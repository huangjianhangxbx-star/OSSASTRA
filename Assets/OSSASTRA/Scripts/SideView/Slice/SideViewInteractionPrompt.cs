/*
 * 显示交互仲裁选定的目标、伙伴提示和实际按键，不读取或消费玩法输入。
 */
using Ossastra.Inventory;
using Ossastra.Interaction;
using Ossastra.UI.GameMenu;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;
using static Ossastra.SideView.Slice.SlicePresentation;

namespace Ossastra.SideView.Slice
{
    [DisallowMultipleComponent]
    public sealed class SideViewInteractionPrompt : MonoBehaviour
    {
        [SerializeField] private InventoryInteraction source;
        [SerializeField] private Camera worldCamera;
        [SerializeField] private GameMenuTheme theme;
        [SerializeField, Min(0)] private float worldHeight = .85f;
        private RectTransform canvas;
        private PromptRow worldPrompt, partnerPrompt;
        private Text resultText;
        public InteractionRoot Root => source != null ? source.Root : null;

        private sealed class PromptRow
        {
            public RectTransform Rect;
            public CanvasGroup Opacity;
            public RawImage Glyph, Arrow;
            public Text Description, Key;
        }

        public bool IsConfigured => source != null && worldCamera != null &&
            source.gameObject.scene == gameObject.scene && worldCamera.gameObject.scene == gameObject.scene;

        public void Configure(InventoryInteraction interaction, Camera camera, GameMenuTheme referenceTheme = null)
        {
            source = interaction;
            worldCamera = camera;
            theme = referenceTheme;
        }

        private void Start()
        {
            if (!IsConfigured) { enabled = false; return; }
            var font = theme != null ? theme.Font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            canvas = Canvas(transform, "场景交互提示 Canvas", 120, false);
            worldPrompt = CreateRow("当前目标提示", font);
            partnerPrompt = CreateRow("伙伴交互提示", font);
            resultText = Label(canvas, "交互结果", new Rect(0, 0, 1000, 70), "", 30, font, TextColor);
            var resultRect = resultText.rectTransform;
            resultRect.anchorMin = resultRect.anchorMax = resultRect.pivot = new Vector2(.5f, .5f);
            resultRect.anchoredPosition = new Vector2(0, -202);
            Shadow(resultText);
        }

        private PromptRow CreateRow(string name, Font font)
        {
            var row = Node(canvas, name, new Rect(0, 0, 320, 50));
            row.anchorMin = row.anchorMax = Vector2.zero;
            row.pivot = new Vector2(0, .5f);
            Image(row, "暗底", new Rect(-34, -20, 295, 95), new Color(0, 0, 0, .50f), "TalkGlow").enabled =
                Art("TalkGlow") != null;
            var result = new PromptRow
            {
                Rect = row,
                Opacity = row.gameObject.AddComponent<CanvasGroup>(),
                Glyph = Image(row, "键帽", new Rect(0, 3, 45, 45), Color.white),
                Arrow = ArtImage(row, "推杆方向", new Rect(30, 1, 24, 24), Color.white, "DpadUp"),
                Key = Label(row, "绑定", new Rect(0, 0, 54, 50), "", 23, font, TextColor),
                Description = Label(row, "动作", new Rect(58, 0, 262, 50), "", 30, font, TextColor, TextAnchor.MiddleLeft)
            };
            Shadow(result.Key);
            Shadow(result.Description);
            Hide(result);
            return result;
        }

        private void LateUpdate()
        {
            if (worldPrompt == null) return;
            var root = Root;
            resultText.text = root != null ? root.FeedbackMessage ?? "" : "";
            bool hasWorld = IsConfigured && root != null && root.TryGetFocus(out var primary) &&
                Show(worldPrompt, primary, root.PromptAction, root.PromptDirectionalAction, false);
            bool hasPartner = IsConfigured && root != null && root.TryGetPartnerFocus(out var partner) &&
                Show(partnerPrompt, partner, root.PartnerPromptAction, null, true);
            if (!hasWorld) Hide(worldPrompt);
            if (!hasPartner) Hide(partnerPrompt);
            if (!hasWorld || !hasPartner) return;

            Vector2 separation = partnerPrompt.Rect.anchoredPosition - worldPrompt.Rect.anchoredPosition;
            if (Mathf.Abs(separation.x) < 270f && Mathf.Abs(separation.y) < 56f)
                partnerPrompt.Rect.anchoredPosition += Vector2.up * (56f - separation.y);
        }

        private bool Show(PromptRow row, InteractionCandidate focus, InputAction action, InputAction direction, bool useKeyboardFallback)
        {
            var anchor = focus.UseLegacyPromptHeight ? focus.WorldAnchor + Vector3.up * worldHeight : focus.WorldAnchor;
            var point = worldCamera.WorldToScreenPoint(anchor);
            if (point.z <= 0 || !worldCamera.pixelRect.Contains(new Vector2(point.x, point.y)) ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, point, null, out var local))
                return false;

            var device = FindDevice(Root);
            string binding = BindingLabel(action, device, out string art);
            bool stickUp = false;
            if (device is Gamepad && direction != null)
                binding = DirectionalLabel(direction, device, out art, out stickUp);
            if (string.IsNullOrEmpty(binding) && useKeyboardFallback && device is Gamepad)
                binding = BindingLabel(action, Keyboard.current, out art);
            if (string.IsNullOrEmpty(binding)) return false;

            row.Glyph.texture = string.IsNullOrEmpty(art) ? null : Art(art);
            row.Glyph.enabled = row.Glyph.texture != null;
            row.Arrow.enabled = stickUp && row.Arrow.texture != null;
            row.Key.enabled = !row.Glyph.enabled;
            row.Key.text = binding;
            row.Description.text = focus.Text;
            row.Rect.anchoredPosition = local - canvas.rect.min - new Vector2(54, 0);
            if (!row.Rect.gameObject.activeSelf) row.Rect.gameObject.SetActive(true);
            row.Opacity.alpha = Mathf.MoveTowards(row.Opacity.alpha, 1f, Time.unscaledDeltaTime / .14f);
            return true;
        }

        private void OnDisable()
        {
            Hide(worldPrompt);
            Hide(partnerPrompt);
            if (resultText != null) resultText.text = "";
        }

        private static void Hide(PromptRow row)
        {
            if (row == null) return;
            row.Opacity.alpha = 0;
            row.Rect.gameObject.SetActive(false);
        }

        private static InputDevice FindDevice(InteractionRoot interaction)
        {
            var inputs = interaction.Coordinator.InputSources;
            var device = InputSystem.GetDeviceById(inputs.MoveDeviceId) ?? InputSystem.GetDeviceById(inputs.AimDeviceId);
            if (device is Gamepad || device is Keyboard) return device;
            return Keyboard.current != null ? Keyboard.current : (InputDevice)Gamepad.current;
        }

        private static string BindingLabel(InputAction action, InputDevice device, out string art)
        {
            art = null;
            if (action == null || device == null) return null;
            for (int i = 0; i < action.bindings.Count; i++)
            {
                var binding = action.bindings[i];
                if (binding.isComposite || binding.isPartOfComposite || string.IsNullOrEmpty(binding.effectivePath)) continue;
                var control = InputControlPath.TryFindControl<InputControl>(device, binding.effectivePath);
                if (control == null) continue;
                art = control.name switch
                {
                    "w" => "W",
                    "f" => "F",
                    "buttonSouth" => "A",
                    "buttonEast" => "B",
                    _ => null
                };
                return action.GetBindingDisplayString(i, InputBinding.DisplayStringOptions.DontIncludeInteractions);
            }
            return null;
        }

        private static string DirectionalLabel(InputAction action, InputDevice device, out string art, out bool stickUp)
        {
            art = null;
            stickUp = false;
            foreach (var binding in action.bindings)
            {
                if (binding.isComposite || binding.isPartOfComposite || string.IsNullOrEmpty(binding.effectivePath)) continue;
                var direction = InputControlPath.TryFindControl<InputControl<Vector2>>(device, binding.effectivePath);
                if (direction == null) continue;
                if (direction is StickControl stick && stick == ((Gamepad)device).leftStick)
                {
                    art = "LeftStickUp";
                    stickUp = true;
                }
                if (direction is DpadControl) art = "DpadUp";
                return direction.name == "leftStick" ? "LS ↑" : direction.shortDisplayName + " ↑";
            }
            return null;
        }
    }
}
