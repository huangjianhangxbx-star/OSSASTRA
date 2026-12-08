using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private int decorControl;
        private Vector2 decorDown, decorPointer;
        private Vector2 decorDownGui;
        private const float DecorDragThreshold = 4f;
        private bool decorDidDrag;
        private bool decorScaling;
        private TerrainDecorGroup gestureGroup;
        private TerrainDecorEdit dragSnapshot;
        private readonly HashSet<Vector2Int> decorCells=new HashSet<Vector2Int>();

        private void SelectDecor(TerrainPart p)
        {
            if(p?.DecorGroup==null)return;
            var group=p.DecorGroup;
            decorPage=group.family==null?2:(map.DecorLayer(group)?.kind==TerrainLayerKind.RearDecor?1:0);
            selectedFamily=FamilyIdentity(group);
            selectedOutput=group.outputLayerId;
            if (decorPage==0) lastFrontOutput=selectedOutput;
            if (decorPage==1) lastRearOutput=selectedOutput;
            if(ActiveDecor!=p.DecorGroup) {
                stampMember=null;
                ResetFamilySlotBrowser();
                ChangeDecorGroup(p.DecorGroup);
            }
            decorKey=p.Key;
            tab=DecorTab;
            decorTool=DecorTool.Pick;
            captureBrush=true;
            Repaint();
        }

        private void StoreDecor(TerrainDecorGroup g,TerrainDecorEdit edit,string label)
        {
            if (!CanWriteDecorTarget(g)) return;
            Edit(label,()=>{
                if(g.family!=null && !map.decorGroups.Contains(g)){map.EnsureDecorLayers();map.decorGroups.Add(g);}
                g.edits.RemoveAll(e=>e!=null && e.key==edit.key);g.edits.Add(edit);
            });
            if(pendingFamily==g)pendingFamily=null;
            decorKey=edit.key;
        }

        private TerrainDecorEdit EditableSnapshot(TerrainDecorGroup g,TerrainPart p)
        {
            var old=g.edits.FirstOrDefault(i=>i!=null && i.key==p.Key);
            return old!=null?old.Copy():TerrainDecorEdit.From(p,map.cellSize);
        }

        private void DrawDecorInstance(TerrainDecorGroup g)
        {
            if(string.IsNullOrEmpty(decorKey))return;
            var part=CurrentDecor;
            var record=g.edits.FirstOrDefault(i=>i!=null && i.key==decorKey);
            if(part==null && record==null)return;
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("本处实例",EditorStyles.boldLabel);
            var edit=record==null?TerrainDecorEdit.From(part,map.cellSize):record.Copy();
            if(record?.deleted==true){
                EditorGUILayout.LabelField("此处已保留空白。",EditorStyles.wordWrappedMiniLabel);
                if(GUILayout.Button("清除本处删除记忆"))RestoreDecor(g,edit);
                return;
            }
            if(part==null && g.enabled) {
                var warning=result?.Issues.FirstOrDefault(i=>i.Key==decorKey);
                EditorGUILayout.HelpBox(warning?.Message ?? "本处人工记录未参与当前显示。",MessageType.Warning);
            }
            EditorGUILayout.LabelField((edit.art!=null?edit.art.name:"缺少图件")+" · "+
                (edit.attached?TerrainWorkshopShelf.Label(edit.side)+"支撑 "+edit.support:"地图构图坐标")+
                " · "+(record==null?"自动铺设":ManualEditKind(record)),EditorStyles.wordWrappedLabel);
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button("定位场景"))FrameDecor(edit.position,EditingPlane(map.DecorLayer(g),edit.attached,g));
                if(GUILayout.Button("定位原素材") && edit.art!=null)Ping(edit.art.sprite!=null?(UnityEngine.Object)edit.art.sprite:edit.art.Image);
                if(GUILayout.Button(edit.locked?"解除锁定":"锁定本件")){edit.locked=!edit.locked;StoreDecor(g,edit,"修改实例锁定");return;}
            }
            using(new EditorGUI.DisabledScope(edit.locked)){
                EditorGUI.BeginChangeCheck();
                var art=edit.art;
                if(g.family==null)art=(TerrainArt)EditorGUILayout.ObjectField("本件替换",edit.art,typeof(TerrainArt),false);
                else if(part!=null)DrawFamilyReplacements(g,part,edit);
                Vector2 pos=EditorGUILayout.Vector2Field("锚点位置（格）",edit.position);
                Vector2 size=EditorGUILayout.Vector2Field("本件尺寸（格）",edit.size);
                if(EditorGUI.EndChangeCheck() && art!=null && art.Image!=null && size.x>.001f && size.y>.001f){
                    CommitDecorTransform(g,edit,art,pos,size);
                }
                using(new EditorGUILayout.HorizontalScope()){
                    var candidate=g.candidates.ElementAtOrDefault(candidateIndex);
                    if(candidate?.art!=null && candidate.art!=edit.art && GUILayout.Button("换成所选候选"))
                        CommitDecorTransform(g,edit,candidate.art,edit.position,edit.size);
                    if(GUILayout.Button("重新附着")){decorTool=DecorTool.Reattach;captureBrush=true;}
                    if(edit.attached && GUILayout.Button("转为构图")){edit.attached=false;StoreDecor(g,edit,"转为构图定位");}
                    if(GUILayout.Button(edit.key.StartsWith("hand:",StringComparison.Ordinal)?"删除手摆件":"删除并留白")){
                        DeleteDecorInstance(g,edit);return;
                    }
                }
            }
            if(record!=null && GUILayout.Button(record.key.StartsWith("hand:")?"移除手摆记录":"恢复本处自动布置"))RestoreDecor(g,edit);
        }

        private void RestoreDecor(TerrainDecorGroup g,TerrainDecorEdit record)
        {
            Edit("清除本处人工记录",()=>g.edits.RemoveAll(i=>i!=null && i.key==record.key));
        }

        private void DeleteDecorInstance(TerrainDecorGroup g,TerrainDecorEdit edit)
        {
            if(edit.key.StartsWith("hand:",StringComparison.Ordinal)){
                RestoreDecor(g,edit);
                return;
            }
            edit.deleted=true;
            StoreDecor(g,edit,"删除并保留空白");
        }

        private static string ManualEditKind(TerrainDecorEdit edit)
        {
            if(edit.deleted)return "已留白";
            bool placed=edit.key?.StartsWith("hand:",StringComparison.Ordinal)==true;
            if(edit.locked)return placed?"手摆件 · 已锁定":"自动件 · 已锁定";
            return placed?"手摆新增":"自动件手调";
        }

        private void DrawManualHistory(TerrainDecorGroup g)
        {
            manualFoldout=EditorGUILayout.Foldout(manualFoldout,"人工记录与留白（"+g.edits.Count+"）",true);
            if(!manualFoldout)return;
            foreach(var item in g.edits){
                if(item==null)continue;
                string label=ManualEditKind(item)+" · "+item.art?.name+"　"+item.position.ToString("F1");
                if(GUILayout.Button(label,EditorStyles.miniButton)){
                    CancelDecorGesture();decorTool=DecorTool.Pick;decorKey=item.key;FrameDecor(item.position,EditingPlane(map.DecorLayer(g),item.attached,g));SceneView.RepaintAll();
                }
            }
        }

        private void CancelDecorGesture()
        {
            if(decorControl!=0 && GUIUtility.hotControl==decorControl)GUIUtility.hotControl=0;
            decorControl=0;gestureGroup=null;dragSnapshot=null;decorDidDrag=false;decorCells.Clear();ClearFamilyPreview();
        }

        private void DrawDecorScene(SceneView view)
        {
            var g=ActiveDecor;
            if (!MatchesDecorTarget(g) || (decorControl!=0 && !ReferenceEquals(gestureGroup,g))) {
                if(decorControl!=0) CancelDecorGesture();
                return;
            }
            var e=Event.current;
            if(e.type==EventType.Repaint)DrawDecorGuides(g);
            if(!CanWriteDecorTarget(g)){CancelDecorGesture();return;}
            int id=GUIUtility.GetControlID(FocusType.Passive);
            if(e.type==EventType.Layout && !e.alt)HandleUtility.AddDefaultControl(id);
            if(e.type==EventType.KeyDown && !EditorGUIUtility.editingTextField) {
                if(e.keyCode==KeyCode.Escape){
                    if(decorControl==0 && selectedOutput==focusedLayerId)ClearLayerFocus();
                    foregroundPreview=null;CancelDecorGesture();decorTool=DecorTool.Pick;e.Use();view.Repaint();Repaint();return;
                }
                if(e.keyCode==KeyCode.Delete || e.keyCode==KeyCode.Backspace) {
                    var part=CurrentDecor;
                    if(part!=null && !part.Locked)DeleteDecorInstance(g,EditableSnapshot(g,part));
                    e.Use();return;
                }
            }
            if(e.type==EventType.Ignore || e.type==EventType.MouseLeaveWindow){
                CancelDecorGesture();view.Repaint();return;
            }
            var ray=HandleUtility.GUIPointToWorldRay(e.mousePosition);
            var owner = map.DecorLayer(g);
            var pick = decorTool == DecorTool.Pick && e.type == EventType.MouseDown && e.button == 0 && !e.alt
                ? VisibleRayHits(map, result, root.transform, ray, p => p.DecorGroup == g && IsLayerShown(p.Layer,p.LayerId)).FirstOrDefault() : null;
            var display = GroupPlane(g);
            if (decorTool == DecorTool.Pick && (pick ?? CurrentDecor) is TerrainPart target)
                display = EditingPlane(owner,target.DecorAttached,g);
            if (decorTool == DecorTool.Reattach) display = EditingPlane(owner,true);
            if (decorTool == DecorTool.Stamp && g.family != null) display = EditingPlane(owner,false,g);
            if (decorControl != 0 && !GestureMatches(view,display,owner?.Id)) { CancelDepthGesture(); return; }
            if (!TryPointer(display,ray,out var local)) return;
            var point=local/map.cellSize;
            if(e.type==EventType.MouseDown && e.button==0 && !e.alt && HandleUtility.nearestControl==id){
                if(decorTool==DecorTool.Stamp && g.family==null){StampDecor(g,point);}
                else if(decorTool==DecorTool.Reattach){ReattachDecor(g,point);}
                else {
                    decorDown=decorPointer=point;decorDownGui=e.mousePosition;decorDidDrag=false;decorScaling=e.shift;
                    if(decorTool==DecorTool.Pick){
                        var p=pick;
                        decorKey=p?.Key;dragSnapshot=p!=null && !p.Locked?EditableSnapshot(g,p):null;
                    }else if(decorTool!=DecorTool.Stamp && paintDecorRegion)PaintRegionSegment(point,point);
                    gestureGroup=g;
                    RememberGesture(view, display, owner?.Id);
                    GUIUtility.hotControl=decorControl=id;
                    if(g.family!=null && decorTool==DecorTool.Allow)UpdateFamilyPreview(g);
                }
                e.Use();Repaint();view.Repaint();return;
            }
            if(decorControl==0 || GUIUtility.hotControl!=decorControl)return;
            Vector2 travel=e.mousePosition-decorDownGui;
            bool beyondThreshold=decorTool==DecorTool.Pick && decorScaling
                ? Mathf.Abs(travel.y)>=DecorDragThreshold
                : travel.sqrMagnitude>=DecorDragThreshold*DecorDragThreshold;
            if(e.type==EventType.MouseDrag){
                decorDidDrag|=beyondThreshold;
                if(paintDecorRegion && decorTool!=DecorTool.Pick && decorTool!=DecorTool.Stamp)PaintRegionSegment(decorPointer,point);
                decorPointer=point;
                if(g.family!=null && decorTool==DecorTool.Allow)UpdateFamilyPreview(g);
                e.Use();view.Repaint();return;
            }
            if(e.type==EventType.MouseUp && e.button==0){
                if(paintDecorRegion && decorTool!=DecorTool.Pick && decorTool!=DecorTool.Stamp)PaintRegionSegment(decorPointer,point);
                decorPointer=point;
                if(decorTool==DecorTool.Stamp){
                    if(!decorDidDrag && !beyondThreshold)StampDecor(g,point);
                }else if(decorTool==DecorTool.Pick) {
                    if(dragSnapshot!=null && decorDidDrag && beyondThreshold){
                        var next=DragResult();
                        CommitDecorTransform(g,dragSnapshot,next.art,next.position,next.size);
                    }
                }else {
                    var kind=decorTool==DecorTool.Allow?TerrainDecorRegionKind.Allow:
                        decorTool==DecorTool.Exclude?TerrainDecorRegionKind.Exclude:TerrainDecorRegionKind.Reroll;
                        CommitDecorRegion(g,kind,paintDecorRegion?PaintedRows():new[]{RegionRect()},decorScaling);
                }
                CancelDecorGesture();e.Use();view.Repaint();Repaint();
            }
        }

        private static bool DecorPixelVisible(TerrainPart part,Vector2 point)
        {
            if(!PieceUV(part,point,out var uv,out float alpha) || alpha<=.02f)return false;
            var image=part.Art?.Image;
            if(image==null)return true;
            if(image.isReadable)return image.GetPixelBilinear(uv.x,uv.y).a*alpha>.02f;
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null)return true;
            var previous=RenderTexture.active;
            var sample=RenderTexture.GetTemporary(1,1,0,RenderTextureFormat.ARGB32);
            Texture2D pixel=null;
            try {
                Graphics.Blit(image,sample,Vector2.zero,uv);
                RenderTexture.active=sample;
                pixel=new Texture2D(1,1,TextureFormat.RGBA32,false);
                pixel.ReadPixels(new Rect(0,0,1,1),0,0,false);
                return pixel.GetPixel(0,0).a*alpha>.02f;
            } finally {
                RenderTexture.active=previous;
                RenderTexture.ReleaseTemporary(sample);
                if(pixel!=null)DestroyImmediate(pixel);
            }
        }

        private TerrainDecorEdit DragResult()
        {
            var edit=dragSnapshot.Copy();
            if(decorScaling)edit.size*=Mathf.Clamp(Mathf.Exp((decorPointer.y-decorDown.y)*.4f),.05f,20);
            else edit.position+=decorPointer-decorDown;
            return edit;
        }

        private void CommitDecorTransform(TerrainDecorGroup group,TerrainDecorEdit edit,TerrainArt art,Vector2 position,Vector2 size,
            TerrainFamilyMember replacement=null)
        {
            if(edit.locked || group.locked || art==null || art.Image==null || size.x<=0 || size.y<=0)return;
            if(edit.art==art && edit.position==position && edit.size==size)return;
            if(edit.attached && edit.position!=position){
                var support=TerrainDecorGroup.SupportAt(position,edit.side);
                var normal=DecorNormal(edit.side);var air=support+normal;
                var grid=map.Read();
                if(!grid.TryGetKit(new TerrainPoint(support.x,support.y),out var kitId) ||
                    grid.TryGetKit(new TerrainPoint(air.x,air.y),out _) ||
                    (!string.IsNullOrEmpty(group.kit) && kitId!=group.kit)){
                    status="新位置没有合法支撑。如需悬空摆放，请先转为构图。";return;
                }
                edit.support=support;edit.kit=kitId;edit.rebound=true;
            }
            int axis=edit.side==TerrainSlot.Left || edit.side==TerrainSlot.Right?1:0;
            edit.supportWidth*=size[axis]/Mathf.Max(.001f,edit.size[axis]);
            if(edit.art!=art){
                edit.art=art;edit.uv=art.UV;
                var spec=replacement ?? group.candidates?.FirstOrDefault(c=>c?.art==art);
                if(replacement!=null){
                    edit.flip=replacement.flipX;
                    edit.flipY=replacement.flipY;
                }
                // Family junctions reserve both legs and store a single primary support cell.
                if(spec!=null && !(spec is TerrainFamilyMember m && (m.role==TerrainFamilyRole.Convex || m.role==TerrainFamilyRole.Concave)))
                    edit.supportWidth=spec.support*size[axis]/Mathf.Max(.001f,spec.size[axis]);
            }
            edit.position=position;edit.size=size;
            StoreDecor(group,edit,"调整本处实例");
        }

        private static Vector2Int DecorNormal(TerrainSlot side) => side==TerrainSlot.Top?Vector2Int.up:
            side==TerrainSlot.Left?Vector2Int.left:side==TerrainSlot.Right?Vector2Int.right:Vector2Int.down;

        private Rect RegionRect()
        {
            var min=Vector2.Min(decorDown,decorPointer);
            var max=Vector2.Max(decorDown,decorPointer);
            return Rect.MinMaxRect(Mathf.Floor(min.x),Mathf.Floor(min.y),Mathf.Floor(max.x)+1,Mathf.Floor(max.y)+1);
        }

        private void PaintRegionSegment(Vector2 fromPoint,Vector2 toPoint)
        {
            var a=Vector2Int.FloorToInt(fromPoint);var b=Vector2Int.FloorToInt(toPoint);
            foreach(var p in TerrainGrid.Line(new TerrainPoint(a.x,a.y),new TerrainPoint(b.x,b.y)))
                for(int y=0;y<brushWidth;y++)for(int x=0;x<brushWidth;x++)
                    decorCells.Add(new Vector2Int(p.x+x-brushWidth/2,p.y+y-brushWidth/2));
        }

        private Rect[] PaintedRows()
        {
            var rects=new List<Rect>();
            foreach(var row in decorCells.GroupBy(c=>c.y)){
                int start=0,end=0;bool hasRun=false;
                foreach(int x in row.Select(c=>c.x).OrderBy(x=>x)){
                    if(!hasRun || x>end+1){
                        if(hasRun)rects.Add(new Rect(start,row.Key,end-start+1,1));
                        start=x;
                    }
                    end=x;hasRun=true;
                }
                if(hasRun)rects.Add(new Rect(start,row.Key,end-start+1,1));
            }
            return rects.ToArray();
        }

        private void CommitDecorRegion(TerrainDecorGroup g,TerrainDecorRegionKind kind,Rect[] areas,bool subtract)
        {
            if(areas.Length==0 || !CanWriteDecorTarget(g))return;
            if(g.family!=null && !map.decorGroups.Contains(g) && (subtract || kind!=TerrainDecorRegionKind.Allow))return;
            int seed=Guid.NewGuid().GetHashCode();
            var baseline=g.family!=null && FamilyInputsCurrent()?result:null;
            bool migrated=false;
            EditRegion(subtract?"擦除本组区域":"绘制本组区域",()=>{
                if(g.family!=null){
                    migrated=map.EnsureDecorLayers();
                    if(!map.decorGroups.Contains(g))map.decorGroups.Add(g);
                }
                if(!subtract){
                    foreach(var area in areas)g.regions.Add(new TerrainDecorRegion{kind=kind,rect=area,seed=seed});
                    return;
                }
                foreach(var area in areas){
                    var next=new List<TerrainDecorRegion>();
                    foreach(var region in g.regions){
                        if(region==null || region.kind!=kind || !area.Overlaps(region.rect)){next.Add(region);continue;}
                        Rect r=region.rect;
                        float l=Mathf.Max(r.xMin,area.xMin),b=Mathf.Max(r.yMin,area.yMin);
                        float h=Mathf.Min(r.xMax,area.xMax),t=Mathf.Min(r.yMax,area.yMax);
                        void Keep(float x1,float y1,float x2,float y2){
                            if(x2>x1 && y2>y1)next.Add(new TerrainDecorRegion{kind=kind,seed=region.seed,rect=Rect.MinMaxRect(x1,y1,x2,y2)});
                        }
                        Keep(r.xMin,r.yMin,r.xMax,b);Keep(r.xMin,t,r.xMax,r.yMax);
                        Keep(r.xMin,b,l,t);Keep(h,b,r.xMax,t);
                    }
                    g.regions=next;
                }
            },()=>baseline!=null && !migrated ? TerrainAssembly.ReplaceFamily(map,g,baseline) : null);
            if(g.family!=null){pendingFamily=null;SetFamilyFeedback(g,areas);}
        }

        private void StampDecor(TerrainDecorGroup g,Vector2 point)
        {
            if (!CanWriteDecorTarget(g) || g.family != null && !g.FamilyMembers.Contains(stampMember)) return;
            var c=g.family!=null?stampMember:g.candidates.ElementAtOrDefault(candidateIndex);
            if(c?.art==null || c.art.Image==null){
                status="请选择有有效图片的图件。";return;
            }
            var edit=new TerrainDecorEdit{key="hand:"+Guid.NewGuid().ToString("N"),art=c.art,position=point,
                size=c.size,pivot=c.pivot,side=g.family!=null?c.coverSide:g.side,attached=g.family==null && (IsEdge(g)||g.attached),uv=c.art.UV,
                flip=(c as TerrainFamilyMember)?.flipX == true, flipY=(c as TerrainFamilyMember)?.flipY == true,
                supportWidth=c.support,footprint=new Rect(point-Vector2.Scale(c.size,c.pivot),c.size)};
            if(edit.attached && !SetSupport(edit,g,point))return;
            edit.footprint=new Rect(edit.position-Vector2.Scale(edit.size,edit.pivot),edit.size);
            StoreDecor(g,edit,"手摆修饰");
            if(g.family!=null){
                decorTool=DecorTool.Pick;
                stampMember=null;
            }
        }

        private void ReattachDecor(TerrainDecorGroup g,Vector2 point)
        {
            var p=CurrentDecor;
            var old=g.edits.Find(i=>i!=null && i.key==decorKey);
            if(p==null && old==null)return;
            var edit=old!=null?old.Copy():TerrainDecorEdit.From(p,map.cellSize);
            if(edit.locked || !SetSupport(edit,g,point))return;
            edit.attached=true;edit.rebound=true;StoreDecor(g,edit,"重新附着");decorTool=DecorTool.Pick;
        }

        private bool SetSupport(TerrainDecorEdit edit,TerrainDecorGroup group,Vector2 point)
        {
            var grid=map.Read();
            var side=group.family!=null?edit.side:group.side;
            var support=TerrainDecorGroup.SupportAt(point,side);
            var outward=DecorNormal(side);
            var air=support+outward;
            if(!grid.TryGetKit(new TerrainPoint(support.x,support.y),out var id) ||
                grid.TryGetKit(new TerrainPoint(air.x,air.y),out _) || (!string.IsNullOrEmpty(group.kit)&&id!=group.kit)){
                status="此处无法附着，请点击「"+TerrainWorkshopShelf.Label(side)+"」的外露边线。";Repaint();return false;
            }
            if(outward.x!=0)point.x=support.x+(outward.x>0?1:0);
            else point.y=support.y+(outward.y>0?1:0);
            var kit=map.Kit(id);
            float offset=result!=null?result.DecorContactOffset(kit,side,point,group.offset):
                TerrainDecorGroup.ContactOffset(kit,side,false,group.offset);
            edit.position=point+(Vector2)outward*offset;
            edit.support=support;edit.kit=id;edit.side=side;
            return true;
        }

        private void DrawDecorGuides(TerrainDecorGroup g)
        {
            float cell=map.cellSize;
            void Mark(Rect r,Color color){var fill=color;fill.a=.06f;DrawBounds(new Rect(r.position*cell,r.size*cell),fill,color,GroupPlane(g));}
            DrawSavedRegionGuides(g);
            if(decorControl!=0 && (decorTool==DecorTool.Allow || decorTool==DecorTool.Exclude || decorTool==DecorTool.Reroll)){
                if(paintDecorRegion){foreach(var area in PaintedRows())Mark(area,Color.yellow);}
                else Mark(RegionRect(),Color.yellow);
            }
            if(g.family!=null)DrawFamilyPreview(g);
            if(foregroundPreview!=null && foregroundGroup==g){
                Mark(foregroundPreview.Area,Color.cyan);
                TerrainWorkshopBake.DrawPreview(root.transform,foregroundPreview.Preview);
            }
            var part=CurrentDecor;
            if(part!=null)DrawBounds(part.Bounds,new Color(1,1,1,.03f),Color.yellow,EditingPlane(map.DecorLayer(g),part.DecorAttached,g));
            else if(decorKey!=null){
                var edit=g.edits.Find(i=>i!=null && i.key==decorKey);
                if(edit!=null)Mark(new Rect(edit.position-Vector2.Scale(edit.size,edit.pivot),edit.size),Color.red);
            }
            if(dragSnapshot==null || !decorDidDrag)return;
            var ghost=DragResult();var bounds=new Rect((ghost.position-Vector2.Scale(ghost.size,ghost.pivot))*cell,ghost.size*cell);
            DrawBounds(bounds,new Color(1,1,1,.03f),Color.cyan,gestureDisplay);
            var p=new TerrainPart{Art=ghost.art,UV=ghost.uv,Tint=new Color(1,1,1,.65f),FlipX=ghost.flip,FlipY=ghost.flipY,
                Layer=map.DecorLayer(g).kind, LayerId=map.DecorLayer(g).Id, DecorGroup=g, DecorAttached=ghost.attached,
                A=bounds.min,B=new Vector2(bounds.xMin,bounds.yMax),C=bounds.max,D=new Vector2(bounds.xMax,bounds.yMin)};
            TerrainWorkshopBake.DrawPreview(root.transform,new TerrainSolution(new System.Collections.Generic.List<TerrainPart>{p},new System.Collections.Generic.List<TerrainIssue>()));
        }

        private void DrawSavedRegionGuides(TerrainDecorGroup group)
        {
            if(!showRegionHistory && inspectedRegion==null)return;
            int focused=-1;
            for(int i=0;i<group.regions.Count;i++)
            {
                var region=group.regions[i];
                if(region==null)continue;
                if(IsRegionInspected(group,region))focused=i;
                else if(showRegionHistory)DrawRegionGuide(group,region,i,false);
            }
            if(focused>=0)DrawRegionGuide(group,group.regions[focused],focused,true);
        }

        private void DrawRegionGuide(TerrainDecorGroup group,TerrainDecorRegion region,int index,bool focused)
        {
            Color border=region.kind==TerrainDecorRegionKind.Allow ? Color.cyan :
                region.kind==TerrainDecorRegionKind.Exclude ? new Color(.97f,.39f,.26f) : new Color(.75f,.54f,1);
            border.a=focused ? 1f : .6f;
            var fill=border;
            fill.a=focused ? .07f : 0f;
            var bounds=new Rect(region.rect.position*map.cellSize,region.rect.size*map.cellSize);
            var display=GroupPlane(group);
            DrawBounds(bounds,fill,border,display);
            if(!focused)return;
            string target=group.family!=null ? FamilyTargetLabel(group) : group.label;
            var position=display.MultiplyPoint3x4(bounds.center);
            Handles.Label(position,$"{target}   #{index+1} {RegionKindLabel(region.kind)}",EditorStyles.helpBox);
        }

        private void DismissRegionGuides()
        {
            showRegionHistory=false;
            inspectedRegion=null;
            editingRegion=null;
        }
    }
}
