/*
 * 脚本：AudioFocusScopeEditor
 * 功能：显示选中作用域的意图、申请和统一混音诊断。
 * 边界：只读运行态。预设引用仍由默认 Inspector 编辑。
 */
using System;
using UnityEditor;
using UnityEngine;

namespace Ossastra.Audio.Editor
{
    [CustomEditor(typeof(AudioFocusScope))]
    public sealed class AudioFocusScopeEditor : UnityEditor.Editor
    {
        private static readonly AudioFocusGroup[] Groups =
            (AudioFocusGroup[])Enum.GetValues(typeof(AudioFocusGroup));

        public override bool RequiresConstantRepaint() => Application.isPlaying;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var scope = (AudioFocusScope)target;
            if (scope.Profile == null)
                EditorGUILayout.HelpBox("尚未指定效果预设。", MessageType.Info);
            else if (!string.IsNullOrEmpty(scope.Profile.ConfigurationIssue))
                EditorGUILayout.HelpBox(scope.Profile.ConfigurationIssue, MessageType.Warning);
            else if (!scope.Profile.HasEffects)
                EditorGUILayout.HelpBox("预设没有启用的衰减或低通，输出保持中性。", MessageType.Info);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("运行状态", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("作用对象", scope.gameObject.name);
            EditorGUILayout.LabelField("效果预设", scope.Profile != null ? scope.Profile.name : "未指定");
            EditorGUILayout.LabelField("模块启用", scope.isActiveAndEnabled ? "是" : "否");
            EditorGUILayout.LabelField("希望生效", scope.DesiredActive ? "是" : "否");
            EditorGUILayout.LabelField("有效申请", scope.HasValidRequest ? "有" : "无");
            EditorGUILayout.LabelField("进退状态", StateLabel(scope.State) + "　" + scope.Weight.ToString("P0"));

            var root = GameAudioRoot.Instance;
            var focus = root != null ? root.Focus : null;
            var mix = root != null ? root.UnifiedMix : null;
            if (focus == null || mix == null) return;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("统一音频根", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("有效 / 淡出申请", $"{focus.ActiveCount} / {focus.FadingCount}");
            if (!string.IsNullOrEmpty(mix.AudioFocusIssue))
                EditorGUILayout.HelpBox(mix.AudioFocusIssue, MessageType.Warning);
            foreach (var request in focus.GetRequests())
            {
                var owner = request.Owner as Component;
                string ownerName = owner != null ? owner.gameObject.name : request.Owner.ToString();
                string profileName = request.Profile != null ? request.Profile.name : "预设已移除";
                EditorGUILayout.LabelField(ownerName, $"{profileName}　{(request.IsActive ? "有效" : "淡出")} {request.Weight:P0}");
            }
            EditorGUILayout.Space();
            foreach (var group in Groups)
            {
                var desired = focus.GetTarget(group);
                var sample = focus.Get(group);
                EditorGUILayout.LabelField(GroupLabel(group), EditorStyles.boldLabel);
                EditorGUILayout.LabelField("目标 / 当前", $"{desired.Gain:F3} / {desired.CutoffHz:F0} Hz　→　{sample.Gain:F3} / {sample.CutoffHz:F0} Hz");
                EditorGUILayout.LabelField("分组输出", $"{mix.FocusOutputGain(group):F3} / {mix.FocusOutputCutoff(group):F0} Hz");
            }
        }

        private static string StateLabel(AudioFocusScopeState state) => state switch
        {
            AudioFocusScopeState.MissingProfile => "缺少预设",
            AudioFocusScopeState.NoEffect => "预设无启用效果",
            AudioFocusScopeState.WaitingForService => "音频服务未就绪",
            AudioFocusScopeState.FadingIn => "淡入",
            AudioFocusScopeState.Active => "生效",
            AudioFocusScopeState.FadingOut => "淡出",
            _ => "未激活"
        };

        private static string GroupLabel(AudioFocusGroup group) => group switch
        {
            AudioFocusGroup.Music => "音乐",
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
