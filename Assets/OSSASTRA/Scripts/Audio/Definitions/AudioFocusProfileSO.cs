/*
 * 脚本：AudioFocusProfileSO
 * 功能：保存各听觉分组的衰减、低通和过渡时间。
 * 边界：只描述效果配置，激活状态和用户音量由各自的运行时对象持有。
 */
using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace Ossastra.Audio
{
    public enum AudioFocusGroup { Music, Player, Companion, Enemy, UI, Interaction, Voice, Ambience }

    [Serializable]
    public sealed class AudioFocusEntry
    {
        [Tooltip("音乐对应 BGM。其他项对应各自的音效叶子分组。")]
        public AudioFocusGroup group;
        public bool participates = true;
        [Tooltip("允许独立关闭衰减，保留此分组的低通。")]
        public bool attenuationEnabled = true;
        [Range(-80f, 0f)] public float attenuationDb = -6f;
        [Tooltip("允许独立关闭低通，保留此分组的衰减。")]
        public bool lowPassEnabled = true;
        [Range(AudioFocusProfileSO.MinCutoffHz, AudioFocusProfileSO.NeutralCutoffHz)]
        public float cutoffHz = 1800f;
    }

    [CreateAssetMenu(menuName = "OSSASTRA/Audio/听觉隔离预设", fileName = "AudioFocusProfile")]
    public sealed class AudioFocusProfileSO : ScriptableObject
    {
        public const float NeutralCutoffHz = 22000f;
        public const float MinCutoffHz = 10f;
        private const float MaxTransitionSeconds = 10f;
        internal const int GroupCount = (int)AudioFocusGroup.Ambience + 1;

        [Header("听觉隔离预设")]
        [Tooltip("供作者和运行状态诊断识别。")]
        public string presetName;
        [Tooltip("淡入秒数。0 表示立即生效。")]
        [Range(0f, MaxTransitionSeconds)] public float enterSeconds = .25f;
        [Tooltip("淡出秒数。0 表示立即恢复。")]
        [Range(0f, MaxTransitionSeconds)] public float exitSeconds = .4f;
        [Tooltip("独立选择要处理的分组。空列表为中性。")]
        public AudioFocusEntry[] groups = Array.Empty<AudioFocusEntry>();

        private int settingsRevision;

        public bool HasEffects => ReadTargets(null);

        /// <summary>代码直接修改预设后通知现有作用域在下一帧更新。</summary>
        public void NotifySettingsChanged() => Interlocked.Increment(ref settingsRevision);

        private void OnValidate() => NotifySettingsChanged();

        public string ConfigurationIssue
        {
            get
            {
                var issues = new List<string>();
                if (!InRange(enterSeconds, 0f, MaxTransitionSeconds)) issues.Add("进入时间无效");
                if (!InRange(exitSeconds, 0f, MaxTransitionSeconds)) issues.Add("退出时间无效");
                var usedGroups = new HashSet<AudioFocusGroup>();
                if (groups != null)
                {
                    foreach (AudioFocusEntry entry in groups)
                    {
                        if (entry == null || !GroupValid(entry.group))
                        {
                            issues.Add("分组条目无效");
                            continue;
                        }
                        if (!entry.participates) continue;
                        if (!usedGroups.Add(entry.group)) issues.Add(entry.group + " 分组重复");
                        if (entry.attenuationEnabled && !InRange(entry.attenuationDb, -80f, 0f))
                            issues.Add(entry.group + " 衰减无效");
                        if (entry.lowPassEnabled && !InRange(entry.cutoffHz, MinCutoffHz, NeutralCutoffHz))
                            issues.Add(entry.group + " 低通截止频率无效");
                    }
                }
                return string.Join("；", issues);
            }
        }

        internal float EnterSeconds => SafeDuration(enterSeconds);
        internal float ExitSeconds => SafeDuration(exitSeconds);
        internal int SettingsRevision => Volatile.Read(ref settingsRevision);
        internal static bool GroupValid(AudioFocusGroup group) => (uint)group < GroupCount;
        internal static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        internal bool ReadTargets(AudioFocusTarget[] result)
        {
            if (result != null) Array.Clear(result, 0, result.Length);
            if (groups == null) return false;
            bool nonNeutral = false;
            foreach (AudioFocusEntry entry in groups)
            {
                if (entry == null || !entry.participates || !GroupValid(entry.group)) continue;
                float db = entry.attenuationEnabled && InRange(entry.attenuationDb, -80f, 0f) ? entry.attenuationDb : 0f;
                float cutoff = entry.lowPassEnabled && InRange(entry.cutoffHz, MinCutoffHz, NeutralCutoffHz)
                    ? entry.cutoffHz : NeutralCutoffHz;
                if (db >= 0f && cutoff >= NeutralCutoffHz) continue;
                if (result == null) return true;
                nonNeutral = true;
                result[(int)entry.group].Include(db, cutoff);
            }
            return nonNeutral;
        }

        private static bool InRange(float value, float min, float max) => value >= min && value <= max;

        private static float SafeDuration(float value)
            => Finite(value) ? Math.Min(Math.Max(0f, value), MaxTransitionSeconds) : 0f;
    }

    internal struct AudioFocusTarget
    {
        private float db;
        private float cutoffHz;

        internal float Decibels => db;
        internal float CutoffHz => HasCutoff ? cutoffHz : AudioFocusProfileSO.NeutralCutoffHz;
        internal bool HasCutoff => cutoffHz > 0f && cutoffHz < AudioFocusProfileSO.NeutralCutoffHz;

        internal void Include(float attenuationDb, float cutoff)
        {
            db = Math.Min(db, attenuationDb);
            cutoffHz = Math.Min(CutoffHz, cutoff);
        }
    }
}
