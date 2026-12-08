/* 核对常用地编入口的选材、输出和配光默认值。校验只使用已有资产和临时内存地图。 */
using System;
using System.Linq;
using Ossastra.WorldRendering.SideView;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static class TerrainWorkshop2DEntryAcceptance
    {
        public static string Run()
        {
            var cave = AssetDatabase.LoadAssetAtPath<TerrainMap>(TerrainForegroundCaveSample.MapPath);
            var hybrid = AssetDatabase.LoadAssetAtPath<TerrainMap>(TerrainHybridCaveSample.MapPath);
            Require(cave != null && hybrid != null, "现有手绘地图或 Hybrid 实验地图缺失。");
            Require(!TerrainWorkshopScenes.UsesExperimentalTerrain(cave) && TerrainWorkshopScenes.UsesExperimentalTerrain(hybrid),
                "手绘与实验地图未能区分。");
            Require(TerrainWorkshopScenes.ExampleScene == TerrainForegroundCaveSample.ScenePath &&
                AssetDatabase.LoadAssetAtPath<SceneAsset>(TerrainWorkshopScenes.ExampleScene) != null,
                "日常样板未指向现有手绘岩洞场景。");

            var draft = TerrainWorkshopScenes.CreateHandDrawnDraft(hybrid);
            try
            {
                Require(draft.kits.SequenceEqual(cave.kits) && draft.tiles.Count == 0 && draft.stamps.Count == 0 &&
                    draft.meshEdits.Count == 0 && !TerrainWorkshopScenes.UsesExperimentalTerrain(draft),
                    "在 Hybrid 中请求新地图时继承了实验数据。");
                var kit = draft.kits.First(item => item != null);
                var area = TerrainGrid.Rectangle(new TerrainPoint(-3, -2), new TerrainPoint(3, -1));
                Require(draft.Edit(grid => grid.Paint(area, kit.Id) > 0), "空白手绘地图不能正常绘制。");
                var solution = TerrainAssembly.Solve(draft);
                Require(solution.Parts.Any(part => part.Layer == TerrainLayerKind.Body) &&
                    solution.Parts.Any(part => part.Layer == TerrainLayerKind.Border) &&
                    TerrainMeshLayout.Solve(draft).Count == 0, "普通重建应产出手绘主体与石沿。");

                draft.atmosphere.enabled = false;
                draft.atmosphere.startupRecipe = (int)SideViewRenderComparison.Recipe.Ace;
                Require(TerrainWorkshopScenes.ResolveTrialRecipe(draft) == SideViewRenderComparison.Recipe.OSLight,
                    "关闭氛围的手绘试玩应以 OSLight 启动。");
                draft.atmosphere.enabled = true;
                Require(TerrainWorkshopScenes.ResolveTrialRecipe(draft) == SideViewRenderComparison.Recipe.OSLight,
                    "旧存档的 ACELight 试玩应采用 D-New。");
                draft.atmosphere.startupRecipe = (int)SideViewRenderComparison.Recipe.Legacy;
                Require(TerrainWorkshopScenes.ResolveTrialRecipe(draft) == SideViewRenderComparison.Recipe.OSLight,
                    "旧主场配方试玩应采用 D-New。");
                draft.atmosphere.startupRecipe = (int)SideViewRenderComparison.Recipe.Silksong;
                Require(TerrainWorkshopScenes.ResolveTrialRecipe(draft) == SideViewRenderComparison.Recipe.Silksong,
                    "显式选择的 B 参考试玩被默认值取代。");
                draft.atmosphere.startupRecipe = -1;
                Require(TerrainWorkshopScenes.ResolveTrialRecipe(draft) == SideViewRenderComparison.Recipe.OSLight,
                    "无效配光值未恢复到手绘试玩默认值。");
            }
            finally { Object.DestroyImmediate(draft); }

            var library = ScriptableObject.CreateInstance<TerrainLibrary>();
            var custom = ScriptableObject.CreateInstance<TerrainMap>();
            try
            {
                library.StoreLayerDefault(new TerrainLayer { kind = TerrainLayerKind.Near, presentation = TerrainPresentation.Sprite2D, order = -23 });
                library.StoreLayerDefault(new TerrainLayer { kind = TerrainLayerKind.Body, presentation = TerrainPresentation.Mesh3D });
                custom.library = library;
                var customDraft = TerrainWorkshopScenes.CreateHandDrawnDraft(custom);
                try
                {
                    Require(customDraft.library == library && customDraft.Layer(TerrainLayerKind.Near).order == -23 &&
                        customDraft.Layer(TerrainLayerKind.Body).presentation == TerrainPresentation.Sprite2D &&
                        library.LayerDefault(TerrainMap.DefaultLayerId(TerrainLayerKind.Body)).presentation == TerrainPresentation.Mesh3D,
                        "普通新地图必须沿用手绘配置并跳过实验默认值，原主题应可供各自路线继续读取。");
                }
                finally { Object.DestroyImmediate(customDraft); }
            }
            finally
            {
                Object.DestroyImmediate(custom);
                Object.DestroyImmediate(library);
            }

            return "手绘样板、Hybrid 内新建手绘地图、主题与输出隔离、试玩 OSLight 缺省及明确配光通过。";
        }

        public static string CheckAtmosphereThemeOwnership()
        {
            var cave = AssetDatabase.LoadAssetAtPath<TerrainMap>(TerrainForegroundCaveSample.MapPath);
            var hybrid = AssetDatabase.LoadAssetAtPath<TerrainMap>(TerrainHybridCaveSample.MapPath);
            var handDrawnTheme = cave?.atmosphere?.theme;
            var experimentalTheme = hybrid?.atmosphere?.theme;
            Require(handDrawnTheme != null && experimentalTheme != null && handDrawnTheme != experimentalTheme &&
                AssetDatabase.GetAssetPath(experimentalTheme) == TerrainHybridCaveSample.AtmosphereThemePath,
                "手绘与 Hybrid 必须引用各自现有的氛围资产。");
            Require(TerrainWorkshopScenes.CanUseAtmosphereTheme(false, handDrawnTheme) &&
                !TerrainWorkshopScenes.CanUseAtmosphereTheme(true, handDrawnTheme) &&
                TerrainWorkshopScenes.CanUseAtmosphereTheme(true, experimentalTheme) &&
                !TerrainWorkshopScenes.CanUseAtmosphereTheme(false, experimentalTheme) &&
                TerrainWorkshopScenes.CanUseAtmosphereTheme(true, null) && TerrainWorkshopScenes.CanUseAtmosphereTheme(false, null),
                "地图写入只能引用本路线的氛围资产，且可使用仅地图覆盖。");

            var draft = TerrainWorkshopScenes.CreateHandDrawnDraft(hybrid);
            try
            {
                Require(draft.atmosphere?.theme == handDrawnTheme,
                    "从 Hybrid 中新建手绘地图应回到手绘主题。");
            }
            finally { Object.DestroyImmediate(draft); }
            return "已有手绘与 Hybrid 氛围资产分离，主题绑定与保存权限双向隔离，跨路线新图使用手绘主题。";
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
