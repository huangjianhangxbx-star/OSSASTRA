/*
 * 脚本：AudioFocusController
 * 功能：按各分组管理可独立撤回的听觉请求和非缩放淡入淡出。
 * 边界：只计算临时效果，混音服务写参数，音频根负责推进与生命周期。
 */
using System;
using System.Collections.Generic;

namespace Ossastra.Audio
{
    public readonly struct AudioFocusMix
    {
        public float Gain { get; }
        public float CutoffHz { get; }
        public bool CutoffRequested { get; }

        internal AudioFocusMix(float gain, float cutoffHz, bool cutoffRequested)
        {
            Gain = gain;
            CutoffHz = cutoffHz;
            CutoffRequested = cutoffRequested;
        }
    }

    public readonly struct AudioFocusRequestInfo
    {
        public object Owner { get; }
        public AudioFocusProfileSO Profile { get; }
        public bool IsActive { get; }
        public float Weight { get; }

        internal AudioFocusRequestInfo(AudioFocusController.Request request)
        {
            Owner = request.Owner;
            Profile = request.Profile;
            IsActive = request.Active;
            Weight = request.Weight;
        }
    }

    public sealed class AudioFocusLease : IDisposable
    {
        private AudioFocusController controller;
        private AudioFocusController.Request request;

        internal AudioFocusLease(AudioFocusController controller, AudioFocusController.Request request)
        {
            this.controller = controller;
            this.request = request;
        }

        public bool IsValid => request?.Active == true;
        public bool IsFadingOut => request != null && !request.Active;
        public float Weight => request?.Weight ?? 0f;

        public void Dispose() => controller?.Release(request, this);

        internal void Detach()
        {
            controller = null;
            request = null;
        }
    }

    public sealed class AudioFocusController
    {
        internal sealed class Request
        {
            internal readonly object Owner;
            internal readonly AudioFocusProfileSO Profile;
            internal readonly AudioFocusTarget[] Targets;
            internal float EnterSeconds, ExitSeconds;
            internal bool Active;
            internal double Progress;
            internal AudioFocusLease Lease;
            internal float Weight => (float)Progress;
            private int settingsRevision;

            internal Request(object owner, AudioFocusProfileSO profile, AudioFocusTarget[] targets, int revision)
            {
                Owner = owner;
                Profile = profile;
                Targets = targets;
                settingsRevision = revision;
                EnterSeconds = profile.EnterSeconds;
                ExitSeconds = profile.ExitSeconds;
            }

            internal bool RefreshSettings()
            {
                if (Profile == null) return false;
                int revision = Profile.SettingsRevision;
                if (revision == settingsRevision) return false;
                Profile.ReadTargets(Targets);
                EnterSeconds = Profile.EnterSeconds;
                ExitSeconds = Profile.ExitSeconds;
                settingsRevision = revision;
                return true;
            }
        }

        private const float NeutralHz = AudioFocusProfileSO.NeutralCutoffHz;
        private static readonly AudioFocusMix Neutral = new AudioFocusMix(1f, NeutralHz, false);
        private readonly List<Request> requests = new List<Request>();
        private readonly AudioFocusMix[] applied = new AudioFocusMix[AudioFocusProfileSO.GroupCount];

        public AudioFocusController() => Clear();

        public int ActiveCount { get; private set; }
        public int FadingCount => requests.Count - ActiveCount;

        public AudioFocusLease Acquire(object owner, AudioFocusProfileSO profile)
        {
            if (owner == null || profile == null) return null;
            Request request = null;
            foreach (Request candidate in requests)
            {
                if (!ReferenceEquals(candidate.Owner, owner)) continue;
                if (candidate.Active) return candidate.Lease;
                if (ReferenceEquals(candidate.Profile, profile)) request = candidate;
            }

            if (request == null)
            {
                var targets = new AudioFocusTarget[AudioFocusProfileSO.GroupCount];
                int revision = profile.SettingsRevision;
                if (!profile.ReadTargets(targets)) return null;
                request = new Request(owner, profile, targets, revision);
                requests.Add(request);
            }
            else request.RefreshSettings();
            // 同一作用域快速重开时沿用当前响度与截止频率，旧句柄在给出新句柄前失效。
            request.Lease?.Detach();
            request.Lease = new AudioFocusLease(this, request);
            request.Active = true;
            if (request.EnterSeconds == 0f) request.Progress = 1d;
            ActiveCount++;
            Rebuild();
            return request.Lease;
        }

        public AudioFocusMix Get(AudioFocusGroup group)
            => AudioFocusProfileSO.GroupValid(group) ? applied[(int)group] : Neutral;

        public AudioFocusMix GetTarget(AudioFocusGroup group)
            => AudioFocusProfileSO.GroupValid(group) ? Compose((int)group, target: true) : Neutral;

        public AudioFocusRequestInfo[] GetRequests()
        {
            var result = new AudioFocusRequestInfo[requests.Count];
            for (int index = 0; index < result.Length; index++)
                result[index] = new AudioFocusRequestInfo(requests[index]);
            return result;
        }

        public void Tick(float unscaledSeconds)
        {
            if (requests.Count == 0 || !AudioFocusProfileSO.Finite(unscaledSeconds) || unscaledSeconds <= 0f) return;
            bool changed = false;
            for (int index = requests.Count - 1; index >= 0; index--)
            {
                Request request = requests[index];
                double previous = request.Progress;
                if (request.Active)
                {
                    changed |= request.RefreshSettings();
                    if (previous < 1d)
                        request.Progress = request.EnterSeconds == 0f ? 1d :
                            Math.Min(1d, previous + (double)unscaledSeconds / request.EnterSeconds);
                }
                else
                {
                    request.Progress = Math.Max(0d, previous - (double)unscaledSeconds / request.ExitSeconds);
                    if (request.Progress == 0d) RemoveAt(index);
                }
                changed |= previous != request.Progress;
            }
            if (changed) Rebuild();
        }

        public void Clear()
        {
            foreach (Request request in requests) request.Lease.Detach();
            requests.Clear();
            ActiveCount = 0;
            for (int index = 0; index < applied.Length; index++) applied[index] = Neutral;
        }

        internal void Release(Request request, AudioFocusLease lease)
        {
            if (!ReferenceEquals(request.Lease, lease) || !request.Active) return;
            // 淡出从本次已生效的混音开始，离开后继续编辑预设不会改变这段尾音。
            if (request.Profile != null) request.ExitSeconds = request.Profile.ExitSeconds;
            request.Active = false;
            ActiveCount--;
            if (request.ExitSeconds == 0f || request.Progress == 0d) RemoveAt(requests.IndexOf(request));
            Rebuild();
        }

        private void RemoveAt(int index)
        {
            requests[index].Lease.Detach();
            requests.RemoveAt(index);
        }

        private void Rebuild()
        {
            for (int index = 0; index < applied.Length; index++)
                applied[index] = Compose(index, target: false);
        }

        private AudioFocusMix Compose(int index, bool target)
        {
            float attenuationDb = 0f;
            double cutoff = NeutralHz;
            bool cutoffRequested = false;
            foreach (Request request in requests)
            {
                if (target && !request.Active) continue;
                double weight = target ? 1d : request.Progress;
                AudioFocusTarget parameters = request.Targets[index];
                attenuationDb = Math.Min(attenuationDb, (float)(parameters.Decibels * weight));
                if (!parameters.HasCutoff) continue;
                cutoffRequested = true;
                double frequency = weight >= 1d ? parameters.CutoffHz :
                    NeutralHz * Math.Pow(parameters.CutoffHz / (double)NeutralHz, weight);
                cutoff = Math.Min(cutoff, frequency);
            }
            float gain = (float)Math.Pow(10d, attenuationDb / 20d);
            return new AudioFocusMix(gain, (float)cutoff, cutoffRequested);
        }
    }
}
