using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        [SerializeField] private int decorPage;
        [SerializeField] private TerrainFamily selectedFamily;
        [SerializeField] private string selectedOutput;
        [SerializeField] private string lastFrontOutput, lastRearOutput;
        private TerrainMap pendingMap, familyPreviewMap;
        private TerrainSolution familyPreviewBase;
        private (UnityEngine.Object asset,int revision)[] familyInputs;
        private Hash128 familyDependencyHash;
        private TerrainDecorGroup pendingFamily, previewGroup;
        private TerrainSolution familyPreview;
        private TerrainGrid familyPreviewGrid;
        private Rect[] previewAreas;
        private TerrainIssue[] strokeIssues = Array.Empty<TerrainIssue>();
        private string familyFeedback;
        private TerrainFamilyMember stampMember;
        private TerrainFamilyTrialWindow familyTrialWindow;
        private static readonly string[] FamilyTools = { "画覆盖", "画留白", "局部换样", "选取／移动" };
        private static readonly DecorTool[] FamilyActions = { DecorTool.Allow, DecorTool.Exclude, DecorTool.Reroll, DecorTool.Pick };
        private static readonly string[] FamilyRoles = { "连续段", "起点", "终点", "短段", "凸角", "凹角" };

        private void DrawFamilyTrialToggle(TerrainFamily family, TerrainFamilyRole role, TerrainSlot side,
            TerrainSlot other, TerrainFamilyMember member)
        {
            bool open = familyTrialWindow != null;
            if (GUILayout.Button(open ? "收起试铺预览" : "试铺预览", GUILayout.Height(28)))
            {
                if (open) { CloseFamilyTrial(); return; }
                familyTrialWindow = CreateInstance<TerrainFamilyTrialWindow>();
                familyTrialWindow.titleContent = new GUIContent("素材族 · 试铺预览");
                familyTrialWindow.minSize = new Vector2(360,320);
                var desktop = UnityEditorInternal.InternalEditorUtility.GetBoundsOfDesktopAtPoint(position.center);
                const float width = 600, height = 548;
                float x = position.x-desktop.xMin >= width ? position.x-width : position.xMax;
                familyTrialWindow.position = new Rect(
                    Mathf.Clamp(x,desktop.xMin,Mathf.Max(desktop.xMin,desktop.xMax-width)),
                    Mathf.Clamp(position.y+24,desktop.yMin,Mathf.Max(desktop.yMin,desktop.yMax-height)),
                    width,height);
                familyTrialWindow.ShowUtility();
            }
            if (familyTrialWindow != null)
            {
                var application = ActiveDecor;
                var trialKit = map.Kit(application.kit) ?? kit ?? map.kits.FirstOrDefault(k=>k!=null);
                familyTrialWindow.SetRuleScope(editingSharedFamily);
                familyTrialWindow.SetSelection(map,trialKit,family,application,role,side,other,member);
            }
        }

        private void CloseFamilyTrial()
        {
            if (familyTrialWindow != null) familyTrialWindow.Close();
            familyTrialWindow = null;
        }

        private void SwitchDecorPage(int page)
        {
            if (page != 2)
            {
                var kind = page == 0 ? TerrainLayerKind.FrontDecor : TerrainLayerKind.RearDecor;
                string previous = page == 0 ? lastFrontOutput : lastRearOutput;
                SelectFamilyOutput(kind, map.Layer(previous)?.kind == kind ? previous : TerrainMap.DefaultLayerId(kind));
                return;
            }
            CancelStroke();
            decorPage = page;
            pendingFamily = null;
            decorGroupId = decorKey = status = familyFeedback = null;
            strokeIssues = Array.Empty<TerrainIssue>();
            scroll = Vector2.zero;
        }

        private static TerrainFamily FamilyIdentity(TerrainDecorGroup group) => group?.family;

        private TerrainFamily[] AvailableFamilies(string layerId)
        {
            var library = map.Layer(layerId)?.library ?? map.library;
            return (map.theme ? map.theme.decorBrushes : library?.families ?? Array.Empty<TerrainFamily>()).Concat(map.decorGroups
                .Where(group => group != null && group.outputLayerId == layerId).Select(FamilyIdentity))
                .Where(f => f != null).Distinct().ToArray();
        }

        private void FocusFamilyLayerForPainting(TerrainLayer layer)
        {
            if (layer == null || map == null || !TerrainMap.IsDecorSide(layer.kind) ||
                !ReferenceEquals(map.Layer(layer.Id),layer)) return;
            bool wasCapturing = captureBrush;
            SelectFamilyOutput(layer.kind,layer.Id);
            if (tab == 1) captureBrush = wasCapturing;
        }

        private void SelectFamilyOutput(TerrainLayerKind kind, string layerId)
        {
            CancelStroke();
            decorPage = kind == TerrainLayerKind.FrontDecor ? 0 : 1;
            selectedOutput = layerId;
            if (decorPage == 0) lastFrontOutput = layerId;
            else lastRearOutput = layerId;
            var available = AvailableFamilies(layerId);
            var next = available.Contains(selectedFamily) ? selectedFamily : available.FirstOrDefault();
            if (next != null)
                ChooseFamily(next, layerId);
            else
            {
                pendingFamily = null;
                selectedFamily = null;
                stampMember = null;
                decorGroupId = decorKey = status = familyFeedback = null;
                editingRegion = null;
                strokeIssues = Array.Empty<TerrainIssue>();
                ResetFamilySlotBrowser();
            }
            SceneView.RepaintAll();
        }

        private bool MatchesDecorTarget(TerrainDecorGroup group)
        {
            if (group == null || map == null || group != ActiveDecor) return false;
            if (decorPage == 2) return group.family == null && map.decorGroups.Contains(group);
            if (group.family == null || FamilyIdentity(group) != selectedFamily ||
                group.outputLayerId != selectedOutput || string.IsNullOrEmpty(selectedOutput)) return false;
            var kind = decorPage == 0 ? TerrainLayerKind.FrontDecor : TerrainLayerKind.RearDecor;
            var layer = map.Layer(selectedOutput);
            if (layer == null) return selectedOutput == TerrainMap.DefaultLayerId(kind);
            return layer.kind == kind && !map.layers.Any(l => l != null && l != layer && l.Id == selectedOutput);
        }

        private bool CanWriteDecorTarget(TerrainDecorGroup group)
        {
            if (!MatchesDecorTarget(group) || group.locked || !group.enabled ||
                root != null && (root.locked || root.frozen)) return false;
            var layer = map.DecorLayer(group);
            if (layer != null) return !layer.locked && map.Visible(layer) && IsLayerShown(layer.kind,layer.Id);
            return group.family != null && IsLayerShown(decorPage == 0 ? TerrainLayerKind.FrontDecor : TerrainLayerKind.RearDecor,
                group.outputLayerId);
        }

        private string FamilyTargetLabel(TerrainDecorGroup group)
        {
            string id = group?.outputLayerId ?? selectedOutput;
            var layer = map?.Layer(id);
            var kind = layer?.kind ?? (decorPage == 0 ? TerrainLayerKind.FrontDecor : TerrainLayerKind.RearDecor);
            string sideLabel = kind == TerrainLayerKind.FrontDecor ? "石前修饰" : "石后修饰";
            if (layer == null) return sideLabel;
            string path = string.IsNullOrEmpty(layer.label) || layer.label == sideLabel ? sideLabel : sideLabel + " / " + layer.label;
            return $"{path}（局部 Z {layer.DisplayDepth(true):0.###} · 顺序 {layer.order}{DuplicateLayerSuffix(layer)}）";
        }

        private string DuplicateLayerSuffix(TerrainLayer layer)
        {
            var peers = map.layers.Where(l => l != null && l.kind == layer.kind && l.label == layer.label &&
                l.order == layer.order).ToArray();
            return peers.Length <= 1 ? "" : "，同名层 " + (Array.IndexOf(peers,layer)+1) + "/" + peers.Length;
        }

        private void ChooseFamily(TerrainFamily family, string layerId)
        {
            if (family == null || map == null) return;
            var application = map.decorGroups.FirstOrDefault(g => g != null && FamilyIdentity(g) == family && g.outputLayerId == layerId);
            pendingMap = map;
            pendingFamily = application == null ? new TerrainDecorGroup {
                family = family, label = string.IsNullOrEmpty(family.label) ? family.name : family.label,
                outputLayerId = layerId, mode = family.sparse ? TerrainDecorMode.Scatter : TerrainDecorMode.Cover,
                density = 1f, spacing = 2.5f, attached = true
            } : null;
            selectedFamily = family;
            selectedOutput = layerId;
            stampMember = null;
            ResetFamilySlotBrowser();
            ChangeDecorGroup(application ?? pendingFamily);
            decorTool = DecorTool.Allow;
            paintDecorRegion = false;
            captureBrush = true;
            familyFeedback = null;
            strokeIssues = Array.Empty<TerrainIssue>();
        }

        private void DrawFamilyPanel()
        {
            var kind = decorPage == 0 ? TerrainLayerKind.FrontDecor : TerrainLayerKind.RearDecor;
            var layers = (map.layers ?? Array.Empty<TerrainLayer>()).Where(l => l != null && l.kind == kind)
                .OrderByDescending(layer => layer.order).ToArray();
            if (string.IsNullOrEmpty(selectedOutput) || (map.Layer(selectedOutput)?.kind != kind &&
                selectedOutput != TerrainMap.DefaultLayerId(kind))) SelectFamilyOutput(kind,TerrainMap.DefaultLayerId(kind));
            if (layers.Length > 0 && map.Layer(selectedOutput) == null)
                FocusFamilyLayerForPainting(layers[0]);
            if (layers.Length > 1) {
                int index = Array.FindIndex(layers, l => l.Id == selectedOutput);
                EditorGUILayout.LabelField("笔画目标层",EditorStyles.boldLabel);
                int across = Mathf.Clamp(Mathf.FloorToInt((position.width-38)/160),1,Mathf.Min(5,layers.Length));
                var labels = layers.Select(l => new GUIContent(l.label+"  ·  "+l.order+DuplicateLayerSuffix(l),
                    "绘制顺序 "+l.order+"\n图层 ID："+l.Id)).ToArray();
                int next = GUILayout.SelectionGrid(index,labels,across,EditorStyles.miniButton);
                if (next >= 0 && next != index) FocusFamilyLayerForPainting(layers[next]);
            }

            var library = map.Layer(selectedOutput)?.library ?? map.library;
            var families = AvailableFamilies(selectedOutput);
            if (families.Length == 0) {
                if (selectedFamily != null || ActiveDecor != null) SelectFamilyOutput(kind,selectedOutput);
                EditorGUILayout.HelpBox("此层的素材库还没有轮廓素材族。可在库资产的 Families 中加入素材族。",MessageType.Info);
                if (library != null && GUILayout.Button("定位当前素材库")) Ping(library);
                return;
            }
            if (!families.Contains(selectedFamily) || FamilyIdentity(ActiveDecor) != selectedFamily || ActiveDecor.outputLayerId != selectedOutput)
                ChooseFamily(families.Contains(selectedFamily) ? selectedFamily : families[0], selectedOutput);

            int columns = Mathf.Max(1, Mathf.FloorToInt((position.width-36)/134));
            for (int row=0; row<families.Length; row+=columns) {
                using (new EditorGUILayout.HorizontalScope()) {
                    for (int i=row; i<Mathf.Min(row+columns,families.Length); i++) {
                        var f = families[i];
                        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox,GUILayout.Width(124))) {
                            Rect tile = GUILayoutUtility.GetRect(116,42,GUILayout.ExpandWidth(false));
                            var members = map.decorGroups.FirstOrDefault(group => group != null && group.family == f &&
                                group.outputLayerId == selectedOutput)?.FamilyMembers ?? f.members;
                            var representative = members.FirstOrDefault(m => m?.art != null && m.role == TerrainFamilyRole.Straight)
                                ?? members.FirstOrDefault(m => m?.art != null);
                            DrawDecorThumb(tile,representative?.art,representative?.flipX == true,representative?.flipY == true);
                            if (selectedFamily==f) EditorGUI.DrawRect(new Rect(tile.x,tile.yMax-2,tile.width,2),Color.cyan);
                            bool clicked = GUI.Button(tile, new GUIContent("",f.name), GUIStyle.none);
                            if (GUILayout.Button(string.IsNullOrEmpty(f.label)?f.name:f.label,EditorStyles.miniButton) || clicked)
                                ChooseFamily(f, selectedOutput);
                        }
                    }
                    GUILayout.FlexibleSpace();
                }
            }

            var g = ActiveDecor;
            if (g == null) return;
            if (!MatchesDecorTarget(g)) {
                EditorGUILayout.HelpBox("目标层无法唯一匹配。请在图层页核对修饰层。",MessageType.Warning);
                return;
            }
            var target = map.Layer(selectedOutput);
            bool editable = CanEdit && !root.frozen && (target == null || !target.locked && map.Visible(target)) &&
                IsLayerShown(kind,selectedOutput) && g.enabled && !g.locked;
            DrawFamilySlotBrowser(g.family, library, editable);
            DrawRegionDisplayToggle(g);
            if (!IsLayerShown(kind, selectedOutput)) {
                if (GUILayout.Button("在 Scene 显示当前图层")) {
                    hiddenLayers.Remove(selectedOutput);
                    soloLayer = null;
                    ApplyLayerPreview();
                    SceneView.RepaintAll();
                }
                return;
            }
            if (target != null && (target.locked || !map.Visible(target)) || g.locked || !g.enabled || root == null || root.frozen) {
                EditorGUILayout.HelpBox("所选图层或布置已隐藏、锁定，或地图已冻结。请先在图层页或地图工具栏恢复编辑。",MessageType.Info);
                return;
            }
            int active = Array.IndexOf(FamilyActions,decorTool);
            EditorGUILayout.LabelField("画笔写入  " + FamilyTargetLabel(g) + "  /  " + g.label, EditorStyles.boldLabel);
            int clickedTool = GUILayout.Toolbar(active,FamilyTools);
            if (clickedTool>=0 && clickedTool!=active) {
                CancelStroke(); decorTool=FamilyActions[clickedTool]; captureBrush=true;
            }
            if (!captureBrush && GUILayout.Button("启用 Scene 画笔")) captureBrush=true;
            if (decorTool==DecorTool.Pick || decorTool==DecorTool.Reattach) {
                EditorGUILayout.LabelField("点图件可替换、锁定或删除，拖动可移动。",EditorStyles.wordWrappedMiniLabel);
                DrawDecorInstance(g);
            } else if(decorTool==DecorTool.Stamp) {
                EditorGUILayout.LabelField("在 Scene 单击放置「"+stampMember?.art?.name+"」，放一件后自动回到选取／移动。",EditorStyles.wordWrappedMiniLabel);
            } else {
                paintDecorRegion=GUILayout.Toolbar(paintDecorRegion?1:0,new[]{"框选台阶","沿轮廓涂画"},EditorStyles.miniButton)==1;
                EditorGUILayout.LabelField(paintDecorRegion?"沿台阶拖动画笔，松手完成。Shift 擦除同类范围。":
                    "在 Scene 拖框跨过台阶，松手铺设。Shift 拖框擦除同类范围。",EditorStyles.wordWrappedMiniLabel);
            }
            if (!string.IsNullOrEmpty(familyFeedback)) EditorGUILayout.LabelField(familyFeedback,EditorStyles.wordWrappedLabel);
            foreach (var issue in strokeIssues.Take(4))
                if (GUILayout.Button(issue.Message,EditorStyles.miniButton)) FrameDecor(issue.Position/map.cellSize, GroupPlane(g));
            if (g.edits.Count>0) DrawManualHistory(g);
            DrawFamilyRegionHistory(g);
        }

        private void DrawFamilyReplacements(TerrainDecorGroup g,TerrainPart part,TerrainDecorEdit edit)
        {
            var role=TerrainFamily.RoleOf(part);
            var layer=map.DecorLayer(g);
            EditorGUILayout.LabelField((layer?.label ?? "修饰")+" / "+g.family.label+" / "+
                (role.HasValue?FamilyRoles[(int)role.Value]:"手摆件")+"  ·  原图裁区 "+edit.art?.Pixels,EditorStyles.wordWrappedMiniLabel);
            var uses = g.FamilyMembers.Where(m=>m?.art!=null && m.art==edit.art &&
                (!role.HasValue || TerrainFamily.MatchesPart(part,m)));
            foreach (var member in uses)
            {
                string action = role.HasValue ? "查看这个位置的候选图" :
                    "查看用图 · " + FamilyRoles[(int)member.role] + " · " + TerrainWorkshopShelf.Label(member.coverSide) +
                    (TerrainFamilySlots.IsCorner(member.role) ? "接"+TerrainWorkshopShelf.Label(member.otherSide) : "");
                if (GUILayout.Button(action)) { RevealFamilySlot(member); GUIUtility.ExitGUI(); }
            }
            foreach (var member in g.FamilyMembers.Where(m=>m?.art!=null && m.enabled && m.art!=edit.art && TerrainFamily.MatchesPart(part,m))) {
                using(new EditorGUILayout.HorizontalScope()) {
                    var tile=GUILayoutUtility.GetRect(62,36,GUILayout.ExpandWidth(false));
                    DrawDecorThumb(tile,member.art,member.flipX,member.flipY);
                    bool clicked=GUI.Button(tile,new GUIContent("",member.art.name),GUIStyle.none);
                    if(GUILayout.Button("换用 "+member.art.name,EditorStyles.miniButton)||clicked){
                        CommitDecorTransform(g,edit,member.art,edit.position,edit.size,member);
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }

        private void ClearFamilyPreview()
        {
            if (familyPreviewMap != null) DestroyImmediate(familyPreviewMap);
            familyPreviewMap=null; previewGroup=null; familyPreviewBase=null; familyPreviewGrid=null; familyPreview=null; previewAreas=null;
        }

        private void RememberFamilyInputs()
        {
            familyInputs=EditorUtility.CollectDependencies(new UnityEngine.Object[]{map}).Append(map)
                .Where(o=>o!=null && (o is ScriptableObject || o is Texture || o is Sprite)).Distinct()
                .Select(o=>(o,EditorUtility.GetDirtyCount(o))).ToArray();
            string path=AssetDatabase.GetAssetPath(map);
            familyDependencyHash=string.IsNullOrEmpty(path)?default:AssetDatabase.GetAssetDependencyHash(path);
        }

        private bool FamilyInputsCurrent() => result!=null && result.HasTerrain(map) && familyInputs!=null &&
            familyInputs.All(entry=>entry.asset!=null && EditorUtility.GetDirtyCount(entry.asset)==entry.revision);

        private void OnProjectChange()
        {
            if(familyInputs==null || map==null)return;
            string path=AssetDatabase.GetAssetPath(map);
            if(!string.IsNullOrEmpty(path) && familyDependencyHash!=AssetDatabase.GetAssetDependencyHash(path)){
                familyInputs=null;ClearFamilyPreview();
            }
        }

        private static bool Touches(Rect area, Rect bounds)
        {
            const float tolerance=.002f;
            return area.xMin <= bounds.xMax+tolerance && area.xMax >= bounds.xMin-tolerance &&
                area.yMin <= bounds.yMax+tolerance && area.yMax >= bounds.yMin-tolerance;
        }

        private void UpdateFamilyPreview(TerrainDecorGroup g)
        {
            if (decorScaling) return;
            var areas=paintDecorRegion?PaintedRows():new[]{RegionRect()};
            if(!FamilyInputsCurrent())Refresh(false);
            if(familyInputs==null || result?.Grid==null || result.Source!=map)return;
            if (previewAreas!=null && previewAreas.SequenceEqual(areas)) return;
            previewAreas=areas;
            if (previewGroup==null) {
                familyPreviewBase=result;
                // Old maps can acquire the new front/rear layers on their first actual brush commit.
                if(map.DecorLayer(g)==null){
                    familyPreviewMap=Instantiate(map);
                    familyPreviewMap.hideFlags=HideFlags.HideAndDontSave;
                    familyPreviewMap.EnsureDecorLayers();
                    familyPreviewBase=TerrainAssembly.Solve(familyPreviewMap);
                }
                previewGroup=g.ForNewMap();
                previewGroup.id=g.id;
                previewGroup.edits=g.edits;
                previewGroup.accepted=g.accepted;
                familyPreviewGrid=familyPreviewBase.Grid;
            }
            previewGroup.regions=new List<TerrainDecorRegion>(g.regions);
            foreach(var area in areas)previewGroup.regions.Add(new TerrainDecorRegion{kind=TerrainDecorRegionKind.Allow,rect=area});
            var solved=TerrainAssembly.SolveFamily(familyPreviewMap!=null?familyPreviewMap:map,previewGroup,familyPreviewBase);
            var pieces=solved.Parts.Where(v=>v.DecorGroup==previewGroup && areas.Any(a=>Touches(a,
                new Rect(v.Bounds.position/map.cellSize,v.Bounds.size/map.cellSize)))).ToList();
            var issues=IssuesInStroke(solved,g,areas);
            familyPreview=new TerrainSolution(pieces,issues.ToList());
        }

        private void DrawFamilyPreview(TerrainDecorGroup g)
        {
            if(familyPreview==null || previewGroup?.id!=g.id || previewAreas==null) return;
            TerrainWorkshopBake.DrawPreview(root.transform,familyPreview);
            var display = GroupPlane(g);
            using(new Handles.DrawingScope(new Color(1f,.68f,.16f))) {
                foreach(var issue in familyPreview.Issues.Take(4)) {
                    var at=display.MultiplyPoint3x4(issue.Position);
                    Handles.DrawWireDisc(at,root.transform.forward,HandleUtility.GetHandleSize(at)*.055f);
                }
            }
            foreach(var edge in familyPreviewGrid.Bands()) {
                var a=new Vector2(edge.Start.x,edge.Start.y);
                var b=new Vector2(edge.End.x,edge.End.y);
                bool vertical=a.x==b.x;
                foreach(var rect in previewAreas) {
                    if (!Touches(rect,Rect.MinMaxRect(Mathf.Min(a.x,b.x),Mathf.Min(a.y,b.y),Mathf.Max(a.x,b.x),Mathf.Max(a.y,b.y))))continue;
                    var low=Vector2.Max(Vector2.Min(a,b),rect.min);
                    var high=Vector2.Min(Vector2.Max(a,b),rect.max);
                    if((vertical?high.y-low.y:high.x-low.x)<=0)continue;
                    using(new Handles.DrawingScope(Color.cyan))
                        Handles.DrawLine(display.MultiplyPoint3x4(low*map.cellSize),display.MultiplyPoint3x4(high*map.cellSize));
                }
            }
        }

        private TerrainIssue[] IssuesInStroke(TerrainSolution solution,TerrainDecorGroup group,Rect[] areas)
        {
            var prefix=group.id+":family:";
            return solution.Issues.Where(i=>i.Key!=null && i.Key.StartsWith(prefix,StringComparison.Ordinal) &&
                areas.Any(a=>Touches(a,new Rect(i.Position/map.cellSize,Vector2.zero)))).ToArray();
        }

        private static Rect BandBounds(TerrainBand band)
            => Rect.MinMaxRect(Mathf.Min(band.Start.x,band.End.x),Mathf.Min(band.Start.y,band.End.y),
                Mathf.Max(band.Start.x,band.End.x),Mathf.Max(band.Start.y,band.End.y));

        private void SetFamilyFeedback(TerrainDecorGroup group, Rect[] areas)
        {
            if(result==null)return;
            int count=result.Parts.Count(p=>p.DecorGroup==group && areas.Any(a=>Touches(a,new Rect(p.Bounds.position/map.cellSize,p.Bounds.size/map.cellSize))));
            strokeIssues=IssuesInStroke(result,group,areas);
            var bands=(result.Grid??map.Read()).Bands().ToArray();
            var hits=bands.Where(b=>{
                var bounds=BandBounds(b);
                int axis=b.Start.y==b.End.y?0:1;
                return areas.Any(a=>Touches(a,bounds) &&
                    Mathf.Min(a.max[axis],bounds.max[axis])-Mathf.Max(a.min[axis],bounds.min[axis])>.001f);
            }).ToArray();
            familyFeedback="本次碰到 "+hits.Length+" 段地边，范围内有 "+count+" 件。";
            if(strokeIssues.Length>0) familyFeedback+="有 "+strokeIssues.Length+" 处提示，可点击定位。";
            if(hits.Length==0 && bands.Length>0 && areas.Length>0) {
                var center=areas[0].center;
                Vector2 NearestPoint(TerrainBand b) {
                    var edge=BandBounds(b);
                    return Vector2.Min(edge.max,Vector2.Max(edge.min,center));
                }
                var nearest=bands.OrderBy(b=>(NearestPoint(b)-center).sqrMagnitude).First();
                strokeIssues=new[]{new TerrainIssue{Position=NearestPoint(nearest)*map.cellSize,
                    Message="定位最近的外露"+TerrainWorkshopShelf.Label(nearest.Slot)}};
            } else if(count==0 && strokeIssues.Length==0 && hits.Length>0) {
                if(!string.IsNullOrEmpty(group.kit) && hits.All(h=>h.Kit!=group.kit))
                    familyFeedback+="此处地形套件为 "+string.Join("、",hits.Select(h=>map.Kit(h.Kit)?.name??h.Kit).Distinct())+"。";
                else if(group.family.sparse)
                    familyFeedback+="稀疏点缀在这些位置没有落点，可从本族点图手摆一件。";
                else familyFeedback+="请查看本层留白和人工占位。";
            }
        }
    }
}
