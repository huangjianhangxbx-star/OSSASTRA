/*
 * 脚本：MenuPortraitPointer
 * 功能：为总览肖像提供轮廓内的悬停与点击，不依赖贴图 Read/Write。
 * 边界：只报告指针事件；不读取全局输入，不移动舞台，不切换全局主控。
 */
using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Ossastra.UI.GameMenu
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RawImage))]
    public sealed class MenuPortraitPointer : MonoBehaviour, ICanvasRaycastFilter,
        IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler, IDragHandler
    {
        // 取总览两张原画的主体边界。替换原画时可在角色表现配置中校准命中区域。
        private static readonly Vector2[] ProtagonistContour =
        {
            new(.25f, .03f), new(.97f, .03f), new(.91f, .42f), new(.875f, .58f),
            new(.854f, .65f), new(.793f, .70f), new(.69f, .75f), new(.66f, .86f),
            new(.61f, .94f), new(.55f, .965f), new(.44f, .965f), new(.36f, .935f),
            new(.29f, .88f), new(.255f, .84f), new(.269f, .77f), new(.312f, .70f),
            new(.379f, .65f), new(.317f, .60f), new(.272f, .55f), new(.238f, .50f),
            new(.27f, .40f), new(.29f, .35f), new(.26f, .25f)
        };
        private static readonly Vector2[] FreyciaContour =
        {
            new(.482f, .03f), new(.674f, .03f), new(.642f, .13f), new(.677f, .246f),
            new(.803f, .35f), new(.81f, .403f), new(.77f, .45f), new(.607f, .50f),
            new(.499f, .55f), new(.637f, .598f), new(.69f, .64f), new(.725f, .705f),
            new(.711f, .78f), new(.702f, .85f), new(.666f, .90f), new(.593f, .942f),
            new(.45f, .957f), new(.356f, .94f), new(.29f, .9f), new(.25f, .85f),
            new(.233f, .8f), new(.211f, .75f), new(.197f, .72f), new(.215f, .68f),
            new(.245f, .645f), new(.35f, .6f), new(.30f, .55f), new(.266f, .5f),
            new(.27f, .35f), new(.285f, .2f), new(.252f, .1f), new(.222f, .055f)
        };

        private RawImage portrait;
        private RectTransform portraitGroup;
        private Vector2[] contour;
        private Action<bool> clicked;
        private Action hoverChanged;
        private bool partner, interactionEnabled, splitAtCenter;

        internal bool IsHovered { get; private set; }

        internal void Configure(RectTransform portraitGroup, bool partner, Vector2[] contour,
            Action<bool> clicked, Action hoverChanged)
        {
            portrait = GetComponent<RawImage>();
            this.portraitGroup = portraitGroup;
            this.partner = partner;
            this.contour = contour != null && contour.Length >= 3 ? contour :
                partner ? FreyciaContour : ProtagonistContour;
            this.clicked = clicked;
            this.hoverChanged = hoverChanged;
            SetInteraction(false, false);
        }

        internal void SetInteraction(bool enabled, bool splitAtCenter)
        {
            interactionEnabled = enabled;
            this.splitAtCenter = splitAtCenter;
            if (portrait != null) portrait.raycastTarget = enabled;
            if (!enabled) SetHovered(false);
        }

        public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera)
        {
            if (!interactionEnabled || !isActiveAndEnabled || portrait == null ||
                !portrait.enabled || portrait.texture == null || portraitGroup == null) return false;

            if (splitAtCenter)
            {
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    portraitGroup, screenPoint, eventCamera, out var groupPoint)) return false;
                // 分界与双人组一起移动，视差不会让另一侧人物抢走点击。
                bool rightHalf = groupPoint.x >= portraitGroup.rect.center.x;
                if (partner != rightHalf) return false;
            }

            var rectTransform = portrait.rectTransform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                rectTransform, screenPoint, eventCamera, out var local)) return false;
            Rect rect = rectTransform.rect;
            if (rect.width <= 0f || rect.height <= 0f || !rect.Contains(local)) return false;
            Vector2 point = new((local.x - rect.xMin) / rect.width, (local.y - rect.yMin) / rect.height);
            return Contains(point, contour);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (IsRaycastLocationValid(eventData.position, eventData.enterEventCamera)) SetHovered(true);
        }

        public void OnPointerExit(PointerEventData eventData) => SetHovered(false);

        // 让 EventSystem 接管拖动阈值。拖开后即使移回同一处，释放也不会打开详情。
        public void OnDrag(PointerEventData eventData) => eventData.eligibleForClick = false;

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || eventData.dragging ||
                !IsRaycastLocationValid(eventData.position, eventData.pressEventCamera)) return;
            clicked?.Invoke(partner);
        }

        private void OnDisable() => SetHovered(false);

        private void SetHovered(bool hovered)
        {
            if (IsHovered == hovered) return;
            IsHovered = hovered;
            hoverChanged?.Invoke();
        }

        private static bool Contains(Vector2 point, Vector2[] polygon)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            {
                Vector2 a = polygon[j], b = polygon[i];
                float cross = (point.x - a.x) * (b.y - a.y) - (point.y - a.y) * (b.x - a.x);
                if (Mathf.Abs(cross) <= .00001f &&
                    point.x >= Mathf.Min(a.x, b.x) && point.x <= Mathf.Max(a.x, b.x) &&
                    point.y >= Mathf.Min(a.y, b.y) && point.y <= Mathf.Max(a.y, b.y)) return true;
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }
            return inside;
        }
    }
}
