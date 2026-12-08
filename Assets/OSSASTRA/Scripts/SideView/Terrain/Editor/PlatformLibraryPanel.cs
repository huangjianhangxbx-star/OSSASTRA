using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Role = Ossastra.SideView.TerrainWorkshop.TerrainPlatformRule.Role;

namespace Ossastra.SideView.TerrainWorkshop
{
    [CustomEditor(typeof(TerrainLibrary))]
    internal sealed class TerrainLibraryInspector : Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            DrawPropertiesExcluding(serializedObject, "platformLeft", "platformMiddle", "platformRight", "platformRule");
            serializedObject.ApplyModifiedProperties();
            PlatformLibraryPanel.Draw((TerrainLibrary)target);
        }
    }

    internal static class PlatformLibraryPanel
    {
        public static void Draw(TerrainLibrary library)
        {
            var data = new SerializedObject(library);
            var rule = data.FindProperty("platformRule");
            EditorGUILayout.PropertyField(rule, new GUIContent("基础地形铺设规则"));
            data.ApplyModifiedProperties();
            EditorGUILayout.Space(6);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                DrawPalette(library);
            EditorGUILayout.Space(8);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("地形位置", EditorStyles.boldLabel);
                DrawShapes(library);
            }
            if (!library.platformRule) return;
            var names = TerrainPlatformRule.SlotNames;
            var middle = data.FindProperty("platformMiddle");
            for (int role = 0; role < names.Length; role++)
            {
                EditorGUILayout.Space(10);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                Header(names[role], library.platformRule, "platform." + (TerrainPlatformRule.Role)role);
                var property = role == 0 ? data.FindProperty("platformLeft") : role == 1 ? middle : data.FindProperty("platformRight");
                var variants = role == 1 ? middle : data.FindProperty(role == 0 ? "leftVariants" : "rightVariants");
                string key = "terrain.pick." + library.GetInstanceID() + ".platform." + role;
                if (role != 1) property.objectReferenceValue = Pick(library, "图件", property.objectReferenceValue as TerrainArt,key,0);
                for (int i = 0; i < variants.arraySize; i++)
                {
                    EditorGUILayout.BeginHorizontal();
                    var entry = variants.GetArrayElementAtIndex(i);
                    entry.objectReferenceValue = Pick(library, "变体 " + (i + (role == 1 ? 1 : 2)), entry.objectReferenceValue as TerrainArt,key,i+(role==1?0:1));
                    if (GUILayout.Button("移除", GUILayout.Width(48)))
                    {
                        entry.objectReferenceValue = null;
                        variants.DeleteArrayElementAtIndex(i--);
                    }
                    EditorGUILayout.EndHorizontal();
                }
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("添加变体", GUILayout.Width(108)))
                {
                    int added = variants.arraySize++;
                    variants.GetArrayElementAtIndex(added).objectReferenceValue = null;
                }
                int index = SessionState.GetInt(key,0);
                int extra = index - (role == 1 ? 0 : 1);
                var selected = extra < 0 ? property.objectReferenceValue as TerrainArt :
                    extra < variants.arraySize ? variants.GetArrayElementAtIndex(extra).objectReferenceValue as TerrainArt : null;
                using (new EditorGUI.DisabledScope(!selected))
                    if (GUILayout.Button("标定并试拼", GUILayout.Width(108))) PlatformCalibrationWindow.Open(library, role, selected,index);
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.Space(3);
                EditorGUILayout.EndVertical();
            }
            data.ApplyModifiedProperties();
            string missing = library.platformRule.Missing(library);
            if (missing != null) EditorGUILayout.HelpBox(missing, MessageType.Warning);
        }
        private static TerrainArt Pick(TerrainLibrary library, string label, TerrainArt current,string key,int index)
        {
            var row = EditorGUILayout.GetControlRect(false, 36);
            var field = EditorGUI.PrefixLabel(row, new GUIContent(label));
            if (current && GUI.Button(new Rect(field.xMax-38, field.y, 38, field.height), "清空"))
                return null;
            if (current) field.width -= 40;
            GUI.Box(field, GUIContent.none);
            if (current && SessionState.GetInt(key,0)==index)
                EditorGUI.DrawRect(field,new Color(.18f,.42f,.62f,.45f));
            if (current && Event.current.type==EventType.MouseDown && Event.current.button==0 && field.Contains(Event.current.mousePosition))
            {
                SessionState.SetInt(key,index);
                Event.current.Use();
                GUI.changed=true;
            }
            if (current)
            {
                DrawThumbnail(new Rect(field.x+3,field.y+2,Mathf.Min(80,field.width/2),field.height-4),current);
                GUI.Label(new Rect(field.x+85,field.y,Mathf.Max(0,field.width-85),field.height), current.name);
            }
            else GUI.Label(field,"  拖入图件、Sprite 或图片",EditorStyles.centeredGreyMiniLabel);
            var e = Event.current;
            if (!field.Contains(e.mousePosition) || (e.type != EventType.DragUpdated && e.type != EventType.DragPerform)) return current;
            var dragged = DragAndDrop.objectReferences;
            var source = dragged.Length == 1 ? dragged[0] : null;
            bool valid = source && AssetDatabase.Contains(source) &&
                (source is Sprite || source is Texture2D || source is TerrainArt art && art.Image);
            DragAndDrop.visualMode = valid ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
            if (valid && e.type == EventType.DragPerform)
            {
                SessionState.SetInt(key,index);
                DragAndDrop.AcceptDrag();
                current = TerrainWorkshopArtImport.FromDrop(library, source) ?? current;
                GUI.changed = true;
            }
            e.Use();
            return current;
        }

        private static void DrawThumbnail(Rect box, TerrainArt art)
        {
            if (!art.Image || art.PixelSize.x <= 0 || art.PixelSize.y <= 0) return;
            var size = art.PixelSize * Mathf.Min(box.width/art.PixelSize.x,box.height/art.PixelSize.y);
            GUI.DrawTextureWithTexCoords(new Rect(box.center-size/2,size),art.Image,art.UV);
        }

        private static void DrawPalette(TerrainLibrary library)
        {
            var images = library.items.Where(a => a && a.Image).ToArray();
            if (images.Length == 0) return;
            EditorGUILayout.LabelField("本库图件（拖到下方位置）",EditorStyles.boldLabel);
            int columns = Mathf.Max(1,(int)((EditorGUIUtility.currentViewWidth-50)/92));
            for (int i=0; i<images.Length; i++)
            {
                if (i%columns==0) EditorGUILayout.BeginHorizontal();
                var art=images[i];
                var rect=GUILayoutUtility.GetRect(86,48,GUILayout.Width(86));
                GUI.Box(rect,new GUIContent("",art.name));
                DrawThumbnail(new Rect(rect.x+3,rect.y+3,80,42),art);
                int id=GUIUtility.GetControlID(FocusType.Passive);
                var e=Event.current;
                if(e.type==EventType.MouseDown && e.button==0 && rect.Contains(e.mousePosition))
                { GUIUtility.hotControl=id; e.Use(); }
                if(e.type==EventType.MouseDrag && GUIUtility.hotControl==id)
                {
                    GUIUtility.hotControl=0;
                    DragAndDrop.PrepareStartDrag();
                    DragAndDrop.objectReferences=new UnityEngine.Object[]{art};
                    DragAndDrop.StartDrag(art.name);
                    e.Use();
                }
                if(e.type==EventType.MouseUp && GUIUtility.hotControl==id) { GUIUtility.hotControl=0; e.Use(); }
                if ((i+1)%columns==0 || i+1==images.Length) { GUILayout.FlexibleSpace(); EditorGUILayout.EndHorizontal(); }
            }
        }

        private static void Header(string title, ScriptableObject owner, string requirement)
        {
                var header = EditorGUILayout.GetControlRect(false, 24);
                EditorGUI.DrawRect(header, EditorGUIUtility.isProSkin ? new Color(.19f,.25f,.29f) : new Color(.76f,.82f,.86f));
                header.xMin += 8;
                var button = new Rect(header.xMax - 82, header.y + 2, 78, header.height - 4);
                header.xMax = button.xMin - 4;
                EditorGUI.LabelField(header, title, EditorStyles.boldLabel);
                if (GUI.Button(button, "查看参考")) TerrainRequirementWindow.Open(owner, requirement, title);
                EditorGUILayout.Space(3);
        }

        private static void DrawShapes(TerrainLibrary library)
        {
            foreach (TerrainSlot slot in Enum.GetValues(typeof(TerrainSlot)))
            {
                if (slot == TerrainSlot.Top && library.platformRule) continue;
                string label = TerrainLibrary.ShapeNames[(int)slot];
                EditorGUILayout.Space(10);
                using var group = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                Header(label, library.platformRule ? (ScriptableObject)library.platformRule : library, "shape." + slot);
                string key = "terrain.pick." + library.GetInstanceID() + ".shape." + slot;
                var rows = library.shapeRules.Where(r=>r != null && r.slot==slot).ToArray();
                for (int i=0;i<Math.Max(1,rows.Length);i++)
                {
                    var row = rows.Length==0 ? null : rows[i];
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        var art = Pick(library, rows.Length<2 ? "图件" : "变体 " + (i+1), row?.art,key,i);
                        if (art != row?.art)
                        {
                            Undo.RecordObject(library,"配置"+label);
                            if (row == null)
                            {
                                row = new TerrainRule { slot=slot };
                                library.shapeRules=library.shapeRules.Append(row).ToArray();
                            }
                            row.art=art;
                            EditorUtility.SetDirty(library);
                        }
                        if (rows.Length>1 && GUILayout.Button("移除",GUILayout.Width(48)))
                        {
                            Undo.RecordObject(library,"移除地形变体");
                            library.shapeRules=library.shapeRules.Where(r=>r!=row).ToArray();
                            EditorUtility.SetDirty(library);
                            continue;
                        }
                    }

                }
                using var actions = new EditorGUILayout.HorizontalScope();
                if (GUILayout.Button("添加变体",GUILayout.Width(108)))
                {
                    Undo.RecordObject(library,"添加地形变体");
                    if (rows.Length==0) library.shapeRules=library.shapeRules.Append(new TerrainRule {slot=slot}).ToArray();
                    library.shapeRules=library.shapeRules.Append(new TerrainRule {slot=slot}).ToArray();
                    EditorUtility.SetDirty(library);
                }
                int selected = SessionState.GetInt(key,0);
                var target = rows.ElementAtOrDefault(selected);
                using (new EditorGUI.DisabledScope(target == null || !target.art))
                    if (GUILayout.Button("标定并试拼",GUILayout.Width(108))) PlatformCalibrationWindow.OpenShape(library,target);
            }
        }

        internal static void DrawCalibration(TerrainLibrary library, TerrainRule row, string label)
        {
                var slot=row.slot;
                var data = new SerializedObject(library);
                var binding = data.FindProperty("shapeRules").GetArrayElementAtIndex(Array.IndexOf(library.shapeRules,row));

                EditorGUI.indentLevel++;
                void Field(string name, string title) => EditorGUILayout.PropertyField(binding.FindPropertyRelative(name), new GUIContent(title));
                Field("rotate","旋转图件"); Field("flip","翻转图件"); Field("offset","沿法线偏移（格）");
                Field("size","显示尺寸（格）");
                if (slot == TerrainSlot.Left || slot == TerrainSlot.Right || slot == TerrainSlot.Top || slot == TerrainSlot.Ceiling || slot == TerrainSlot.Attached)
                {
                    Field("start","起始接点（比例）"); Field("end","结束接点（比例）");
                    Field("anchor","横向基准（比例）"); Field("span","重复跨度（格）");
                    Field("spacing","间距（格）"); Field("overlap","重叠（格）"); Field("minLength","最短边长（格）");
                }
                EditorGUI.indentLevel--;
                if (data.ApplyModifiedProperties()) TerrainWorkshopWindow.PlatformCalibrationChanged(library);
        }
    }
}
