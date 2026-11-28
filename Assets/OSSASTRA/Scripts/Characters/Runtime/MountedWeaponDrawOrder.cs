/* 脚本：MountedWeaponDrawOrder
 * 功能：按当前 Spine 绘制顺序把手持武器放入身体分片之间。
 * 边界：只管理当前角色的分片和排序，握持与离手的姿势仍由装备表现端口负责。
 */
using System;
using System.Collections.Generic;
using Spine;
using Spine.Unity;
using UnityEngine;
using Ossastra.SceneVisibility.Rooms;

namespace Ossastra.Characters
{
    // 武器在角色原 SortingGroup 内插入 Spine 切片之间。离手时由装备端口恢复独立世界排序。
    internal sealed class MountedWeaponDrawOrder : IDisposable
    {
        private readonly SkeletonRenderer body;
        private readonly MeshRenderer bodyMesh;
        private readonly Transform actor;
        private readonly Action restoreAttachments;
        private readonly Slot[] originalSlots;
        private readonly bool originalSeparation;
        private readonly bool originalSingleSubmesh;
        private SkeletonRenderSeparator separator;

        public MountedWeaponDrawOrder(SkeletonRenderer body, Transform actor, Action restoreAttachments)
        {
            this.body = body;
            this.actor = actor;
            this.restoreAttachments = restoreAttachments;
            bodyMesh = body.GetComponent<MeshRenderer>();
            originalSlots = body.SeparatorSlots.ToArray();
            originalSeparation = body.EnableSeparatorSlots;
            originalSingleSubmesh = body.singleSubmesh;
        }

        public void Apply(Slot left, WeaponPresentationRoot leftWeapon, Slot right, WeaponPresentationRoot rightWeapon)
        {
            if (bodyMesh == null) return;
            var skeleton = body.Skeleton;
            var order = skeleton.DrawOrder.AppliedPose;
            Slot leftCut = FindBoundary(skeleton, left);
            Slot rightCut = FindBoundary(skeleton, right);
            int leftIndex = leftCut == null ? order.Count : order.IndexOf(leftCut);
            int rightIndex = rightCut == null ? order.Count : order.IndexOf(rightCut);

            if (separator == null)
            {
                // 已有作者分层或自定义网格接管时保留其绑定，避免创建第二个渲染写入者。
                if (body.HasGenerateMeshOverride || body.GetComponent<SkeletonRenderSeparator>() != null) return;
                separator = SkeletonRenderSeparator.AddToSkeletonRenderer(body, bodyMesh.sortingLayerID,
                    extraPartsRenderers: 1, addMinimumPartsRenderers: false);
                separator.OnMeshAndMaterialsUpdated += RestoreAttachments;
                ConfigureMember(separator.partsRenderers[0]);
            }

            var cuts = body.SeparatorSlots;
            cuts.Clear();
            if (leftIndex <= rightIndex)
            {
                if (leftCut != null) cuts.Add(leftCut);
                if (rightCut != null && rightCut != leftCut) cuts.Add(rightCut);
            }
            else
            {
                cuts.Add(rightCut);
                if (leftCut != null) cuts.Add(leftCut);
            }

            while (separator.partsRenderers.Count < cuts.Count + 1)
                ConfigureMember(separator.AddPartsRenderer());
            body.singleSubmesh = false;
            if (!separator.enabled)
            {
                foreach (var part in separator.partsRenderers) part.gameObject.SetActive(true);
                separator.enabled = true;
            }

            int leftSpan = SortSpan(leftWeapon, left, out int leftMinimum);
            int rightSpan = SortSpan(rightWeapon, right, out int rightMinimum);
            int stride = leftSpan + rightSpan + 1;
            bool sameGap = leftIndex == rightIndex && left != null && right != null;
            bool leftFirst = !sameGap || order.IndexOf(left) <= order.IndexOf(right);
            for (int i = 0; i < separator.partsRenderers.Count; i++)
            {
                var part = separator.partsRenderers[i].MeshRenderer;
                part.sortingLayerID = bodyMesh.sortingLayerID;
                part.sortingOrder = bodyMesh.sortingOrder + i * stride;
            }

            if (left != null)
                leftWeapon?.Sort(bodyMesh, 1 + (rightCut != null && rightIndex < leftIndex ? stride : 0) +
                    (leftFirst ? 0 : rightSpan) - leftMinimum);
            if (right != null)
                rightWeapon?.Sort(bodyMesh, 1 + (leftCut != null && leftIndex < rightIndex ? stride : 0) +
                    (sameGap && leftFirst ? leftSpan : 0) - rightMinimum);
        }

        // 4.3 会在检查切分前跳过透明槽。直到下一份可见几何之间没有像素，切在它前面等价于切在武器槽处。
        internal static Slot FindBoundary(Skeleton skeleton, Slot marker)
        {
            if (marker == null) return null;
            var order = skeleton.DrawOrder.AppliedPose;
            int start = order.IndexOf(marker);
            if (start < 0) return null;
            for (int i = start + 1; i < order.Count; i++)
            {
                Slot candidate = order.Items[i];
                if (candidate.Bone.Active && candidate.AppliedPose.GetColor().a > 0f &&
                    (candidate.AppliedPose.Attachment is RegionAttachment || candidate.AppliedPose.Attachment is MeshAttachment))
                    return candidate;
            }
            return null;
        }

        private static int SortSpan(WeaponPresentationRoot weapon, Slot marker, out int minimum)
        {
            minimum = 0;
            if (marker == null || weapon == null) return 0;
            int maximum = 0;
            foreach (int offset in weapon.rendererOrderOffsets)
            {
                minimum = Mathf.Min(minimum, offset);
                maximum = Mathf.Max(maximum, offset);
            }
            return maximum - minimum + 1;
        }

        private void ConfigureMember(SkeletonPartsRenderer part)
        {
            part.gameObject.layer = bodyMesh.gameObject.layer;
            var mesh = part.MeshRenderer;
            mesh.renderingLayerMask = bodyMesh.renderingLayerMask;
            mesh.lightProbeUsage = bodyMesh.lightProbeUsage;
            mesh.reflectionProbeUsage = bodyMesh.reflectionProbeUsage;
            mesh.shadowCastingMode = bodyMesh.shadowCastingMode;
            mesh.receiveShadows = bodyMesh.receiveShadows;
            mesh.motionVectorGenerationMode = bodyMesh.motionVectorGenerationMode;
            mesh.probeAnchor = bodyMesh.probeAnchor;
            RoomPresentationBinding.Attach(mesh, actor.position, false, actor, environmentRole: 2);
        }

        private void RestoreAttachments(ISkeletonRenderer _) => restoreAttachments();

        public void AppendRenderers(List<Renderer> target)
        {
            if (separator == null || !separator.isActiveAndEnabled) return;
            foreach (var part in separator.partsRenderers) target.Add(part.MeshRenderer);
        }

        public void Suspend()
        {
            if (separator == null || !separator.enabled) return;
            restoreAttachments();
            if (body == null) return;
            body.singleSubmesh = originalSingleSubmesh;
            body.SeparatorSlots.Clear();
            body.SeparatorSlots.AddRange(originalSlots);
            separator.enabled = false;
            body.EnableSeparatorSlots = originalSeparation;
            foreach (var part in separator.partsRenderers) part.gameObject.SetActive(false);
        }

        public void Dispose()
        {
            Suspend();
            if (separator == null) return;
            separator.OnMeshAndMaterialsUpdated -= RestoreAttachments;
            foreach (var part in separator.partsRenderers) UnityEngine.Object.Destroy(part.gameObject);
            UnityEngine.Object.Destroy(separator);
        }
    }
}
