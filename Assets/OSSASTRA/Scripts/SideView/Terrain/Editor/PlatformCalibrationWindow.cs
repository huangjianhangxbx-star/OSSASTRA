using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Role = Ossastra.SideView.TerrainWorkshop.TerrainPlatformRule.Role;

namespace Ossastra.SideView.TerrainWorkshop
{
    [CustomPropertyDrawer(typeof(TerrainContactShadow))]
    internal sealed class TerrainContactShadowDrawer : PropertyDrawer
    {
        private static readonly string[] Fields = { "enabled", "side", "direction", "width", "reach", "offset", "opacity" };
        private static readonly string[] Labels = { "启用", "接触边", "延伸方向", "沿边宽度（1 = 整边）", "延伸长度", "起点偏移（向外为正）", "阴影浓度" };
        private static float Step => EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
        private static readonly GUIContent Advanced = new GUIContent("高级设置 · 叠加接触边");
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) =>
            EditorGUIUtility.singleLineHeight + (property.isExpanded ? Fields.Length * Step + EditorGUIUtility.standardVerticalSpacing + EditorGUI.GetPropertyHeight(property.FindPropertyRelative("extraEdges"), Advanced, true) : 0);
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            position.height = EditorGUIUtility.singleLineHeight;
            property.isExpanded = EditorGUI.Foldout(position, property.isExpanded, "接触阴影", true);
            if (property.isExpanded)
            {
                EditorGUI.indentLevel++;
                for (int i = 0; i < Fields.Length; i++)
                {
                    position.y += Step;
                    EditorGUI.PropertyField(position, property.FindPropertyRelative(Fields[i]), new GUIContent(Labels[i]));
                }
                var extra = property.FindPropertyRelative("extraEdges");
                position.y += Step;
                position.height = EditorGUI.GetPropertyHeight(extra, Advanced, true);
                EditorGUI.PropertyField(position, extra, Advanced, true);
                EditorGUI.indentLevel--;
            }
            EditorGUI.EndProperty();
        }
    }

    internal sealed class PlatformCalibrationWindow : EditorWindow
    {
        [SerializeField] private TerrainLibrary library;
        [SerializeField] private int slot, variant, leftIndex, rightIndex;
        [SerializeField] private float zoomFactor = 1;
        private Vector2 scroll;
        private TerrainPart[] shapeTrial;
        private int trialRevision;
        private TerrainRule trialRow;

        private TerrainPart[] BuildShapeTrial(TerrainRule row)
        {
            var board = CreateInstance<TerrainMap>();
            var kit = CreateInstance<TerrainKit>();
            try
            {
                kit.SetAuthoringId("图件试拼");
                kit.rules = row.slot == TerrainSlot.Cap ? new[]{row,new TerrainRule { slot=TerrainSlot.Top, art=row.art, minLength=100 }} : new[]{row};
                board.cellSize = 1;
                board.kits = new[]{kit};
                var grid = board.Read();
                grid.Paint(TerrainGrid.Rectangle(new TerrainPoint(0,0),new TerrainPoint(6,2)),kit.Id);
                grid.Paint(TerrainGrid.Rectangle(new TerrainPoint(4,3),new TerrainPoint(6,4)),kit.Id);
                return TerrainAssembly.Solve(board,grid).Parts.Where(p=>p.Slot==row.slot && p.Art==row.art).ToArray();
            }
            finally { DestroyImmediate(board); DestroyImmediate(kit); }
        }


        [SerializeField] private TerrainArt targetArt;
        [SerializeField] private int shapeIndex;
        internal static void OpenShape(TerrainLibrary library,TerrainRule row)
        {
            var window = Open(library,-1,row.art,0);
            window.shapeIndex = Array.IndexOf(library.shapeRules,row);
        }

        internal static PlatformCalibrationWindow Open(TerrainLibrary library, int slot,TerrainArt art,int index)
        {
            var window = GetWindow<PlatformCalibrationWindow>(true, "地形接点标定与试拼", true);
            window.minSize = new Vector2(600, 480);
            window.library = library;
            window.slot = slot;
            window.targetArt = art;
            window.shapeTrial = null;
            window.variant = slot == 1 ? index : 0;
            window.leftIndex = slot == 0 ? Array.IndexOf(library.EndChoices(true),art) : 0;
            window.rightIndex = slot == 2 ? Array.IndexOf(library.EndChoices(false),art) : 0;
            window.scroll = Vector2.zero;
            window.Show();
            window.Focus();
            window.Repaint();
            return window;
        }

        private void OnEnable() => Undo.undoRedoPerformed += Repaint;
        private void OnDisable() => Undo.undoRedoPerformed -= Repaint;

        internal static bool DrawContactShadow(TerrainArt art)
        {
            using var settings = new SerializedObject(art);
            EditorGUILayout.PropertyField(settings.FindProperty("contactShadow"), true);
            return settings.ApplyModifiedProperties();
        }

        private void OnGUI()
        {
            if (!library) return;
            EditorGUILayout.LabelField(library.name, EditorStyles.boldLabel);
            if (targetArt && DrawContactShadow(targetArt)) GUI.changed = true;
            if (slot < 0)
            {
                var row = library.shapeRules.ElementAtOrDefault(shapeIndex);
                if (row == null || !targetArt || row.art != targetArt) { EditorGUILayout.HelpBox("图件已更改，请重新选取。",MessageType.Info); return; }
                string label = TerrainLibrary.ShapeNames[(int)row.slot];
                EditorGUILayout.LabelField(label + " · " + targetArt.name,EditorStyles.boldLabel);
                if (row.slot != TerrainSlot.Fill) PlatformLibraryPanel.DrawCalibration(library,row,label);
                else EditorGUILayout.LabelField("内部填充按地形区域铺满。");
                var box=GUILayoutUtility.GetRect(100,100,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
                int revision = EditorUtility.GetDirtyCount(library);
                if (shapeTrial == null || trialRevision != revision || trialRow != row)
                {
                    shapeTrial = BuildShapeTrial(row);
                    trialRevision = revision;
                    trialRow = row;
                }
                if (Event.current.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(box,new Color(.14f,.20f,.26f));
                    float fit = Mathf.Min(box.width/10,box.height/8);
                    TerrainWorkshopWindow.DrawMappedParts(box,shapeTrial,p=>new Vector2(box.width/2+(p.x-3.5f)*fit,box.height/2-(p.y-2.5f)*fit));
                    if (shapeTrial.Length == 0) GUI.Label(box,"当前参数在试拼地形中未生成图件",EditorStyles.centeredGreyMiniLabel);
                }
                return;
            }
            if (!library.platformRule) return;
            EditorGUILayout.LabelField(TerrainPlatformRule.SlotNames[slot]);
            Role selected = (Role)slot;
            var mids = library.platformMiddle ?? Array.Empty<TerrainArt>();
            if (mids.Length > 0)
                variant = Mathf.Clamp(variant,0,mids.Length-1);
            var mid = mids.Length > 0 ? mids[variant] : null;
            TerrainArt End(bool left, ref int index)
            {
                var choices = library.EndChoices(left);
                if (choices.Length == 0) return null;
                index = Mathf.Clamp(index,0,choices.Length-1);

                return choices[index];
            }
            var leftArt = End(true, ref leftIndex);
            var rightArt = End(false, ref rightIndex);
            var art = selected == Role.Left ? leftArt : selected == Role.Right ? rightArt : mid;
            if (!art || !art.Image || art != targetArt) { EditorGUILayout.HelpBox("请先为此槽位选择图件。", MessageType.Info); return; }
            var pixels = library.PlatformPixels(art, selected);
            EditorGUILayout.LabelField(art.name, EditorStyles.boldLabel);
            EditorGUILayout.LabelField("拖动接点调整接缝。绿色横线对应地图地表。", EditorStyles.miniLabel);
            zoomFactor = EditorGUILayout.Slider("预览放大倍率", zoomFactor, 1, 5);
            scroll = EditorGUILayout.BeginScrollView(scroll);
            float canvasWidth = Mathf.Max(250, position.width - 30) * zoomFactor;
            float canvasHeight = Mathf.Max(140, (position.height - 230) * .5f);
            Rect canvas = GUILayoutUtility.GetRect(canvasWidth, canvasHeight, GUILayout.Width(canvasWidth));
            EditorGUI.DrawRect(canvas, new Color(.15f,.15f,.15f));
            float scale = Mathf.Min((canvas.width-24)/art.PixelSize.x,(canvas.height-24)/art.PixelSize.y);
            
            var rect = new Rect(canvas.center - art.PixelSize * scale / 2, art.PixelSize * scale);
            GUI.DrawTextureWithTexCoords(rect, art.Image, art.UV);
            float depth = pixels.y, left = pixels.x, right = art.PixelSize.x - pixels.xMax;
            float line = rect.y + depth * scale;
            EditorGUI.DrawRect(new Rect(rect.x,line,rect.width,1),Color.green);
            void Handle(bool end, ref float inset)
            {
                float x = end ? rect.xMax - inset * scale : rect.x + inset * scale;
                var hit = new Rect(x-6,line-6,12,12);
                EditorGUI.DrawRect(hit, end ? Color.yellow : Color.cyan);
                int id = GUIUtility.GetControlID(FocusType.Passive);
                var e = Event.current;
                switch (e.GetTypeForControl(id))
                {
                    case EventType.MouseDown when hit.Contains(e.mousePosition) && e.button == 0:
                        GUIUtility.hotControl = id; e.Use(); break;
                    case EventType.MouseDrag when GUIUtility.hotControl == id:
                        inset = Mathf.Round((end ? rect.xMax-e.mousePosition.x : e.mousePosition.x-rect.x)/scale);
                        depth = Mathf.Round((e.mousePosition.y-rect.y)/scale);
                        GUI.changed = true; e.Use(); break;
                    case EventType.MouseUp when GUIUtility.hotControl == id:
                        GUIUtility.hotControl = 0; e.Use(); break;
                }
            }
            if (selected != Role.Right) Handle(true, ref right);
            if (selected != Role.Left) Handle(false, ref left);
            if (selected != Role.Left) left = EditorGUILayout.FloatField("左接点距左边（像素）",left);
            if (selected != Role.Right) right = EditorGUILayout.FloatField("右接点距右边（像素）",right);
            depth = EditorGUILayout.FloatField("地表距图顶（像素）",depth);
            left = Mathf.Clamp(left,0,art.PixelSize.x-1);
            right = Mathf.Clamp(right,0,art.PixelSize.x-left-1);
            depth = Mathf.Clamp(depth,0,art.PixelSize.y);
            if (left != pixels.x || right != art.PixelSize.x-pixels.xMax || depth != pixels.y)
            {
                Undo.RecordObject(library,"标定平台接点");
                var seam = library.platformSeams.Find(s => s != null && s.art == art && s.role == selected);
                if (seam == null) { seam = new TerrainLibrary.Seam { art = art, role = selected }; library.platformSeams.Add(seam); }
                seam.leftInset = left; seam.rightInset = right; seam.surfaceDepth = depth;
                EditorUtility.SetDirty(library);
                TerrainWorkshopWindow.PlatformCalibrationChanged(library);
                GUI.changed = true;
            }
            var next = mids.Length > 0 && library.platformRule.alternate ? mids[(variant+1)%mids.Length] : mid;
            Preview(library, new[]{leftArt, mid, next, rightArt}, canvasWidth, canvasHeight);
            EditorGUILayout.EndScrollView();
        }

        private static void Preview(TerrainLibrary lib, TerrainArt[] arts, float canvasWidth, float canvasHeight)
        {
            var box = GUILayoutUtility.GetRect(canvasWidth, canvasHeight, GUILayout.Width(canvasWidth));
            EditorGUI.DrawRect(box, new Color(.13f,.17f,.2f));
            var roles = new[]{ Role.Left, Role.Middle, Role.Middle, Role.Right };
            var sizes = new Rect[arts.Length];
            float width = 0, above = 0, below = 0;
            for (int i=0;i<arts.Length;i++)
            {
                var a = arts[i];
                if (!a || !a.Image) continue;
                var px = lib.PlatformPixels(a, roles[i]);
                float ppu = a.sprite ? a.sprite.pixelsPerUnit : 100;
                sizes[i] = new Rect(px.position/ppu,px.size/ppu);
                width += sizes[i].width;
                above = Mathf.Max(above,sizes[i].y);
                below = Mathf.Max(below,sizes[i].height-sizes[i].y);
            }
            if (width <= 0) return;
            float zoom = Mathf.Min((box.width-12)/width,(box.height-12)/(above+below));
            float x = box.center.x-width*zoom/2, y = box.center.y+(above-below)*zoom/2;
            for (int i=0;i<arts.Length;i++)
            {
                var a=arts[i]; if (!a || !a.Image) continue;
                var px=lib.PlatformPixels(a,roles[i]); var uv=a.UV; var s=sizes[i];
                GUI.DrawTextureWithTexCoords(new Rect(x,y-s.y*zoom,s.width*zoom,s.height*zoom),a.Image,
                    new Rect(uv.x+uv.width*px.x/a.PixelSize.x,uv.y,uv.width*px.width/a.PixelSize.x,uv.height));
                x+=s.width*zoom;
            }
            EditorGUI.DrawRect(new Rect(box.x,y,box.width,1),new Color(0,1,.3f,.55f));
        }
    }
}
