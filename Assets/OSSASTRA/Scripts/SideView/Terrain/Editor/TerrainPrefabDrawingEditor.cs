using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    [CustomEditor(typeof(TerrainPrefabDrawing))]
    internal sealed class TerrainPrefabDrawingEditor : Editor
    {
        private TerrainMap referenceMap;
        private static readonly TerrainLayer[] DefaultLayers = TerrainMap.CreateLayers();

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var drawing = (TerrainPrefabDrawing)target;
            var owner = drawing.GetComponentInParent<TerrainWorkshopRoot>();
            var map = owner ? owner.map : null;
            if (!map)
            {
                referenceMap = (TerrainMap)EditorGUILayout.ObjectField(new GUIContent("参考地图",
                    "在预制体中编辑时可选一张地图，使用该图中的自定义层。"), referenceMap, typeof(TerrainMap), false);
                map = referenceMap;
            }
            var layers = (map ? map.layers : DefaultLayers) ?? DefaultLayers;
            var groups = serializedObject.FindProperty("groups");
            for (int i = 0; i < groups.arraySize; ++i)
            {
                var group = groups.GetArrayElementAtIndex(i);
                using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                var label = group.FindPropertyRelative("label");
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.PropertyField(label, new GUIContent("分组名称"));
                    if (GUILayout.Button("移除分组", GUILayout.Width(72)))
                    {
                        groups.DeleteArrayElementAtIndex(i);
                        break;
                    }
                }

                var node = group.FindPropertyRelative("node");
                EditorGUI.BeginChangeCheck();
                EditorGUILayout.PropertyField(node, new GUIContent("部件根节点", "该节点及其子节点一起绘制，保留内部遮挡顺序。"));
                if (EditorGUI.EndChangeCheck() && node.objectReferenceValue && string.IsNullOrWhiteSpace(label.stringValue))
                    label.stringValue = node.objectReferenceValue.name;
                DrawLayer(group.FindPropertyRelative("layerId"), layers);
                EditorGUILayout.PropertyField(group.FindPropertyRelative("orderOffset"), new GUIContent("层内顺序偏移"));
            }
            if (GUILayout.Button("添加绘制分组"))
            {
                // Unity grows arrays by duplicating the last entry. Start an independent group.
                int index = groups.arraySize;
                groups.arraySize = index + 1;
                var group = groups.GetArrayElementAtIndex(index);
                group.FindPropertyRelative("label").stringValue = string.Empty;
                group.FindPropertyRelative("node").objectReferenceValue = null;
                group.FindPropertyRelative("layerId").stringValue = string.Empty;
                group.FindPropertyRelative("orderOffset").intValue = 0;
            }
            serializedObject.ApplyModifiedProperties();
            if (!drawing.TryValidate(out var issue))
                EditorGUILayout.HelpBox(issue, MessageType.Warning);
        }

        private static void DrawLayer(SerializedProperty field, TerrainLayer[] layers)
        {
            var ids = new List<string> { string.Empty };
            var labels = new List<string> { "跟随图件所属层" };
            foreach (var layer in layers.Where(layer => layer != null).OrderBy(layer => layer.order))
            {
                if (ids.Contains(layer.Id)) continue;
                ids.Add(layer.Id);
                labels.Add($"{layer.label}（{layer.order}）");
            }
            string current = field.stringValue ?? string.Empty;
            int index = ids.IndexOf(current);
            if (index < 0)
            {
                index = ids.Count;
                ids.Add(current);
                labels.Add("参考地图中缺少此层 · " + current);
            }
            var rect = EditorGUILayout.GetControlRect();
            using (new EditorGUI.PropertyScope(rect, new GUIContent("绘制层"), field))
            {
                int next = EditorGUI.Popup(rect, "绘制层", index, labels.ToArray());
                if (next != index) field.stringValue = ids[next];
            }
        }
    }
}
