/* 编辑当前地图的改造范围、保护来源、地下用料及雷达。所有作者权限记录由原有地图保存流程持久化。 */
using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using SideViewCharacter = Ossastra.Characters.CharacterRoot;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private enum ModificationBrush { Inspect, Bounds, Breakable, Protection, Cells, Interest }
        private static readonly string[] ModificationBrushNames = { "检查", "框地图", "画可挖区", "画保护区", "调整单格", "定兴趣点" };
        private static readonly RectInt[] ContactTemplates =
        {
            new RectInt(-1, -1, 3, 2), new RectInt(-1, -2, 3, 2),
            new RectInt(-1, 0, 3, 2), new RectInt(-2, -1, 2, 3), new RectInt(0, -1, 2, 3)
        };
        private ModificationBrush modificationBrush;
        private bool showModificationGuides = true, editInterior, editInterests;
        private int modificationControl, maskNumber = 15, shellIndex;
        private TerrainPoint? modificationStart, modificationEnd, modificationCell;
        private string protectionId, interestId;

        private void DrawModificationPanel()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                DrawModificationRun();
                return;
            }
            var config = map.modification ?? new TerrainModificationConfig();
            using var writable = new EditorGUI.DisabledScope(!CanEdit || root.frozen);
            EditorGUI.BeginChangeCheck();
            bool enabled = EditorGUILayout.ToggleLeft("允许在此地图改造地块", config.enabled);
            var boundary = config.bounds;
            int width = config.boundaryWidth;
            if (enabled)
            {
                boundary = EditorGUILayout.RectIntField("有效地图范围（格）", config.bounds);
                width = EditorGUILayout.IntSlider("边界保留厚度（格）", config.boundaryWidth, 0, 8);
            }
            if (EditorGUI.EndChangeCheck())
                EditModification("设置地图改造范围", () =>
                {
                    map.modification = config;
                    config.enabled = enabled;
                    if (enabled && string.IsNullOrWhiteSpace(config.id)) config.id = Guid.NewGuid().ToString("N");
                    config.bounds = boundary.width > 0 && boundary.height > 0 ? boundary : DefaultModificationBounds();
                    config.boundaryWidth = width;
                });
            if (!enabled) return;

            EditorGUILayout.LabelField(map.name + " · 作者地图", EditorStyles.miniBoldLabel);
            modificationBrush = (ModificationBrush)GUILayout.Toolbar((int)modificationBrush, ModificationBrushNames);
            showModificationGuides = EditorGUILayout.ToggleLeft("在 Scene 显示改造范围和接触点", showModificationGuides);
            EditorGUILayout.HelpBox(ModificationBrushHint(), MessageType.None);
            DrawModificationCell(config);

            DrawProtectionSources(config);
            editInterior = EditorGUILayout.Foldout(editInterior, "地下材质与外壳显露", true);
            if (editInterior) DrawModificationInterior(config);
            editInterests = EditorGUILayout.Foldout(editInterests, "雷达兴趣点", true);
            if (editInterests) DrawInterestPoints(config);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("试玩配置", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            var nextKit = (TerrainKit)EditorGUILayout.ObjectField("放置套件", map.Kit(config.placementKit),
                typeof(TerrainKit), false);
            if (EditorGUI.EndChangeCheck())
                EditModification("改变放置套件", () =>
                {
                    if (nextKit == null) config.placementKit = null;
                    else if (map.kits.Contains(nextKit)) config.placementKit = nextKit.Id;
                    else status = "放置套件必须属于当前地图。";
                });
            DrawModificationTool(config);
        }

        private void DrawModificationTool(TerrainModificationConfig config)
        {
            var component = root != null ? root.GetComponent<TerrainModificationTool>() : null;
            var definition = (TerrainToolDefinitionSO)EditorGUILayout.ObjectField("场景专用工具", component != null ? component.tool : null,
                typeof(TerrainToolDefinitionSO), false);
            if (definition != null && (component == null || component.tool != definition))
                Guard(() => BindModificationTool(config, definition));
            if (component == null)
                GUILayout.Label("选择带已有角色动作的工具资产，即可在当前场景启用试玩。", EditorStyles.wordWrappedMiniLabel);
            else
            {
                if (definition == null && component.tool != null)
                {
                    Undo.RecordObject(component, "移除场景专用工具");
                    component.tool = null;
                    EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
                }
                if (definition != null && definition.toolId != config.toolId && GUILayout.Button("让本地图使用这个工具"))
                    EditModification("连接当前地图与工具", () => config.toolId = definition.toolId);
            }
        }

        private void BindModificationTool(TerrainModificationConfig config, TerrainToolDefinitionSO definition)
        {
            if (!CanEdit || root.frozen) return;
            if (string.IsNullOrWhiteSpace(definition.toolId) || definition.ability == null)
                throw new InvalidOperationException("工具资产需要唯一标识和现有动作定义。");
            var scene = root.gameObject.scene;
            var actors = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<SideViewCharacter>(true))
                .Where(actor => actor.GetComponent<Ossastra.Characters.CharacterInputHandler>() != null).ToArray();
            var camera = Camera.main;
            if (camera == null || camera.gameObject.scene != scene || actors.Length == 0)
                throw new InvalidOperationException("当前场景需要真实横版相机及角色才能接入工具。");
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("连接地块改造工具");
            var runtime = root.GetComponent<RuntimeTerrainStudy>();
            if (runtime == null) runtime = Undo.AddComponent<RuntimeTerrainStudy>(root.gameObject);
            Undo.RecordObject(runtime, "连接改造地图");
            runtime.workshop = root;
            runtime.showControls = false;
            var tool = root.GetComponent<TerrainModificationTool>();
            if (tool == null) tool = Undo.AddComponent<TerrainModificationTool>(root.gameObject);
            Undo.RecordObject(tool, "配置当前场景工具");
            tool.terrain = runtime;
            if (tool.tool != definition) tool.actorAbilities = Array.Empty<TerrainToolActorAbility>();
            tool.tool = definition;
            tool.viewCamera = camera;
            tool.actors = actors;
            var radar = root.GetComponent<TerrainModificationRadar>();
            if (radar == null) radar = Undo.AddComponent<TerrainModificationRadar>(root.gameObject);
            Undo.RecordObject(radar, "连接改造雷达");
            radar.terrain = runtime;
            radar.actors = actors;
            EditModification("连接本地图与专用工具", () => config.toolId = definition.toolId);
            EditorSceneManager.MarkSceneDirty(scene);
            Undo.CollapseUndoOperations(group);
        }

        private string ModificationBrushHint() => modificationBrush switch
        {
            ModificationBrush.Bounds => "在 Scene 拖框设置有效地图范围。",
            ModificationBrush.Breakable => "拖框授予挖掘资格。按住 Shift 可把框内单格标为不可挖。",
            ModificationBrush.Protection => "选中一个保护来源后拖框。独立保护记地图位置，物件保护记相对接触点的位置。",
            ModificationBrush.Cells => "点选或拖框调整格子。所选保护来源使用加减覆盖。未选来源时调整挖掘资格。Shift 用于擦除。",
            ModificationBrush.Interest => "先在雷达兴趣点中选一项，再点 Scene 指定位置。",
            _ => "在 Scene 点一格，查看是否可挖及所有保护来源。"
        };

        private void DrawModificationCell(TerrainModificationConfig config)
        {
            if (!modificationCell.HasValue) return;
            var cell = modificationCell.Value;
            var sources = config.protections.Where(source => source != null && (source.blockDig || source.blockPlace) &&
                source.Covers(cell, source.IsObject ? TerrainProtectionAnchor.Resolve(root, source.objectId) : source.anchor)).ToArray();
            string dig = !config.Includes(cell) ? "地图外" : config.OnBoundary(cell) ? "地图边界保护" :
                !map.Read().TryGetKit(cell, out _) ? "空气" : sources.Any(source => source.blockDig) ? "硬保护" :
                config.IsBreakable(cell) ? "有挖掘资格" : "未授予挖掘资格";
            EditorGUILayout.LabelField($"所选格（{cell.x}, {cell.y}） · {dig}");
            foreach (var source in sources)
                EditorGUILayout.LabelField(source.label + " · " + (source.blockDig ? "禁挖 " : "") + (source.blockPlace ? "禁放" : ""),
                    EditorStyles.miniLabel);
        }

        private TerrainProtectionSource ActiveProtection(TerrainModificationConfig config) =>
            config.protections.FirstOrDefault(source => source != null && source.id == protectionId);

        private void DrawProtectionSources(TerrainModificationConfig config)
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("保护来源", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("新建独立保护区")) AddProtection(config, null);
                var selected = Selection.activeGameObject;
                bool canBind = IsProtectionObject(selected);
                using (new EditorGUI.DisabledScope(!canBind))
                    if (GUILayout.Button("从 Scene 选中物件建立保护")) AddProtection(config, selected);
            }
            foreach (var source in config.protections.Where(source => source != null))
            {
                string prefix = source.IsObject ? "物件 · " : "区域 · ";
                bool selected = source.id == protectionId;
                if (GUILayout.Toggle(selected, prefix + source.label, EditorStyles.miniButton) != selected)
                {
                    protectionId = selected ? null : source.id;
                    SceneView.RepaintAll();
                }
            }
            var active = ActiveProtection(config);
            if (active == null) return;
            using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            var anchor = active.IsObject ? TerrainProtectionAnchor.Find(root, active.objectId) : null;
            if (active.IsObject && anchor == null)
                EditorGUILayout.HelpBox("场景里的关联物件已移除或标识重复。此来源暂不生效。", MessageType.Warning);
            else if (anchor != null)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(anchor.name + " · 接触点随物件移动");
                    if (GUILayout.Button("定位物件", GUILayout.ExpandWidth(false)))
                    {
                        Selection.activeGameObject = anchor.gameObject;
                        EditorGUIUtility.PingObject(anchor.gameObject);
                    }
                }
                var offset = EditorGUILayout.Vector2Field("接触点偏移（物件局部）", anchor.contactOffset);
                if (offset != anchor.contactOffset)
                {
                    Undo.RecordObject(anchor, "调整保护接触点");
                    anchor.contactOffset = offset;
                    EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
                    SceneView.RepaintAll();
                }
            }
            EditorGUI.BeginChangeCheck();
            string label = EditorGUILayout.DelayedTextField("名称", active.label);
            var area = EditorGUILayout.RectIntField(active.IsObject ? "相对接触点范围（格）" : "地图范围（格）", active.area);
            int padding = EditorGUILayout.IntSlider("周围加宽（格）", active.padding, 0, 6);
            bool dig = EditorGUILayout.ToggleLeft("禁止挖掘", active.blockDig);
            bool place = EditorGUILayout.ToggleLeft("禁止放置", active.blockPlace);
            var direction = active.direction;
            if (active.IsObject)
                direction = (TerrainProtectionDirection)EditorGUILayout.Popup("接触模板", (int)direction,
                    new[] { "自定义", "接地", "悬挂", "左侧墙", "右侧墙" });
            if (EditorGUI.EndChangeCheck())
                EditModification("编辑保护来源", () =>
                {
                    active.label = label;
                    active.area = direction != active.direction && direction != TerrainProtectionDirection.Custom
                        ? ContactTemplates[(int)direction] : area;
                    active.direction = direction;
                    active.padding = padding;
                    active.blockDig = dig;
                    active.blockPlace = place;
                });
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("在 Scene 重新框范围")) modificationBrush = ModificationBrush.Protection;
                if (GUILayout.Button("移除此保护来源"))
                    EditModification("移除保护来源", () => { config.protections.Remove(active); protectionId = null; });
            }
        }

        private bool IsProtectionObject(GameObject candidate)
        {
            if (root == null || candidate == null || candidate.scene != root.gameObject.scene || candidate == root.gameObject) return false;
            var baked = root.transform.Find(TerrainWorkshopBake.OutputName);
            return baked == null || !candidate.transform.IsChildOf(baked);
        }

        private void AddProtection(TerrainModificationConfig config, GameObject candidate)
        {
            TerrainProtectionAnchor anchor = null;
            if (candidate != null)
            {
                anchor = candidate.GetComponent<TerrainProtectionAnchor>();
                if (anchor == null) anchor = Undo.AddComponent<TerrainProtectionAnchor>(candidate);
                if (string.IsNullOrWhiteSpace(anchor.id) || TerrainProtectionAnchor.Find(root, anchor.id) != anchor)
                {
                    Undo.RecordObject(anchor, "登记保护物件");
                    anchor.id = Guid.NewGuid().ToString("N");
                    EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
                }
            }
            var entry = new TerrainProtectionSource
            {
                label = candidate != null ? candidate.name : "独立保护区",
                objectId = anchor != null ? anchor.id : null,
                anchor = anchor != null ? anchor.Cell(root) : default,
                direction = anchor != null ? TerrainProtectionDirection.Ground : TerrainProtectionDirection.Custom,
                area = anchor != null ? ContactTemplates[1] : default
            };
            EditModification("新建保护来源", () => config.protections.Add(entry));
            protectionId = entry.id;
            modificationBrush = ModificationBrush.Protection;
        }

        private void DrawInterestPoints(TerrainModificationConfig config)
        {
            foreach (var point in config.interests.Where(point => point != null))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    bool selected = point.id == interestId;
                    if (GUILayout.Toggle(selected, $"{point.category} · {point.label}", EditorStyles.miniButton) != selected)
                    {
                        interestId = selected ? null : point.id;
                        SceneView.RepaintAll();
                    }
                    if (GUILayout.Button("移除", GUILayout.Width(48)))
                    {
                        EditModification("移除兴趣点", () => config.interests.Remove(point));
                        return;
                    }
                }
                if (point.id != interestId) continue;
                EditorGUI.BeginChangeCheck();
                string label = EditorGUILayout.DelayedTextField("显示名称", point.label);
                string category = EditorGUILayout.DelayedTextField("雷达类别", point.category);
                var cell = EditorGUILayout.Vector2IntField("地图坐标（格）", new Vector2Int(point.point.x, point.point.y));
                bool active = EditorGUILayout.ToggleLeft("开始时启用", point.active);
                if (EditorGUI.EndChangeCheck())
                    EditModification("编辑兴趣点", () =>
                    {
                        point.label = label;
                        point.category = category;
                        point.point = new TerrainPoint(cell.x, cell.y);
                        point.active = active;
                    });
                if (GUILayout.Button("在 Scene 重设位置")) modificationBrush = ModificationBrush.Interest;
            }
            if (GUILayout.Button("新建兴趣点"))
            {
                var point = new TerrainInterestPoint { point = modificationCell ?? default };
                EditModification("新建兴趣点", () => config.interests.Add(point));
                interestId = point.id;
                modificationBrush = ModificationBrush.Interest;
            }
        }

        private RectInt DefaultModificationBounds()
        {
            var tiles = map.Read().Tiles.Select(entry => entry.point).ToArray();
            if (tiles.Length == 0) return new RectInt(-12, -8, 24, 18);
            return ModificationRectangle(new TerrainPoint(tiles.Min(p => p.x) - 1, tiles.Min(p => p.y) - 1),
                new TerrainPoint(tiles.Max(p => p.x) + 1, tiles.Max(p => p.y) + 1));
        }

        private void EditModification(string label, Action apply)
        {
            if (!CanEdit || root.frozen) return;
            Undo.RecordObject(map, label);
            apply();
            EditorUtility.SetDirty(map);
            action = label;
            Repaint();
            SceneView.RepaintAll();
        }
    }
}
