using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    internal sealed class TerrainFamilyTrialWindow : EditorWindow
    {
        private static readonly TerrainFamilyTrialMode[] Modes = { TerrainFamilyTrialMode.Current,
            TerrainFamilyTrialMode.Empty, TerrainFamilyTrialMode.SelectedOnly, TerrainFamilyTrialMode.Custom };
        private static readonly string[] Labels = { "当前配置", "暂时缺件", "只用所选", "自选试配" };
        private TerrainMap map;
        private TerrainKit kit;
        private TerrainFamily family;
        private TerrainDecorGroup application;
        private TerrainFamilyRole role;
        private TerrainSlot side, other;
        private TerrainFamilyMember selected;
        private TerrainFamilyTrialMode mode;
        private TerrainFamilyTrial current, simulated;
        private readonly List<TerrainArt> choices = new List<TerrainArt>();
        private TerrainArt[] palette = Array.Empty<TerrainArt>();
        private TerrainLibrary paletteLibrary;
        private int libraryRevision;
        private Vector2 paletteScroll;
        private int seed = 1;
        private int mapRevision, kitRevision, familyRevision;
        private string problem;
        private bool previewThemeRules;
        private bool ruleScopeChanged;

        internal void SetRuleScope(bool useTheme)
        {
            if (previewThemeRules == useTheme) return;
            previewThemeRules = useTheme;
            ruleScopeChanged = true;
        }

        internal void SetSelection(TerrainMap source, TerrainKit terrainKit, TerrainFamily sourceFamily,
            TerrainDecorGroup group, TerrainFamilyRole slotRole, TerrainSlot face, TerrainSlot secondFace, TerrainFamilyMember member)
        {
            if (source != null)
                terrainKit = (!string.IsNullOrEmpty(group?.kit) ? source.Kit(group.kit) : null) ?? terrainKit ??
                    source.kits?.FirstOrDefault(k=>k!=null);
            bool newSlot = ruleScopeChanged || map != source || kit != terrainKit || family != sourceFamily || application != group ||
                role != slotRole || side != face || other != secondFace;
            ruleScopeChanged = false;
            bool newMember = !ReferenceEquals(selected,member);
            map = source;
            kit = terrainKit;
            family = sourceFamily;
            application = group;
            role = slotRole;
            side = face;
            other = secondFace;
            selected = member;
            if (newSlot || RevisionsChanged())
            {
                ReloadInputs(newSlot);
            }
            else if (newMember)
            {
                ClearSimulation();
                Repaint();
            }
        }

        private bool RevisionsChanged() => map != null && family != null &&
            (mapRevision != EditorUtility.GetDirtyCount(map) || kitRevision != (kit == null ? 0 : EditorUtility.GetDirtyCount(kit)) ||
             familyRevision != EditorUtility.GetDirtyCount(family));

        private void ReloadInputs(bool resetChoices)
        {
            ClearTrials();
            if (map == null || family == null || application == null) return;
            mapRevision = EditorUtility.GetDirtyCount(map);
            kitRevision = kit == null ? 0 : EditorUtility.GetDirtyCount(kit);
            familyRevision = EditorUtility.GetDirtyCount(family);
            paletteLibrary = map.Layer(application.outputLayerId)?.library ?? map.library;
            libraryRevision = paletteLibrary == null ? 0 : EditorUtility.GetDirtyCount(paletteLibrary);
            var rules = previewThemeRules ? family.members : application.FamilyMembers;
            var assigned = rules.Where(m => m != null && m.Matches(role,side,other)).ToArray();
            palette = assigned.Select(m => m.art).Concat(paletteLibrary?.items ?? Array.Empty<TerrainArt>())
                .Concat(rules.Where(m => m != null).Select(m => m.art))
                .Where(art => art != null && art.Image != null).Distinct().ToArray();
            if (resetChoices)
            {
                choices.Clear();
                choices.AddRange(assigned.Where(m => m.enabled && TerrainFamilySlots.CanEnable(family,m,rules))
                    .Select(m => m.art).Distinct());
                paletteScroll = Vector2.zero;
            }
            else choices.RemoveAll(art => !palette.Contains(art));
            Repaint();
        }

        private void OnInspectorUpdate()
        {
            if (RevisionsChanged() || (paletteLibrary != null && EditorUtility.GetDirtyCount(paletteLibrary) != libraryRevision))
                ReloadInputs(false);
        }

        private void OnProjectChange() => ReloadInputs(false);
        private void OnDisable() => ClearTrials();

        private void ClearSimulation()
        {
            simulated?.Dispose();
            simulated = null;
            problem = null;
        }

        private void ClearTrials()
        {
            ClearSimulation();
            current?.Dispose();
            current = null;
        }

        private void EnsureTrials()
        {
            if (problem != null) return;
            try
            {
                if (current != null && (mode == TerrainFamilyTrialMode.Current || simulated != null)) return;
                var previewGroup = application;
                if (previewThemeRules && application.useLocalFamilyMembers)
                {
                    previewGroup = application.ForNewMap();
                    previewGroup.id = application.id;
                    previewGroup.useLocalFamilyMembers = false;
                }
                current ??= TerrainFamilyTrial.Build(map,kit,previewGroup,role,side,other,selected,TerrainFamilyTrialMode.Current,seed);
                if (mode != TerrainFamilyTrialMode.Current && simulated == null)
                    simulated = TerrainFamilyTrial.Build(map,kit,previewGroup,role,side,other,selected,mode,seed,
                        mode == TerrainFamilyTrialMode.Custom ? choices.ToArray() : null);
            }
            catch (Exception error)
            {
                ClearTrials();
                problem = error.Message;
            }
        }

        private void OnGUI()
        {
            if (map == null || family == null || application == null)
            {
                EditorGUILayout.HelpBox("请在工坊选择一个素材族与地形位置。",MessageType.Info);
                return;
            }
            GUILayout.Space(3);
            string scope = previewThemeRules ? "总体（主题共用）" : map.Layer(application.outputLayerId)?.label ?? "本层";
            EditorGUILayout.LabelField($"{scope}  /  {family.label}  /  {LocationLabel()}",EditorStyles.boldLabel);
            int next = GUILayout.Toolbar(Array.IndexOf(Modes,mode),Labels,EditorStyles.miniButton);
            if (next >= 0 && mode != Modes[next])
            {
                mode = Modes[next];
                ClearSimulation();
            }
            if (mode == TerrainFamilyTrialMode.Custom) DrawChoices();
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("青色标记为当前地形位置",EditorStyles.miniLabel);
                if (GUILayout.Button("换个排列",EditorStyles.miniButton,GUILayout.Width(72)))
                {
                    seed = seed == int.MaxValue ? 1 : seed + 1;
                    ClearTrials();
                }
            }
            if (mode == TerrainFamilyTrialMode.SelectedOnly && selected?.art == null)
            {
                EditorGUILayout.HelpBox("这个位置还没有图件，可用「自选试配」临时选一张。",MessageType.Info);
                return;
            }
            EnsureTrials();
            if (problem != null)
            {
                EditorGUILayout.HelpBox("试铺未完成  " + problem,MessageType.Warning);
                return;
            }
            Rect board = GUILayoutUtility.GetRect(1,100000,1,100000,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
            if (Event.current.type != EventType.Repaint || current == null) return;
            if (simulated == null)
            {
                DrawResult(board,current,current.Frame,"当前配置",0);
                return;
            }
            const float gap = 6;
            Vector2 min = Vector2.Min(current.Frame.min,simulated.Frame.min);
            Vector2 max = Vector2.Max(current.Frame.max,simulated.Frame.max);
            var frame = Rect.MinMaxRect(min.x,min.y,max.x,max.y);
            float width = (board.width-gap)*.5f, height = (board.height-gap)*.5f;
            float sideBySideScale = Scale(width,board.height-22,frame);
            float stackedScale = Scale(board.width,height-22,frame);
            bool horizontal = sideBySideScale >= stackedScale;
            var first = new Rect(board.position, horizontal ? new Vector2(width,board.height) : new Vector2(board.width,height));
            var second = first;
            second.position += horizontal ? new Vector2(width+gap,0) : new Vector2(0,height+gap);
            DrawResult(first,current,frame,"当前配置",0);
            int requested = mode == TerrainFamilyTrialMode.Custom ? choices.Count :
                mode == TerrainFamilyTrialMode.SelectedOnly ? 1 : 0;
            DrawResult(second,simulated,frame,Labels[Array.IndexOf(Modes,mode)],requested);
        }

        private void DrawChoices()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label($"点图试配   已选 {choices.Count} 件",EditorStyles.miniLabel);
                using (new EditorGUI.DisabledScope(choices.Count == 0))
                    if (GUILayout.Button("清空试选",EditorStyles.miniButton,GUILayout.Width(72)))
                    {
                        choices.Clear();
                        ClearSimulation();
                    }
            }
            const float stride = 82;
            var view = GUILayoutUtility.GetRect(1,90,GUILayout.ExpandWidth(true));
            var content = new Rect(0,0,Mathf.Max(view.width-1,palette.Length*stride),68);
            paletteScroll = GUI.BeginScrollView(view,paletteScroll,content,false,false);
            if (palette.Length == 0) GUI.Label(content,"素材库暂无图件",EditorStyles.centeredGreyMiniLabel);
            int start = Mathf.Max(0,Mathf.FloorToInt(paletteScroll.x/stride));
            int end = Mathf.Min(palette.Length,Mathf.CeilToInt((paletteScroll.x+view.width)/stride)+1);
            for (int i=start;i<end;i++)
            {
                var art = palette[i];
                var card = new Rect(i*stride,0,stride-4,68);
                var picture = new Rect(card.x,0,card.width,49);
                TerrainWorkshopShelf.DrawArt(picture,art,false,0);
                if (choices.Contains(art))
                {
                    EditorGUI.DrawRect(new Rect(picture.x,picture.yMax-3,picture.width,3),Color.cyan);
                    GUI.Label(new Rect(card.x+2,0,18,18),"✓",EditorStyles.whiteBoldLabel);
                }
                GUI.Label(new Rect(card.x,50,card.width,18),art.name,EditorStyles.miniLabel);
                if (GUI.Button(card,new GUIContent("",art.name),GUIStyle.none))
                {
                    if (!choices.Remove(art)) choices.Add(art);
                    ClearSimulation();
                }
            }
            GUI.EndScrollView();
        }

        private string LocationLabel()
        {
            string face = TerrainWorkshopShelf.Label(side);
            if (TerrainFamilySlots.IsCorner(role))
                return (role == TerrainFamilyRole.Convex ? "凸角" : "凹角") + " · " + face + "接" + TerrainWorkshopShelf.Label(other);
            bool vertical = side == TerrainSlot.Left || side == TerrainSlot.Right;
            switch (role)
            {
                case TerrainFamilyRole.LowEnd: return face + (vertical ? "下端" : "左端");
                case TerrainFamilyRole.HighEnd: return face + (vertical ? "上端" : "右端");
                case TerrainFamilyRole.Short: return face + "短段整件";
                default: return face + (family.sparse ? "点缀" : "直段");
            }
        }

        private static float Scale(float width, float height, Rect frame) =>
            Mathf.Max(.001f,Mathf.Min(width/Mathf.Max(frame.width,.001f),height/Mathf.Max(frame.height,.001f)));

        private static void DrawResult(Rect board, TerrainFamilyTrial trial, Rect frame, string label, int requested)
        {
            string summary = $"{label}  ·  {trial.CandidateCount} 种候选  ·  铺出 {trial.SlotHits} 件";
            GUI.Label(new Rect(board.x+3,board.y,board.width-6,19),
                new GUIContent(summary,trial.SlotHits == 0 ? trial.Messages.FirstOrDefault() : ""),EditorStyles.boldLabel);
            var surface = Rect.MinMaxRect(board.x,board.y+21,board.xMax,board.yMax);
            EditorGUI.DrawRect(surface,new Color(.14f,.20f,.26f));
            float scale = Scale(surface.width,surface.height,frame);
            Vector2 ToLocal(Vector2 world) => surface.size*.5f + Vector2.Scale(world-frame.center,new Vector2(scale,-scale));
            TerrainWorkshopWindow.DrawMappedParts(surface,trial.Solution.Parts.OrderBy(p => p.SortOrder(trial.Map)),ToLocal);
            var marker = surface.position + ToLocal(trial.Marker);
            var ink = new Color(.27f,.92f,.89f,.95f);
            EditorGUI.DrawRect(new Rect(marker.x-10,marker.y,5,1.5f),ink);
            EditorGUI.DrawRect(new Rect(marker.x+5,marker.y,5,1.5f),ink);
            EditorGUI.DrawRect(new Rect(marker.x,marker.y-10,1.5f,5),ink);
            EditorGUI.DrawRect(new Rect(marker.x,marker.y+5,1.5f,5),ink);
            if (trial.SlotHits == 0)
            {
                string note = trial.CandidateCount == 0
                    ? (requested > 0 ? "所选图件没有可用的尺寸或接点。" : "这个位置没有启用的图件。")
                    : trial.Messages.FirstOrDefault() ?? "本次排列没有在此位置放入图件。";
                var content = new GUIContent(note,note);
                float h = Mathf.Min(surface.height*.33f,EditorStyles.wordWrappedMiniLabel.CalcHeight(content,Mathf.Max(1,surface.width-8))+5);
                var strip = new Rect(surface.x,surface.yMax-h,surface.width,h);
                EditorGUI.DrawRect(strip,new Color(.07f,.10f,.13f,.9f));
                GUI.Label(new Rect(strip.x+4,strip.y+1,strip.width-8,strip.height),content,EditorStyles.wordWrappedMiniLabel);
            }
        }
    }
}
