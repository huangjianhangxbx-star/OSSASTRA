/*
 * 脚本：GameAudioMixService
 * 功能：统一写入用户增益及听觉隔离的各组衰减、低通。
 * 边界：不选曲、不播放声音、不创建快照；旧BgmMixController仍唯一持有Master/BGM/mute设置。
 * 协作：GameAudioRoot在显式Tick应用参数，监控只改用户设置；对话duck始终留在BGM局部增益。
 * 关键约束：每个用户因子只出现于一个Mixer组；0映射-80dB的Mixer静音下限，绝不Log10(0)。
 */
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

namespace Ossastra.Audio
{
    public sealed class GameAudioMixService
    {
        private static readonly string[] busParameters =
            { "PlayerGain", "CompanionGain", "EnemyGain", "UIGain", "InteractionGain", "VoiceGain", "AmbienceGain" };
        // 保留既有 SfxBus 和路由数组索引，音乐只通过单独入口处理。
        private static readonly AudioFocusGroup[] busFocusGroups =
        {
            AudioFocusGroup.Player, AudioFocusGroup.Companion, AudioFocusGroup.Enemy, AudioFocusGroup.UI,
            AudioFocusGroup.Interaction, AudioFocusGroup.Voice, AudioFocusGroup.Ambience
        };
        private static readonly string[] focusCutoffParameters =
        {
            "AudioFocusBgmCutoffHz", "AudioFocusPlayerCutoffHz", "AudioFocusCompanionCutoffHz",
            "AudioFocusEnemyCutoffHz", "AudioFocusUICutoffHz", "AudioFocusInteractionCutoffHz",
            "AudioFocusVoiceCutoffHz", "AudioFocusAmbienceCutoffHz"
        };
        private readonly BgmMixController bgm;
        private readonly float[] busVolumes = { 1, 1, 1, 1, 1, 1, 0 };
        private readonly Dictionary<string, float> applied = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly bool[] focusCutoffAvailable = new bool[focusCutoffParameters.Length];
        private readonly List<string> failedGains = new List<string>();
        private readonly List<string> focusIssues = new List<string>();
        private bool focusParametersWritten;
        private float sfxVolume = 1;

        public AudioMixer Mixer { get; }
        public bool IsConfigured { get; private set; }
        public bool RoutingReady => IsConfigured;
        public bool AudioFocusReady => IsConfigured && Mixer != null;
        public string LastError { get; private set; } = string.Empty;
        public string AudioFocusIssue { get; private set; } = string.Empty;
        public float SfxVolume { get => sfxVolume; set => sfxVolume = Clamp(value); }
        public float MasterVolume { get => bgm.MasterVolume; set => bgm.MasterVolume = value; }
        public float BgmVolume { get => bgm.UserBgmVolume; set => bgm.UserBgmVolume = value; }
        public bool Muted { get => bgm.Muted; set => bgm.Muted = value; }

        public GameAudioMixService(BgmMixController bgm, AudioMixer mixer)
        {
            this.bgm = bgm ?? throw new ArgumentNullException(nameof(bgm));
            Mixer = mixer;
            if (Mixer == null) { LastError = "MIXER_MISSING"; return; }
            var missing = new List<string>();
            Check("MasterGain", missing);
            Check("BgmGain", missing);
            Check("SfxGain", missing);
            foreach (string parameter in busParameters) Check(parameter, missing);
            IsConfigured = missing.Count == 0;
            if (!IsConfigured) LastError = "MIXER_PARAMETER_MISSING: " + string.Join(", ", missing);
            for (int index = 0; index < focusCutoffAvailable.Length; index++)
                focusCutoffAvailable[index] = Mixer.GetFloat(focusCutoffParameters[index], out _);
        }

        public float GetBusVolume(SfxBus bus) => busVolumes[BusIndex(bus)];
        public void SetBusVolume(SfxBus bus, float value) => busVolumes[BusIndex(bus)] = Clamp(value);

        /// <summary>目标线性增益用于诊断；Mixer的-80dB静音下限可能仍留下极小物理残余。</summary>
        public float EffectiveSfxGain(SfxBus bus) => bgm.Muted ? 0 : bgm.MasterVolume * sfxVolume * GetBusVolume(bus);

        public static string FocusCutoffParameter(AudioFocusGroup group) => focusCutoffParameters[FocusIndex(group)];
        public bool SupportsFocusCutoff(AudioFocusGroup group) => focusCutoffAvailable[FocusIndex(group)];

        /// <summary>最近成功写入的分组线性增益。主音量与短音总线增益单独生效。</summary>
        public float FocusOutputGain(AudioFocusGroup group)
        {
            if (!AudioFocusReady) return 1f;
            int busIndex = Array.IndexOf(busFocusGroups, group);
            string parameter = group == AudioFocusGroup.Music ? "BgmGain" : busParameters[busIndex];
            if (applied.TryGetValue(parameter, out float db))
                return db <= -80f ? 0f : Mathf.Pow(10f, db / 20f);
            return group == AudioFocusGroup.Music ? bgm.UserBgmVolume : busVolumes[busIndex];
        }

        public float FocusOutputCutoff(AudioFocusGroup group) =>
            applied.TryGetValue(FocusCutoffParameter(group), out float hz) ? hz : AudioFocusProfileSO.NeutralCutoffHz;

        /// <summary>仅在Root初始化时显式读新增键；不覆盖既有Master/BGM/muted键。</summary>
        public void LoadUserSettings()
        {
            SfxVolume = PlayerPrefs.GetFloat("ossastra.audio.sfx", 1);
            for (int index = 0; index < busVolumes.Length; index++)
                // 测试场未布置实际环境发声物；持续环境层默认关闭，明确开启后的选择继续持久化。
                busVolumes[index] = Clamp(PlayerPrefs.GetFloat(BusPreference(index), index == (int)SfxBus.Ambience ? 0 : 1));
        }

        public void SaveUserSettings()
        {
            PlayerPrefs.SetFloat("ossastra.audio.sfx", sfxVolume);
            for (int index = 0; index < busVolumes.Length; index++)
                PlayerPrefs.SetFloat(BusPreference(index), busVolumes[index]);
        }

        public bool Tick() => Tick(null);

        /// <summary>写入当前用户增益与作用域处理。低通缺失时仍保留分组衰减。</summary>
        public bool Tick(AudioFocusController focus)
        {
            if (!AudioFocusReady) return false;
            failedGains.Clear();
            focusIssues.Clear();
            Apply("MasterGain", LinearToDecibels(bgm.Muted ? 0 : bgm.MasterVolume), failedGains);
            Apply("SfxGain", LinearToDecibels(sfxVolume), failedGains);
            ApplyFocusGroups(focus);
            UpdateIssues();
            return failedGains.Count == 0;
        }

        /// <summary>关闭音频根时撤回本功能已写入的值，保留当前用户设置。</summary>
        public void ResetAudioFocus()
        {
            if (!focusParametersWritten || Mixer == null) return;
            failedGains.Clear();
            focusIssues.Clear();
            applied.Clear();
            ApplyFocusGroups(null);
            UpdateIssues();
            focusParametersWritten = failedGains.Count > 0 || focusIssues.Count > 0;
            applied.Clear();
        }

        private void ApplyFocusGroups(AudioFocusController focus)
        {
            ApplyFocus(AudioFocusGroup.Music, "BgmGain", bgm.UserBgmVolume, focus);
            for (int index = 0; index < busParameters.Length; index++)
                ApplyFocus(busFocusGroups[index], busParameters[index], busVolumes[index], focus);
        }

        private void ApplyFocus(AudioFocusGroup group, string gainParameter, float userGain, AudioFocusController focus)
        {
            var mix = focus?.Get(group);
            focusParametersWritten |= Apply(gainParameter, LinearToDecibels(userGain * (mix?.Gain ?? 1f)), failedGains);
            string cutoffParameter = FocusCutoffParameter(group);
            if (SupportsFocusCutoff(group))
                focusParametersWritten |= Apply(cutoffParameter, mix?.CutoffHz ?? AudioFocusProfileSO.NeutralCutoffHz, focusIssues);
            else if (mix?.CutoffRequested == true)
                focusIssues.Add("缺少 " + cutoffParameter);
        }

        private void UpdateIssues()
        {
            LastError = failedGains.Count == 0 ? string.Empty : "MIXER_WRITE_FAILED: " + string.Join(", ", failedGains);
            AudioFocusIssue = focusIssues.Count == 0 ? string.Empty : string.Join("；", focusIssues);
        }

        public static float LinearToDecibels(float linear)
        {
            float safe = Clamp(linear);
            return safe <= .0001f ? -80 : Mathf.Clamp(20 * Mathf.Log10(safe), -80, 0);
        }

        private void Check(string parameter, List<string> missing)
        {
            if (!Mixer.GetFloat(parameter, out _)) missing.Add(parameter);
        }

        private bool Apply(string parameter, float value, List<string> failed)
        {
            if (applied.TryGetValue(parameter, out float previous) && Mathf.Abs(previous - value) < .00001f) return true;
            if (Mixer.SetFloat(parameter, value))
            {
                applied[parameter] = value;
                return true;
            }
            applied.Remove(parameter);
            failed.Add(parameter);
            return false;
        }

        private static int FocusIndex(AudioFocusGroup group)
        {
            int index = (int)group;
            if (index < 0 || index >= focusCutoffParameters.Length) throw new ArgumentOutOfRangeException(nameof(group));
            return index;
        }

        private static int BusIndex(SfxBus bus)
        {
            int index = (int)bus;
            if (index < 0 || index >= busParameters.Length) throw new ArgumentOutOfRangeException(nameof(bus));
            return index;
        }

        private static string BusPreference(int index) => "ossastra.audio.sfx." + ((SfxBus)index).ToString().ToLowerInvariant();
        private static float Clamp(float value) => float.IsNaN(value) || float.IsInfinity(value) ? 0 : Mathf.Clamp01(value);
    }
}
