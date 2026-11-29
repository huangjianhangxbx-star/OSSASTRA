# 芙蕾茜娅交互立绘

从现有横版标题进入玩法地图。非战斗时让两位角色站在同一侧并靠近，看到「伙伴交互」提示后按 **J**。无论当前控制谁，都会打开芙蕾茜娅的主页。普通世界交互沿用 **W**。对话可以点按钮，也可以用当前普通交互键继续。**Esc** 先退出子页，再关闭主页。

对话按发言节点显示说话者，左侧固定显示芙蕾茜娅。进入商店后沿用三列交易和既有账本，保留动态模糊；返回主页后恢复立绘。

在 Unity 直接对正式地图点 Play，也可以按 **J** 调试。直跑时的背包改动、对话选择和交易只在本次 Play 生效。正式档继续从标题进入。

## 调整取景

选择 `Assets/OSSASTRA/SideView/Resources/Commerce/FreyciaInteractionPortrait.asset`。在 Inspector 调整屏幕锚点、裁剪区域位置、裁剪范围、立绘偏移与缩放。打开互动时可以直接看到调整效果。确认后在 Unity 保存对应的资产。背景模糊、降采样倍数、压暗和淡入淡出也在这份 Profile。

换素材时更新 `FreyciaInteractionGraphic.prefab` 的 SkeletonData 或将 Profile 指向新的 SkeletonGraphic。保留 Linear，并使用 Straight Alpha 的 Spine Canvas 材质。当前 `animation` 片段没有关键帧，所以显示导出的静止姿势。完成分件与动画后，更新导出即可沿用同一界面。

个人店配置引用原有 `sample-florecia` 和 `companion`；店铺实例保持 `merchant:florecia-personal`，没有额外初授钱币或物品。
