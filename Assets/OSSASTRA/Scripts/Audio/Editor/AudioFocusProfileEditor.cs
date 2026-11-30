/*
 * 脚本：AudioFocusProfileEditor
 * 功能：直接编辑背景音乐的听觉隔离和过渡时间，并查看统一混音输出。
 * 边界：通过序列化属性编辑预设，运行状态和 Mixer 参数只读。
 */
using UnityEditor;
using UnityEngine;

namespace Ossastra.Audio
{
    [CustomEditor(typeof(AudioFocusProfileSO))]
    public sealed class AudioFocusProfileEditor : UnityEditor.Editor
    {
        private bool showOtherGroups;

        public override bool RequiresConstantRepaint() => Application.isPlaying;

        public override void OnInspectorGUI()
        {
            if (target is not AudioFocusProfileSO profile) return;
            serializedObject.Update();
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(AudioFocusProfileSO.presetName)), new GUIContent("预设名称"));

            var groups = serializedObject.FindProperty(nameof(AudioFocusProfileSO.groups));
            DrawMusic(groups);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("过渡时间", EditorStyles.boldLabel);
            DrawNumber(serializedObject.FindProperty(nameof(AudioFocusProfileSO.enterSeconds)), "淡入时长（秒）",
                "打开界面后，达到目标音量和低通截止频率所需的时间。", 0f, 10f);
            DrawNumber(serializedObject.FindProperty(nameof(AudioFocusProfileSO.exitSeconds)), "恢复时长（秒）",
                "关闭界面后，恢复原声所需的时间。", 0f, 10f);

            EditorGUILayout.Space();
            int musicIndex = FindGroup(groups, AudioFocusGroup.Music);
            DrawOtherGroups(groups, musicIndex);
            serializedObject.ApplyModifiedProperties();

            string issue = profile.ConfigurationIssue;
            if (!string.IsNullOrEmpty(issue))
                EditorGUILayout.HelpBox(issue, MessageType.Warning);
            else if (!profile.HasEffects)
                EditorGUILayout.HelpBox("预设当前没有启用衰减或低通。", MessageType.Info);

            if (Application.isPlaying) DrawLiveMusic(profile);
        }

        private static void DrawMusic(SerializedProperty groups)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("背景音乐听觉隔离", EditorStyles.boldLabel);
            int index = FindGroup(groups, AudioFocusGroup.Music);
            if (index < 0)
            {
                if (GUILayout.Button("添加背景音乐组")) AddGroup(groups, AudioFocusGroup.Music);
                return;
            }

            var entry = groups.GetArrayElementAtIndex(index);
            var participates = entry.FindPropertyRelative(nameof(AudioFocusEntry.participates));
            var attenuation = entry.FindPropertyRelative(nameof(AudioFocusEntry.attenuationEnabled));
            var lowPass = entry.FindPropertyRelative(nameof(AudioFocusEntry.lowPassEnabled));
            EditorGUILayout.PropertyField(participates, new GUIContent("处理背景音乐"));
            using (new EditorGUI.DisabledScope(!participates.boolValue))
            {
                EditorGUILayout.PropertyField(lowPass, new GUIContent("启用低通"));
                using (new EditorGUI.DisabledScope(!lowPass.boolValue))
                    DrawNumber(entry.FindPropertyRelative(nameof(AudioFocusEntry.cutoffHz)), "低通截止（Hz）",
                        "频率越低，滤掉的高频越多，音乐越闷。", AudioFocusProfileSO.MinCutoffHz, AudioFocusProfileSO.NeutralCutoffHz);
                EditorGUILayout.PropertyField(attenuation, new GUIContent("启用衰减"));
                using (new EditorGUI.DisabledScope(!attenuation.boolValue))
                    DrawNumber(entry.FindPropertyRelative(nameof(AudioFocusEntry.attenuationDb)), "额外衰减（dB）",
                        "数值越负，菜单中的音乐越轻。", -80f, 0f);
            }
        }

        private void DrawOtherGroups(SerializedProperty groups, int musicIndex)
        {
            showOtherGroups = EditorGUILayout.Foldout(showOtherGroups, "其他分组与分组管理", true);
            if (!showOtherGroups) return;
            using (new EditorGUI.IndentLevelScope())
            {
                for (int index = 0; index < groups.arraySize; index++)
                {
                    if (index == musicIndex) continue;
                    var entry = groups.GetArrayElementAtIndex(index);
                    var group = (AudioFocusGroup)entry.FindPropertyRelative(nameof(AudioFocusEntry.group)).intValue;
                    EditorGUILayout.PropertyField(entry, new GUIContent(GroupLabel(group)), true);
                    if (entry.isExpanded && GUILayout.Button("移除此分组", EditorStyles.miniButton))
                    {
                        groups.DeleteArrayElementAtIndex(index);
                        break;
                    }
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("添加其他分组", EditorStyles.miniButton)) AddGroup(groups, AudioFocusGroup.Player);
                    if (musicIndex >= 0 && GUILayout.Button("移除背景音乐组", EditorStyles.miniButton))
                        groups.DeleteArrayElementAtIndex(musicIndex);
                }
            }
        }

        private static int FindGroup(SerializedProperty groups, AudioFocusGroup group)
        {
            for (int index = 0; index < groups.arraySize; index++)
                if (groups.GetArrayElementAtIndex(index).FindPropertyRelative(nameof(AudioFocusEntry.group)).intValue == (int)group)
                    return index;
            return -1;
        }

        private static void AddGroup(SerializedProperty groups, AudioFocusGroup group)
        {
            int index = groups.arraySize;
            groups.InsertArrayElementAtIndex(index);
            var entry = groups.GetArrayElementAtIndex(index);
            var defaults = new AudioFocusEntry();
            entry.FindPropertyRelative(nameof(AudioFocusEntry.group)).intValue = (int)group;
            entry.FindPropertyRelative(nameof(AudioFocusEntry.participates)).boolValue = defaults.participates;
            entry.FindPropertyRelative(nameof(AudioFocusEntry.attenuationEnabled)).boolValue = defaults.attenuationEnabled;
            entry.FindPropertyRelative(nameof(AudioFocusEntry.attenuationDb)).floatValue = defaults.attenuationDb;
            entry.FindPropertyRelative(nameof(AudioFocusEntry.lowPassEnabled)).boolValue = defaults.lowPassEnabled;
            entry.FindPropertyRelative(nameof(AudioFocusEntry.cutoffHz)).floatValue = defaults.cutoffHz;
            entry.isExpanded = true;
        }

        private static void DrawNumber(SerializedProperty property, string name, string tooltip, float min, float max)
        {
            var rect = EditorGUILayout.GetControlRect();
            var label = EditorGUI.BeginProperty(rect, new GUIContent(name, tooltip), property);
            EditorGUI.BeginChangeCheck();
            float value = EditorGUI.FloatField(rect, label, property.floatValue);
            if (EditorGUI.EndChangeCheck() && !float.IsNaN(value) && !float.IsInfinity(value))
                property.floatValue = Mathf.Clamp(value, min, max);
            EditorGUI.EndProperty();
        }

        private static void DrawLiveMusic(AudioFocusProfileSO profile)
        {
            var root = GameAudioRoot.Instance;
            if (root == null || !root.AudioFocusReady) return;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("当前背景音乐混音", EditorStyles.boldLabel);
            bool active = false;
            bool fading = false;
            foreach (var request in root.Focus.GetRequests())
            {
                if (request.Profile != profile) continue;
                if (request.IsActive) active = true;
                else fading = true;
            }
            EditorGUILayout.LabelField("本预设状态", active ? "已申请，可实时试听" : fading ? "正在恢复" : "未激活");
            var goal = root.Focus.GetTarget(AudioFocusGroup.Music);
            float goalDb = GameAudioMixService.LinearToDecibels(goal.Gain);
            EditorGUILayout.LabelField("作用域合成目标", $"{goalDb:0.#} dB / {goal.CutoffHz:F0} Hz");

            var mix = root.UnifiedMix;
            if (mix.Mixer.GetFloat("BgmGain", out float actualDb))
                EditorGUILayout.LabelField("Mixer 实际增益（含用户音量）", $"{actualDb:0.#} dB");
            string cutoffParameter = GameAudioMixService.FocusCutoffParameter(AudioFocusGroup.Music);
            EditorGUILayout.LabelField("Mixer 实际截止", mix.Mixer.GetFloat(cutoffParameter, out float actualHz)
                ? $"{actualHz:F0} Hz" : "缺少低通参数");
        }

        private static string GroupLabel(AudioFocusGroup group) => group switch
        {
            AudioFocusGroup.Music => "背景音乐",
            AudioFocusGroup.Player => "主角",
            AudioFocusGroup.Companion => "搭档",
            AudioFocusGroup.Enemy => "敌人",
            AudioFocusGroup.UI => "界面",
            AudioFocusGroup.Interaction => "交互",
            AudioFocusGroup.Voice => "语音",
            AudioFocusGroup.Ambience => "环境",
            _ => group.ToString()
        };
    }
}
