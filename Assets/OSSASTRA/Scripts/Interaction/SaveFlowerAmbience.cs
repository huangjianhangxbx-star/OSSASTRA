/*
 * 蓝花附近的双轨提示。由实控角色的横版距离驱动，在同一个 DSP 时刻起播。
 * 声部、音量设置与世界释放归 GameAudioRoot。花心闪光只读播放进度，不影响存档。
 */
using Ossastra.Audio;
using AudioOwner = Ossastra.Audio.GameAudioRoot;
using Ossastra.Characters;
using Ossastra.SideView.Slice;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ossastra.Interaction
{
    [DisallowMultipleComponent, RequireComponent(typeof(SaveFlowerView))]
    [AddComponentMenu("OSSASTRA/场景交互/蓝花花音")]
    public sealed class SaveFlowerAmbience : MonoBehaviour
    {
        private enum Voice
        {
            [InspectorName("A · 空灵回响")] Echo,
            [InspectorName("B · 碎光")] Shimmer
        }

        [SerializeField, InspectorName("花音方案")] private Voice preset = Voice.Shimmer;
        [SerializeField, Range(0, 1), InspectorName("花音总音量")] private float volume = .78f;
        [SerializeField, Range(0, 1), InspectorName("底音音量"), Tooltip("持续的和声与微风。设为 0 时只保留闪音。")] private float airGain = .1f;
        [SerializeField, Range(0, 1), InspectorName("闪音音量")] private float glintGain = .3f;
        [SerializeField, Min(0), InspectorName("近处满音量（米）")] private float near = 1.45f;
        [SerializeField, Min(.1f), InspectorName("最远听见（米）")] private float far = 6.5f;
        [SerializeField, Min(.05f), InspectorName("渐变时间（秒）")] private float fade = .65f;
        [SerializeField, InspectorName("跟随环境音量"), Tooltip("默认走交互音效。勾选后走环境声，游戏中环境声默认关闭。")]
        private bool useAmbienceBus;

        [Header("A · 空灵回响")]
        [SerializeField, InspectorName("A 底音")] private AudioClip echoAir;
        [SerializeField, InspectorName("A 闪音")] private AudioClip echoGlints;
        [Header("B · 碎光")]
        [SerializeField, InspectorName("B 底音")] private AudioClip shimmerAir;
        [SerializeField, InspectorName("B 闪音")] private AudioClip shimmerGlints;
        [SerializeField, InspectorName("花心闪光时刻（秒）"), Tooltip("两套原音共用。按闪音文件的时间标记填写，清空可关闭同步闪光。")]
        private float[] flashes = { 3.48f, 5.92f, 8.55f, 10.42f, 12.70f };

        [Header("首次激活")]
        [SerializeField, InspectorName("激活音效"), Tooltip("首次存档成功时播放一次。原音在 2.82 秒落下星露、3.85 秒绽放，余音自然结束。")]
        private AudioClip activationClip;
        [SerializeField, Range(0, 1), InspectorName("激活音量")] private float activationGain = .65f;

        private SfxSourceHandle activationSource;
        private SfxEventDefinitionSO activation;
        private long activationId;
        private CharacterControlCoordinator coordinator;
        private SaveFlowerView view;
        private SfxSourceHandle source;
        private SfxEventDefinitionSO air, glints;
        private long airId, glintId;
        private float gain, light, nextSearch, nextAttempt;
        private AudioOwner owner;

        private void Awake() => view = GetComponent<SaveFlowerView>();

        private void OnValidate()
        {
            near = Mathf.Max(0, near);
            far = Mathf.Max(near + .1f, far);
        }

        private float Proximity()
        {
            if (coordinator == null || !coordinator.isActiveAndEnabled || coordinator.gameObject.scene != gameObject.scene)
            {
                if (Time.unscaledTime < nextSearch) return 0;
                nextSearch = Time.unscaledTime + .5f;
                coordinator = FormalSideViewScene.FindActive<CharacterControlCoordinator>(gameObject.scene);
            }
            var actor = coordinator == null ? null : coordinator.Current;
            if (actor == null || !actor.isActiveAndEnabled || !actor.IsAlive) return 0;
            float distance = Vector2.Distance(actor.transform.position, transform.position);
            return Mathf.SmoothStep(0, 1, Mathf.InverseLerp(far, near, distance));
        }

        private SfxBus Bus => useAmbienceBus ? SfxBus.Ambience : SfxBus.Interaction;

        private bool CanPlay(AudioOwner root) => root != null && root.SfxAvailable &&
            gameObject.scene == SceneManager.GetActiveScene() && root.UnifiedMix.EffectiveSfxGain(Bus) > 0;

        // 独立于循环双轨，离开听距、切换方案或演出收束均不裁掉尾音。
        internal void PlayActivation(float elapsed)
        {
            var root = AudioOwner.Instance;
            elapsed = Mathf.Max(0, elapsed);
            if (!Application.isPlaying || !isActiveAndEnabled || activationSource != null ||
                activationClip == null || elapsed >= activationClip.length || activationGain <= 0 || volume <= 0 ||
                !CanPlay(root) || !Ready(activationClip))
                return;

            activationSource = root.RegisterSfxSource("save-flower-activation:" + GetInstanceID());
            if (activationSource == null) return;
            activation = CreateTrack(activationClip, Bus, "activation", false);
            activation.volume = volume * activationGain;
            // 等待存档确认期间演出已经推进，按已过秒数跳到音轨对应采样。
            var playback = new SfxPlaybackSettings(activation.volume, 1, 1, elapsed * 1000f);
            var decision = root.SubmitSceneSfx(activationSource, activation, "activation", transform.position, playback: playback);
            activationId = decision.VoiceId;
            if (!decision.Accepted || !root.Sfx.TryGetVoice(activationId, out _)) StopActivation();
        }

        internal void StopActivation()
        {
            activationSource?.Dispose();
            activationSource = null;
            if (activation != null) Destroy(activation);
            activation = null;
            activationId = 0;
        }

        private void LateUpdate()
        {
            var root = AudioOwner.Instance;
            var bus = Bus;
            if (!CanPlay(root))
            {
                StopActivation();
                Release();
                return;
            }

            if (activationSource != null && (activationSource.IsDisposed || activationSource.WorldScopeId != root.WorldScopeId ||
                !root.Sfx.TryGetVoice(activationId, out _)))
                StopActivation();

            AudioClip a = preset == Voice.Echo ? echoAir : shimmerAir;
            AudioClip g = preset == Voice.Echo ? echoGlints : shimmerGlints;
            if (airGain <= 0) a = null;
            if (glintGain <= 0) g = null;
            float target = (a == null && g == null) || volume <= 0 ? 0 : Proximity();
            if (source != null && (owner != root || source.IsDisposed || source.WorldScopeId != root.WorldScopeId))
                Release();

            if (source == null)
            {
                if (target <= 0 || Time.unscaledTime < nextAttempt) return;
                owner = root;
                source = root.RegisterSfxSource("save-flower:" + GetInstanceID());
                double start = AudioSettings.dspTime + .1;
                if (source == null || !StartTrack(a, bus, start, "air", ref air, out airId) ||
                    !StartTrack(g, bus, start, "glints", ref glints, out glintId))
                {
                    RetryLater();
                    return;
                }
            }

            // 热换方案或片段先短淡出。走出范围、被抢占或单轨启动失败都归还整组。
            bool changing = !Matches(air, a, bus) || !Matches(glints, g, bus);
            gain = Mathf.MoveTowards(gain, changing ? 0 : target,
                Time.unscaledDeltaTime / (changing ? .15f : Mathf.Max(.05f, fade)));
            if (gain <= 0 && (target <= 0 || changing)) { Release(); return; }
            var pool = root.SfxPlayer;
            if ((airId != 0 && !pool.SetVoice(airId, transform.position, gain * volume * airGain)) ||
                (glintId != 0 && !pool.SetVoice(glintId, transform.position, gain * volume * glintGain)))
            {
                RetryLater();
                return;
            }
            float intensity = 0;
            if (glintId != 0 && flashes != null)
            {
                float seconds = pool.LoopSeconds(glintId);
                foreach (float beat in flashes)
                {
                    float dt = seconds - beat;
                    if (dt < -.08f || dt > .52f) continue;
                    intensity = Mathf.Max(intensity, Mathf.SmoothStep(1, 0, dt < 0 ? -dt / .08f : dt / .52f));
                }
            }
            SetLight(intensity * gain * glintGain);
        }

        private static bool Matches(SfxEventDefinitionSO track, AudioClip clip, SfxBus bus) =>
            track == null ? clip == null : track.clips[0] == clip && track.bus == bus;

        private static bool Ready(AudioClip clip)
        {
            if (clip.loadState == AudioDataLoadState.Unloaded) clip.LoadAudioData();
            return clip.loadState == AudioDataLoadState.Loaded;
        }

        private static SfxEventDefinitionSO CreateTrack(AudioClip clip, SfxBus bus, string layer, bool loop)
        {
            var track = ScriptableObject.CreateInstance<SfxEventDefinitionSO>();
            track.hideFlags = HideFlags.HideAndDontSave;
            track.eventId = "interaction.save-flower." + layer;
            track.clips = new[] { clip };
            track.bus = bus;
            track.volume = 1;
            track.priority = loop ? 20 : 70;
            track.maxPerSource = loop ? 2 : 1;
            track.loop = loop;
            track.provenance = "蓝花存档点 / " + clip.name;
            return track;
        }

        private bool StartTrack(AudioClip clip, SfxBus bus, double start, string layer,
            ref SfxEventDefinitionSO track, out long id)
        {
            id = 0;
            if (clip == null) return true;
            if (!Ready(clip)) return false;
            track = CreateTrack(clip, bus, layer, true);
            var decision = owner.SubmitSceneLoop(source, track, layer, transform.position, start);
            id = decision.VoiceId;
            return decision.Accepted && owner.SfxPlayer.SetVoice(id, transform.position, 0);
        }

        private void SetLight(float value)
        {
            if (light == value) return;
            light = value;
            if (view != null) view.SetGlint(value);
        }

        private void RetryLater()
        {
            Release();
            nextAttempt = Time.unscaledTime + .65f;
        }

        private void OnDisable()
        {
            StopActivation();
            Release();
        }

        private void Release()
        {
            source?.Dispose();
            source = null;
            owner = null;
            if (air != null) Destroy(air);
            if (glints != null) Destroy(glints);
            air = glints = null;
            airId = glintId = 0;
            gain = 0;
            SetLight(0);
        }
    }
}
