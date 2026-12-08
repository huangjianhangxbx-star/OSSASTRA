/* 地形改造专用道具配置。输入与消耗是本次验证候选，动作资产继续由角色动画校准提供。 */
using Ossastra.Characters;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Ossastra.SideView.TerrainWorkshop
{
    [CreateAssetMenu(menuName = "OSSASTRA/地形工坊/地形改造工具")]
    public sealed class TerrainToolDefinitionSO : ScriptableObject
    {
        public string toolId = "terrain.test";
        public AbilityDefinitionSO ability;
        [Min(.1f)] public float range = 3.5f;
        [Min(0)] public float minimumInterval = .25f;
        [Min(0)] public int placementUnits = 20;

        public InputAction select = Button("地形工具", "<Keyboard>/k", "<Gamepad>/leftStickPress");
        public InputAction dig = Button("挖掘", "<Keyboard>/g", "<Gamepad>/rightStickPress");
        public InputAction place = Button("铺放", "<Keyboard>/h", "<Gamepad>/dpad/up");
        public InputAction gamepadAim = new InputAction("地形工具瞄准", InputActionType.Value,
            "<Gamepad>/rightStick", expectedControlType: "Vector2");

        private static InputAction Button(string name, string keyboard, string gamepad)
        {
            var action = new InputAction(name, InputActionType.Button, keyboard);
            action.AddBinding(gamepad);
            return action;
        }
    }
}
