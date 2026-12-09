using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

namespace Ossastra.Interaction
{
    // HUD 观察真实输入，不启用或消费任何动作。手柄静置时的摇杆漂移不切换键帽。
    internal static class InteractionPromptDevice
    {
        private static InputDevice lastDevice;
        private static Texture2D arrowKey, leftStickUp, confirmA, leftMouse;

        public static InputDevice Current
        {
            get
            {
                if (lastDevice != null && lastDevice.added && lastDevice.enabled) return lastDevice;
                return Keyboard.current != null ? Keyboard.current : (InputDevice)Gamepad.current ?? Mouse.current;
            }
        }

        public static Texture2D ConfirmGlyph => Current is Gamepad
            ? Load(ref confirmA, "ConfirmA") : Load(ref leftMouse, "MouseLeft");
        public static Texture2D ArrowKey => Load(ref arrowKey, "UpArrow");
        public static Texture2D LeftStickUp => Load(ref leftStickUp, "LeftStickUp");

        private static Texture2D Load(ref Texture2D texture, string name)
        {
            if (texture == null) texture = Resources.Load<Texture2D>("InteractionGlyphs/" + name);
            return texture;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            lastDevice = null;
            InputSystem.onEvent -= Observe;
            InputSystem.onEvent += Observe;
        }

        private static void Observe(InputEventPtr input, InputDevice device)
        {
            if (device == lastDevice || InputState.currentUpdateType == InputUpdateType.Editor ||
                (input.type != StateEvent.Type && input.type != DeltaStateEvent.Type)) return;
            if (!(device is Keyboard || device is Gamepad || device is Mouse)) return;

            // 重新聚焦和窗口同步也会提交绝对鼠标坐标。只有相对位移、滚轮和按下才代表操作。
            if (device is Mouse mouse &&
                (mouse.delta.ReadValueFromEvent(input, out var delta) && delta.sqrMagnitude >= 1f ||
                 mouse.scroll.ReadValueFromEvent(input, out var scroll) && scroll.sqrMagnitude > 0f))
            {
                lastDevice = device;
                return;
            }
            if (device is Gamepad pad && (MovedStick(pad.leftStick, input) || MovedStick(pad.rightStick, input)))
            {
                lastDevice = device;
                return;
            }
            foreach (var control in input.EnumerateChangedControls(device, magnitudeThreshold: InputSystem.settings.defaultButtonPressPoint))
                if (control is ButtonControl button && !button.isPressed)
                {
                    lastDevice = device;
                    return;
                }
        }

        private static bool MovedStick(StickControl stick, InputEventPtr input)
        {
            // onEvent 先于状态更新；静置时连续上报相同状态不会抢回手柄图样。
            return stick.ReadValueFromEvent(input, out var value) && value.sqrMagnitude >= .25f * .25f &&
                   (value - stick.ReadValue()).sqrMagnitude >= .025f * .025f;
        }
    }
}
