/* 在既有岩洞主样板设置有限的地块改造试玩。所有作者数据和运行组件均由 Unity 原生保存。 */
using System;
using System.Linq;
using Ossastra.Characters;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using SideViewCharacter = Ossastra.Characters.CharacterRoot;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static class TerrainModificationCaveSample
    {
        private const string MapId = "cave-foreground-terrain-sample";
        private const string ToolId = "terrain.cave.trial";
        private const string InteriorTexture =
            "Assets/XingHaiHuiLang/Art/PBRDungeonCartoon_v1/Textures/DecayV3/Anime_Wall_Decayed_Albedo.png";
        private const string BlueAction = "Assets/OSSASTRA/Configs/Actions/Rozeul_Basic1.asset";
        private const string FreyciaAction = "Assets/OSSASTRA/LocalMedia/FreyciaShadow/FreyciaShadow_Basic1.asset";

        public static string Configure()
        {
            var scene = SceneManager.GetActiveScene();
            var root = TerrainWorkshopScenes.Find(scene);
            var map = root != null ? root.map : null;
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != TerrainForegroundCaveSample.ScenePath ||
                scene.isDirty || root == null || root.frozen || root.locked || map == null ||
                AssetDatabase.GetAssetPath(map) != TerrainForegroundCaveSample.MapPath || EditorUtility.IsDirty(map))
                throw new InvalidOperationException("请在已保存的原岩洞主样板接入地块改造。");
            if (map.modification?.enabled == true)
            {
                if (map.modification.id != MapId) throw new InvalidOperationException("样板已有其他改造配置。");
                return VerifySetup();
            }
            if (map.modification != null && (!string.IsNullOrEmpty(map.modification.id) ||
                map.modification.breakableAreas.Count != 0 || map.modification.protections.Count != 0 ||
                map.modification.interests.Count != 0))
                throw new InvalidOperationException("样板已有作者改造记录，请保留现有配置。");

            var texture = Required<Texture2D>(InteriorTexture);
            var blue = Required<ActionDefinitionSO>(BlueAction);
            var freycia = Required<ActionDefinitionSO>(FreyciaAction);
            var kit = map.Kit(map.Read().Tiles.First().kit);
            if (kit == null || kit.blockArt == null) throw new InvalidOperationException("原岩洞套件没有整块石料。");
            var actors = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<SideViewCharacter>(true))
                .Where(actor => actor.GetComponent<CharacterInputHandler>() != null).ToArray();
            var blueActor = actors.Single(actor => actor.name == "PlayerCharacter_BlueFiveFace_SideView");
            var freyciaActor = actors.Single(actor => actor.name == "PlayerCharacter_B_SideView");
            var camera = Camera.main;
            if (camera == null || camera.gameObject.scene != scene) throw new InvalidOperationException("原岩洞缺少游戏相机。");

            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("启用原岩洞改造试玩");
            Undo.RecordObject(map, "设置岩洞改造作者数据");
            var config = new TerrainModificationConfig
            {
                enabled = true, id = MapId, toolId = ToolId, bounds = new RectInt(-25, -10, 102, 31),
                boundaryWidth = 1, placementKit = kit.Id,
                interior = new TerrainInteriorStyle
                {
                    texture = texture, tint = new Color(.50f, .65f, .86f),
                    revealCells = 3.2f, softness = 1.6f
                }
            };
            config.breakableAreas.Add(new RectInt(3, -7, 12, 9));
            config.breakableAreas.Add(new RectInt(10, 12, 7, 4));
            config.protections.Add(new TerrainProtectionSource
            {
                label = "保留地基", area = new RectInt(6, -4, 3, 4), blockDig = true
            });
            config.protections.Add(new TerrainProtectionSource
            {
                label = "入口净空", area = new RectInt(-2, 0, 4, 3), blockDig = false, blockPlace = true
            });
            config.protections.Add(Anchor(root, "地面保护标记", "cave-floor-contact",
                new TerrainPoint(7, 0), TerrainProtectionDirection.Ground, new RectInt(-1, -2, 3, 2)));
            config.protections.Add(Anchor(root, "悬挂保护标记", "cave-ceiling-contact",
                new TerrainPoint(14, 13), TerrainProtectionDirection.Ceiling, new RectInt(0, 0, 2, 3)));
            config.interests.Add(new TerrainInterestPoint
            {
                id = "cave-buried-cache", label = "岩层补给", category = "物资", point = new TerrainPoint(4, -3)
            });
            config.interests.Add(new TerrainInterestPoint
            {
                id = "cave-hall-signal", label = "大厅信号", category = "探索", point = new TerrainPoint(20, 0)
            });
            CalibrateShell(config.interior, kit);

            map.modification = config;
            // 在原路线中添一处可跳过的小石台，让整块拐角、侧面与下方都可实测。
            map.Edit(grid =>
            {
                int changed = grid.Paint(TerrainGrid.Rectangle(new TerrainPoint(10, 0), new TerrainPoint(12, 1)), kit.Id);
                changed += grid.Paint(TerrainGrid.Rectangle(new TerrainPoint(12, 12), new TerrainPoint(15, 13)), kit.Id);
                return changed > 0;
            });

            var executor = AddConfig<TerrainToolExecutorSO>(map, "岩洞改造测试执行器");
            var blueAbility = CreateAbility(map, executor, blue, "cave-tool-blue");
            var freyciaAbility = CreateAbility(map, executor, freycia, "cave-tool-freycia");
            var definition = AddConfig<TerrainToolDefinitionSO>(map, "岩洞改造工具 · 测试");
            definition.toolId = ToolId;
            definition.ability = blueAbility;
            definition.range = 3.5f;
            definition.placementUnits = 20;
            EditorUtility.SetDirty(definition);
            var runtime = Undo.AddComponent<RuntimeTerrainStudy>(root.gameObject);
            runtime.workshop = root;
            runtime.showControls = false;
            var tool = Undo.AddComponent<TerrainModificationTool>(root.gameObject);
            tool.terrain = runtime;
            tool.tool = definition;
            tool.viewCamera = camera;
            tool.actors = new[] { blueActor, freyciaActor };
            tool.actorAbilities = new[] { new TerrainToolActorAbility { actor = freyciaActor, ability = freyciaAbility } };
            var radar = Undo.AddComponent<TerrainModificationRadar>(root.gameObject);
            radar.terrain = runtime;
            radar.actors = tool.actors;
            radar.completeOnArrival = true;

            TerrainWorkshopBake.Rebuild(root);
            EditorUtility.SetDirty(map);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssetIfDirty(map);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("岩洞主样板保存失败。");
            Undo.CollapseUndoOperations(undoGroup);
            return VerifySetup();
        }

        public static string VerifySetup()
        {
            var scene = SceneManager.GetActiveScene();
            var root = TerrainWorkshopScenes.Find(scene);
            var map = root != null ? root.map : null;
            if (scene.path != TerrainForegroundCaveSample.ScenePath || map?.modification?.id != MapId ||
                !root.TryGetComponent<RuntimeTerrainStudy>(out _) || !root.TryGetComponent<TerrainModificationTool>(out var tool) ||
                tool.tool == null || !root.TryGetComponent<TerrainModificationRadar>(out _))
                throw new InvalidOperationException("原岩洞没有可试玩的改造配置。");
            var state = new TerrainModificationState(map, _ => false, id => TerrainProtectionAnchor.Resolve(root, id));
            int sources = map.modification.ProtectionAt(new TerrainPoint(7, -1), TerrainModifyOperation.Dig,
                id => TerrainProtectionAnchor.Resolve(root, id)).Count();
            if (sources != 2 || state.Check(new TerrainPoint(3, -1), TerrainModifyOperation.Dig) != TerrainModifyReason.Allowed ||
                state.Check(new TerrainPoint(7, -1), TerrainModifyOperation.Dig) != TerrainModifyReason.Protected ||
                state.Check(new TerrainPoint(12, 12), TerrainModifyOperation.Dig) != TerrainModifyReason.Allowed)
                throw new InvalidOperationException("原样板的可挖格或独立／物件保护未配置到预期位置。");
            return $"原岩洞改造 · 保护 {map.modification.protections.Count} 个来源，兴趣点 {map.modification.interests.Count} 个，外壳标记 {map.modification.interior.shellMarks.Count} 张。";
        }

        private static TerrainProtectionSource Anchor(TerrainWorkshopRoot root, string label, string id, TerrainPoint at,
            TerrainProtectionDirection direction, RectInt area)
        {
            var marker = new GameObject(label);
            Undo.RegisterCreatedObjectUndo(marker, "新建保护接触标记");
            Undo.SetTransformParent(marker.transform, root.transform, "布置保护接触标记");
            marker.transform.localPosition = new Vector3(at.x + .5f, at.y + .5f) * TerrainScale.Cell(root.map);
            var contact = Undo.AddComponent<TerrainProtectionAnchor>(marker);
            contact.id = id;
            return new TerrainProtectionSource { label = label, objectId = id, anchor = at, direction = direction, area = area };
        }

        private static void CalibrateShell(TerrainInteriorStyle style, TerrainKit kit)
        {
            var whole = kit.blockArt;
            var surface = whole.UV;
            // 只标定整块石料的实黑中心，并把同一原图的裁片投回其各自 UV。
            var black = new Rect(surface.x + .24f * surface.width, surface.y + .25f * surface.height,
                .51f * surface.width, .49f * surface.height);
            var arts = kit.rules.Where(rule => rule != null).Select(rule => rule.art)
                .Concat(kit.jointCorners).Append(whole).Where(art => art != null && art.Image == whole.Image).Distinct();
            foreach (var art in arts)
            {
                var uv = art.UV;
                float x = Mathf.Max(uv.xMin, black.xMin), y = Mathf.Max(uv.yMin, black.yMin);
                float width = Mathf.Min(uv.xMax, black.xMax) - x, height = Mathf.Min(uv.yMax, black.yMax) - y;
                if (width <= 0 || height <= 0) continue;
                style.shellMarks.Add(new TerrainShellMark
                {
                    art = art, fill = new Rect((x - uv.x) / uv.width, (y - uv.y) / uv.height, width / uv.width, height / uv.height)
                });
            }
        }

        private static AbilityDefinitionSO CreateAbility(TerrainMap map, TerrainToolExecutorSO executor,
            ActionDefinitionSO action, string id)
        {
            var ability = AddConfig<AbilityDefinitionSO>(map, $"地形挥击 · {action.name}");
            ability.definitionId = id;
            ability.displayName = "地形改造";
            ability.executor = executor;
            ability.action = action;
            ability.acceptCost = ability.releaseCost = ability.holdCostPerSecond = ability.cooldown = 0;
            ability.finishAt = action.finishAt;
            ability.moveReadyAt = action.moveReadyAt;
            ability.attackReadyAt = action.attackReadyAt;
            ability.Compile();
            EditorUtility.SetDirty(ability);
            return ability;
        }

        private static T AddConfig<T>(TerrainMap map, string name) where T : ScriptableObject
        {
            var value = ScriptableObject.CreateInstance<T>();
            value.name = name;
            AssetDatabase.AddObjectToAsset(value, map);
            return value;
        }

        private static T Required<T>(string path) where T : UnityEngine.Object
        {
            var value = AssetDatabase.LoadAssetAtPath<T>(path);
            return value != null ? value : throw new InvalidOperationException($"缺少原工程资源 {path}。");
        }
    }
}
