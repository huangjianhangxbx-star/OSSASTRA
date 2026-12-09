/*
 * 显示场景物件的交互按键与结果，同行伙伴不显示头顶提示。
 */
using Ossastra.Characters;
using Ossastra.Commerce.Runtime;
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
        private PromptRow worldPrompt, pickupPrompt;
        private Text resultText;
        public InteractionRoot Root => source != null ? source.Root : null;

        private sealed class PromptRow
        {
            public RectTransform Rect;
            public CanvasGroup Opacity;
            public RawImage Glyph;
            public Text Description, Key;
            public string ActionText;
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
            pickupPrompt = CreatePickupPrompt(font);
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
                Key = Label(row, "绑定", new Rect(0, 0, 54, 50), "", 23, font, TextColor),
                Description = Label(row, "动作", new Rect(58, 0, 262, 50), "", 30, font, TextColor, TextAnchor.MiddleLeft)
            };
            Shadow(result.Key);
            Shadow(result.Description);
            Hide(result);
            return result;
        }

        private PromptRow CreatePickupPrompt(Font font)
        {
            var row = Node(canvas, "拾取操作提示", new Rect(0, 0, 440, 114));
            row.anchorMin = row.anchorMax = Vector2.zero;
            row.pivot = new Vector2(.5f, 0);
            var prompt = new PromptRow
            {
                Rect = row,
                Opacity = row.gameObject.AddComponent<CanvasGroup>(),
                Description = Label(row, "操作说明", new Rect(0, 0, 440, 46), "", 32, font, TextColor),
                Glyph = Image(row, "键帽", new Rect(188, 50, 64, 64), Color.white),
                Key = Label(row, "绑定", new Rect(0, 50, 440, 64), "", 42, font, TextColor)
            };
            prompt.Description.resizeTextForBestFit = true;
            prompt.Description.resizeTextMinSize = 19;
            prompt.Description.resizeTextMaxSize = 32;
            prompt.Description.supportRichText = false;
            Shadow(prompt.Description);
            Shadow(prompt.Key);
            Hide(prompt);
            return prompt;
        }

        private void LateUpdate()
        {
            if (worldPrompt == null) return;
            var root = Root;
            resultText.text = root != null ? root.FeedbackMessage ?? "" : "";
            PromptRow visible = null;
            if (IsConfigured && root != null && root.TryGetFocus(out var primary) && !IsPartyShop(primary, root.Coordinator))
            {
                var row = primary.Priority == InteractionPriority.FixedPickup ? pickupPrompt : worldPrompt;
                if (Show(row, primary, root.PromptAction, root.PromptDirectionalAction)) visible = row;
            }
            if (visible != worldPrompt) Hide(worldPrompt);
            if (visible != pickupPrompt) Hide(pickupPrompt);
        }

        private static bool IsPartyShop(InteractionCandidate focus, CharacterControlCoordinator party)
        {
            if (!(focus.Target is MerchantShop shop) || !shop.personalShop) return false;
            foreach (var member in party.Characters)
                if (member != null && member.gameObject == shop.gameObject) return true;
            return false;
        }

        private bool Show(PromptRow row, InteractionCandidate focus, InputAction action, InputAction direction)
        {
            var anchor = focus.UseLegacyPromptHeight ? focus.WorldAnchor + Vector3.up * worldHeight : focus.WorldAnchor;
            var point = worldCamera.WorldToScreenPoint(anchor);
            if (point.z <= 0 || !worldCamera.pixelRect.Contains(new Vector2(point.x, point.y)) ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, point, null, out var local))
                return false;

            var device = InteractionPromptDevice.Current;
            string binding = BindingLabel(action, device, out string art);
            if (string.IsNullOrEmpty(binding) && device is Mouse)
                binding = BindingLabel(action, Keyboard.current, out art);
            if (device is Gamepad pad && direction != null)
            {
                var stickBinding = DirectionalLabel(direction, pad, out var stickArt);
                if (!string.IsNullOrEmpty(stickBinding))
                {
                    binding = stickBinding;
                    art = stickArt;
                }
            }
            if (string.IsNullOrEmpty(binding)) return false;

            row.Glyph.texture = art switch
            {
                "UpArrow" => InteractionPromptDevice.ArrowKey,
                "LeftStickUp" => InteractionPromptDevice.LeftStickUp,
                null => null,
                _ => Art(art)
            };
            row.Glyph.enabled = row.Glyph.texture != null;
            row.Key.enabled = !row.Glyph.enabled;
            if (row == pickupPrompt)
            {
                if (art == "UpArrow") binding = "↑";
                if (row.Key.text != binding || row.ActionText != focus.Text)
                {
                    row.ActionText = focus.Text;
                    row.Description.text = art switch
                    {
                        "LeftStickUp" => "向上推左摇杆" + focus.Text,
                        "DpadUp" => "按十字键上" + focus.Text,
                        _ => "按 " + binding + " " + focus.Text
                    };
                }
                row.Rect.anchoredPosition = local - canvas.rect.min;
            }
            else
            {
                row.Description.text = focus.Text;
                row.Rect.anchoredPosition = local - canvas.rect.min - new Vector2(54, 0);
            }
            row.Key.text = binding;
            if (!row.Rect.gameObject.activeSelf) row.Rect.gameObject.SetActive(true);
            row.Opacity.alpha = Mathf.MoveTowards(row.Opacity.alpha, 1f, Time.unscaledDeltaTime / .14f);
            return true;
        }

        private void OnDisable()
        {
            Hide(worldPrompt);
            Hide(pickupPrompt);
            if (resultText != null) resultText.text = "";
        }

        private static void Hide(PromptRow row)
        {
            if (row == null || !row.Rect.gameObject.activeSelf) return;
            row.Opacity.alpha = 0;
            row.Rect.gameObject.SetActive(false);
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
                    "upArrow" => "UpArrow",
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

        private static string DirectionalLabel(InputAction action, Gamepad device, out string art)
        {
            art = null;
            foreach (var binding in action.bindings)
            {
                if (binding.isComposite || binding.isPartOfComposite || string.IsNullOrEmpty(binding.effectivePath)) continue;
                var direction = InputControlPath.TryFindControl<InputControl<Vector2>>(device, binding.effectivePath);
                if (direction == null) continue;
                if (direction is StickControl stick && stick == device.leftStick)
                    art = "LeftStickUp";
                if (direction is DpadControl) art = "DpadUp";
                return direction.name == "leftStick" ? "LS ↑" : direction.shortDisplayName + " ↑";
            }
            return null;
        }
    }
}
