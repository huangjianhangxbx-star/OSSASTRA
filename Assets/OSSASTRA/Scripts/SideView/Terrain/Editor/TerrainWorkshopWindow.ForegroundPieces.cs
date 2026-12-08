/* 近镜素材用途、缩略图和单件修改。实例来源与作者覆盖通过同一稳定 ID 对应。 */
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private void DrawForegroundMaterialGallery(TerrainForeground data, TerrainForegroundRegion region, TerrainLayer layer)
        {
            showForegroundArt = EditorGUILayout.Foldout(showForegroundArt, replaceForegroundArt ? "选图替换所选前景件" : "前景素材与用途", true);
            if (!showForegroundArt) return;
            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            var available = data.materials.Where(item => item != null).Select(item => item.art)
                .Concat(layer.library?.items ?? BrowserLibrary?.items ?? Array.Empty<TerrainArt>())
                .Where(art => art?.Image != null).Distinct().OrderBy(art => FindForegroundMaterial(art) == null).ToArray();
            DrawFamilyArtGrid(available, art => art, art => art == foregroundArt, art =>
            {
                foregroundArt = art;
                if (!replaceForegroundArt) return;
                var selected = SelectedForegroundPiece;
                if (selected != null && !selected.Locked && art != selected.Art)
                    ModifyForegroundPiece(region, selected, "替换近镜前景图件", record =>
                    {
                        record.art = art;
                        record.uv = art.UV;
                        record.rebound = true;
                    });
                replaceForegroundArt = false;
                GUIUtility.ExitGUI();
            }, ref foregroundArtScroll, "从基础地形的原始素材库收录图件。");
            if (foregroundArt?.Image == null) return;
            var material = FindForegroundMaterial(foregroundArt);
            using var disabled = new EditorGUI.DisabledScope(!CanEditForegroundLayer);
            EditorGUILayout.LabelField(foregroundArt.name, EditorStyles.boldLabel);
            GUILayout.Label(string.IsNullOrWhiteSpace(foregroundArt.origin) ? AssetDatabase.GetAssetPath(foregroundArt.Image) :
                foregroundArt.origin, EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("手摆这件"))
                {
                    CancelForegroundGesture();
                    foregroundTool = ForegroundTool.Place;
                    foregroundSceneTools = true;
                    replaceForegroundArt = false;
                    SceneView.RepaintAll();
                }
                if (GUILayout.Button("定位原图", GUILayout.Width(78))) EditorGUIUtility.PingObject(foregroundArt.Image);
            }
            if (material == null)
            {
                GUILayout.Label("未标定，可手摆。加入后可指定哪些预设能使用此图。", EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button("加入自动布置素材"))
                    Edit("标定近镜前景素材", () => data.materials.Add(new TerrainForegroundMaterial
                    {
                        art = foregroundArt,
                        use = ForegroundUse(region.preset),
                        size = TerrainScale.StampCells(foregroundArt, map),
                        pivot = new Vector2(.5f, region.preset == TerrainForegroundPreset.Hanging ? 1 : 0)
                    }));
                return;
            }
            EditorGUI.BeginChangeCheck();
            var use = material.use;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("可用位置", GUILayout.Width(78));
                use = ToggleForegroundUse(use, TerrainForegroundUse.Hanging, "顶部垂挂");
                use = ToggleForegroundUse(use, TerrainForegroundUse.Clusters, "底部簇群");
                use = ToggleForegroundUse(use, TerrainForegroundUse.Structure, "侧向大件");
            }
            var role = (TerrainForegroundRole)EditorGUILayout.Popup("图件用途", (int)material.role,
                new[] { "完整轮廓", "可接续中段", "自然端头" });
            var cuts = material.cutEdges;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("隐藏裁边", GUILayout.Width(78));
                cuts = ToggleForegroundCut(cuts, TerrainForegroundCut.Top, "上");
                cuts = ToggleForegroundCut(cuts, TerrainForegroundCut.Bottom, "下");
                cuts = ToggleForegroundCut(cuts, TerrainForegroundCut.Left, "左");
                cuts = ToggleForegroundCut(cuts, TerrainForegroundCut.Right, "右");
            }
            float cell = TerrainScale.Cell(map);
            Vector2 size = EditorGUILayout.Vector2Field("自然尺寸（世界单位）", material.size * cell) / cell;
            Vector2 pivot = EditorGUILayout.Vector2Field("挂接点（0–1）", material.pivot);
            bool mirror = EditorGUILayout.ToggleLeft("自动布置允许水平翻转", material.mirror);
            Vector2 join = material.join;
            string joinKey = material.joinKey;
            Rect supportOpaque = material.supportOpaque;
            if (role != TerrainForegroundRole.Outline)
            {
                joinKey = EditorGUILayout.DelayedTextField("接续组", material.joinKey ?? "");
                join = EditorGUILayout.Vector2Field("纵向接续区间（0–1）", join);
            }
            if (region.preset == TerrainForegroundPreset.Hanging && (showForegroundSupport || supportOpaque.width > 0))
                supportOpaque = EditorGUILayout.RectField("承接图的实心区域（0–1）", material.supportOpaque);
            if (EditorGUI.EndChangeCheck() && float.IsFinite(size.x) && float.IsFinite(size.y) &&
                float.IsFinite(pivot.x) && float.IsFinite(pivot.y) && float.IsFinite(join.x) && float.IsFinite(join.y) &&
                float.IsFinite(supportOpaque.xMin) && float.IsFinite(supportOpaque.xMax) &&
                float.IsFinite(supportOpaque.yMin) && float.IsFinite(supportOpaque.yMax))
                Edit("调整本图前景图件用途", () =>
                {
                    material.use = use; material.role = role; material.cutEdges = cuts; material.mirror = mirror;
                    material.size = Vector2.Max(size, Vector2.one * .1f);
                    material.pivot = new Vector2(Mathf.Clamp01(pivot.x), Mathf.Clamp01(pivot.y));
                    material.join = new Vector2(Mathf.Clamp01(join.x), Mathf.Clamp01(join.y));
                    material.joinKey = joinKey?.Trim();
                    material.supportOpaque = Rect.MinMaxRect(Mathf.Clamp01(supportOpaque.xMin), Mathf.Clamp01(supportOpaque.yMin),
                        Mathf.Clamp01(supportOpaque.xMax), Mathf.Clamp01(supportOpaque.yMax));
                });
            if (region.preset == TerrainForegroundPreset.Hanging)
            {
                showForegroundSupport = EditorGUILayout.Foldout(showForegroundSupport, "顶部承接", true);
                if (showForegroundSupport)
                {
                    GUILayout.Label("承接图与根须同层。用原图中连续实心的区域盖住上裁边，宽度不足时这一件会跳过。",
                        EditorStyles.wordWrappedMiniLabel);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (region.supportArt != null)
                            TerrainWorkshopShelf.DrawArt(GUILayoutUtility.GetRect(84, 40, GUILayout.Width(84)), region.supportArt, true, 0);
                        using var column = new EditorGUILayout.VerticalScope();
                        GUILayout.Label(region.supportArt == null ? "未指定承接图" : region.supportArt.name, EditorStyles.miniBoldLabel);
                        bool canSupport = material.role == TerrainForegroundRole.Outline && material.cutEdges == TerrainForegroundCut.None &&
                            material.supportOpaque.width > 0 && material.supportOpaque.height > 0 && region.supportArt != foregroundArt;
                        using (new EditorGUI.DisabledScope(!canSupport))
                            if (GUILayout.Button("用所选图承接本区"))
                                EditForegroundRegion(region, "设置本区顶部承接", () => region.supportArt = foregroundArt);
                        if (region.supportArt != null && GUILayout.Button("清除本区承接图", EditorStyles.miniButton))
                            EditForegroundRegion(region, "清除本区顶部承接", () => region.supportArt = null);
                    }
                }
            }
            bool eligible = (material.use & ForegroundUse(region.preset)) != 0;
            using (new EditorGUI.DisabledScope(!eligible))
            {
                bool chosen = region.choices.Contains(foregroundArt);
                bool next = EditorGUILayout.ToggleLeft("将此图加入本区自选候选", chosen);
                if (next != chosen) EditForegroundRegion(region, "调整本区候选图", () =>
                {
                    if (next) region.choices.Add(foregroundArt);
                    else region.choices.Remove(foregroundArt);
                });
            }
            GUILayout.Label(region.choices.Count == 0 ? "本区使用所有符合用途的标定图件。" :
                $"本区只从自选的 {region.choices.Count} 张图中挑选。", EditorStyles.wordWrappedMiniLabel);
            if (region.choices.Count > 0 && GUILayout.Button("本区恢复全部合适图件", EditorStyles.miniButton))
                EditForegroundRegion(region, "恢复本区按用途选择图件", region.choices.Clear);
        }

        private static TerrainForegroundUse ToggleForegroundUse(TerrainForegroundUse value, TerrainForegroundUse flag, string label)
            => GUILayout.Toggle((value & flag) != 0, label, EditorStyles.miniButton) ? value | flag : value & ~flag;

        private static TerrainForegroundCut ToggleForegroundCut(TerrainForegroundCut value, TerrainForegroundCut flag, string label)
            => GUILayout.Toggle((value & flag) != 0, label, EditorStyles.miniButton) ? value | flag : value & ~flag;

        private void DrawForegroundPieceGallery(TerrainForegroundRegion region)
        {
            var pieces = ForegroundPieces.Where(part => part.ForegroundRegionId == region.id && part.Art?.Image != null &&
                !part.ForegroundSupport).ToArray();
            showForegroundPieces = EditorGUILayout.Foldout(showForegroundPieces, $"本区图件（{pieces.Length}）", true);
            if (!showForegroundPieces) return;
            DrawFamilyArtGrid(pieces, part => part.Art, part => part.Key == foregroundPieceKey, piece =>
            {
                foregroundPieceKey = piece.Key;
                foregroundTool = ForegroundTool.Select;
                FrameForegroundPiece(piece);
                Repaint();
            }, ref foregroundPieceScroll, "本区目前没有图件。");
        }

        private bool showForegroundSupport;

        private void DrawForegroundSelection(TerrainForeground data, TerrainForegroundRegion current)
        {
            var piece = SelectedForegroundPiece;
            if (piece?.Art?.Image == null) return;
            var region = data.regions.FirstOrDefault(item => item?.id == piece.ForegroundRegionId) ?? current;
            var record = region.edits.Find(edit => edit?.key == piece.Key);
            bool manual = TerrainForegroundLayout.IsManual(piece.Key);
            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            using (new EditorGUILayout.HorizontalScope())
            {
                TerrainWorkshopShelf.DrawArt(GUILayoutUtility.GetRect(92, 56, GUILayout.Width(92)), piece.Art, true, 0);
                using var fields = new EditorGUILayout.VerticalScope();
                GUILayout.Label(piece.Art.name, EditorStyles.boldLabel);
                GUILayout.Label(region.label + " · " + (manual ? "手摆" : piece.Locked ? "已锁定" : record != null ? "已手调" : "自动布置"),
                    EditorStyles.wordWrappedMiniLabel);
                if (!string.IsNullOrWhiteSpace(piece.Reason)) GUILayout.Label(piece.Reason, EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button("定位这件", EditorStyles.miniButton)) FrameForegroundPiece(piece);
            }
            using var layerLock = new EditorGUI.DisabledScope(!CanEditForegroundLayer);
            bool locked = EditorGUILayout.ToggleLeft("锁定位置、尺寸和图件", piece.Locked);
            if (locked != piece.Locked)
            {
                ModifyForegroundPiece(region, piece, locked ? "锁定近镜前景件" : "解锁近镜前景件", edit => edit.locked = locked);
                GUIUtility.ExitGUI();
            }
            using var pieceLock = new EditorGUI.DisabledScope(locked);
            float cell = TerrainScale.Cell(map);
            EditorGUI.BeginChangeCheck();
            Vector2 position = EditorGUILayout.Vector2Field("地图锚点（世界单位）", piece.DecorAnchor * cell) / cell;
            Vector2 size = EditorGUILayout.Vector2Field("本件尺寸（世界单位）", piece.Bounds.size) / cell;
            bool flip = EditorGUILayout.ToggleLeft("水平翻转本件", piece.FlipX);
            if (EditorGUI.EndChangeCheck() && float.IsFinite(position.x) && float.IsFinite(position.y) &&
                float.IsFinite(size.x) && float.IsFinite(size.y) && size.x > .02f && size.y > .02f)
                ModifyForegroundPiece(region, piece, "微调近镜前景件", edit =>
                {
                    edit.position = position; edit.size = size; edit.flip = flip; edit.rebound = true;
                });
            using var row = new EditorGUILayout.HorizontalScope();
            if (GUILayout.Button("换图"))
            {
                replaceForegroundArt = !replaceForegroundArt;
                showForegroundArt = true;
                foregroundArt = piece.Art;
            }
            if (GUILayout.Button(manual ? "移除手摆件" : "删除并留白"))
            {
                if (manual) EditForegroundRegion(region, "移除手摆前景", () => region.edits.Remove(record));
                else ModifyForegroundPiece(region, piece, "删除自动前景并留白", edit => edit.deleted = true);
                foregroundPieceKey = null;
                showForegroundEdits = true;
                GUIUtility.ExitGUI();
            }
            if (record != null && !manual && GUILayout.Button("恢复自动"))
                EditForegroundRegion(region, "恢复该镜前景件的自动布置", () => region.edits.Remove(record));
        }

        private void ModifyForegroundPiece(TerrainForegroundRegion region, TerrainPart piece, string label, Action<TerrainDecorEdit> change)
        {
            if (!CanEditForegroundLayer) return;
            EditForegroundRegion(region, label, () =>
            {
                var record = region.edits.Find(edit => edit?.key == piece.Key);
                if (record == null)
                {
                    record = TerrainDecorEdit.From(piece, TerrainScale.Cell(map));
                    region.edits.Add(record);
                }
                change(record);
            });
        }

        private void DrawForegroundRecords(TerrainForegroundRegion region)
        {
            if (region.blanks.Count == 0 && region.edits.Count == 0 && region.anchors.Count == 0) return;
            showForegroundEdits = EditorGUILayout.Foldout(showForegroundEdits, "留白、锚点与人工记录", true);
            if (!showForegroundEdits) return;
            using var disabled = new EditorGUI.DisabledScope(!CanEditForegroundLayer);
            float cell = TerrainScale.Cell(map);
            for (int i = 0; i < region.blanks.Count; i++)
            {
                Rect blank = region.blanks[i];
                using var row = new EditorGUILayout.HorizontalScope();
                GUILayout.Label($"留白 · {blank.center * cell:F1}", EditorStyles.miniLabel);
                int index = i;
                if (GUILayout.Button("定位", GUILayout.Width(48))) FrameForegroundArea(blank);
                if (GUILayout.Button("取消留白", GUILayout.Width(70)))
                {
                    EditForegroundRegion(region, "移除近镜前景留白", () => region.blanks.RemoveAt(index));
                    GUIUtility.ExitGUI();
                }
            }
            foreach (var anchor in region.anchors.Where(item => item != null))
            {
                using var row = new EditorGUILayout.HorizontalScope();
                Vector2 point = EditorGUILayout.Vector2Field("大结构锚点", anchor.position * cell) / cell;
                if (point != anchor.position && float.IsFinite(point.x) && float.IsFinite(point.y))
                    EditForegroundRegion(region, "移动大结构锚点", () => anchor.position = point);
                if (GUILayout.Button("移除", GUILayout.Width(48)))
                {
                    EditForegroundRegion(region, "移除大结构锚点", () => region.anchors.Remove(anchor));
                    GUIUtility.ExitGUI();
                }
            }
            foreach (var record in region.edits.Where(item => item != null))
            {
                using var row = new EditorGUILayout.HorizontalScope();
                var part = ForegroundPieces.FirstOrDefault(item => item.Key == record.key);
                string caption = record.deleted ? "删除留白" : record.locked ? "已锁定" : part != null ? "手调" : "原位置失配";
                GUILayout.Label($"{caption} · {record.art?.name ?? "图件"}  {record.position * cell:F1}", EditorStyles.miniLabel);
                if (GUILayout.Button("定位", GUILayout.Width(48)))
                {
                    foregroundPieceKey = part?.Key;
                    if (part != null) FrameForegroundPiece(part);
                    else FrameForegroundArea(new Rect(record.position - Vector2.one, Vector2.one * 2));
                }
                if (!TerrainForegroundLayout.IsManual(record.key) && GUILayout.Button("恢复自动", GUILayout.Width(70)))
                {
                    EditForegroundRegion(region, "撤销此近镜前景覆盖", () => region.edits.Remove(record));
                    GUIUtility.ExitGUI();
                }
            }
        }
    }
}
