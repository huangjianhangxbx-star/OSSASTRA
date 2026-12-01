using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ossastra.Characters
{
    public sealed partial class CharacterMovement
    {
        internal bool Gliding { get; set; }
        internal bool SprintRequested { get; set; }
        private bool sprintMomentum;
        private float runVelocity, wallImpactSpeed;
        private ViewSpace.CharacterViewSpaceAdapter wallPresentation;
        private int wallVisualSide;
        private CharacterInputButton hookGesture;
        private Collider hookSurface;
        private Matrix4x4 hookMatrix;
        private Bounds hookBounds;
        private Vector3 hookPoint;
        private float hookSpeed;
        private LineRenderer hookLine;
        private Material hookMaterial;
        private RaycastHit[] hookHits = new RaycastHit[12];

        internal int Option(SideViewMobilityOption option) => SideViewMobilityOptions.Read(root, option);
        internal bool CanEnterWallRun(int side)
            => SprintRequested && side != 0 && Mathf.Max(side * runVelocity, side * wallImpactSpeed) > JumpProfile.runSpeed * .95f;

        internal void ResetRunSpeed()
        {
            sprintMomentum = false;
            runVelocity = wallImpactSpeed = 0f;
        }

        private float StepRunSpeed(float normalTarget, CharacterJumpProfile profile, float dt)
        {
            if (SprintRequested && Mathf.Abs(normalTarget) > .01f) sprintMomentum = true;
            if (!sprintMomentum)
            {
                runVelocity = normalTarget;
                return normalTarget;
            }
            var tuning = profile.mobility;
            float maxSpeed = profile.runSpeed * Mathf.Max(1f, tuning.sprintMultiplier);
            float target = SprintRequested ? normalTarget * tuning.sprintMultiplier : normalTarget;
            float seconds = !Grounded ? tuning.airBrakingSeconds :
                Mathf.Abs(target) > Mathf.Abs(runVelocity) && target * runVelocity >= 0 ? tuning.accelerationSeconds : tuning.brakingSeconds;
            runVelocity = Mathf.MoveTowards(runVelocity, target, maxSpeed * dt / Mathf.Max(.01f, seconds));
            if (runVelocity == target && !SprintRequested) sprintMomentum = false;
            return runVelocity;
        }

        internal void SetWallVisual(int side)
        {
            if (side == wallVisualSide) return;
            if (wallVisualSide != 0 && side == 0 && VerticalSpeed > 0f) VerticalSpeed = 0f;
            if (wallPresentation == null) wallPresentation = GetComponent<ViewSpace.CharacterViewSpaceAdapter>();
            wallVisualSide = side;
            if (wallPresentation != null) wallPresentation.SetTraversalRoll(90f * side);
        }

        internal void CancelOptionalMotion()
        {
            Gliding = SprintRequested = false;
            ResetRunSpeed();
            SetWallVisual(0);
            EndHook(false);
        }

        internal void BeginHook(CharacterInputFrame frame)
        {
            var tuning = JumpProfile.mobility;
            Vector3 origin = body.bounds.center;
            Vector3 direction;
            if (frame.grapplePointer)
            {
                if (root.StateViewCamera == null) return;
                var ray = SideViewCameraFollow.GameplayRay(root.StateViewCamera, frame.grappleAim);
                if (!new Plane(Vector3.forward, origin).Raycast(ray, out var t)) return;
                direction = ray.GetPoint(t) - origin;
            }
            else direction = frame.grappleAim;
            direction.z = 0f;
            if (direction.sqrMagnitude < .01f) return;
            var world = gameObject.scene.GetPhysicsScene();
            int count;
            while ((count = world.Raycast(origin, direction.normalized, hookHits, tuning.grappleRange,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) == hookHits.Length)
                Array.Resize(ref hookHits, hookHits.Length * 2);
            var nearest = default(RaycastHit);
            for (int i = 0; i < count; i++)
            {
                var hit = hookHits[i];
                if (hit.collider.transform.IsChildOf(transform) || !IsEnvironmentContact(hit.collider)) continue;
                if (nearest.collider == null || hit.distance < nearest.distance) nearest = hit;
            }
            var target = nearest.collider;
            if (!IsTraversalObstacle(target) || target.attachedRigidbody != null ||
                target.GetComponentInParent<SideViewMovingSupport>() != null ||
                (tuning.grappleSurfaces.value & (1 << target.gameObject.layer)) == 0) return;
            hookSurface = target;
            hookMatrix = target.transform.localToWorldMatrix;
            hookBounds = target.bounds;
            hookPoint = nearest.point;
            hookGesture = frame.grappleButton;
            hookSpeed = 0f;
            Gliding = false;
            ResetRunSpeed();
            if (hookLine == null)
            {
                var lineObject = new GameObject("钩索");
                lineObject.layer = gameObject.layer;
                lineObject.transform.SetParent(transform, false);
                hookLine = lineObject.AddComponent<LineRenderer>();
                var shader = Shader.Find("Sprites/Default");
                if (shader != null)
                {
                    hookMaterial = new Material(shader);
                    hookLine.sharedMaterial = hookMaterial;
                }
                hookLine.useWorldSpace = true;
                hookLine.widthMultiplier = .035f;
                hookLine.positionCount = 2;
                hookLine.sortingOrder = 100;
            }
            hookLine.enabled = true;
            hookLine.SetPosition(0, origin);
            hookLine.SetPosition(1, hookPoint);
        }

        internal bool PlanHook(CharacterInputFrame frame, float step, out SideViewMotion motion)
        {
            motion = default;
            if (!hookGesture.HasIdentity) return false;
            if (!frame.grappleButton.Held || !hookGesture.SameGesture(frame.grappleButton) || hookSurface == null ||
                !hookSurface.enabled || !hookSurface.gameObject.activeInHierarchy ||
                hookSurface.transform.localToWorldMatrix != hookMatrix || hookSurface.bounds != hookBounds)
            {
                EndHook(true);
                return false;
            }
            var tuning = JumpProfile.mobility;
            Vector3 delta = hookPoint - body.bounds.center;
            delta.z = 0f;
            var dir = delta.normalized;
            // 胶囊沿拉近方向的支撑半径，包括站立胶囊的竖向半轴。
            float radius = body.bounds.extents.x;
            float keep = radius + Mathf.Abs(dir.y) * Mathf.Max(0f, body.bounds.extents.y - radius) + tuning.grappleClearance;
            float remaining = delta.magnitude - keep;
            if (remaining <= .005f)
            {
                EndHook(true);
                return false;
            }
            hookSpeed = Mathf.MoveTowards(hookSpeed, tuning.grappleSpeed, tuning.grappleAcceleration * step);
            var velocity = dir * Mathf.Min(hookSpeed, remaining / step);
            motion = new SideViewMotion(velocity.x, velocity.y);
            return true;
        }

        internal void ObserveHook(Vector3 before, SideViewMotion motion, float step)
        {
            hookLine.SetPosition(0, body.bounds.center);
            Vector3 requested = new Vector3(motion.X.Value, motion.Y.Value, 0f) * step;
            if (LastEnvironmentSideBlocked || (LastCollision != CollisionFlags.None &&
                Vector3.Dot(transform.position - before, requested.normalized) + .002f < requested.magnitude))
                EndHook(true);
        }

        internal void EndHook(bool coast)
        {
            if (!hookGesture.HasIdentity) return;
            hookGesture = default;
            hookSurface = null;
            hookLine.enabled = false;
            VerticalSpeed = 0f;
            if (coast)
            {
                float cap = JumpProfile.mobility.grappleExitSpeed;
                runVelocity = Mathf.Clamp(RequestedVelocity.x, -cap, cap);
                sprintMomentum = Mathf.Abs(runVelocity) > .001f;
            }
        }

        private void OnDestroy()
        {
            if (hookMaterial != null) Destroy(hookMaterial);
        }
    }
}
