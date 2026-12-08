using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Ossastra.SideView.TerrainWorkshop
{
    internal sealed class TerrainRequirementWindow : EditorWindow
    {
        [SerializeField] private ScriptableObject owner;
        [SerializeField] private string requirement, label;
        private TerrainArt[] examples;
        private int exampleIndex;

        internal static void Open(ScriptableObject owner, string requirement, string label)
        {
            var window = GetWindow<TerrainRequirementWindow>(true, "地形素材参考", true);
            window.owner = owner;
            window.requirement = requirement;
            window.label = label;
            window.examples = null;
            window.exampleIndex = 0;
            window.minSize = new Vector2(440, 340);
            window.Focus();
            window.Repaint();
        }

        private void OnEnable() => Undo.undoRedoPerformed += Repaint;
        private void OnDisable() => Undo.undoRedoPerformed -= Repaint;

        private TerrainArt[] ReadExamples()
        {
            var kit = AssetDatabase.LoadAssetAtPath<TerrainKit>(
                "Assets/OSSASTRA/SideView/PrivateValidation/OS-TERRAIN-03B/岩洞尺度配置/遗迹岩洞.asset");
            TerrainSlot slot;
            if (requirement == "platform.Middle") slot = TerrainSlot.Top;
            else if (!requirement.StartsWith("shape.") || !Enum.TryParse(requirement.Substring(6), out slot))
                return Array.Empty<TerrainArt>();
            return kit ? kit.rules.Where(r => r != null && r.slot == slot && r.art && r.art.Image)
                .Select(r => r.art).Distinct().ToArray() : Array.Empty<TerrainArt>();
        }

        private static bool Image(Object value, out Texture texture, out Rect uv)
        {
            uv = new Rect(0,0,1,1);
            texture = value as Texture2D;
            if (value is TerrainArt art) { texture = art.Image; uv = art.UV; }
            if (value is Sprite sprite)
            {
                texture = sprite.texture;
                var v = UnityEngine.Sprites.DataUtility.GetOuterUV(sprite);
                    uv = Rect.MinMaxRect(v.x,v.y,v.z,v.w);
            }
            return texture != null && uv.width > 0 && uv.height > 0;
        }

        private void OnGUI()
        {
            if (!owner) return;
            EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
            EditorGUILayout.LabelField("参考配置归属", owner.name);
            var data = new SerializedObject(owner);
            var entries = data.FindProperty("requirementReferences");
            SerializedProperty entry = null;
            for (int i = 0; i < entries.arraySize; i++)
            {
                var item = entries.GetArrayElementAtIndex(i);
                if (item.FindPropertyRelative("requirement").stringValue == requirement) { entry = item; break; }
            }
            var image = entry?.FindPropertyRelative("image").objectReferenceValue;
            var chosen = EditorGUILayout.ObjectField("自定义参考图", image, typeof(Object), false);
            var area = GUILayoutUtility.GetRect(100, 100, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            EditorGUI.DrawRect(area, new Color(.15f,.15f,.15f));
            var e = Event.current;
            if (area.Contains(e.mousePosition) && (e.type == EventType.DragUpdated || e.type == EventType.DragPerform))
            {
                var dragged = DragAndDrop.objectReferences;
                bool valid = dragged.Length == 1 && EditorUtility.IsPersistent(dragged[0]) && Image(dragged[0],out _,out _);
                DragAndDrop.visualMode = valid ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
                if (valid && e.type == EventType.DragPerform) { chosen = dragged[0]; DragAndDrop.AcceptDrag(); }
                e.Use();
            }
            if (chosen != image && (!chosen || Image(chosen,out _,out _)))
            {
                if (entry == null)
                {
                    entry = entries.GetArrayElementAtIndex(entries.arraySize++);
                    entry.FindPropertyRelative("requirement").stringValue = requirement;
                }
                entry.FindPropertyRelative("image").objectReferenceValue = chosen;
                data.ApplyModifiedProperties();
                AssetDatabase.SaveAssetIfDirty(owner);
                image = chosen;
            }
            examples ??= ReadExamples();
            if (!image && examples.Length > 0)
            {
                exampleIndex = EditorGUILayout.Popup("遗迹岩洞旧版示例", Mathf.Clamp(exampleIndex,0,examples.Length-1), examples.Select(a=>a.name).ToArray());
                image = examples[exampleIndex];
            }
            if (Image(image,out var texture,out var uv))
            {
                Vector2 size = Vector2.Scale(uv.size,new Vector2(texture.width,texture.height));
                size *= Mathf.Min(area.width/size.x,area.height/size.y);
                GUI.DrawTextureWithTexCoords(new Rect(area.center-size/2,size),texture,uv);
            }
            else GUI.Label(area,"拖入 Sprite、图片或地形图件作为参考",EditorStyles.centeredGreyMiniLabel);
        }
    }
}
