/*
 * 脚本：ChainDaggerWeaponView
 * 功能：用实际投递或目标位置摆放离手的同一匕首，并按真实端点铺链。
 * 挂点和链长只影响画面，真实接触及目标位移由执行实例与现有战斗运动器掌管。
 */
using System;
using Spine.Unity;
using UnityEngine;

namespace Ossastra.Characters
{
    [DefaultExecutionOrder(115)]
    [DisallowMultipleComponent]
    public sealed class ChainDaggerWeaponView : MonoBehaviour
    {
        public Transform tipAnchor;
        public string tipBone = "命中点";
        public Transform chainAnchor;
        public string chainBone;
        public string sourceSocket;
        public LineRenderer chain;
        [Min(.01f)] public float textureWorldLength = .40f;
        [Min(0)] public float sag;
        private WeaponPresentationRoot weapon;
        private SkeletonAnimation body;
        private ResolvedRigSocket outlet;
        private Spine.SkeletonData bodyData;
        private Transform attachment;
        private Vector3 contactLocal, flightTip, direction;
        private bool thrown;

        public Vector3 TipPosition => Point(tipAnchor, tipBone);
        public Vector3 ChainEnd => Point(chainAnchor, chainBone);

        internal bool Begin(CharacterRoot owner, WeaponPresentationRoot mounted, SkeletonAnimation mountedBody, Vector3 heading, out string reason)
        {
            reason = null;
            weapon = mounted;
            body = mountedBody;
            bodyData = body?.Skeleton?.Data;
            if (bodyData == null || owner.Definition?.rigProfile == null || string.IsNullOrWhiteSpace(sourceSocket))
            {
                reason = "未配置链匕首出链挂点";
                return false;
            }

            try
            {
                outlet = owner.Definition.rigProfile.Resolve(sourceSocket, bodyData);
                if (!chain || !HasPoint(tipAnchor, tipBone) || !HasPoint(chainAnchor, chainBone))
                    throw new ArgumentException("链匕首 Prefab 缺少刀尖、接链点或锁链");
                direction = new Vector3(heading.x, heading.y, 0f).normalized;
                if (direction.sqrMagnitude < .001f) throw new ArgumentException("链匕首投递方向无效");
            }
            catch (ArgumentException ex)
            {
                reason = ex.Message;
                return false;
            }

            flightTip = TipPosition;
            attachment = null;
            chain.textureMode = LineTextureMode.Tile;
            chain.textureScale = new Vector2(1f / Mathf.Max(.01f, textureWorldLength), 1f);
            thrown = true;
            Draw();
            return true;
        }

        private bool HasPoint(Transform marker, string bone)
            => marker || (!string.IsNullOrEmpty(bone) && weapon.primarySkeleton?.Skeleton?.FindBone(bone) != null);

        internal void SetFlightTip(Vector3 value)
        {
            flightTip = value;
            if (thrown) SetTip(flightTip);
        }

        internal void Attach(Transform target, Vector3 local)
        {
            attachment = target;
            contactLocal = local;
            if (thrown) Draw();
        }

        internal void Rest()
        {
            thrown = false;
            attachment = null;
            if (chain) chain.enabled = false;
        }

        private void OnDisable() => Rest();
        private void LateUpdate()
        {
            if (!thrown) return;
            if (!body || !ReferenceEquals(bodyData, body.Skeleton?.Data)) { Rest(); return; }
            Draw();
        }

        private Vector3 Point(Transform marker, string boneName)
        {
            if (marker) return marker.position;
            var skeleton = weapon?.primarySkeleton;
            var bone = string.IsNullOrEmpty(boneName) ? null : skeleton?.Skeleton?.FindBone(boneName);
            if (bone == null) return weapon == null ? transform.position : weapon.GripWorldPosition;
            var pose = bone.AppliedPose;
            return skeleton.transform.TransformPoint(new Vector3(pose.WorldX, pose.WorldY, 0f));
        }

        private void SetTip(Vector3 point)
        {
            var root = weapon.visualRoot;
            Vector3 axis = TipPosition - ChainEnd;
            float angle = Vector2.SignedAngle(axis, direction);
            if (axis.sqrMagnitude > .000001f) root.rotation = Quaternion.AngleAxis(angle, Vector3.forward) * root.rotation;
            root.position += point - TipPosition;
        }

        private void Draw()
        {
            SetTip(attachment ? attachment.TransformPoint(contactLocal) : flightTip);
            var socketPose = body.Skeleton.Bones.Items[outlet.BoneIndex].AppliedPose;
            Vector3 start = body.transform.TransformPoint(outlet.Position(socketPose)), end = ChainEnd;
            float length = Vector3.Distance(start, end);
            chain.enabled = length > .025f && weapon.primarySkeleton && weapon.primarySkeleton.GetComponent<Renderer>().enabled;
            if (!chain.enabled) return;
            bool bend = sag > .0001f;
            chain.positionCount = bend ? 3 : 2;
            chain.SetPosition(0, start);
            if (bend) chain.SetPosition(1, (start + end) * .5f - Vector3.up * Mathf.Min(sag, .3f * length));
            chain.SetPosition(chain.positionCount - 1, end);
        }
    }
}
