using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ossastra.Characters
{
    public enum SideViewMobilityOption { Grapple, AirJump, Sprint, WallRun, WallSlide, WallJump }
    public enum AirJumpMode { [InspectorName("关闭")] Off, [InspectorName("缓降")] Glide, [InspectorName("二段跳")] DoubleJump }

    // 角色配置提供原始能力；调试菜单只保存本次会话按角色发放的来源。
    public static class SideViewMobilityOptions
    {
        private static readonly Dictionary<(string, SideViewMobilityOption), int> values = new Dictionary<(string, SideViewMobilityOption), int>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession() => values.Clear();

        public static int Read(CharacterRoot actor, SideViewMobilityOption option)
        {
            if (actor == null || string.IsNullOrEmpty(actor.ActorId)) return 0;
            var profile = actor.StateMovement?.JumpProfile;
            if (profile == null) return 0;
            var tuning = profile.mobility;
            int authored = option switch
            {
                SideViewMobilityOption.Grapple => tuning.grapple ? 1 : 0,
                SideViewMobilityOption.AirJump => (int)tuning.airJump,
                SideViewMobilityOption.Sprint => tuning.sprint ? 1 : 0,
                SideViewMobilityOption.WallRun => tuning.wallRun ? 1 : 0,
                SideViewMobilityOption.WallSlide => profile.traversal?.allowWallSlide == true ? 1 : 0,
                SideViewMobilityOption.WallJump => profile.traversal?.allowWallJump == true ? 1 : 0,
                _ => 0
            };
            return values.TryGetValue((actor.ActorId,option), out var value) ? value : authored;
        }

        public static void Set(CharacterRoot actor, SideViewMobilityOption option, int value)
        {
            if (actor == null || string.IsNullOrEmpty(actor.ActorId) || actor.StateMovement?.JumpProfile == null) return;
            var key = (actor.ActorId, option);
            if (option == SideViewMobilityOption.WallSlide || option == SideViewMobilityOption.WallJump || value != 0)
                values[key] = Mathf.Clamp(value, 0, option == SideViewMobilityOption.AirJump ? 2 : 1);
            else values.Remove(key);
            actor.StateArbitrator?.Movement?.OnMobilityOptionChanged(option);
        }
    }

    [Serializable]
    public sealed class SideViewMobilitySettings
    {
        [InspectorName("拥有钩锁")] public bool grapple;
        [InspectorName("空中再按跳跃")] public AirJumpMode airJump;
        [InspectorName("拥有高速跑步")] public bool sprint;
        [InspectorName("拥有跑步上墙")] public bool wallRun;
        [InspectorName("跑步速度倍率"), Min(1f)] public float sprintMultiplier = 1.5f;
        [InspectorName("跑步加速时间（秒）"), Min(.01f)] public float accelerationSeconds = .12f;
        [InspectorName("跑步制动时间（秒）"), Min(.01f)] public float brakingSeconds = .2f;
        [InspectorName("跑跳空中制动时间（秒）"), Min(.01f)] public float airBrakingSeconds = .8f;
        [InspectorName("缓降限速占最大落速比例"), Range(.05f, 1f)] public float glideFallRatio = .4f;
        [InspectorName("沿墙跑速度"), Min(.1f)] public float wallRunSpeed = 6f;
        [InspectorName("钩锁可附着层")] public LayerMask grappleSurfaces = Physics.DefaultRaycastLayers;
        [InspectorName("钩锁射程"), Min(.1f)] public float grappleRange = 12f;
        [InspectorName("钩锁拉近速度"), Min(.1f)] public float grappleSpeed = 11f;
        [InspectorName("钩锁拉近加速度"), Min(.1f)] public float grappleAcceleration = 65f;
        [InspectorName("钩锁额外停止距离"), Min(.01f)] public float grappleClearance = .12f;
        [InspectorName("钩锁退出最大水平速度"), Min(0f)] public float grappleExitSpeed = 2f;
    }
}
