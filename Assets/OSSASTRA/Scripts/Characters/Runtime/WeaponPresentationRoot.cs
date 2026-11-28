/*
 * 脚本：WeaponPresentationRoot
 * 功能：声明独立武器的受控表现根、握持参考和渲染器；给手持与离手显示提供同一个坐标基准。
 * 边界：不推进动作、技能、投递或武器动画。挂接只改实例，原 Prefab 与共享骨架保持只读。
 */
using System;
using System.Collections.Generic;
using Spine.Unity;
using UnityEngine;

namespace Ossastra.Characters
{
    [DisallowMultipleComponent]
    public sealed class WeaponPresentationRoot : MonoBehaviour
    {
        public Transform visualRoot;
        public Transform gripAnchor;
        public string gripBone;
        public SkeletonAnimation primarySkeleton;
        public Renderer[] managedRenderers = Array.Empty<Renderer>();
        public int[] rendererOrderOffsets = Array.Empty<int>();
        [Tooltip("外置武器装配时隐藏角色本体的这些确切插槽。装备显隐来源应使用其它插槽。")]
        public string[] hiddenBodySlots = Array.Empty<string>();
        [Tooltip("与隐藏插槽逐项对应，只屏蔽这些确切附件。")]
        public string[] hiddenBodyAttachments = Array.Empty<string>();

        private bool[] authoredVisibility;
        private Color[] authoredSpriteColors;
        private Color authoredSpineColor = Color.white;
        private Vector3 gripLocalPosition;
        private float gripLocalAngle;

        public Vector3 GripWorldPosition => visualRoot != null ? visualRoot.TransformPoint(gripLocalPosition) : transform.position;

        public void ValidatePresentation()
        {
            string field = name + ".WeaponPresentationRoot.";
            if (!Under(visualRoot, transform))
                throw new ArgumentException(field + "visualRoot 必须位于此预制体内");
            bool transformGrip = gripAnchor != null;
            bool boneGrip = !string.IsNullOrWhiteSpace(gripBone);
            if (transformGrip == boneGrip)
                throw new ArgumentException(field + "须且只能指定 gripAnchor / gripBone 之一");
            if (transformGrip && !Under(gripAnchor, visualRoot))
                throw new ArgumentException(field + "gripAnchor 必须位于 visualRoot 内");
            if (primarySkeleton != null && !Under(primarySkeleton.transform, visualRoot))
                throw new ArgumentException(field + "primarySkeleton 必须位于 visualRoot 内");
            if (primarySkeleton != null && (primarySkeleton.GetComponent<SkeletonRenderer>() == null ||
                primarySkeleton.skeletonDataAsset?.GetSkeletonData(false) == null))
                throw new ArgumentException(field + "primarySkeleton 缺少 SkeletonRenderer 或可加载的 SkeletonData");
            if (boneGrip && (primarySkeleton == null || primarySkeleton.skeletonDataAsset.GetSkeletonData(false).FindBone(gripBone) == null))
                throw new ArgumentException(field + "gripBone 不存在：" + gripBone);
            if (managedRenderers == null || managedRenderers.Length == 0 || rendererOrderOffsets == null ||
                managedRenderers.Length != rendererOrderOffsets.Length)
                throw new ArgumentException(field + "managedRenderers 与 rendererOrderOffsets 须逐项对应");
            var seen = new HashSet<Renderer>();
            var rendererNodes = new HashSet<GameObject>();
            foreach (Renderer renderer in managedRenderers)
            {
                if (renderer == null || !Under(renderer.transform, visualRoot) || !seen.Add(renderer))
                    throw new ArgumentException(field + "managedRenderers 必须唯一且位于 visualRoot 内");
                if (!rendererNodes.Add(renderer.gameObject))
                    throw new ArgumentException(field + "同一节点只能登记一个 Renderer；为各 Renderer 使用独立子节点");
            }
            if (primarySkeleton != null && !seen.Contains(primarySkeleton.GetComponent<Renderer>()))
                throw new ArgumentException(field + "须登记主 Spine 的 Renderer");
            if (visualRoot.GetComponent<BoneFollower>() != null || visualRoot.GetComponent<PointFollower>() != null)
                throw new ArgumentException(field + "visualRoot 已由其它骨骼跟随器控制");
        }

        internal void ValidateHiddenSlots(Spine.SkeletonData body, string visibilitySlot, bool followsSlot)
        {
            var slots = hiddenBodySlots ?? Array.Empty<string>();
            if (slots.Length != (hiddenBodyAttachments?.Length ?? 0))
                throw new ArgumentException(name + ".hiddenBodySlots 与 hiddenBodyAttachments 须逐项对应");
            var names = new HashSet<(string, string)>();
            for (int i = 0; i < slots.Length; i++)
            {
                string slot = slots[i], attachment = hiddenBodyAttachments[i];
                var slotData = body.FindSlot(slot);
                if (slotData == null || string.IsNullOrWhiteSpace(attachment) || !names.Add((slot, attachment)))
                    throw new ArgumentException(name + ".隐藏插槽／附件缺失或重复：" + slot + " / " + attachment);
                bool found = false;
                foreach (var skin in body.Skins)
                    if (skin.GetAttachment(slotData.Index, attachment) != null) { found = true; break; }
                if (!found)
                    throw new ArgumentException(name + ".hiddenBodyAttachments 找不到：" + slot + " / " + attachment);
                if (followsSlot && slot == visibilitySlot)
                    throw new ArgumentException(name + ".hiddenBodySlots 不能隐藏武器的显隐／颜色来源：" + slot);
            }
        }

        internal void InitializeStaticPose()
        {
            authoredVisibility = new bool[managedRenderers.Length];
            authoredSpriteColors = new Color[managedRenderers.Length];
            for (int i = 0; i < managedRenderers.Length; i++)
            {
                authoredVisibility[i] = managedRenderers[i].enabled;
                if (managedRenderers[i] is SpriteRenderer sprite) authoredSpriteColors[i] = sprite.color;
            }

            if (primarySkeleton != null)
            {
                primarySkeleton.Initialize(false);
                primarySkeleton.UpdateTiming = UpdateTiming.ManualUpdate;
                primarySkeleton.UpdateMode = UpdateMode.FullUpdate;
                primarySkeleton.AnimationState.ClearTracks();
                primarySkeleton.Skeleton.SetupPose();
                primarySkeleton.Update(0f);
                authoredSpineColor = primarySkeleton.Skeleton.GetColor();
            }

            Vector3 worldPoint;
            Vector3 worldAxis;
            if (gripAnchor != null)
            {
                worldPoint = gripAnchor.position;
                worldAxis = gripAnchor.TransformVector(Vector3.right);
            }
            else
            {
                var pose = primarySkeleton.Skeleton.FindBone(gripBone).AppliedPose;
                worldPoint = primarySkeleton.transform.TransformPoint(new Vector3(pose.WorldX, pose.WorldY, 0f));
                worldAxis = primarySkeleton.transform.TransformVector(new Vector3(pose.A, pose.C, 0f));
            }

            gripLocalPosition = visualRoot.InverseTransformPoint(worldPoint);
            Vector3 axis = visualRoot.InverseTransformVector(worldAxis);
            gripLocalAngle = Mathf.Atan2(axis.y, axis.x) * Mathf.Rad2Deg;
        }

        internal void Mount(Transform body, Vector3 anchor, float targetAngle, Vector3 signedScale)
        {
            // 手持基准位于身体坐标。持握方向和位置先由 visualRoot 局部握持参考反解。
            float orientation = targetAngle - Mathf.Sign(signedScale.x * signedScale.y) * gripLocalAngle;
            Quaternion rotation = Quaternion.Euler(0f, 0f, orientation);
            Vector3 position = anchor - rotation * Vector3.Scale(signedScale, gripLocalPosition);
            Transform parent = visualRoot.parent;
            if (parent == body)
            {
                visualRoot.localPosition = position;
                visualRoot.localRotation = rotation;
                visualRoot.localScale = signedScale;
                return;
            }

            // 中间校准节点允许旋转及统一缩放，将目标姿态转换到实际父节点。
            Matrix4x4 relative = parent == null ? body.localToWorldMatrix : parent.worldToLocalMatrix * body.localToWorldMatrix;
            Matrix4x4 pose = relative * Matrix4x4.TRS(position, rotation, signedScale);
            Vector3 x = pose.GetColumn(0), y = pose.GetColumn(1), z = pose.GetColumn(2);
            float sign = Vector3.Dot(Vector3.Cross(x, y), z) < 0f ? -1f : 1f;
            visualRoot.localPosition = pose.GetColumn(3);
            visualRoot.localRotation = Quaternion.LookRotation(z.normalized, sign * y.normalized);
            visualRoot.localScale = new Vector3(x.magnitude, sign * y.magnitude, z.magnitude);
        }

        internal void Sort(Renderer body, int baseOffset)
        {
            if (body == null) return;
            for (int i = 0; i < managedRenderers.Length; i++)
            {
                Renderer renderer = managedRenderers[i];
                renderer.sortingLayerID = body.sortingLayerID;
                renderer.sortingOrder = body.sortingOrder + baseOffset + rendererOrderOffsets[i];
            }
        }

        internal void ShowHeld(bool visible, Color tint)
        {
            for (int i = 0; i < managedRenderers.Length; i++)
            {
                Renderer renderer = managedRenderers[i];
                renderer.enabled = authoredVisibility[i] && visible;
                if (renderer is SpriteRenderer sprite) sprite.color = authoredSpriteColors[i] * tint;
            }
            if (primarySkeleton != null) primarySkeleton.Skeleton.SetColor(authoredSpineColor * tint);
        }

        internal void HideAll()
        {
            foreach (var renderer in managedRenderers)
                if (renderer != null) renderer.enabled = false;
        }

        private static bool Under(Transform member, Transform root)
            => member != null && (member == root || member.IsChildOf(root));
    }
}
