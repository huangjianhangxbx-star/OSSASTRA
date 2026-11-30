/*
 * 脚本：AudioFocusMixerAuthoring
 * 功能：通过原生 Mixer 编辑接口增量安装焦点低通并暴露截止频率。
 * 边界：只使用正式 Bootstrap 已指定的 BGM 和音效叶子路由，保留现有混音组、效果与快照。
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;
using Object = UnityEngine.Object;

namespace Ossastra.Audio.Editor
{
    public static class AudioFocusMixerAuthoring
    {
        private const string EffectMarker = "OSSASTRA Audio Focus Lowpass";
        private const BindingFlags Access = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Instance | BindingFlags.Static;
        private const string UndoLabel = "安装听觉隔离低通";

        private static readonly (AudioFocusGroup focus, SfxBus bus)[] SfxRoutes =
        {
            (AudioFocusGroup.Player, SfxBus.Player), (AudioFocusGroup.Companion, SfxBus.Companion),
            (AudioFocusGroup.Enemy, SfxBus.Enemy), (AudioFocusGroup.UI, SfxBus.UI),
            (AudioFocusGroup.Interaction, SfxBus.Interaction), (AudioFocusGroup.Voice, SfxBus.Voice),
            (AudioFocusGroup.Ambience, SfxBus.Ambience)
        };

        public sealed class InstallReport
        {
            public string mixerPath;
            public int addedEffects;
            public int addedParameters;
            public string[] parameters;
        }

        [MenuItem("OSSASTRA/Audio/安装听觉隔离低通")]
        public static void InstallMenu()
        {
            var result = Install(GameAudioBootstrap.LoadConfiguration());
            Debug.Log($"听觉隔离低通已核对。新增效果 {result.addedEffects}，暴露参数 {result.addedParameters}。{result.mixerPath}");
        }

        public static InstallReport Install(GameAudioBootstrapSO bootstrap)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("听觉隔离低通只能在编辑状态安装。");
            if (bootstrap == null || bootstrap.mixer == null)
                throw new InvalidOperationException("缺少统一音频 Bootstrap 或 Mixer。");

            AudioMixer mixer = bootstrap.mixer;
            string path = AssetDatabase.GetAssetPath(mixer);
            if (string.IsNullOrEmpty(path) || AssetDatabase.LoadMainAssetAtPath(path) != mixer)
                throw new InvalidOperationException("统一 Mixer 必须是已保存的主资产。");

            var api = new NativeMixerEditor(mixer);
            var targets = new List<Target>();
            var usedGroups = new HashSet<AudioMixerGroup>();
            targets.Add(InspectTarget(api, bootstrap.bgmOutput, AudioFocusGroup.Music, usedGroups));
            foreach (var (focus, bus) in SfxRoutes)
                targets.Add(InspectTarget(api, bootstrap.Route(bus), focus, usedGroups));

            var report = new InstallReport { mixerPath = path, parameters = targets.Select(value => value.parameter).ToArray() };
            if (targets.All(value => value.exposed)) return report;
            if (EditorUtility.IsDirty(mixer) || api.Snapshots.Cast<Object>().Any(EditorUtility.IsDirty) ||
                targets.Any(value => EditorUtility.IsDirty(value.group)))
                throw new InvalidOperationException("统一 Mixer 存在尚未保存的编辑，请先完成当前修改。");

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(UndoLabel);
            var touched = new List<Object> { mixer };
            touched.AddRange(api.Snapshots.Cast<Object>());
            touched.AddRange(targets.Where(value => value.effect == null).Select(value => value.group));
            Undo.RegisterCompleteObjectUndo(touched.ToArray(), UndoLabel);
            try
            {
                var exposures = api.Exposures.Cast<object>().ToList();
                foreach (Target target in targets)
                {
                    if (target.exposed) continue;
                    if (target.effect == null)
                    {
                        target.effect = api.AddEffect(target.group, target.effectCount);
                        report.addedEffects++;
                    }
                    object guid = api.CutoffGuid(target.effect);
                    if (SameGuid(guid, Activator.CreateInstance(guid.GetType())) ||
                        exposures.Any(entry => SameGuid(guid, api.ExposedGuid.GetValue(entry))))
                        throw new InvalidOperationException("音频焦点截止频率的参数 ID 无效或重叠。" + target.parameter);
                    api.SetNeutral(target.effect);
                    object exposure = Activator.CreateInstance(api.ExposedGuid.DeclaringType);
                    api.ExposedGuid.SetValue(exposure, guid);
                    api.ExposedName.SetValue(exposure, target.parameter);
                    exposures.Add(exposure);
                    report.addedParameters++;
                }
                api.SaveExposures(exposures);
                foreach (Target target in targets)
                    if (!mixer.GetFloat(target.parameter, out _))
                        throw new InvalidOperationException("Mixer 无法读回已暴露的截止频率。" + target.parameter);
                foreach (Object asset in touched) EditorUtility.SetDirty(asset);
                AssetDatabase.SaveAssetIfDirty(mixer);
                Undo.CollapseUndoOperations(undoGroup);
                return report;
            }
            catch
            {
                Undo.RevertAllDownToGroup(undoGroup);
                throw;
            }
        }

        private static Target InspectTarget(NativeMixerEditor api, AudioMixerGroup group, AudioFocusGroup focus,
            HashSet<AudioMixerGroup> usedGroups)
        {
            string parameter = GameAudioMixService.FocusCutoffParameter(focus);
            if (group == null || group.audioMixer != api.Mixer || !usedGroups.Add(group) ||
                !api.IsLeaf(group))
                throw new InvalidOperationException("听觉隔离需要独立、有效的叶子路由。" + focus);

            Array effects = api.Effects(group);
            var owned = effects.Cast<Object>().Where(value => value != null && value.name == EffectMarker).ToArray();
            if (owned.Length > 1 || owned.Length == 1 && api.EffectName(owned[0]) != api.LowpassName)
                throw new InvalidOperationException("听觉隔离低通身份冲突。" + group.name);
            object exposure = api.Exposures.Cast<object>().SingleOrDefault(value =>
                string.Equals((string)api.ExposedName.GetValue(value), parameter, StringComparison.Ordinal));
            Object effect = owned.SingleOrDefault();
            if (exposure != null)
            {
                // 新建和重载的 Mixer 子对象包装可能不同。以本组 Lowpass 的截止频率 ID 为准。
                object cutoffId = api.ExposedGuid.GetValue(exposure);
                var exposedEffect = effects.Cast<Object>().SingleOrDefault(value => value != null &&
                    api.EffectName(value) == api.LowpassName && SameGuid(cutoffId, api.CutoffGuid(value)));
                if (exposedEffect == null || (effect != null && effect != exposedEffect))
                    throw new InvalidOperationException("暴露参数已被其他效果使用。" + parameter);
                if (!api.Mixer.GetFloat(parameter, out _))
                    throw new InvalidOperationException("Mixer 的已暴露低通参数无法读取。" + parameter);
                effect = exposedEffect;
            }
            return new Target { group = group, effect = effect, parameter = parameter,
                exposed = exposure != null, effectCount = effects.Length };
        }

        private static bool SameGuid(object left, object right) => left != null && right != null &&
            string.Equals(left.ToString(), right.ToString(), StringComparison.Ordinal);

        private sealed class Target
        {
            public AudioMixerGroup group;
            public Object effect;
            public string parameter;
            public bool exposed;
            public int effectCount;
        }

        // Tuanjie 的 Mixer 编辑控制器为内部类型。安装前解析版本相关 API 并验证内置参数。
        private sealed class NativeMixerEditor
        {
            private readonly PropertyInfo exposedParameters, groupEffects, groupChildren, effectName;
            private readonly ConstructorInfo newEffect;
            private readonly MethodInfo preallocate, insert, parameterGuid, setParameterValue, changedExposure;
            private readonly string cutoffName, resonanceName;
            public readonly AudioMixer Mixer;
            public readonly FieldInfo ExposedGuid, ExposedName;
            public readonly Array Exposures, Snapshots;
            public readonly string LowpassName;

            public NativeMixerEditor(AudioMixer mixer)
            {
                Mixer = mixer;
                var editor = typeof(EditorApplication).Assembly;
                Type Controller(string name) => editor.GetType("UnityEditor.Audio." + name, throwOnError: true);
                var controller = Controller("AudioMixerController");
                var group = Controller("AudioMixerGroupController");
                var effect = Controller("AudioMixerEffectController");
                var definitions = Controller("MixerEffectDefinitions");
                var exposed = Controller("ExposedAudioParameter");
                exposedParameters = Need(controller.GetProperty("exposedParameters", Access));
                ExposedGuid = Need(exposed.GetField("guid", Access));
                ExposedName = Need(exposed.GetField("name", Access));
                groupEffects = Need(group.GetProperty("effects", Access));
                groupChildren = Need(group.GetProperty("children", Access));
                effectName = Need(effect.GetProperty("effectName", Access));
                newEffect = Need(effect.GetConstructor(Access, null, new[] { typeof(string) }, null));
                preallocate = Need(effect.GetMethod("PreallocateGUIDs", Access));
                insert = Need(group.GetMethod("InsertEffect", Access));
                parameterGuid = Need(effect.GetMethod("GetGUIDForParameter", Access));
                setParameterValue = Need(effect.GetMethod("SetValueForParameter", Access));
                changedExposure = Need(controller.GetMethod("OnChangedExposedParameter", Access));
                Exposures = (Array)exposedParameters.GetValue(mixer);
                Snapshots = (Array)Need(controller.GetProperty("snapshots", Access)).GetValue(mixer);
                if (Snapshots == null || Snapshots.Length == 0)
                    throw new InvalidOperationException("统一 Mixer 缺少有效快照。");

                string[] effectNames = (string[])Need(definitions.GetMethod("GetEffectList", Access)).Invoke(null, null);
                LowpassName = effectNames.FirstOrDefault(name => name.Equals("Lowpass", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Low Pass", StringComparison.OrdinalIgnoreCase));
                if (LowpassName == null) throw new NotSupportedException("当前编辑器没有可用的内置 Lowpass。");
                var parameters = (Array)Need(definitions.GetMethod("GetEffectParameters", Access))
                    .Invoke(null, new object[] { LowpassName });
                cutoffName = ResolveParameter(parameters, AudioFocusProfileSO.NeutralCutoffHz, "Cutoff freq", "Cutoff Frequency");
                resonanceName = ResolveParameter(parameters, 1f, "Resonance");
            }

            public bool IsLeaf(AudioMixerGroup group) => ((Array)groupChildren.GetValue(group)).Length == 0;
            public Array Effects(AudioMixerGroup group) => (Array)groupEffects.GetValue(group);
            public string EffectName(Object effect) => (string)effectName.GetValue(effect);
            public object CutoffGuid(Object effect) => parameterGuid.Invoke(effect, new object[] { cutoffName });

            public Object AddEffect(AudioMixerGroup group, int index)
            {
                var effect = (Object)newEffect.Invoke(new object[] { LowpassName });
                effect.name = EffectMarker;
                AssetDatabase.AddObjectToAsset(effect, Mixer);
                Undo.RegisterCreatedObjectUndo(effect, UndoLabel);
                preallocate.Invoke(effect, null);
                insert.Invoke(group, new object[] { effect, index });
                return effect;
            }

            public void SetNeutral(Object effect)
            {
                foreach (object snapshot in Snapshots)
                {
                    setParameterValue.Invoke(effect, new[] { Mixer, snapshot, cutoffName, AudioFocusProfileSO.NeutralCutoffHz });
                    setParameterValue.Invoke(effect, new[] { Mixer, snapshot, resonanceName, 1f });
                }
            }

            public void SaveExposures(List<object> values)
            {
                var array = Array.CreateInstance(ExposedGuid.DeclaringType, values.Count);
                for (int index = 0; index < values.Count; index++) array.SetValue(values[index], index);
                exposedParameters.SetValue(Mixer, array);
                changedExposure.Invoke(Mixer, null);
            }

            private static string ResolveParameter(Array parameters, float value, params string[] knownNames)
            {
                foreach (object parameter in parameters)
                {
                    Type type = parameter.GetType();
                    string name = (string)Need(type.GetField("name", Access)).GetValue(parameter);
                    if (!knownNames.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                    float min = (float)Need(type.GetField("minRange", Access)).GetValue(parameter);
                    float max = (float)Need(type.GetField("maxRange", Access)).GetValue(parameter);
                    if (value >= min && value <= max) return name;
                }
                throw new NotSupportedException("当前编辑器的低通参数与预期范围不兼容。" + string.Join("/", knownNames));
            }

            private static T Need<T>(T member) where T : MemberInfo => member ??
                throw new NotSupportedException("当前编辑器缺少所需的 Mixer 编辑 API。");
        }
    }
}
