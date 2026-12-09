using Ossastra.Characters;
using Ossastra.SideView.Slice;
using Ossastra.UserInterface;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Ossastra.Interaction
{
    using CharacterRoot = Ossastra.Characters.CharacterRoot;
    using ItemDefinitionSO = Ossastra.Characters.ItemDefinitionSO;

    /// <summary>库存已取得物品后的确认栏。背包持有输入捕获，确认不会再次提交奖励。</summary>
    [DisallowMultipleComponent, AddComponentMenu("")]
    public sealed class ScenePickupReceipt : MonoBehaviour
    {
        private static readonly Color Ivory = new Color32(245, 227, 193, 255);
        private RectTransform canvas;
        private Button confirm;
        private Image icon;
        private RawImage glyph;
        private Text itemName, quantity, itemFallback, keyFallback;
        private Font font;
        private InventoryView view;
        private CharacterHudView hud;
        private CharacterControlCoordinator party;
        private CharacterRoot actor;
        private EventSystem events;
        private GameObject previousSelection;
        private int openingFrame;
        private bool confirmed, waitForOpeningRelease;
        public bool IsOpen { get; private set; }

        internal bool Prepare(InventoryView surface)
        {
            if (!isActiveAndEnabled || IsOpen) return false;
            if (canvas == null) Build(surface);
            return true;
        }

        internal void Show(InventoryView surface, InteractionContext context, ItemDefinitionSO item, Sprite displayIcon, int count)
        {
            view = surface;
            party = context.Coordinator;
            actor = context.Actor;
            icon.sprite = displayIcon;
            icon.enabled = displayIcon != null;
            itemFallback.text = icon.enabled ? "" : item.inventoryGlyph;
            itemName.text = item.displayName;
            quantity.text = "×" + count;

            openingFrame = Time.frameCount;
            confirmed = false;
            IsOpen = true;
            view.SetCommerceInputCapture(this, true, true);
            hud = FormalSideViewScene.FindActive<CharacterHudView>(gameObject.scene);
            if (hud != null) hud.SetQuickSlotsCovered(true);
            UpdateHint();
            canvas.gameObject.SetActive(true);
            events = EventSystem.current;
            waitForOpeningRelease = ConfirmHeld();
            if (events != null)
            {
                previousSelection = events.currentSelectedGameObject;
                events.SetSelectedGameObject(confirm.gameObject);
            }
        }

        private void Build(InventoryView surface)
        {
            font = Font.CreateDynamicFontFromOSFont(new[] { "SimSun", "Songti SC", "Noto Serif CJK SC",
                surface.Skin != null ? surface.Skin.fontName : "Microsoft YaHei", "Arial" }, 40);
            canvas = SlicePresentation.Canvas(transform, "获取道具 Canvas", 310, true);
            canvas.gameObject.SetActive(false);

            // 透明按钮覆盖整屏，鼠标点击任意位置与 EventSystem 的 Submit 使用同一个入口。
            var hit = SlicePresentation.Image(canvas, "任意位置确认", default, Color.clear);
            SlicePresentation.Stretch(hit.rectTransform);
            hit.raycastTarget = true;
            confirm = hit.gameObject.AddComponent<Button>();
            confirm.targetGraphic = hit;
            confirm.transition = Selectable.Transition.None;
            confirm.navigation = new Navigation { mode = Navigation.Mode.None };
            confirm.onClick.AddListener(Confirm);

            var tray = SlicePresentation.Node(canvas, "底部获取栏", new Rect(0, 0, 1220, 188));
            tray.anchorMin = tray.anchorMax = tray.pivot = new Vector2(.5f, 0);
            tray.anchoredPosition = new Vector2(0, 42);
            var veil = Resources.Load<Texture2D>("SceneInteraction/PickupVeil");
            var band = SlicePresentation.Image(tray, "旧金薄幕", new Rect(0, 0, 1220, 112),
                veil != null ? Color.white : new Color(.04f, .04f, .045f, .90f));
            band.texture = veil;
            icon = SlicePresentation.Node(tray, "道具图标", new Rect(190, 8, 100, 96)).gameObject.AddComponent<Image>();
            icon.preserveAspect = true;
            icon.raycastTarget = false;
            itemFallback = Label(tray, "图标备用字形", new Rect(190, 8, 100, 96), "", 42);
            itemName = Label(tray, "道具名称", new Rect(350, 8, 592, 96), "", 48, TextAnchor.MiddleLeft);
            itemName.resizeTextForBestFit = true;
            itemName.resizeTextMinSize = 22;
            itemName.resizeTextMaxSize = 48;
            quantity = Label(tray, "数量", new Rect(948, 8, 91, 96), "", 43, TextAnchor.MiddleRight);
            quantity.resizeTextForBestFit = true;
            quantity.resizeTextMinSize = 19;
            quantity.resizeTextMaxSize = 43;

            var confirmRow = SlicePresentation.Node(tray, "确认标记", new Rect(290, 131, 640, 50));
            AddRule(confirmRow, 0, veil, false);
            AddRule(confirmRow, 434, veil, true);
            glyph = SlicePresentation.Image(confirmRow, "设备图样", new Rect(250, 4, 42, 42), Color.white);
            keyFallback = Label(confirmRow, "按键备用文字", new Rect(214, 0, 84, 50), "", 25);
            Label(confirmRow, "确定", new Rect(313, 0, 106, 50), "确定", 36, TextAnchor.MiddleLeft);
        }

        private Text Label(RectTransform parent, string name, Rect rect, string value, int size,
            TextAnchor alignment = TextAnchor.MiddleCenter)
        {
            var label = SlicePresentation.Label(parent, name, rect, value, size, font, Ivory, alignment);
            label.supportRichText = false;
            return label;
        }

        private static void AddRule(RectTransform row, float x, Texture2D veil, bool mirror)
        {
            var rule = SlicePresentation.Image(row, "金线", new Rect(x, 25, 206, 1.5f), Color.white);
            rule.texture = veil;
            rule.uvRect = new Rect(mirror ? .30f : 0f, .986f, mirror ? -.30f : .30f, 0);
            if (veil == null) rule.color = new Color(.57f, .45f, .28f);
        }

        private void UpdateHint()
        {
            var art = InteractionPromptDevice.ConfirmGlyph;
            bool pad = InteractionPromptDevice.Current is Gamepad;
            glyph.texture = art;
            glyph.enabled = art != null;
            keyFallback.text = art != null ? "" : pad ? "A" : "左键";
        }

        private void Confirm()
        {
            if (IsOpen && !waitForOpeningRelease && Time.frameCount > openingFrame) confirmed = true;
        }

        private bool ConfirmHeld()
        {
            var module = events != null ? events.currentInputModule as InputSystemUIInputModule : null;
            return Mouse.current?.leftButton.isPressed == true || (module?.submit?.action?.IsPressed() ??
                (Gamepad.current?.buttonSouth.isPressed == true || Keyboard.current?.enterKey.isPressed == true));
        }

        private void LateUpdate()
        {
            if (!IsOpen) return;
            if (actor == null || !actor.IsAlive || party == null || party.Current != actor ||
                view == null || !view.isActiveAndEnabled || gameObject.scene != SceneManager.GetActiveScene() ||
                InteractionRoot.ForScene(gameObject.scene) == null)
            {
                Close();
                return;
            }
            UpdateHint();
            if (waitForOpeningRelease)
            {
                waitForOpeningRelease = ConfirmHeld();
                return;
            }
            // 旧地图缺少 UI 模块时仍可确认。正常地图由选中的 uGUI Button 接收重绑定后的 Submit。
            var module = events != null ? events.currentInputModule as InputSystemUIInputModule : null;
            if ((events == null || events.currentInputModule == null) && Mouse.current?.leftButton.wasPressedThisFrame == true)
                Confirm();
            if ((module?.submit?.action == null || !module.submit.action.enabled) &&
                (Gamepad.current?.buttonSouth.wasPressedThisFrame == true || Keyboard.current?.enterKey.wasPressedThisFrame == true))
                Confirm();
            if (confirmed) Close();
        }

        private void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            if (events != null && events.currentSelectedGameObject == confirm.gameObject)
                events.SetSelectedGameObject(previousSelection != null && previousSelection.activeInHierarchy ? previousSelection : null);
            canvas.gameObject.SetActive(false);
            if (hud != null) hud.SetQuickSlotsCovered(false);
            hud = null;
            if (view != null) view.SetCommerceInputCapture(this, false, true);
            else if (party != null)
            {
                party.SetInventoryCapture(this, false);
                foreach (var member in party.Characters)
                    if (member != null && member.TryGetComponent<CharacterInputHandler>(out var input))
                        input.SetInventoryCapture(this, false, true);
            }
            previousSelection = null;
            events = null;
            view = null;
            party = null;
            actor = null;
        }

        private void OnDisable() => Close();
        private void OnDestroy()
        {
            Close();
            if (canvas != null) Destroy(canvas.gameObject);
            if (font != null) Destroy(font);
        }
    }
}
