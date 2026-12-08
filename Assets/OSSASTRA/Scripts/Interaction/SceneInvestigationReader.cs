using Ossastra.Characters;
using Ossastra.SideView.Slice;
using Ossastra.UserInterface;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Ossastra.Interaction
{
    /// <summary>共用阅读面板。交互根负责确认，原窗口的取消动作及捕获门负责屏蔽同一手势。</summary>
    [DisallowMultipleComponent, AddComponentMenu("")]
    public sealed class SceneInvestigationReader : MonoBehaviour, ISceneInteractionWindow, ICancelHandler
    {
        private RectTransform canvas;
        private Text title, body, hint;
        private Font font;
        private SceneInteractable owner;
        private InteractionRoot host;
        private InventoryView view;
        private CharacterControlCoordinator coordinator;
        private Ossastra.Characters.CharacterRoot actor;
        private int revision, openedFrame, pageEnd;
        private string content;
        private EventSystem events;
        private GameObject previousSelection;
        public bool IsOpen { get; private set; }

        internal InteractionResult Open(SceneInteractable point, InteractionRoot root, InventoryView surface, InteractionContext context)
        {
            if (!isActiveAndEnabled || IsOpen || surface.IsOpen || surface.HasCommerceCapture || context.Coordinator.IsWorldInputCaptured)
                return InteractionResult.Reject("当前窗口正占用输入。");
            if (string.IsNullOrWhiteSpace(point.Body)) return InteractionResult.Reject("调查正文为空。");
            if (canvas == null) Build(surface);
            owner = point;
            host = root;
            view = surface;
            coordinator = context.Coordinator;
            actor = context.Actor;
            title.text = point.Title;
            content = point.Body.Replace("\r\n", "\n").Replace('\r', '\n');
            openedFrame = Time.frameCount;
            IsOpen = true;
            canvas.gameObject.SetActive(true);
            ShowPage(0);
            view.SetCommerceInputCapture(this, true, true);
            revision = coordinator.ControlRevision;
            root.SetReadingWindow(this);
            events = EventSystem.current;
            if (events != null)
            {
                previousSelection = events.currentSelectedGameObject;
                events.SetSelectedGameObject(gameObject);
            }
            return InteractionResult.Success();
        }

        private void Build(InventoryView surface)
        {
            font = Font.CreateDynamicFontFromOSFont(new[] { surface.Skin != null ? surface.Skin.fontName : "Microsoft YaHei", "SimSun", "Arial" }, 30);
            canvas = SlicePresentation.Canvas(transform, "调查阅读 Canvas", 190, false);
            var panel = SlicePresentation.Node(canvas, "阅读栏", new Rect(0, 0, 1100, 252));
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(.5f, 0);
            panel.anchoredPosition = new Vector2(0, 70);
            var background = SlicePresentation.Image(panel, "底色", new Rect(0, 0, 1100, 252), new Color(.034f,.047f,.06f,.95f));
            SlicePresentation.Stretch(background.rectTransform);
            background.rectTransform.offsetMin = background.rectTransform.offsetMax = Vector2.zero;
            SlicePresentation.Rule(panel, "分隔线", new Rect(36, 71, 1028, 1), SlicePresentation.AccentColor);
            title = SlicePresentation.Label(panel, "标题", new Rect(36, 14, 1028, 47), "", 33, font, SlicePresentation.AccentColor, TextAnchor.MiddleLeft);
            body = SlicePresentation.Label(panel, "正文", new Rect(36, 87, 1028, 111), "", 28, font, SlicePresentation.TextColor, TextAnchor.UpperLeft);
            hint = SlicePresentation.Label(panel, "操作", new Rect(36, 202, 1028, 36), "", 21, font, SlicePresentation.TextColor, TextAnchor.MiddleRight);
            title.supportRichText = body.supportRichText = false;
        }

        private void ShowPage(int start)
        {
            string remaining = content.Substring(start);
            var settings = body.GetGenerationSettings(body.rectTransform.rect.size);
            settings.verticalOverflow = VerticalWrapMode.Overflow;
            var generator = body.cachedTextGenerator;
            generator.Populate(remaining, settings);
            var lines = generator.lines;
            int count = remaining.Length;
            for (int i = 1; i < lines.Count; i++)
            {
                if (lines[0].topY - lines[i].topY + lines[i].height <= body.rectTransform.rect.height * body.pixelsPerUnit) continue;
                count = Mathf.Clamp(lines[i].startCharIdx, 1, remaining.Length);
                break;
            }
            pageEnd = start + count;
            body.text = remaining.Substring(0, count).TrimEnd('\n');
            hint.text = pageEnd < content.Length ? "交互翻页　　取消关闭" : "交互或取消关闭";
        }

        private void Update()
        {
            if (!IsOpen) return;
            if (host == null || !host.isActiveAndEnabled || InteractionRoot.ForScene(gameObject.scene) != host ||
                owner == null || !owner.isActiveAndEnabled ||
                view == null || !view.isActiveAndEnabled || coordinator == null || actor == null ||
                !coordinator.IsIntentSamplingAllowed || coordinator.IsWorldInputCaptured || coordinator.Current != actor ||
                coordinator.ControlRevision != revision || !actor.CanSimulateIntent || !actor.IsWorldPresent ||
                !owner.InReach(actor.transform.position) || gameObject.scene != UnityEngine.SceneManagement.SceneManager.GetActiveScene())
            { Close(); return; }
            if (Time.frameCount != openedFrame && view.ConsumeCommerceCancel()) Close();
        }

        public void ConfirmInteraction()
        {
            if (!IsOpen || Time.frameCount == openedFrame) return;
            if (pageEnd < content.Length) ShowPage(pageEnd);
            else Close();
        }

        public void OnCancel(BaseEventData eventData)
        {
            if (!IsOpen || Time.frameCount == openedFrame) return;
            eventData.Use();
            Close();
        }

        internal void CloseFor(SceneInteractable point) { if (owner == point) Close(); }
        private void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            if (host != null) host.ClearReadingWindow(this);
            if (view != null) view.SetCommerceInputCapture(this, false, true);
            else if (coordinator != null)
            {
                coordinator.SetInventoryCapture(this, false);
                foreach (var member in coordinator.Characters)
                    if (member != null && member.TryGetComponent<CharacterInputHandler>(out var input))
                        input.SetInventoryCapture(this, false, true);
            }
            if (canvas != null) canvas.gameObject.SetActive(false);
            if (events != null && events.currentSelectedGameObject == gameObject)
                events.SetSelectedGameObject(previousSelection != null && previousSelection.activeInHierarchy ? previousSelection : null);
            previousSelection = null;
            events = null;
            host = null;
            view = null;
            owner = null;
            coordinator = null;
            actor = null;
            content = null;
        }

        private void OnApplicationFocus(bool focused) { if (!focused) Close(); }
        private void OnApplicationPause(bool paused) { if (paused) Close(); }
        private void OnDisable() => Close();
        private void OnDestroy()
        {
            Close();
            if (font != null) Destroy(font);
            if (canvas != null) Destroy(canvas.gameObject);
        }
    }
}
