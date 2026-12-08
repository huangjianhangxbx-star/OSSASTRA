using UnityEditor;
using UnityEngine;

namespace Ossastra.WorldRendering.SideView
{
    [CustomEditor(typeof(SideViewAceLighting)), CanEditMultipleObjects]
    internal sealed class SideViewAceLightingEditor : UnityEditor.Editor
    {
        private static readonly GUIContent WorldAmbient = new GUIContent("场景环境底光",
            "地形、石像等受光场景画片的基础光色。局部灯覆盖越强，底光影响越小。");
        private static readonly GUIContent CharacterAmbient = new GUIContent("角色环境底光",
            "角色光图的基础光色。身体材质按光照响应和最低可读度处理；局部灯覆盖越强，底光影响越小。");

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var field = serializedObject.GetIterator();
            for (bool enterChildren = true; field.NextVisible(enterChildren); enterChildren = false)
            {
                var label = field.propertyPath switch
                {
                    "worldAmbient" => WorldAmbient,
                    "characterAmbient" => CharacterAmbient,
                    _ => null
                };
                using (new EditorGUI.DisabledScope(field.propertyPath == "m_Script"))
                    EditorGUILayout.PropertyField(field, label, true);
            }
            serializedObject.ApplyModifiedProperties();
        }
    }
}
