using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private const int DecorTab = 3;
        private enum DecorTool { Pick, Allow, Exclude, Reroll, Stamp, Reattach }
        private static readonly string[] DecorTools = {"选取／拖动", "允许区", "留白区", "局部换样", "手摆"};
        private static readonly string[] DecorModes = {"边缘点缀", "连续覆盖", "中近景", "近景剪影"};
        private static readonly string[] DecorSides = {"顶面", "左墙", "右墙", "洞顶"};
        private static readonly TerrainSlot[] Sides = {TerrainSlot.Top,TerrainSlot.Left,TerrainSlot.Right,TerrainSlot.Ceiling};
        [SerializeField] private string decorGroupId, decorKey;
        private DecorTool decorTool;
        private TerrainDecorMode newMode;
        private int candidateIndex, previewBackdrop;
        private bool createGroupFoldout, ruleFoldout, regionsFoldout, candidateFoldout, manualFoldout, libraryFoldout;
        private bool configureDecor, candidateDetails;
        private TerrainDecorRegion editingRegion, inspectedRegion;
        private bool showRegionHistory;
        private bool paintDecorRegion;
        private string decorQuery="";
        private TerrainForegroundDraft foregroundPreview;
        private TerrainDecorGroup foregroundGroup;
        private Rect foregroundArea = new Rect(-12,-3,24,10);
        private TerrainDecorGroup ActiveDecor => map?.decorGroups?.FirstOrDefault(g => g != null && g.id == decorGroupId)
            ?? (pendingMap == map && pendingFamily?.id == decorGroupId ? pendingFamily : null);
        private TerrainPart CurrentDecor => string.IsNullOrEmpty(decorKey) ? null :
            ActiveDecor == null ? null : result?.Parts.FirstOrDefault(p => p.Key == decorKey && p.DecorGroup == ActiveDecor);
        private static bool IsEdge(TerrainDecorGroup g) => g.mode==TerrainDecorMode.Scatter || g.mode==TerrainDecorMode.Cover;
        private static void Ping(UnityEngine.Object obj) { if (obj!=null) EditorGUIUtility.PingObject(obj); }

        private void DrawDecorPanel()
        {
            int page = GUILayout.Toolbar(decorPage, new[] { "石前修饰", "石后修饰", "旧布置与前景草案" });
            if (page != decorPage) SwitchDecorPage(page);
            if (decorPage < 2) { DrawFamilyPanel(); return; }
            if (map.decorGroups == null) return;
            var groups=map.decorGroups.Where(g=>g!=null && g.family==null).ToArray();
            if (ActiveDecor==null && groups.Length>0) ChangeDecorGroup(groups[0]);
            createGroupFoldout=EditorGUILayout.Foldout(createGroupFoldout || groups.Length==0,"新建布置组",true);
            if(createGroupFoldout) using(new EditorGUILayout.HorizontalScope()) {
                newMode=(TerrainDecorMode)EditorGUILayout.Popup("新组类型",(int)newMode,DecorModes);
                using(new EditorGUI.DisabledScope(!CanEdit))
                if(GUILayout.Button("添加布置组",GUILayout.Width(100))) {
                    var g=new TerrainDecorGroup {id=Guid.NewGuid().ToString("N"),mode=newMode,label=DecorModes[(int)newMode],
                        naturalCover=newMode==TerrainDecorMode.Cover,requireCoverRegion=newMode==TerrainDecorMode.Cover};
                    if(!IsEdge(g)){g.draftForeground=true;g.order=newMode==TerrainDecorMode.NearForeground?18:10;g.parallax=newMode==TerrainDecorMode.NearForeground?-.13f:-.06f;}
                    Edit("添加布置组",()=>map.decorGroups.Add(g));ChangeDecorGroup(g);createGroupFoldout=false;return;
                }
            }
            var group=ActiveDecor;
            if(group==null){EditorGUILayout.HelpBox("选择布置类型，添加当前地图的第一组。",MessageType.Info);return;}
            int columns=Mathf.Max(1,Mathf.FloorToInt((position.width-36)/134));
            for(int row=0;row<groups.Length;row+=columns){
                using(new EditorGUILayout.HorizontalScope()){
                    for(int i=row;i<Mathf.Min(groups.Length,row+columns);i++){
                        var entry=groups[i];
                        using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox,GUILayout.Width(126))){
                            var card=GUILayoutUtility.GetRect(116,44,GUILayout.ExpandWidth(false));
                            var images=entry.candidates.Where(c=>c?.art!=null).Select(c=>c.art).Distinct().Take(3).ToArray();
                            if(images.Length==0)GUI.Label(card,"暂无候选图件",EditorStyles.centeredGreyMiniLabel);
                            for(int j=0;j<images.Length;j++)
                                DrawDecorThumb(new Rect(card.x+j*card.width/images.Length,card.y,card.width/images.Length,card.height),images[j]);
                            if(entry==group)EditorGUI.DrawRect(new Rect(card.x,card.yMax-2,card.width,2),Color.cyan);
                            bool picked=GUI.Button(card,new GUIContent("",entry.label),GUIStyle.none);
                            if(GUILayout.Button(entry.label,EditorStyles.miniButton)||picked){
                                if(entry!=group){ChangeDecorGroup(entry);Repaint();GUIUtility.ExitGUI();}
                            }
                        }
                    }
                    GUILayout.FlexibleSpace();
                }
            }
            using(new EditorGUI.DisabledScope(!CanEdit)) {
                using(new EditorGUILayout.HorizontalScope()){
                    bool enabled=GUILayout.Toggle(group.enabled,"显示",EditorStyles.miniButton);
                    bool locked=GUILayout.Toggle(group.locked,"锁定此组",EditorStyles.miniButton);
                    if(enabled!=group.enabled || locked!=group.locked)Edit("调整布置组状态",()=>{group.enabled=enabled;group.locked=locked;});
                    if(GUILayout.Button("重新生成当前地图",EditorStyles.miniButton))Refresh(true);
                }
                using(new EditorGUI.DisabledScope(group.locked)){
                    if(group.mode==TerrainDecorMode.Cover && group.naturalCover)DrawCoverSample(group);
                    if(group.Foreground && group.draftForeground)DrawForegroundDraft(group);
                    EditorGUILayout.Space(4);
                    if(!captureBrush) {
                        if(GUILayout.Button("启用修饰 Scene 画笔"))captureBrush=true;
                    } else EditorGUILayout.LabelField("Scene 工具",EditorStyles.boldLabel);
                    int tool=GUILayout.Toolbar(decorTool==DecorTool.Reattach?-1:(int)decorTool,DecorTools);
                    if(tool>=0 && tool!=(int)decorTool) {CancelStroke();decorTool=(DecorTool)tool;captureBrush=true;}
                    bool region=decorTool==DecorTool.Allow || decorTool==DecorTool.Exclude || decorTool==DecorTool.Reroll;
                    if(region)paintDecorRegion=GUILayout.Toolbar(paintDecorRegion?1:0,new[]{"矩形区域","区域笔刷"},EditorStyles.miniButton)==1;
                    string hint=decorTool==DecorTool.Pick?"点击当前组图件，拖动移动，Shift 拖动改变大小。":
                        decorTool==DecorTool.Stamp?"点击放置当前候选素材。":decorTool==DecorTool.Reattach?"点击新的合法支撑面。Esc 取消。":
                        (paintDecorRegion?"在 Scene 涂画，顶部滑条调整笔宽。":"在 Scene 拖出矩形。")+"Shift 擦除同类区域，松手提交。";
                    EditorGUILayout.LabelField(hint,EditorStyles.wordWrappedMiniLabel);
                    if(!IsEdge(group) && !group.draftForeground && !group.regions.Any(r=>r!=null && r.kind==TerrainDecorRegionKind.Allow))
                        EditorGUILayout.HelpBox("先绘制允许区，前景才会自动出现。",MessageType.Info);
                    DrawRegionDisplayToggle(group);
                    DrawFamilyRegionHistory(group);
                    DrawDecorInstance(group);
                    DrawManualHistory(group);
                    configureDecor=EditorGUILayout.Foldout(configureDecor,"配置本组素材与生成规则",true);
                    if(configureDecor){
                    ruleFoldout=EditorGUILayout.Foldout(ruleFoldout,"整组规则 · "+group.label,true);
                    if(ruleFoldout) DrawDecorRule(group);
                    DrawDecorCandidates(group);
                    }
                }
            }
        }

        private void ChangeDecorGroup(TerrainDecorGroup g)
        {
            configureDecor=false;regionsFoldout=false;status=null;foregroundPreview=null;CancelStroke();decorGroupId=g.id;decorKey=null;candidateIndex=0;decorTool=DecorTool.Pick;
            candidateDetails=false;DismissRegionGuides();candidateFoldout=false;SceneView.RepaintAll();
        }

        private void DrawForegroundDraft(TerrainDecorGroup g)
        {
            var area=g.regions.LastOrDefault(r=>r!=null && r.kind==TerrainDecorRegionKind.Allow);
            using(new EditorGUILayout.HorizontalScope()){
                bool room=GUILayout.Button("预览整个房间");
                bool latest=false;
                using(new EditorGUI.DisabledScope(area==null))
                    latest=GUILayout.Button("预览最后画的允许区");
                if(latest || (room && map.tiles.Count>0)){
                    foregroundArea=latest?area.rect:Rect.MinMaxRect(map.tiles.Min(t=>t.point.x),map.tiles.Min(t=>t.point.y),
                        map.tiles.Max(t=>t.point.x)+1,map.tiles.Max(t=>t.point.y)+1);
                    foregroundPreview=new TerrainForegroundDraft(map,g,foregroundArea);
                    foregroundGroup=g;captureBrush=true;status=null;SceneView.RepaintAll();
                }
                using(new EditorGUI.DisabledScope(foregroundPreview==null || foregroundGroup!=g)){
                    if(GUILayout.Button(foregroundPreview==null?"放入地图":"放入地图（"+foregroundPreview.Preview.Parts.Count+" 件）")){
                        var proposal=foregroundPreview;foregroundPreview=null;
                        Edit("采用前景选区草案",()=>proposal.Apply(g));
                    }
                    if(GUILayout.Button("取消预览")){foregroundPreview=null;SceneView.RepaintAll();}
                }
            }
            if(foregroundPreview!=null && foregroundGroup==g)
                EditorGUILayout.LabelField("待采用 "+foregroundPreview.Preview.Parts.Count+" 件 · Scene 青色范围",EditorStyles.miniLabel);
        }

        private void DrawDecorRule(TerrainDecorGroup g)
        {
            EditorGUI.BeginChangeCheck();
            string label=EditorGUILayout.DelayedTextField("组名",g.label);
            bool natural=g.naturalCover, requireRegion=g.requireCoverRegion;
            if(g.mode==TerrainDecorMode.Cover){
                natural=EditorGUILayout.Toggle("使用中段与自然端头",natural);
                if(natural)requireRegion=EditorGUILayout.Toggle("仅在覆盖允许区内",requireRegion);
            }
            bool edge=IsEdge(g);
            bool attached=edge || EditorGUILayout.Toggle("依附地形",g.attached);
            var side=g.side;
            if(attached)side=Sides[GUILayout.Toolbar(Mathf.Max(0,Array.IndexOf(Sides,g.side)),new[]{"↑ 地面上方","← 左墙外侧","→ 右墙外侧","↓ 洞顶下方"})];
            string kitId=g.kit;
            if(attached) {
                var kits=map.kits.Where(k=>k!=null).ToArray();
                string[] labels=new[]{"全部套件"}.Concat(kits.Select(k=>k.name)).ToArray();
                int current=Array.FindIndex(kits,k=>k.Id==g.kit)+1;
                int sel=EditorGUILayout.Popup("适用套件",current,labels);
                if(sel!=current)kitId=sel==0?null:kits[sel-1].Id;
            }
            float density=g.density,spacing=g.spacing;bool clustered=g.clustered;
            if(g.mode!=TerrainDecorMode.Cover){
                density=Mathf.Clamp01(EditorGUILayout.DelayedFloatField("密度（0–1）",density));
                spacing=Mathf.Max(.1f,EditorGUILayout.DelayedFloatField("最小间距（格）",spacing));
                clustered=EditorGUILayout.Toggle("成簇分布",clustered);
            }
            var scale=g.scaleRange;
            if(g.mode!=TerrainDecorMode.Cover){
                scale=EditorGUILayout.Vector2Field("缩放范围（最小／最大）",scale);
                scale.x=Mathf.Clamp(scale.x,.05f,20);scale.y=Mathf.Clamp(scale.y,scale.x,20);
            }
            float corner=g.cornerClearance,offset=g.offset;
            if(attached){
                corner=Mathf.Max(0,EditorGUILayout.DelayedFloatField("角部避让（格）",corner));
                offset=EditorGUILayout.DelayedFloatField("沿法线偏移（格）",offset);
            }
            int seed=EditorGUILayout.DelayedIntField("整组种子",g.seed);
            int order=EditorGUILayout.DelayedIntField("绘制顺序",g.order);
            float parallax=g.parallax;
            if(!attached)parallax=EditorGUILayout.DelayedFloatField("镜头视差",parallax);
            float light=Mathf.Clamp01(EditorGUILayout.DelayedFloatField("受光比例（0–1）",g.light));
            Color tint=EditorGUILayout.ColorField("组颜色",g.tint);
            if(EditorGUI.EndChangeCheck())Edit("修改本图布置组",()=>{
                g.naturalCover=natural;g.requireCoverRegion=requireRegion;
                g.label=label;g.attached=attached;g.side=side;g.kit=kitId;g.density=density;g.spacing=spacing;g.scaleRange=scale;
                g.clustered=clustered;g.cornerClearance=corner;g.offset=offset;g.seed=seed;g.order=order;g.parallax=parallax;g.light=light;g.tint=tint;
            });
        }

        private static string RegionKindLabel(TerrainDecorRegionKind kind)
            => kind == TerrainDecorRegionKind.Allow ? "覆盖" : kind == TerrainDecorRegionKind.Exclude ? "留白" : "局部换样";

        private bool IsRegionInspected(TerrainDecorGroup group, TerrainDecorRegion region)
            => group == ActiveDecor && region != null && region == inspectedRegion;

        private void DrawRegionDisplayToggle(TerrainDecorGroup group)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                bool show = GUILayout.Toggle(showRegionHistory, $"显示本组历史线框（{group.regions.Count}）", EditorStyles.miniButton);
                if (show != showRegionHistory)
                {
                    if (show) showRegionHistory = true;
                    else DismissRegionGuides();
                    SceneView.RepaintAll();
                }
                if (inspectedRegion != null && GUILayout.Button("隐藏定位框", EditorStyles.miniButton))
                {
                    DismissRegionGuides();
                    SceneView.RepaintAll();
                }
            }
        }

        private void DrawFamilyRegionHistory(TerrainDecorGroup group)
        {
            regionsFoldout = EditorGUILayout.Foldout(regionsFoldout, $"本组笔画记录（{group.regions.Count}）", true);
            if (!regionsFoldout) return;
            DrawDecorRegions(group);
            if (group.regions.Count > 0 && GUILayout.Button("清空本组笔画…"))
            {
                string target = group.family == null ? group.label : FamilyTargetLabel(group) + " / " + group.label;
                if (EditorUtility.DisplayDialog("清空笔画", $"清空「{target}」的 {group.regions.Count} 条范围并重新铺设？可撤销。", "清空笔画", "取消"))
                    RemoveFamilyRegions(group,null,true);
            }
        }

        private bool CanChangeRegions(TerrainDecorGroup group)
        {
            if (!CanEdit || root.frozen || !MatchesDecorTarget(group) || group.locked || !group.enabled) return false;
            var layer = map.DecorLayer(group);
            return layer != null && !layer.locked && map.Visible(layer) && IsLayerShown(layer.kind,layer.Id);
        }

        private bool RemoveFamilyRegions(TerrainDecorGroup group, TerrainDecorRegion region, bool all)
        {
            if (!CanChangeRegions(group) || group.regions.Count == 0 || (!all && !group.regions.Contains(region))) return false;
            Edit(all ? "清空本组笔画" : "删除本组笔画", () => {
                if (all) group.regions.Clear();
                else group.regions.Remove(region);
            });
            if (all || inspectedRegion == region || editingRegion == region) DismissRegionGuides();
            SceneView.RepaintAll();
            return true;
        }

        private void DrawDecorRegions(TerrainDecorGroup g)
        {
            for(int i=g.regions.Count-1;i>=0;i--){
                var r=g.regions[i];if(r==null)continue;
                using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox)){
                    using(new EditorGUILayout.HorizontalScope()){
                        GUILayout.Label($"#{i+1}  {RegionKindLabel(r.kind)}    {r.rect.width:0.#} × {r.rect.height:0.#} 格");
                        if(GUILayout.Button(editingRegion==r?"收起坐标":"精调坐标",GUILayout.Width(72)))editingRegion=editingRegion==r?null:r;
                        if(GUILayout.Button("定位",GUILayout.Width(46))) {inspectedRegion=r;FrameDecor(r.rect.center,GroupPlane(g));SceneView.RepaintAll();}
                        if(GUILayout.Button("移除",GUILayout.Width(46))){RemoveFamilyRegions(g,r,false);return;}
                    }
                    if(editingRegion!=r)continue;
                    Rect rect=EditorGUILayout.RectField("范围（格）",r.rect);
                    int seed=r.kind==TerrainDecorRegionKind.Reroll?EditorGUILayout.DelayedIntField("局部种子",r.seed):r.seed;
                    if((rect!=r.rect || seed!=r.seed) && rect.width>0 && rect.height>0 && CanChangeRegions(g))
                        Edit("调整区域",()=>{r.rect=rect;r.seed=seed;});
                }
            }
        }

        private void FrameDecor(Vector2 cells, Matrix4x4? display = null)
        {
            var view=SceneView.lastActiveSceneView;
            if(view!=null && root!=null){view.pivot=(display ?? root.transform.localToWorldMatrix).MultiplyPoint3x4(cells*map.cellSize);view.Repaint();}
        }

        private void DrawCoverSample(TerrainDecorGroup g)
        {
            EditorGUILayout.LabelField("当前地图接续效果 · "+TerrainWorkshopShelf.Label(g.side),EditorStyles.boldLabel);
            var art=g.candidates.ElementAtOrDefault(candidateIndex)?.art;
            var groupParts=result?.Parts.Where(p=>p.DecorGroup==g).ToArray() ?? Array.Empty<TerrainPart>();
            int wrong=g.candidates.Count(c=>c!=null && c.enabled && c.coverSide!=g.side);
            if(wrong>0)EditorGUILayout.HelpBox($"{wrong} 件已启用候选的方向与本组支撑面不符，自动铺设会跳过。可在整组规则改支撑面，或点具体裁片检查可用方向。",MessageType.Warning);
            var focus=groupParts.FirstOrDefault(p=>p.Art==art) ?? groupParts.FirstOrDefault();
            if(focus==null){EditorGUILayout.LabelField("当前地图没有本组实例。请检查组开关、允许区、方向和匹配接点。",EditorStyles.wordWrappedMiniLabel);return;}
            var rect=GUILayoutUtility.GetRect(1,110,GUILayout.ExpandWidth(true));
            if(Event.current.type!=EventType.Repaint)return;
            EditorGUI.DrawRect(rect,new Color(.14f,.20f,.26f));
            float zoom=Mathf.Min(rect.width/8f,rect.height/3f)/TerrainScale.Cell(map);
            Vector2 center=focus.Bounds.center;
            Vector2 Screen(Vector2 p)=>rect.size*.5f+Vector2.Scale(p-center,new Vector2(zoom,-zoom));
            var visible=new Rect(center-rect.size/(2*zoom),rect.size/zoom);
            DrawMappedParts(rect,result.Parts.Where(p=>p.Bounds.Overlaps(visible) &&
                (p.Layer==TerrainLayerKind.Body || p.Layer==TerrainLayerKind.Border || p.DecorGroup==g)),Screen);
        }

        private void DrawDecorCandidates(TerrainDecorGroup g)
        {
            EditorGUILayout.LabelField("本组候选素材",EditorStyles.boldLabel);
            libraryFoldout=EditorGUILayout.Foldout(libraryFoldout,"添加候选 · 从地图素材库点图",true);
            if(libraryFoldout && map.library!=null){
                decorQuery=EditorGUILayout.TextField("按名称／用途筛选",decorQuery);
                var matches=(map.library.items??Array.Empty<TerrainArt>()).Where(a=>a!=null &&
                    (a.name+" "+a.purpose).IndexOf(decorQuery??"",StringComparison.OrdinalIgnoreCase)>=0).ToArray();
                for(int i=0;i<matches.Length;i+=4){
                    using(new EditorGUILayout.HorizontalScope())
                    for(int j=i;j<Math.Min(i+4,matches.Length);j++){
                        var choice=matches[j];
                        using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox,GUILayout.Width(80))){
                            var thumb=GUILayoutUtility.GetRect(68,48);DrawDecorThumb(thumb,choice);
                            if(GUI.Button(thumb,new GUIContent("",choice.name+" · 点击加入或选中"),GUIStyle.none))AddDecorCandidate(g,choice);
                            GUILayout.Label(g.candidates.Any(c=>c?.art==choice)?"已加入":choice.name,EditorStyles.miniLabel);
                        }
                    }
                }
            }
            if(g.candidates.Count==0)return;
            candidateIndex=Mathf.Clamp(candidateIndex,0,g.candidates.Count-1);
            previewBackdrop=GUILayout.Toolbar(previewBackdrop,new[]{"棋盘底","浅底","深底"},EditorStyles.miniButton);
            var groups=g.candidates.Where(item=>item!=null).GroupBy(item=>g.mode==TerrainDecorMode.Cover && g.naturalCover ? (int)item.coverRole : -1)
                .OrderBy(row=>row.Key==(int)TerrainCoverRole.LeftEnd?-2:row.Key);
            foreach(var bucket in groups){
            if(bucket.Key>=0)GUILayout.Label(new[]{"中段候选","起点／左端","终点／右端","短整丛"}[bucket.Key],EditorStyles.boldLabel);
            var items=bucket.ToArray();
            for(int start=0;start<items.Length;start+=4){
                using(new EditorGUILayout.HorizontalScope()){
                    for(int j=start;j<Mathf.Min(start+4,items.Length);j++){
                        var item=items[j];int i=g.candidates.IndexOf(item);
                        using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox,GUILayout.Width(80))){
                            var rect=GUILayoutUtility.GetRect(68,56);
                            DrawDecorThumb(rect,item.art);
                            if(GUI.Button(rect,GUIContent.none,GUIStyle.none)){candidateIndex=i;candidateFoldout=true;candidateDetails=false;}
                            GUILayout.Label(item.art!=null?item.art.name:"缺少图件",EditorStyles.miniLabel);
                            if(!item.enabled || item.status!=TerrainDecorStatus.Ready)GUILayout.Label("未自动铺设",EditorStyles.miniLabel);
                            if(i==candidateIndex)EditorGUI.DrawRect(new Rect(rect.x,rect.yMax-2,rect.width,2),Color.cyan);
                        }
                    }
                }
            }
            }
            var c=g.candidates[candidateIndex];
            if(c==null)return;
            candidateFoldout=EditorGUILayout.Foldout(candidateFoldout,"本组素材标定 · "+(c.art!=null?c.art.name:"缺少图件"),true);
            if(!candidateFoldout)return;
            bool automatic=c.enabled && c.status==TerrainDecorStatus.Ready;
            if(EditorGUILayout.Toggle("参与自动铺设",automatic)!=automatic)
                Edit("调整自动铺设",()=>{c.enabled=!automatic;c.status=automatic?TerrainDecorStatus.ManualOnly:TerrainDecorStatus.Ready;});
            if(g.mode==TerrainDecorMode.Cover && g.naturalCover && c.coverSide!=g.side)
            {
                var target=TerrainWorkshopShelf.Label(c.coverSide);
                EditorGUILayout.HelpBox("本组正在寻找"+TerrainWorkshopShelf.Label(g.side)+"。这张图件适用"+target+"，继续画允许区也无法让它自动生成。",MessageType.Warning);
                if(GUILayout.Button("将本组支撑面改为「"+target+"」并重新生成")){
                    Edit("按图件方向调整整组支撑面",()=>g.side=c.coverSide);
                    status="本组已按"+target+"重新生成。";
                    SceneView.RepaintAll();
                    GUIUtility.ExitGUI();
                }
            }
            candidateDetails=EditorGUILayout.Foldout(candidateDetails,"精调此图件 · 概率、尺寸与接点",true);
            if(!candidateDetails)return;
            var art=c.art;
            if(art!=null){
                EditorGUILayout.LabelField(art.purpose+" · "+art.origin,EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField(art.Image!=null?AssetDatabase.GetAssetPath(art.Image):"缺少原图",EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField("裁区（像素） "+art.Pixels+"　世界尺寸 "+(c.size*map.cellSize).ToString("F2"),EditorStyles.wordWrappedMiniLabel);
                var refs=map.decorGroups.Where(gr=>gr!=null && gr.candidates.Any(row=>row?.art==art)).Select(gr=>gr.label);
                EditorGUILayout.LabelField("本图引用组　"+string.Join("、",refs),EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField("本组朝向　"+(IsEdge(g)||g.attached?TerrainWorkshopShelf.Label(g.side):"自由构图")+" · 保持原图方向",EditorStyles.wordWrappedMiniLabel);
                DrawDecorCalibration(c,g.mode==TerrainDecorMode.Cover);
                if(GUILayout.Button("定位原图／Sprite"))Ping(art.sprite!=null?(UnityEngine.Object)art.sprite:art.Image);
            }
            EditorGUI.BeginChangeCheck();
            float weight=Mathf.Max(0,EditorGUILayout.DelayedFloatField("候选权重",c.weight));
            var size=EditorGUILayout.Vector2Field("尺寸（格）",c.size);size.x=Mathf.Max(.01f,size.x);size.y=Mathf.Max(.01f,size.y);
            var pivot=EditorGUILayout.Vector2Field("锚点（0–1）",c.pivot);pivot.x=Mathf.Clamp01(pivot.x);pivot.y=Mathf.Clamp01(pivot.y);
            float support=Mathf.Max(0,EditorGUILayout.DelayedFloatField("所需支撑宽（格）",c.support));
            bool mirror=EditorGUILayout.Toggle("允许水平镜像",c.mirror);
            var span=c.span;
            var role=c.coverRole;var direction=c.coverSide;var join=c.coverJoin;
            if(g.mode==TerrainDecorMode.Cover){
                if(g.naturalCover){
                    role=(TerrainCoverRole)EditorGUILayout.Popup("覆盖用途",(int)role,new[]{"连续中段","自然左端／起点","自然右端／终点","短整丛"});
                    direction=Sides[EditorGUILayout.Popup("可用方向",Mathf.Max(0,Array.IndexOf(Sides,direction)),DecorSides)];
                    join=EditorGUILayout.DelayedTextField("匹配接点",join??"");
                }
                span=EditorGUILayout.Vector2Field("连续裁区 U（起／终）",span);
                span.x=Mathf.Clamp(span.x,0,.999f);span.y=Mathf.Clamp(span.y,span.x+.001f,1);
            }
            if(EditorGUI.EndChangeCheck())Edit("校准本组候选",()=>{
                c.coverRole=role;c.coverSide=direction;c.coverJoin=join;
                c.weight=weight;c.size=size;c.pivot=pivot;c.support=support;c.mirror=mirror;c.span=span;
            });
            if(GUILayout.Button("从本组移除候选"))Edit("移除候选",()=>g.candidates.Remove(c));
        }

        private void AddDecorCandidate(TerrainDecorGroup g,TerrainArt art)
        {
            int index=g.candidates.FindIndex(c=>c!=null && c.art==art);
            if(index<0){
                var sz=art.PixelSize;
                var c=new TerrainDecorCandidate {art=art,size=new Vector2(1,sz.y/Mathf.Max(1,sz.x)),status=TerrainDecorStatus.Ready};
                Edit("加入本组候选",()=>g.candidates.Add(c));index=g.candidates.Count-1;
            }
            candidateIndex=index;candidateFoldout=true;
        }

        private void DrawDecorThumb(Rect rect,TerrainArt art,bool flipX=false,bool flipY=false)
        {
            if(Event.current.type!=EventType.Repaint)return;
            EditorGUI.DrawRect(rect,previewBackdrop==1?new Color(.8f,.8f,.8f):new Color(.16f,.16f,.16f));
            if(previewBackdrop==0){
                for(int y=0;y<rect.height;y+=8)for(int x=0;x<rect.width;x+=8)
                    if((x/8+y/8)%2==0)EditorGUI.DrawRect(new Rect(rect.x+x,rect.y+y,Mathf.Min(8,rect.width-x),Mathf.Min(8,rect.height-y)),new Color(.27f,.27f,.27f));
            }
            if(art==null || art.Image==null)return;
            var size=art.PixelSize;
            float factor=Mathf.Min(rect.width/Mathf.Max(1,size.x),rect.height/Mathf.Max(1,size.y));
            var uv=art.UV;
            if(flipX){uv.x+=uv.width;uv.width=-uv.width;}
            if(flipY){uv.y+=uv.height;uv.height=-uv.height;}
            GUI.DrawTextureWithTexCoords(new Rect(rect.center-size*factor*.5f,size*factor),art.Image,uv,true);
        }

        private void DrawDecorCalibration(TerrainDecorCandidate c,bool cover)
        {
            var box=GUILayoutUtility.GetRect(100,108,GUILayout.ExpandWidth(true));
            DrawDecorThumb(box,c.art);
            if(Event.current.type!=EventType.Repaint)return;
            var pixels=c.art.PixelSize;
            float factor=Mathf.Min(box.width/Mathf.Max(1,pixels.x),box.height/Mathf.Max(1,pixels.y));
            Rect image=new Rect(box.center-pixels*factor*.5f,pixels*factor);
            Vector2 anchor=Rect.NormalizedToPoint(image,new Vector2(c.pivot.x,1-c.pivot.y));
            if(cover){
                float from=image.x+image.width*c.span.x, to=image.x+image.width*c.span.y;
                EditorGUI.DrawRect(new Rect(from,image.y,1,image.height),Color.cyan);
                EditorGUI.DrawRect(new Rect(to,image.y,1,image.height),Color.cyan);
                EditorGUI.DrawRect(new Rect(from,anchor.y,to-from,1),Color.cyan);
            }
            EditorGUI.DrawRect(new Rect(anchor.x-4,anchor.y-1,8,2),Color.yellow);
            EditorGUI.DrawRect(new Rect(anchor.x-1,anchor.y-4,2,8),Color.yellow);
        }
    }
}
