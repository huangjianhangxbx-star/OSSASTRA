/* 用现有正式场景和岩洞样板验证作者数据与当前相机的实际呈现归属。 */
using System;
using System.IO;
using System.Linq;
using Ossastra.Development.VoxelSurface;
using Ossastra.EnvironmentSimulation;
using Ossastra.WorldRendering.SideView;
using Ossastra.WorldRendering.VoxelSurface;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static class TerrainTwoDimensionalReturnAcceptance
    {
        private const string AdventurePath = "Assets/OSSASTRA/SideView/SC_SideViewAdventure.unity";

        public static string VerifyAuthoringRoundTrip()
        {
            var scene = SceneManager.GetActiveScene();
            var root = TerrainWorkshopScenes.Find(scene);
            var original = root == null ? null : root.map;
            Require(!EditorApplication.isPlayingOrWillChangePlaymode && scene.path == TerrainForegroundCaveSample.ScenePath &&
                original != null && !EditorUtility.IsDirty(original) && !scene.isDirty,
                "需在原岩洞的干净编辑状态检查地编作者数据。");
            Require(AssetDatabase.GetAssetPath(original) == TerrainForegroundCaveSample.MapPath &&
                original.layers.All(layer => layer.presentation == TerrainPresentation.Sprite2D) &&
                original.modification?.interior?.texture != null, "原岩洞缺少手绘图层或地下纹理。");

            var draft = Object.Instantiate(original);
            TerrainMap reloaded = null;
            var file = Path.Combine(Path.GetTempPath(), $"ossastra-2d-authoring-{Guid.NewGuid():N}.asset");
            try
            {
                float size = TerrainScale.Cell(draft);
                var existing = original.Read();
                var kit = draft.Kit(existing.Tiles.First().kit);
                Require(kit != null, "手绘地图没有有效套件。");
                int x = existing.Tiles.Max(tile => tile.point.x) + 16;
                var first = new TerrainPoint(x, 0);
                var last = new TerrainPoint(x + 7, 2);
                var cells = TerrainGrid.Rectangle(first, last).ToArray();
                int before = existing.Count;
                Require(draft.Edit(grid => grid.Paint(cells, kit.Id) == cells.Length), "画格没有提交作者地图。");

                var solved = TerrainAssembly.Solve(draft);
                var top = solved.Parts.FirstOrDefault(piece => piece.Layer == TerrainLayerKind.Border &&
                    piece.Slot == TerrainSlot.Top && piece.Bounds.center.x > x * size && piece.Art?.Image != null);
                Require(top != null && solved.Parts.Any(piece => piece.Layer == TerrainLayerKind.Body && piece.Bounds.center.x > x * size),
                    "新画的实体没有生成手绘主体和顶边。");
                Require(!TerrainMeshLayout.Solve(draft, solved.Grid).Any(), "手绘地图生成了体素图块。");

                var replacement = kit.rules.FirstOrDefault(rule => rule != null && rule.slot == top.Slot &&
                    rule.art?.Image != null && rule.art != top.Art)?.art;
                Require(replacement != null, "当前手绘套件缺少可换的同向顶边图件。");
                var edit = TerrainPieceEdit.Capture(solved, top, size);
                edit.replacement = replacement;
                edit.locked = true;
                draft.pieceEdits.Add(edit);
                Require(draft.Edit(grid => grid.Paint(new[] { first }, null) == 1) &&
                    draft.tiles.Count == before + cells.Length - 1 && !draft.Read().TryGetKit(first, out _), "擦格没有提交作者地图。");
                VerifyReplacement(TerrainAssembly.Solve(draft));

                InternalEditorUtility.SaveToSerializedFileAndForget(new Object[] { draft }, file, true);
                reloaded = InternalEditorUtility.LoadSerializedFileAndForget(file).OfType<TerrainMap>().Single();
                Require(reloaded.tiles.Count == draft.tiles.Count && !reloaded.Read().TryGetKit(first, out _) &&
                    reloaded.pieceEdits.Count == draft.pieceEdits.Count && reloaded.modification.interior.texture == draft.modification.interior.texture,
                    "临时作者存档没有保留占格、覆盖或地下纹理引用。");
                VerifyReplacement(TerrainAssembly.Solve(reloaded));
                Require(original.tiles.Count == before && !original.Read().TryGetKit(first, out _) && !EditorUtility.IsDirty(original),
                    "作者数据验收污染了原样板。");
                return $"手绘作者链通过 · 增加 {cells.Length} 格、擦除 1 格、换同向石沿并锁定。原生临时序列化往返后，覆盖项和地下纹理引用完整。";

                void VerifyReplacement(TerrainSolution current) => Require(current.Parts.Any(piece =>
                    piece.Layer == TerrainLayerKind.Border && piece.Key == edit.key && piece.Locked &&
                    piece.Overridden && piece.Art == replacement), "重建后丢失手绘单件替换或锁定。");
            }
            finally
            {
                if (reloaded != null) Object.DestroyImmediate(reloaded);
                Object.DestroyImmediate(draft);
                if (File.Exists(file)) File.Delete(file);
            }
        }

        public static string InspectCurrentPlay(string screenshotPath = null)
        {
            var scene = SceneManager.GetActiveScene();
            bool hybrid = scene.path == TerrainHybridCaveSample.ScenePath;
            bool cave = scene.path == TerrainForegroundCaveSample.ScenePath;
            Require(EditorApplication.isPlaying && (hybrid || cave || scene.path == AdventurePath),
                "需在既有正式场景、手绘岩洞或混合实验的 Play 中读取状态。");
            var roots = scene.GetRootGameObjects();
            T[] Active<T>() where T : Behaviour => roots.SelectMany(root => root.GetComponentsInChildren<T>())
                .Where(component => component.isActiveAndEnabled).ToArray();
            var camera = Camera.main;
            Require(camera != null && camera.gameObject.scene == scene, "当前场景没有活动游戏相机。");
            var comparison = camera.GetComponent<SideViewRenderComparison>();
            var catalog = Active<SideViewComparisonCardCatalog>().SingleOrDefault();
            Require(comparison != null && comparison.Active == SideViewRenderComparison.Recipe.OSLight && catalog != null,
                "活动相机没有通过 OSLight 正常显示当前场景。" + comparison?.Status);
            var cards = catalog.Entries.Where(entry => entry.Renderer != null && entry.Renderer.enabled &&
                entry.Renderer.gameObject.activeInHierarchy && !entry.Renderer.forceRenderingOff).Select(entry => entry.Renderer).ToArray();
            Require(cards.All(renderer => renderer.gameObject.scene == scene) && cards.Distinct().Count() == cards.Length,
                "画片清单存在重复登记或其他场景的渲染对象。");

            var sessions = Active<HybridVoxelSurfaceSession>();
            var voxel = Active<VoxelSurfaceComparison>();
            var panels = Active<VoxelSurfacePanel>();
            var bridges = Active<SideViewHybridLighting>();
            int models = TerrainMeshInstance.ActiveInstances.Count(item => item != null && item.gameObject.scene == scene);
            if (hybrid)
            {
                Require(sessions.Length == 1 && sessions[0].OwnsActiveScene && voxel.Length == 1 && panels.Length == 1 &&
                    bridges.Length == 1 && voxel[0].BindingCount > 0 && models > 0 && cards.Length == 0,
                    "混合实验缺少独立部件，或被登记到手绘画片清单。");
                Require(voxel[0].bindings.All(item => item.renderer != null && item.renderer.gameObject.scene == scene &&
                    item.renderer.GetComponentInParent<TerrainMeshInstance>() != null), "混合比较接管了非实验体素。");
            }
            else Require(sessions.Length == 0 && voxel.Length == 0 && panels.Length == 0 && bridges.Length == 0 &&
                models == 0 && cards.Length > 0, "手绘场景仍有实验运行部件或缺少已登记画片。");

            if (cave)
            {
                var terrain = Active<RuntimeTerrainStudy>().SingleOrDefault();
                var visible = terrain?.CurrentOutput ?? terrain?.workshop.transform.Find(TerrainWorkshopBake.OutputName);
                Require(terrain?.State != null && visible != null && cards.Any(renderer => renderer.transform.IsChildOf(visible)),
                    "手绘作者图或改造输出未进入正常渲染。");
            }

            string environment = "沿用本场基础环境";
            if (EnvironmentCameraRegistry.TryGet(camera, out var frame))
            {
                var publisher = Active<EnvironmentRoot>().SingleOrDefault(root => root.gameplayCamera == camera && ReferenceEquals(root.Current, frame));
                Require(publisher != null && frame.Enabled && (!hybrid || publisher == sessions[0].environment),
                    "当前相机的环境登记不属于场内有效发布者。");
                environment = publisher.name;
            }
            else Require(!hybrid, "混合相机缺少实验环境发布者。");

            if (!string.IsNullOrWhiteSpace(screenshotPath)) TerrainHybridFix01Acceptance.Capture(camera, screenshotPath);
            return $"{scene.name} · {comparison.Active} · 2D 画片 {cards.Length} · 3D 模型 {models} · 3D 会话 {sessions.Length} · 环境 {environment}";
        }

        public static string VerifyCaveRuntime()
        {
            var scene = SceneManager.GetActiveScene();
            Require(EditorApplication.isPlaying && scene.path == TerrainForegroundCaveSample.ScenePath, "需在手绘岩洞 Play 中验收改造。");
            var terrain = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<RuntimeTerrainStudy>()).Single();
            var state = terrain.State;
            Require(state != null && state.Snapshot.Changed.Count == 0, "当前试玩已有改造，需保留当前记录。");
            var corner = new TerrainPoint(10, 1);
            var protectedCell = new TerrainPoint(7, -1);
            var boundary = terrain.workshop.map.modification.bounds.position;
            Require(state.Check(protectedCell, TerrainModifyOperation.Dig) == TerrainModifyReason.Protected &&
                state.Check(new TerrainPoint(boundary.x, boundary.y), TerrainModifyOperation.Dig) == TerrainModifyReason.Boundary,
                "原岩洞保护格或地图边界未拒绝挖掘。");
            Require(Collides(corner), "大角块验收需要原始实体碰撞。");
            try
            {
                Submit(TerrainModifyOperation.Dig);
                var interior = terrain.workshop.map.modification.interior.texture;
                Require(!Collides(corner) && !terrain.Occupied(corner) && terrain.CurrentOutput != null &&
                    terrain.CurrentOutput.GetComponentsInChildren<MeshRenderer>().Any(renderer =>
                        renderer.sharedMaterials.Any(material => material != null && material.mainTexture == interior)),
                    "挖开大角后，占格、碰撞或实际地下贴图没有更新。");
                Require(terrain.RebuiltModelChunks == 0, "手绘改造生成了三维块。");

                Submit(TerrainModifyOperation.Place);
                Require(Collides(corner) && terrain.Occupied(corner) && !state.Snapshot.IsOriginal(corner) && terrain.RebuiltModelChunks == 0,
                    "回填后，碰撞、作者来源判定或手绘生成路径失效。");
                return "手绘地块服务 · 原角块挖开时逻辑与碰撞消失，地下纹理进入实际画片。回填时碰撞恢复并保留新格来源，边界和保护格均拒绝挖掘。";
            }
            finally
            {
                if (state.Snapshot.Changed.Count > 0)
                    Require(state.Reset().Success && Collides(corner), "验收结束后未恢复作者角块。");
            }

            void Submit(TerrainModifyOperation operation)
            {
                var result = state.Submit(new TerrainModificationRequest
                {
                    actionId = Guid.NewGuid().ToString("N"), mapId = state.MapId, toolId = state.ToolId,
                    revision = state.Revision, operation = operation, points = new[] { corner }
                });
                Require(result.Success && result.Results.Count == 1 && result.Results[0].Allowed,
                    $"测试石台 {operation} 未成功。{result.Reason}");
            }

            bool Collides(TerrainPoint point)
            {
                Physics.SyncTransforms();
                var root = terrain.workshop.transform;
                float cell = TerrainScale.Cell(terrain.workshop.map);
                var position = root.TransformPoint((point.x + .5f) * cell, (point.y + .5f) * cell, 0);
                return Physics.OverlapSphere(position, cell * .1f, ~0, QueryTriggerInteraction.Ignore).OfType<BoxCollider>()
                    .Any(collider => collider.transform.IsChildOf(root));
            }
        }

        private static void Require(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
        }
    }
}
