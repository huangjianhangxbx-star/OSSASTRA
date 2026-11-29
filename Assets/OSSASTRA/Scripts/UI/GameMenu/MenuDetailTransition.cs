/*
 * 脚本：MenuDetailTransition
 * 功能：推进装备详情的聚焦、遮黑、换画面与显现。
 * 边界：只保存本次表现请求，页面和角色记忆由菜单提交。
 */
namespace Ossastra.UI.GameMenu
{
    internal sealed class MenuDetailTransition
    {
        private enum Phase { Idle, Zoom, FadeOut, Black, FadeIn }
        private Phase phase;
        private float elapsed, zoomSeconds, fadeOutSeconds, blackSeconds, fadeInSeconds;

        internal bool IsActive => phase != Phase.Idle;
        internal bool Partner { get; private set; }
        internal bool IsRevealing => phase == Phase.FadeIn;
        internal float RevealProgress => IsRevealing ? Ease(elapsed / fadeInSeconds) : 0f;
        internal bool PresentsDetail => phase == Phase.Black || phase == Phase.FadeIn;
        internal float Zoom => phase == Phase.Zoom ? Ease(elapsed / zoomSeconds) : hadZoom && IsActive ? 1f : 0f;
        internal float Blackout => phase switch
        {
            Phase.FadeOut => Ease(elapsed / fadeOutSeconds),
            Phase.Black => 1f,
            Phase.FadeIn => 1f - Ease(elapsed / fadeInSeconds),
            _ => 0f
        };
        private bool hadZoom;

        internal void Begin(bool partner, bool zoom, float zoomTime, float fadeOut, float black, float fadeIn)
        {
            Partner = partner;
            zoomSeconds = System.Math.Max(.001f, zoomTime);
            fadeOutSeconds = System.Math.Max(.001f, fadeOut);
            blackSeconds = System.Math.Max(.001f, black);
            fadeInSeconds = System.Math.Max(.001f, fadeIn);
            hadZoom = zoom && zoomTime > 0f;
            elapsed = 0f;
            phase = hadZoom ? Phase.Zoom : Phase.FadeOut;
        }

        internal void Tick(float delta)
        {
            if (!IsActive) return;
            elapsed += System.Math.Max(0f, delta);
            float duration = phase switch
            {
                Phase.Zoom => zoomSeconds,
                Phase.FadeOut => fadeOutSeconds,
                Phase.Black => blackSeconds,
                _ => fadeInSeconds
            };
            if (elapsed < duration) return;
            // 每帧最多前进一步。低帧率时也会先交付一帧全黑，再开始显现。
            elapsed = 0f;
            phase = phase == Phase.FadeIn ? Phase.Idle : (Phase)((int)phase + 1);
        }

        internal void Cancel()
        {
            phase = Phase.Idle;
            elapsed = 0f;
        }

        private static float Ease(float progress) => progress * progress * (3f - 2f * progress);
    }
}
