/*
 * 脚本：SideViewCameraFollow
 * 功能：唯一写入横版游戏相机。跟随角色的显示位置，合成交接推近和命中震动。
 * 边界：基础镜头不回读上一帧演出。边界与玩法瞄准采用实际投影，移除平移震动。
 */
using Ossastra.Combat;
using UnityEngine;

namespace Ossastra.Characters
{
    /// <summary>地图保存的正对 XY 游玩面的竖向构图。停用时沿用场景相机。</summary>
    [System.Serializable]
    public sealed class SideViewMapLens
    {
        public const float RecommendedHeight = 16.19681f;
        public const float RecommendedFov = 24f;
        public bool enabled;
        [Min(.1f)] public float visibleHeight = RecommendedHeight;
        [Range(5f, 90f)] public float fieldOfView = RecommendedFov;

        public float VerticalFov => Mathf.Clamp(fieldOfView, 5f, 90f);
        public float PlaneDistance => Mathf.Max(.1f, visibleHeight) /
            (2f * Mathf.Tan(.5f * Mathf.Deg2Rad * VerticalFov));

        public static bool TryMeasure(Camera camera, float planeZ, out float height)
        {
            height = 0f;
            if (camera == null || Vector3.Dot(camera.transform.forward, Vector3.forward) < .9999f) return false;
            var plane = new Plane(Vector3.forward, new Vector3(0f, 0f, planeZ));
            var bottom = camera.ViewportPointToRay(new Vector3(.5f, 0f));
            var top = camera.ViewportPointToRay(new Vector3(.5f, 1f));
            if (!plane.Raycast(bottom, out float a) || !plane.Raycast(top, out float b)) return false;
            height = Vector3.Distance(bottom.GetPoint(a), top.GetPoint(b));
            return height > .1f;
        }
    }

    /// <summary>唯一横版镜头写入者。消费主控的显示锚点和运动事实，投影由实际相机提供。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class SideViewCameraFollow : MonoBehaviour, ICombatImpactShakeSink
    {
        [SerializeField] private CharacterControlCoordinator session;
        [SerializeField] private SideViewCameraProfile profile;
        [SerializeField] private Vector2 minimumCenter = new Vector2(14.5f, 6.3f);
        [SerializeField] private Vector2 maximumCenter = new Vector2(98f, 22f);
        [SerializeField] private float verticalOffset = 5.4f;
        [SerializeField] private float depth = -38.1f;
        [SerializeField, Min(0f)] private float smoothTime = .12f;
        [Header("命中震屏")]
        [SerializeField] private SideViewCameraShakeSettings shake = new SideViewCameraShakeSettings();

        private readonly SideViewCameraShake impactShake = new SideViewCameraShake();
        private Camera view;
        private CharacterRoot followed;
        private CharacterMovement motor;
        private CharacterController followedBody;
        private uint contactRevision;
        private Vector2 velocity;
        private float lookX, lookY, switchRemaining;
        private float requestedSwitchZoom = 1f;
        private float originalProjection, appliedProjection;
        private bool ownsProjection, projectionWasOrthographic;
        private Transform mapPlane;
        private SideViewMapLens mapLens;
        private bool ownsMapLens, savedOrthographic;
        private float savedFov, savedDepth, baseLensFov;

        private Transform boundsOwner;
        private Rect mapBounds;
        public Rect CameraBounds => boundsOwner != null ? mapBounds : LegacyCameraBounds;
        public Rect LegacyCameraBounds => profile != null ? profile.worldBounds : new Rect(-18, -8, 80, 23);

        public void SetMapBounds(Transform owner, Rect bounds)
        {
            boundsOwner = owner;
            mapBounds = bounds;
        }

        public void ReleaseMapBounds(Transform owner)
        {
            if (boundsOwner == owner) boundsOwner = null;
        }

        public Vector2 TargetCenter { get; private set; }
        public Vector3 BasePosition { get; private set; }
        public Vector2 AppliedShakeOffset { get; private set; }
        public SideViewCameraShakeSettings ShakeSettings => shake;

        public void Configure(CharacterControlCoordinator coordinator) => session = coordinator;

        public void BindMapLens(Transform plane, SideViewMapLens lens)
        {
            if (mapPlane != plane) RestoreMapLens();
            mapPlane = plane;
            mapLens = lens;
        }

        public void ReleaseMapLens(Transform plane)
        {
            if (mapPlane != plane) return;
            mapPlane = null;
            mapLens = null;
            RestoreMapLens();
        }

        private float ApplyMapLens()
        {
            if (mapPlane == null || mapLens == null || !mapLens.enabled ||
                Vector3.Dot(transform.forward, Vector3.forward) < .9999f)
            {
                RestoreMapLens();
                return depth;
            }

            float targetFov = mapLens.VerticalFov;
            if (!ownsMapLens || targetFov != baseLensFov)
            {
                RestoreSwitchProjection();
                if (!ownsMapLens)
                {
                    savedOrthographic = view.orthographic;
                    savedFov = view.fieldOfView;
                    savedDepth = transform.position.z;
                }
                ownsMapLens = true;
                view.orthographic = false;
                view.fieldOfView = baseLensFov = targetFov;
            }
            float targetZ = mapPlane.position.z - mapLens.PlaneDistance;
            if (targetZ != BasePosition.z || targetZ != transform.position.z) SetDepth(targetZ);
            return targetZ;
        }

        private void RestoreMapLens()
        {
            if (!ownsMapLens) return;
            RestoreSwitchProjection();
            view.orthographic = savedOrthographic;
            view.fieldOfView = savedFov;
            SetDepth(savedDepth);
            ownsMapLens = false;
        }

        private void SetDepth(float z)
        {
            var position = transform.position;
            position.z = z;
            transform.position = position;
            BasePosition = new Vector3(BasePosition.x, BasePosition.y, z);
        }

        private void Awake()
        {
            view = GetComponent<Camera>();
            BasePosition = transform.position;
            // 横版画片按固定世界深度排序，镜头横移或冲击不能交换同层画片。
            view.transparencySortMode = TransparencySortMode.CustomAxis;
            view.transparencySortAxis = Vector3.forward;
        }

        internal void ResetAttackLabCamera()
        {
            ClearSwitchZoom();
            ClearShake();
            ResetFollow();
        }

        private void OnDisable()
        {
            ClearSwitchZoom();
            ClearShake();
            RestoreMapLens();
            ResetFollow();
        }

        /// <summary>接收当前帧的交接画面倍率。投影仍在同一个镜头求解中写入。</summary>
        internal void SetSwitchZoom(float multiplier) => requestedSwitchZoom = Mathf.Max(1f, multiplier);

        internal void ClearSwitchZoom()
        {
            requestedSwitchZoom = 1f;
            RestoreSwitchProjection();
        }

        private void ApplySwitchProjection()
        {
            if (requestedSwitchZoom <= 1f)
            {
                RestoreSwitchProjection();
                return;
            }

            bool orthographic = view.orthographic;
            if (ownsProjection && projectionWasOrthographic != orthographic) RestoreSwitchProjection();
            float projection = ReadProjection(orthographic);
            if (!ownsProjection || projection != appliedProjection) originalProjection = projection;

            float target = orthographic
                ? SwitchLinkPresentationClock.OrthographicSize(originalProjection, requestedSwitchZoom)
                : SwitchLinkPresentationClock.PerspectiveFieldOfView(originalProjection, requestedSwitchZoom);
            WriteProjection(orthographic, target);
            appliedProjection = ReadProjection(orthographic);
            projectionWasOrthographic = orthographic;
            ownsProjection = true;
        }

        private void RestoreSwitchProjection()
        {
            if (!ownsProjection) return;
            if (view != null && ReadProjection(projectionWasOrthographic) == appliedProjection)
                WriteProjection(projectionWasOrthographic, originalProjection);
            ownsProjection = false;
        }

        private float ReadProjection(bool orthographic) => orthographic ? view.orthographicSize : view.fieldOfView;

        private void WriteProjection(bool orthographic, float value)
        {
            if (orthographic) view.orthographicSize = value;
            else view.fieldOfView = value;
        }

        private void ResetFollow()
        {
            followed = null;
            motor = null;
            followedBody = null;
            velocity = Vector2.zero;
            lookX = lookY = switchRemaining = 0f;
        }

        public void RequestImpact(CombatImpactShakeRequest request)
        {
            if (isActiveAndEnabled && session != null && session.Current != null)
                impactShake.Request(request, shake);
        }

        /// <summary>以当前实际缩放投影读取玩法瞄准，再从射线移除平移震动。</summary>
        public static Ray GameplayRay(Camera camera, Vector2 pixel)
        {
            var ray = camera.ScreenPointToRay(pixel);
            if (camera.TryGetComponent<SideViewCameraFollow>(out var follow))
                ray.origin -= (Vector3)follow.AppliedShakeOffset;
            return ray;
        }

        private void ClearShake()
        {
            impactShake.Clear();
            if (AppliedShakeOffset != Vector2.zero) transform.position = BasePosition;
            AppliedShakeOffset = Vector2.zero;
        }

        private void LateUpdate()
        {
            float cameraZ = ApplyMapLens();
            var current = session == null ? null : session.Current;
            if (current == null)
            {
                ClearSwitchZoom();
                ClearShake();
                if (followed != null) ResetFollow();
                return;
            }

            bool switched = current != followed;
            bool initial = followed == null;
            bool preserve = switched && !initial && session.PreserveCameraRevision == session.ControlSelectionRevision;
            if (switched)
            {
                followed = current;
                motor = current.GetComponent<CharacterMovement>();
                followedBody = current.GetComponent<CharacterController>();
                velocity = Vector2.zero;
                if (!preserve) lookX = lookY = 0f;
                switchRemaining = profile == null ? 0f : profile.switchBlendSeconds;
            }
            uint revision = motor == null ? 0 : motor.ContactRevision;
            bool relocated = !switched && revision != contactRevision;
            contactRevision = revision;
            Vector3 anchor = motor == null ? current.transform.position : motor.PresentedPosition;
            float elapsed = Time.deltaTime;
            // 先写本帧投影，再计算地图边界和震动屏占比。
            ApplySwitchProjection();
            var center = (Vector2)BasePosition;
            Vector2 minOffset = default, maxOffset = default;
            float viewportHeight = view.orthographic ? view.orthographicSize * 2f :
                2f * Mathf.Abs(anchor.z - cameraZ) * Mathf.Tan(view.fieldOfView * .5f * Mathf.Deg2Rad);
            float footY = anchor.y;
            if (followedBody != null && followedBody.enabled)
                footY += followedBody.bounds.min.y - current.transform.position.y;
            // 底部快捷栏、角色卡和技能键最高至屏高约 30%。按实际投影预留脚底空间。
            // 跌出房间时止于房间下沿，以免镜头追进地图之外。
            if (profile != null || boundsOwner != null) footY = Mathf.Max(footY, CameraBounds.yMin);
            const float footViewportFloor = .32f;
            float highestSafeCenter = footY + (.5f - footViewportFloor) * viewportHeight;
            if (profile == null)
            {
                TargetCenter = new Vector2(Mathf.Clamp(anchor.x, minimumCenter.x, maximumCenter.x),
                    Mathf.Min(Mathf.Clamp(anchor.y + verticalOffset, minimumCenter.y, maximumCenter.y), highestSafeCenter));
                center = (switched && !preserve) || relocated || smoothTime <= 0f ? TargetCenter :
                    Vector2.SmoothDamp(center, TargetCenter, ref velocity, smoothTime);
            }
            else
            {
                bool falling = motor != null && motor.VerticalSpeed < -profile.fallingSpeedThreshold;
                float direction = motor == null || Mathf.Abs(motor.Velocity.x) < .01f ? 0f : Mathf.Sign(motor.Velocity.x);
                lookX = Mathf.MoveTowards(lookX, direction * profile.horizontalLookAhead, profile.horizontalLookSpeed * elapsed);
                lookY = Mathf.MoveTowards(lookY, falling ? -profile.fallingLookAhead : 0f, profile.fallingLookSpeed * elapsed);
                TargetCenter = new Vector2(anchor.x + lookX, anchor.y + profile.verticalOffset + lookY);
                foreach (var area in profile.roomFraming)
                {
                    if (!area.actorArea.Contains(anchor)) continue;
                    TargetCenter = new Vector2(Mathf.Min(TargetCenter.x, area.maximumCameraX), area.cameraY);
                    break;
                }
                ReadViewportOffsets(anchor.z, out minOffset, out maxOffset);
                TargetCenter = Confine(TargetCenter, minOffset, maxOffset);
                TargetCenter = new Vector2(TargetCenter.x, Mathf.Min(TargetCenter.y, highestSafeCenter));
                bool snap = initial || relocated || switched && !preserve && Vector2.Distance(center, TargetCenter) > profile.switchSnapDistance;
                if (snap)
                {
                    center = TargetCenter;
                    velocity = Vector2.zero;
                    switchRemaining = 0f;
                }
                else if (elapsed > 0f)
                {
                    float tx = switchRemaining > 0f ? profile.switchSmoothTime : profile.horizontalSmoothTime;
                    float ty = switchRemaining > 0f ? profile.switchSmoothTime :
                        falling ? profile.fallingSmoothTime : profile.verticalSmoothTime;
                    center.x = Mathf.SmoothDamp(center.x, TargetCenter.x, ref velocity.x, tx);
                    center.y = Mathf.SmoothDamp(center.y, TargetCenter.y, ref velocity.y, ty);
                    center = Confine(center, minOffset, maxOffset);
                    switchRemaining = Mathf.Max(0f, switchRemaining - elapsed);
                }
            }
            if (preserve) center = BasePosition;
            if (center.y > highestSafeCenter)
            {
                center.y = highestSafeCenter;
                velocity.y = Mathf.Min(velocity.y, 0f);
            }
            BasePosition = new Vector3(center.x, center.y, cameraZ);
            // 用角色平面的可见高度标定平移幅度，镜头缩放时仍保持相近的屏幕占比。
            var finalCenter = center + impactShake.Tick(elapsed, viewportHeight, shake);
            if (profile == null && boundsOwner != null) ReadViewportOffsets(anchor.z, out minOffset, out maxOffset);
            if (profile != null || boundsOwner != null) finalCenter = Confine(finalCenter, minOffset, maxOffset);
            finalCenter.y = Mathf.Min(finalCenter.y, highestSafeCenter);
            AppliedShakeOffset = finalCenter - center;
            transform.position = new Vector3(finalCenter.x, finalCenter.y, cameraZ);
        }

        private Vector2 Confine(Vector2 center, Vector2 minOffset, Vector2 maxOffset)
            => new Vector2(ConfineAxis(center.x, CameraBounds.xMin - minOffset.x, CameraBounds.xMax - maxOffset.x),
                ConfineAxis(center.y, CameraBounds.yMin - minOffset.y, CameraBounds.yMax - maxOffset.y));

        private static float ConfineAxis(float desired, float minimum, float maximum)
            => minimum <= maximum ? Mathf.Clamp(desired, minimum, maximum) : (minimum + maximum) * .5f;

        private void ReadViewportOffsets(float planeZ, out Vector2 minimum, out Vector2 maximum)
        {
            minimum = maximum = Vector2.zero;
            var plane = new Plane(Vector3.forward, new Vector3(0f, 0f, planeZ));
            for (int i = 0; i < 4; i++)
            {
                var ray = view.ViewportPointToRay(new Vector3(i & 1, i >> 1, 0f));
                // 射线带当前本帧投影。去掉上一帧平移震动，再计算稳定基准的边界偏移。
                ray.origin -= (Vector3)AppliedShakeOffset;
                if (!plane.Raycast(ray, out float distance)) continue;
                Vector2 offset = ray.GetPoint(distance) - BasePosition;
                minimum = Vector2.Min(minimum, offset);
                maximum = Vector2.Max(maximum, offset);
            }
        }
    }
}
