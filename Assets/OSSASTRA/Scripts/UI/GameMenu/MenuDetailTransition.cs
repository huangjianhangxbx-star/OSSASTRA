/*
 * 脚本：MenuDetailTransition
 * 功能：以连续时轴重叠推进聚焦与入雾，并在换图前后分别交付完整遮挡帧。
 * 边界：只计算表现参数；调用方每个渲染帧至多 Tick 一次，负责目标准备、实际换图和输入捕获。
 */
namespace Ossastra.UI.GameMenu
{
    internal sealed class MenuDetailTransition
    {
        private enum Phase { Idle, Ingress, CoveredOrigin, CoveredDestination, Reveal }
        private Phase phase;
        private double phaseElapsed, ingressSeconds, coveredSeconds, revealSeconds, forwardIngressSeconds;
        private float elapsed, ingressStartDensity;
        private bool hasZoom;

        internal bool IsActive => phase != Phase.Idle;
        internal bool Partner { get; private set; }
        internal bool IsReturning { get; private set; }
        internal bool IsRevealing => phase == Phase.Reveal;
        internal bool IsCovered => IsActive && Density == 1f;
        internal bool PresentsDetail => phase switch
        {
            Phase.CoveredDestination or Phase.Reveal => !IsReturning,
            Phase.Ingress or Phase.CoveredOrigin => IsReturning,
            _ => false
        };
        internal float Elapsed => elapsed;
        internal float Zoom => !IsActive || !hasZoom ? 0f :
            phase == Phase.Ingress ? EaseProgress(phaseElapsed, ingressSeconds) : 1f;
        internal float Density => phase switch
        {
            Phase.Ingress => ingressStartDensity + (1f - ingressStartDensity) * EaseProgress(phaseElapsed, ingressSeconds),
            Phase.CoveredOrigin or Phase.CoveredDestination => 1f,
            Phase.Reveal => 1f - EaseProgress(phaseElapsed, revealSeconds),
            _ => 0f
        };

        // 供根菜单迁移到 Density/Elapsed 期间编译；旧名不再代表独立的串行阶段。
        internal float Blackout => Density;
        internal float RevealProgress => IsRevealing ? 1f - Density : 0f;

        internal void Begin(bool partner, bool zoom, float zoomTime, float fogIn, float black, float fogOut)
        {
            Partner = partner;
            IsReturning = false;
            double focus = Duration(zoomTime);
            hasZoom = zoom && focus > 0d;
            // 共用较长的入场窗口，避免推近已经停住、雾却尚未覆盖的清晰夹层。
            forwardIngressSeconds = hasZoom ? System.Math.Max(focus, Duration(fogIn)) : Duration(fogIn);
            ingressSeconds = forwardIngressSeconds;
            coveredSeconds = Duration(black);
            revealSeconds = Duration(fogOut);
            elapsed = 0f;
            ingressStartDensity = 0f;
            phaseElapsed = 0d;
            phase = Phase.Ingress;
        }

        internal void ReturnToSource()
        {
            if (!IsActive || IsReturning || !PresentsDetail) return;
            ingressStartDensity = Density;
            IsReturning = true;
            hasZoom = false;
            // 反向请求从当前雾量继续覆盖，只使用尚未覆盖的比例，不重播总览推近。
            ingressSeconds = forwardIngressSeconds * (1f - ingressStartDensity);
            phaseElapsed = 0d;
            phase = Phase.Ingress;
        }

        internal void Tick(float delta)
        {
            if (!IsActive) return;
            double advance = Duration(delta);
            elapsed = (float)System.Math.Min(float.MaxValue, (double)elapsed + advance);
            phaseElapsed += advance;
            switch (phase)
            {
                case Phase.Ingress:
                    if (phaseElapsed >= ingressSeconds)
                    {
                        phaseElapsed -= ingressSeconds;
                        phase = Phase.CoveredOrigin;
                    }
                    // 本次只交付满盖的当前视图。即使余量很大，也不能在同一 Tick 开始换图。
                    break;
                case Phase.CoveredOrigin:
                    if (phaseElapsed >= coveredSeconds)
                    {
                        phaseElapsed -= coveredSeconds;
                        phase = Phase.CoveredDestination;
                    }
                    // 此时才允许调用方换图，Density 仍严格为 1；下一 Tick 才能出雾。
                    break;
                case Phase.CoveredDestination:
                    phase = Phase.Reveal;
                    goto case Phase.Reveal;
                case Phase.Reveal:
                    if (phaseElapsed >= revealSeconds)
                    {
                        phase = Phase.Idle;
                        phaseElapsed = 0d;
                    }
                    break;
            }
        }

        internal void Cancel()
        {
            phase = Phase.Idle;
            phaseElapsed = 0d;
            elapsed = 0f;
            hasZoom = false;
            IsReturning = false;
        }

        private static double Duration(float value)
            => value > 0f && !float.IsInfinity(value) ? value : 0d;

        private static float EaseProgress(double time, double duration)
        {
            if (time <= 0d || duration <= 0d) return 0f;
            if (time >= duration) return 1f;
            float progress = (float)(time / duration);
            return progress * progress * (3f - 2f * progress);
        }
    }
}

