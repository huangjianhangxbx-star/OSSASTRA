using System;
using System.Collections.Generic;
using Ossastra.Characters;
using UnityEngine;
using UnityEngine.UI;
using Actor = Ossastra.Characters.CharacterRoot;

namespace Ossastra.UI.GameMenu
{
    // 只列本轮可操作的队伍及角色设置。菜单选择角色不会移交世界输入。
    internal sealed class MenuGameplayDebug
    {
        private readonly MenuPageBuilder view;
        private readonly ScrollArea list;
        private readonly Func<CharacterControlCoordinator> party;
        private readonly MenuCharacterPresentationProfile profile;
        private readonly List<Action> refresh = new();
        private Actor target;

        internal MenuGameplayDebug(MenuPageBuilder view, Func<CharacterControlCoordinator> party,
            MenuCharacterPresentationProfile profile)
        {
            this.view = view;
            this.party = party;
            this.profile = profile;
            view.BandLabel(view.Body, "队伍与移动能力", 168, 161, 1440);
            list = view.Scroll(view.Body, "Gameplay options", 168, 226, 1440, 666);
            Add("同行关系", () => party() == null ? "队伍未就绪" : party().CompanionFollows ? "相随" : "分离",
                () => { var p = party(); if (p != null) p.CompanionFollows = !p.CompanionFollows; });
            Add("能力调试对象", TargetLabel, NextActor);
            AddAbility("钩锁拉近", SideViewMobilityOption.Grapple);
            AddAbility("空中再次跳跃", SideViewMobilityOption.AirJump);
            AddAbility("按住跑步", SideViewMobilityOption.Sprint);
            AddAbility("跑步上墙", SideViewMobilityOption.WallRun);
            AddAbility("贴墙缓降", SideViewMobilityOption.WallSlide);
            AddAbility("蹬墙跳", SideViewMobilityOption.WallJump);
        }

        private string TargetLabel()
        {
            if (target == null) return "无可用角色";
            if (profile != null && target.ActorId == profile.protagonistActorId) return "主角";
            if (profile != null && target.ActorId == profile.partnerActorId) return "芙蕾茜娅";
            return target.Definition != null ? target.Definition.displayName : target.name;
        }

        private void NextActor()
        {
            var members = party()?.Characters;
            if (members == null || members.Count == 0) return;
            int current = -1;
            for (int i = 0; i < members.Count; i++)
                if (members[i] == target) current = i;
            for (int i = 1; i <= members.Count; i++)
            {
                var candidate = members[(current + i) % members.Count];
                if (candidate == null) continue;
                target = candidate;
                break;
            }
        }

        private void AddAbility(string label, SideViewMobilityOption option)
        {
            bool air = option == SideViewMobilityOption.AirJump;
            Add(label, () =>
            {
                if (target == null) return "无可用角色";
                int value = SideViewMobilityOptions.Read(target, option);
                if (air) return value == 1 ? "缓降" : value == 2 ? "二段跳" : "关闭";
                string state = value == 0 ? "关闭" : "开启";
                if (option == SideViewMobilityOption.WallRun && SideViewMobilityOptions.Read(target, SideViewMobilityOption.Sprint) == 0)
                    state += "（需要开启跑步）";
                return state;
            }, () =>
            {
                if (target == null) return;
                int next = (SideViewMobilityOptions.Read(target, option) + 1) % (air ? 3 : 2);
                SideViewMobilityOptions.Set(target, option, next);
            });
        }

        private void Add(string label, Func<string> value, Action change)
        {
            const float height = 80;
            var row = MenuPageBuilder.Box(list.Content, label, 0, 0, list.Width, height);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = height;
            MenuPageBuilder.Image(row, MenuPageBuilder.Row, true);
            view.Label(row, "设置", label, 26, 0, 560, height, 28);
            var result = view.Label(row, "当前选项", "", 596, 0, list.Width - 634, height, 28,
                MenuPageBuilder.Cyan, TextAnchor.MiddleRight);
            refresh.Add(() => result.text = value());
            void Toggle() { change(); Refresh(); }
            var focus = view.Button(row, null, Toggle, list.Scroll);
            row.GetComponent<MenuPagePointer>().Clicked = () => { focus(); Toggle(); };
        }

        internal void Refresh()
        {
            if (target == null) target = party()?.Current;
            foreach (var update in refresh) update();
        }
    }
}
