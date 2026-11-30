/*
 * 脚本：GameMenuAudioFocusAdapter
 * 功能：用主菜单整会话状态驱动可选的听觉隔离作用域。
 * 边界：只读取 IsOpen 和 Closed；页签、详情转场与声音设置的显隐不分割会话。
 */
using Ossastra.UI.GameMenu;
using UnityEngine;

namespace Ossastra.Audio
{
    [DefaultExecutionOrder(100), DisallowMultipleComponent, AddComponentMenu("OSSASTRA/音频/主菜单听觉隔离绑定")]
    public sealed class GameMenuAudioFocusAdapter : MonoBehaviour
    {
        [Header("整会话状态")]
        [SerializeField, Tooltip("主菜单的持久 owner。读取逻辑 IsOpen 状态，声音设置期间仍沿用同一次申请。")]
        private GameMenuRoot menu;
        [SerializeField, Tooltip("跟随此主菜单状态的听觉隔离作用域。禁用或移除任一模块会退出效果。")]
        private AudioFocusScope scope;

        private GameMenuRoot observedMenu;
        private AudioFocusScope drivenScope;

        private void Reset()
        {
            menu = GetComponent<GameMenuRoot>();
            scope = GetComponent<AudioFocusScope>();
        }

        private void OnEnable() => Synchronize();

        private void Update() => Synchronize();

        private void OnDisable()
        {
            if (observedMenu != null) observedMenu.Closed -= OnMenuClosed;
            observedMenu = null;
            ReleaseScope();
        }

        private void Synchronize()
        {
            if (observedMenu != menu)
            {
                if (observedMenu != null) observedMenu.Closed -= OnMenuClosed;
                observedMenu = menu;
                if (observedMenu != null) observedMenu.Closed += OnMenuClosed;
            }

            if (drivenScope != scope)
            {
                ReleaseScope();
                drivenScope = scope;
            }

            if (drivenScope != null)
                drivenScope.SetScopeActive(observedMenu != null && observedMenu.IsOpen);
        }

        private void OnMenuClosed()
        {
            if (drivenScope != null) drivenScope.SetScopeActive(false);
        }

        private void ReleaseScope()
        {
            OnMenuClosed();
            drivenScope = null;
        }
    }
}
