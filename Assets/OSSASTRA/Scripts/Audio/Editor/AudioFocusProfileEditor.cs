/*
 * 脚本：AudioFocusProfileEditor
 * 功能：在预设 Inspector 直接显示配置问题或中性状态。
 * 边界：检查预设数据，不申请焦点，也不写入 Mixer。
 */
using UnityEditor;

namespace Ossastra.Audio
{
    [CustomEditor(typeof(AudioFocusProfileSO))]
    public sealed class AudioFocusProfileEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            if (target is not AudioFocusProfileSO profile) return;

            string issue = profile.ConfigurationIssue;
            if (!string.IsNullOrEmpty(issue))
                EditorGUILayout.HelpBox(issue, MessageType.Warning);
            else if (!profile.HasEffects)
                EditorGUILayout.HelpBox("预设当前没有启用衰减或低通。", MessageType.Info);
        }
    }
}
