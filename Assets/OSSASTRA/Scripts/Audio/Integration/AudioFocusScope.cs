/*
 * 脚本：AudioFocusScope
 * 功能：根据功能 owner 的真实状态，申请并撤回自己的听觉隔离。
 * 边界：只管理申请，不写 Mixer，不播放声音，不根据对象显隐猜测作用范围。
 */
using UnityEngine;

namespace Ossastra.Audio
{
    public enum AudioFocusScopeState
    {
        Inactive, MissingProfile, NoEffect, WaitingForService, FadingIn, Active, FadingOut
    }

    [DisallowMultipleComponent, AddComponentMenu("OSSASTRA/音频/听觉隔离作用域")]
    public sealed class AudioFocusScope : MonoBehaviour
    {
        [Header("听觉隔离")]
        [SerializeField, Tooltip("由此预设指定参与分组、音量衰减、低通和进退时间。功能入口调用 SetScopeActive 传入真实开启状态。")]
        private AudioFocusProfileSO profile;

        private GameAudioRoot requestRoot;
        private AudioFocusProfileSO requestProfile;
        private AudioFocusLease request;
        private AudioFocusLease fading;

        public AudioFocusProfileSO Profile
        {
            get => profile;
            set
            {
                if (profile == value) return;
                profile = value;
                RefreshRequest();
            }
        }

        public bool DesiredActive { get; private set; }
        public bool HasValidRequest => request?.IsValid == true;
        public float Weight => HasValidRequest ? request.Weight : fading?.Weight ?? 0f;

        public AudioFocusScopeState State
        {
            get
            {
                if (HasValidRequest)
                    return request.Weight < 1f ? AudioFocusScopeState.FadingIn : AudioFocusScopeState.Active;
                if (isActiveAndEnabled && DesiredActive)
                {
                    if (profile == null) return AudioFocusScopeState.MissingProfile;
                    if (!profile.HasEffects) return AudioFocusScopeState.NoEffect;
                    return AudioFocusScopeState.WaitingForService;
                }
                return fading?.IsFadingOut == true ? AudioFocusScopeState.FadingOut : AudioFocusScopeState.Inactive;
            }
        }

        public void SetScopeActive(bool active)
        {
            if (DesiredActive == active) return;
            DesiredActive = active;
            RefreshRequest();
        }

        private void OnEnable() => RefreshRequest();

        private void Update() => RefreshRequest();

        private void OnDisable() => Release();

        private void RefreshRequest()
        {
            if (fading != null && !fading.IsFadingOut) fading = null;
            if (!isActiveAndEnabled || !DesiredActive || profile == null)
            {
                Release();
                return;
            }

            var root = GameAudioRoot.Instance;
            var controller = root != null && root.AudioFocusReady ? root.Focus : null;
            if (controller != null && root == requestRoot && profile == requestProfile && HasValidRequest) return;
            Release();
            if (controller == null || !profile.HasEffects) return;
            request = controller.Acquire(this, profile);
            if (!HasValidRequest) return;
            requestRoot = root;
            requestProfile = profile;
            fading = null;
        }

        private void Release()
        {
            if (request == null) return;
            request.Dispose();
            if (request.IsFadingOut) fading = request;
            request = null;
            requestRoot = null;
            requestProfile = null;
        }
    }
}
