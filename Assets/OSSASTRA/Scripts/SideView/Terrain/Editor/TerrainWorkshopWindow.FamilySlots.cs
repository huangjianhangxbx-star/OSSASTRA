using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private static readonly TerrainFamilyRole[] SlotKinds = {
            TerrainFamilyRole.Straight, TerrainFamilyRole.Convex, TerrainFamilyRole.Concave,
            TerrainFamilyRole.LowEnd, TerrainFamilyRole.Short
        };
        private static readonly string[] SlotTabs = { "直段", "凸角", "凹角", "端头", "短段整件" };
        private enum SlotPicker { Closed, Add, Replace }
        private bool showFamilySlots = true;
        private int slotTab, slotIndex;
        private TerrainFamilyMember browsedMember;
        private SlotPicker slotPicker;
        private bool editCornerPorts;
        private bool editingSharedFamily;
        private static readonly string[] FamilyRuleScopes = { "仅本层", "总体（主题共用）" };
        private List<TerrainFamilyMember> SlotMembers(TerrainFamily family) =>
            editingSharedFamily ? family.members : ActiveDecor.FamilyMembers;

        private bool BeginFamilySlotEdit(TerrainFamily family, string action, ref TerrainFamilyMember member,
            out List<TerrainFamilyMember> members, out UnityEngine.Object owner)
        {
            var group = ActiveDecor;
            members = null;
            owner = null;
            if (EditorApplication.isPlayingOrWillChangePlaymode || group?.family != family || !MatchesDecorTarget(group)) return false;
            if (editingSharedFamily)
            {
                members = family.members;
                owner = family;
                return owner != null && (member == null || members?.Contains(member) == true);
            }
            if (!CanEdit || !CanWriteDecorTarget(group)) return false;
            int index = member == null ? -1 : group.FamilyMembers?.IndexOf(member) ?? -1;
            if (member != null && index < 0) return false;
            Undo.RecordObject(map,action);
            group.UseLocalFamilyMembers();
            if (!map.decorGroups.Contains(group))
            {
                map.EnsureDecorLayers();
                map.decorGroups.Add(group);
                pendingFamily = null;
            }
            members = group.localFamilyMembers;
            member = index < 0 ? null : members[index];
            owner = map;
            EditorUtility.SetDirty(map);
            return true;
        }

        private void DrawRuleScope(TerrainDecorGroup group, bool canPlace)
        {
            var next = GUILayout.Toolbar(editingSharedFamily ? 1 : 0,FamilyRuleScopes,EditorStyles.miniButton);
            if ((next == 1) != editingSharedFamily)
            {
                CancelStroke();
                editingSharedFamily = next == 1;
                BrowseFamilyMember(null);
            }
            if (editingSharedFamily)
                EditorGUILayout.LabelField("编辑主题素材族  ·  所有跟随此族的地图与图层共用",EditorStyles.miniLabel);
            else
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(FamilyTargetLabel(group) +
                        (group.useLocalFamilyMembers ? "  ·  独立配图" : "  ·  跟随主题，首次修改后独立"),EditorStyles.miniLabel);
                    if (group.useLocalFamilyMembers)
                    using (new EditorGUI.DisabledScope(!canPlace))
                        if (GUILayout.Button("恢复跟随主题",EditorStyles.miniButton,GUILayout.Width(96)))
                        {
                            Undo.RecordObject(map,"恢复本层跟随主题配图");
                            group.useLocalFamilyMembers = false;
                            group.localFamilyMembers.Clear();
                            EditorUtility.SetDirty(map);
                            BrowseFamilyMember(null);
                            Refresh(true);
                            GUIUtility.ExitGUI();
                        }
                }
            }
        }
        [SerializeField] private float familyGalleryHeight = 156f;
        private const float GalleryCardWidth = 144f, GalleryCardHeight = 108f, GalleryGap = 6f;
        private Vector2 candidateScroll, pickerScroll;
        private float resizeStartY, resizeStartHeight;
        private bool revealCandidate;

        private readonly struct FamilySlot
        {
            internal readonly TerrainFamilyRole role;
            internal readonly TerrainSlot side, other;
            internal readonly string label;
            internal bool Corner => role == TerrainFamilyRole.Convex || role == TerrainFamilyRole.Concave;

            internal FamilySlot(TerrainFamilyRole kind, int index)
            {
                role = kind;
                other = TerrainSlot.Right;
                if (kind == TerrainFamilyRole.Convex || kind == TerrainFamilyRole.Concave)
                {
                    side = index < 2 ? TerrainSlot.Top : TerrainSlot.Ceiling;
                    other = index % 2 == 0 ? TerrainSlot.Right : TerrainSlot.Left;
                    label = (side == TerrainSlot.Top ? "顶面" : "洞顶") + "接" + (other == TerrainSlot.Right ? "右墙" : "左墙");
                }
                else if (kind == TerrainFamilyRole.LowEnd)
                {
                    side = Sides[index / 2];
                    bool vertical = side == TerrainSlot.Left || side == TerrainSlot.Right;
                    bool low = index % 2 == 0;
                    role = low ? TerrainFamilyRole.LowEnd : TerrainFamilyRole.HighEnd;
                    label = DecorSides[index / 2] + (vertical ? (low ? "下端" : "上端") : (low ? "左端" : "右端"));
                }
                else
                {
                    side = Sides[index];
                    label = DecorSides[index];
                }
            }

            internal bool Accepts(TerrainFamilyMember m) => m != null && m.Matches(role,side,other);
        }

        private void ResetFamilySlotBrowser()
        {
            editingSharedFamily = false;
            slotTab = slotIndex = 0;
            slotPicker = SlotPicker.Closed;
            browsedMember = null;
            editCornerPorts = false;
            candidateScroll = pickerScroll = Vector2.zero;
        }

        private void BrowseFamilyMember(TerrainFamilyMember member)
        {
            if (decorTool == DecorTool.Stamp) decorTool = DecorTool.Pick;
            stampMember = null;
            browsedMember = member;
            slotPicker = SlotPicker.Closed;
            editCornerPorts = false;
        }

        private void ArmFamilyStamp(TerrainFamilyMember member)
        {
            CancelStroke();
            stampMember = member;
            decorTool = DecorTool.Stamp;
            captureBrush = true;
            familyFeedback = status = null;
        }

        private static int SlotCount(TerrainFamilyRole kind) => kind == TerrainFamilyRole.LowEnd ? 8 : 4;

        private void RevealFamilySlot(TerrainFamilyMember member)
        {
            var tabRole = member.role == TerrainFamilyRole.HighEnd ? TerrainFamilyRole.LowEnd : member.role;
            int tabIndex = Array.IndexOf(SlotKinds,tabRole);
            if (tabIndex < 0) return;
            for (int i = 0; i < SlotCount(tabRole); i++)
            {
                if (!new FamilySlot(tabRole,i).Accepts(member)) continue;
                slotTab = tabIndex;
                slotIndex = i;
                BrowseFamilyMember(member);
                revealCandidate = true;
                showFamilySlots = true;
                scroll = Vector2.zero;
                return;
            }
        }

        private void DrawFamilySlotBrowser(TerrainFamily family, TerrainLibrary library, bool canPlace)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                showFamilySlots = EditorGUILayout.Foldout(showFamilySlots, "按地形位置选图 · " +
                    (string.IsNullOrEmpty(family.label) ? family.name : family.label), true);
                if (!showFamilySlots) return;
                DrawRuleScope(ActiveDecor,canPlace);
                bool canChange = !EditorApplication.isPlayingOrWillChangePlaymode && (editingSharedFamily || canPlace);
                if (family.sparse)
                    EditorGUILayout.LabelField("散布图件按贴附面选用",EditorStyles.label,GUILayout.Height(26));
                else
                {
                    int next = GUILayout.Toolbar(slotTab, SlotTabs, EditorStyles.miniButton,GUILayout.Height(26));
                    if (next != slotTab)
                    {
                        slotTab = next;
                        slotIndex = 0;
                        BrowseFamilyMember(null);
                        candidateScroll = Vector2.zero;
                    }
                }
                var kind = family.sparse ? TerrainFamilyRole.Straight : SlotKinds[slotTab];
                DrawSlotDirections(family,kind);
                var current = new FamilySlot(kind,slotIndex);
                var members = SlotMembers(family).Where(m => current.Accepts(m) && m.art != null).ToArray();
                if (!members.Contains(browsedMember)) browsedMember = members.FirstOrDefault();
                DrawFamilyTrialToggle(family,current.role,current.side,current.other,browsedMember);
                int resizeId = GUIUtility.GetControlID("FamilyGalleryResize".GetHashCode(),FocusType.Passive);
                if (slotPicker != SlotPicker.Closed && canChange)
                    DrawSlotPicker(family,library,current,members);
                else
                {
                    EditorGUILayout.LabelField($"{current.label} · 候选图（{members.Length}）",EditorStyles.boldLabel,GUILayout.Height(24));
                    DrawFamilyArtGrid(members, m => m.art, m => m == browsedMember, BrowseFamilyMember,
                        ref candidateScroll, current.label + "尚未配图");
                }
                DrawFamilyGalleryGrip(resizeId);
                if (slotPicker == SlotPicker.Closed) DrawCandidateOrientation(family,canChange);
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(!canPlace || browsedMember?.art?.Image == null ||
                        !ActiveDecor.FamilyMembers.Contains(browsedMember)))
                        if (GUILayout.Button("手摆这一件")) ArmFamilyStamp(browsedMember);
                    using (new EditorGUI.DisabledScope(!canChange))
                        if (GUILayout.Button(members.Length == 0 ? "＋ 为此位置选图" : "＋ 添加候选图"))
                            OpenSlotPicker(SlotPicker.Add);
                }
                DrawFamilySource(browsedMember?.art, browsedMember != null &&
                    (!browsedMember.enabled || !TerrainFamilySlots.CanEnable(family,browsedMember,SlotMembers(family))));
                var art = browsedMember?.art;
                using (new EditorGUI.DisabledScope(art == null))
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("定位源图",EditorStyles.miniButton)) Ping(art.sprite != null ? (UnityEngine.Object)art.sprite : art.Image);
                    using (new EditorGUI.DisabledScope(!canChange))
                    {
                        if (GUILayout.Button("换图",EditorStyles.miniButton)) OpenSlotPicker(SlotPicker.Replace);
                        if (GUILayout.Button("从此位置移除",EditorStyles.miniButton) &&
                            BeginFamilySlotEdit(family,"移出用途变体",ref browsedMember,out var rules,out var owner) &&
                            TerrainFamilySlots.Remove(family,browsedMember,rules,owner))
                            FinishSlotEdit(null);
                    }
                }
                if (current.Corner && slotPicker == SlotPicker.Closed && art?.Image != null)
                    using (new EditorGUI.DisabledScope(!canChange)) DrawFamilyCornerPorts(family,browsedMember);
                else
                    GUILayout.Space(EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing);
            }
        }

        private void DrawSlotDirections(TerrainFamily family, TerrainFamilyRole kind)
        {
            const float gap = 4f, height = 28f;
            const int columns = 4;
            var area = EditorGUILayout.GetControlRect(false,height*2 + gap);
            float width = Mathf.Clamp((area.width - (columns-1)*gap)/columns,1,164);
            for (int i=0; i<SlotCount(kind); i++)
            {
                var slot = new FamilySlot(kind,i);
                int used = SlotMembers(family).Count(m=>slot.Accepts(m) && m.art!=null);
                var rect = new Rect(area.x+(i%columns)*(width+gap),area.y+(i/columns)*(height+gap),width,height);
                string label = slot.label + (used == 0 ? " · 空" : " · " + used);
                if (GUI.Toggle(rect,slotIndex==i,new GUIContent("",label),EditorStyles.miniButton) && slotIndex!=i)
                {
                    slotIndex=i;
                    candidateScroll=Vector2.zero;
                    BrowseFamilyMember(null);
                }
                float textInset=4;
                if (width>=112)
                {
                    DrawSlotShape(new Rect(rect.x+5,rect.center.y-8,16,16),slot);
                    textInset=26;
                }
                GUI.Label(new Rect(rect.x+textInset,rect.y,Mathf.Max(1,width-textInset),height),label,
                    width>=130 ? EditorStyles.label : EditorStyles.miniLabel);
            }
        }

        private static void DrawFamilySource(TerrainArt art, bool inactive)
        {
            var label = GUIContent.none;
            if (art != null)
            {
                var rect = art.Pixels;
                bool full = art.Image != null && rect == new Rect(0,0,art.Image.width,art.Image.height);
                string region = full ? "整张图" : $"裁片 ({rect.x:0}, {rect.y:0})";
                string source = art.Image == null ? "缺少原图" : art.Image.name;
                string text = $"图源 {source}  ·  {region}  {rect.width:0} × {rect.height:0} px";
                if (inactive || art.Image == null) text = "未参与自动铺设  ·  " + text;
                label = new GUIContent(text,text+"\n"+art.origin);
            }
            EditorGUILayout.LabelField(label,EditorStyles.miniLabel,GUILayout.Height(EditorGUIUtility.singleLineHeight));
        }

        private void OpenSlotPicker(SlotPicker operation)
        {
            BrowseFamilyMember(browsedMember);
            slotPicker = operation;
            pickerScroll = Vector2.zero;
        }

        private void DrawCandidateOrientation(TerrainFamily family, bool canChange)
        {
            var member = browsedMember;
            using (new EditorGUILayout.HorizontalScope())
            using (new EditorGUI.DisabledScope(!canChange || member?.art?.Image == null))
            {
                GUILayout.Label("所选候选图",EditorStyles.miniLabel,GUILayout.Width(70));
                bool flipY = GUILayout.Toggle(member?.flipY == true,"上下翻转",EditorStyles.miniButtonLeft);
                bool flipX = GUILayout.Toggle(member?.flipX == true,"左右翻转",EditorStyles.miniButtonRight);
                if (member == null || member.flipX == flipX && member.flipY == flipY) return;
                if (!BeginFamilySlotEdit(family,"翻转候选图",ref member,out _,out var owner)) return;
                Undo.RecordObject(owner,"翻转候选图");
                member.flipX = flipX;
                member.flipY = flipY;
                EditorUtility.SetDirty(owner);
                FinishSlotEdit(member);
            }
        }

        private void DrawFamilyCornerPorts(TerrainFamily family, TerrainFamilyMember member)
        {
            editCornerPorts = EditorGUILayout.Foldout(editCornerPorts,"微调此角的接点",true);
            if (!editCornerPorts) return;
            var box = GUILayoutUtility.GetRect(100,108,GUILayout.ExpandWidth(true));
            DrawDecorThumb(box,member.art,member.flipX,member.flipY);
            Vector2 size = member.art.PixelSize;
            size *= Mathf.Min(box.width / Mathf.Max(1,size.x),box.height / Mathf.Max(1,size.y));
            Rect image = new Rect(box.center - size * .5f,size);
            var anchor = new Vector2(image.x + image.width*member.pivot.x,image.yMax - image.height*member.pivot.y);
            EditorGUI.DrawRect(new Rect(anchor.x-5,anchor.y-1,10,2),Color.yellow);
            EditorGUI.DrawRect(new Rect(anchor.x-1,anchor.y-5,2,10),Color.yellow);
            EditorGUILayout.LabelField("点图对齐地砖拐点（金色十字）。两侧长度决定直段从哪里接上。",EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                Vector2 pivot = member.pivot;
                if (GUI.Button(image,new GUIContent("", "将地砖拐点对齐到这里"),GUIStyle.none))
                {
                    var p = Rect.PointToNormalized(image,Event.current.mousePosition);
                    pivot = new Vector2(p.x,1f-p.y);
                }
                var reach = member.cornerLengths;
                reach.x = EditorGUILayout.DelayedFloatField(TerrainWorkshopShelf.Label(member.coverSide)+"接出长度（格）",reach.x);
                reach.y = EditorGUILayout.DelayedFloatField(TerrainWorkshopShelf.Label(member.otherSide)+"接出长度（格）",reach.y);
                if (pivot != member.pivot || reach != member.cornerLengths)
                {
                    if (!BeginFamilySlotEdit(family,"微调素材族转角接点",ref member,out _,out var owner)) return;
                    Undo.RecordObject(owner,"微调素材族转角接点");
                    member.pivot = pivot;
                    member.cornerLengths = Vector2.Max(Vector2.one*.01f,reach);
                    browsedMember = member;
                    EditorUtility.SetDirty(owner);
                    Refresh(true);
                }
            }
        }

        private void DrawSlotPicker(TerrainFamily family, TerrainLibrary library, FamilySlot slot, TerrainFamilyMember[] members)
        {
            bool replace = slotPicker == SlotPicker.Replace;
            var header = EditorGUILayout.GetControlRect(false,24);
            GUI.Label(new Rect(header.x,header.y,Mathf.Max(0,header.width-92),header.height),
                (replace ? "从素材库换图" : "从素材库加图")+" · "+slot.label+
                    (editingSharedFamily ? "（主题共用）" : "（仅本层）"),EditorStyles.boldLabel);
            if (GUI.Button(new Rect(header.xMax-86,header.y,86,22),"返回候选图",EditorStyles.miniButton))
                slotPicker = SlotPicker.Closed;
            var choices = (library?.items ?? Array.Empty<TerrainArt>()).Concat(SlotMembers(family).Where(m=>m!=null).Select(m=>m.art))
                .Where(art => art != null && art.Image != null).Distinct().ToArray();
            DrawFamilyArtGrid(choices, art=>art, art=>members.Any(m=>m.art==art), art =>
            {
                if (members.Any(m=>m.art==art)) return;
                var member = replace ? browsedMember : null;
                if (!BeginFamilySlotEdit(family,replace ? "替换候选图" : "添加候选图",ref member,out var rules,out var owner)) return;
                if (replace)
                {
                    if (TerrainFamilySlots.Replace(family,member,art,rules,owner)) FinishSlotEdit(member);
                }
                else
                {
                    var added = TerrainFamilySlots.Add(family,slot.role,slot.side,slot.other,art,map,rules,owner);
                    if (added != null) FinishSlotEdit(added);
                }
            },ref pickerScroll,"先在基础地形的原始素材库中收录图件。",true);
        }

        private void FinishSlotEdit(TerrainFamilyMember member)
        {
            BrowseFamilyMember(member);
            revealCandidate = member != null;
            status = "已更新"+(editingSharedFamily ? "主题共用配图" : FamilyTargetLabel(ActiveDecor)+"配图")+"，可撤销。";
            Refresh(true);
            GUIUtility.ExitGUI();
        }

        private static Rect FamilyGalleryCard(float width, int index)
        {
            int columns = Mathf.Max(1,Mathf.FloorToInt((width+GalleryGap)/(GalleryCardWidth+GalleryGap)));
            return new Rect((index%columns)*(GalleryCardWidth+GalleryGap), (index/columns)*(GalleryCardHeight+GalleryGap),
                Mathf.Min(GalleryCardWidth,width),GalleryCardHeight);
        }

        private void DrawFamilyArtGrid<T>(T[] items, Func<T,TerrainArt> artOf, Func<T,bool> marked, Action<T> choose,
            ref Vector2 offset, string emptyLabel, bool picker = false)
        {
            var frame = EditorGUILayout.GetControlRect(false,familyGalleryHeight);
            GUI.Box(frame,GUIContent.none,EditorStyles.helpBox);
            var view = new Rect(frame.x+5,frame.y+5,Mathf.Max(1,frame.width-10),Mathf.Max(1,frame.height-10));
            if (items.Length==0)
            {
                GUI.Label(view,emptyLabel,EditorStyles.centeredGreyMiniLabel);
                offset = Vector2.zero;
                return;
            }
            float width = view.width;
            var last = FamilyGalleryCard(width,items.Length-1);
            bool overflow = last.yMax > view.height;
            if (overflow)
            {
                var bar = GUI.skin.verticalScrollbar;
                width = Mathf.Max(1,width-Mathf.Max(18,bar.fixedWidth+bar.margin.left+bar.margin.right+1));
                last = FamilyGalleryCard(width,items.Length-1);
            }
            if (!picker && revealCandidate && Event.current.type==EventType.Repaint)
            {
                int index = Array.FindIndex(items,item=>marked(item));
                if (index>=0)
                {
                    var selected = FamilyGalleryCard(width,index);
                    offset.y = Mathf.Clamp(offset.y,Mathf.Max(0,selected.yMax-view.height),selected.y);
                }
                revealCandidate=false;
            }
            var content = new Rect(0,0,width,Mathf.Max(view.height,last.yMax));
            // The layout pass hasn't assigned the frame its final width yet.
            if (Event.current.type!=EventType.Layout)
                offset = new Vector2(0,Mathf.Clamp(offset.y,0,Mathf.Max(0,content.height-view.height)));
            Vector2 scrolled = GUI.BeginScrollView(view,offset,content,false,overflow);
            if (Event.current.type!=EventType.Layout) offset=scrolled;
            try
            {
                for (int i=0; i<items.Length; i++)
                {
                    var tile = FamilyGalleryCard(width,i);
                    if (tile.yMax<offset.y) continue;
                    if (tile.y>offset.y+view.height) break;
                    var item = items[i];
                    var art = artOf(item);
                    bool selected = marked(item);
                    GUI.Box(tile,GUIContent.none,EditorStyles.helpBox);
                    var image = new Rect(tile.x+3,tile.y+3,Mathf.Max(1,tile.width-6),tile.height-26);
                    if (item is TerrainFamilyMember member) DrawDecorThumb(image,art,member.flipX,member.flipY);
                    else DrawDecorThumb(image,art);
                    if (selected) EditorGUI.DrawRect(new Rect(image.x,image.yMax-3,image.width,3),Color.cyan);
                    GUI.Label(new Rect(tile.x+3,image.yMax+1,Mathf.Max(1,tile.width-6),21),
                        picker && selected ? "已配入 · "+art.name : art.name,EditorStyles.label);
                    using (new EditorGUI.DisabledScope(picker && selected))
                        if (GUI.Button(tile,new GUIContent("",art.name),GUIStyle.none)) choose(item);
                }
            }
            finally { GUI.EndScrollView(overflow); }
        }

        private void DrawFamilyGalleryGrip(int id)
        {
            var grip = EditorGUILayout.GetControlRect(false,9);
            var e = Event.current;
            EditorGUIUtility.AddCursorRect(grip,MouseCursor.ResizeVertical,id);
            EditorGUI.DrawRect(new Rect(grip.center.x-22,grip.center.y-1,44,2),new Color(.55f,.55f,.55f));
            GUI.Label(grip,new GUIContent("","上下拖动调整图片区高度"));
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown when e.button==0 && grip.Contains(e.mousePosition):
                    GUIUtility.hotControl=id;
                    resizeStartY=GUIUtility.GUIToScreenPoint(e.mousePosition).y;
                    resizeStartHeight=familyGalleryHeight;
                    e.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl==id:
                    familyGalleryHeight=Mathf.Clamp(resizeStartHeight+GUIUtility.GUIToScreenPoint(e.mousePosition).y-resizeStartY,126,500);
                    e.Use();
                    Repaint();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl==id:
                    GUIUtility.hotControl=0;
                    e.Use();
                    break;
            }
        }

        private static void DrawSlotShape(Rect rect, FamilySlot slot)
        {
            if (Event.current.type != EventType.Repaint) return;
            EditorGUI.DrawRect(rect,new Color(.14f,.16f,.17f));
            var stone = new Color(.60f,.75f,.76f);
            for (int y=0;y<2;y++)
                for (int x=0;x<2;x++)
                {
                    bool behind = SolidQuadrant(slot.side,x,y);
                    if (slot.Corner)
                    {
                        bool other = SolidQuadrant(slot.other,x,y);
                        behind = slot.role == TerrainFamilyRole.Convex ? behind && other : behind || other;
                    }
                    if (behind) EditorGUI.DrawRect(new Rect(rect.x+x*8,rect.y+y*8,8,8),stone);
                }
        }

        private static bool SolidQuadrant(TerrainSlot side, int x, int y)
        {
            switch (side)
            {
                case TerrainSlot.Top: return y==1;
                case TerrainSlot.Ceiling: return y==0;
                case TerrainSlot.Left: return x==1;
                default: return x==0;
            }
        }
    }
}
