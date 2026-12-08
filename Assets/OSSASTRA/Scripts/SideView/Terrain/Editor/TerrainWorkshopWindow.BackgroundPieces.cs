using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private void DrawBackgroundLandmarks(TerrainBackground data)
        {
            var region = BackgroundRegion;
            foreach (var structure in data.landmarks.Where(l => l != null))
            {
                using var row = new EditorGUILayout.HorizontalScope();
                if (GUILayout.Toggle(backgroundLandmarkId == structure.id, structure.label, EditorStyles.miniButton) &&
                    backgroundLandmarkId != structure.id)
                {
                    ClearBackgroundPiece();
                    backgroundLandmarkId = structure.id;
                    backgroundTool = BackgroundTool.Select;
                    SceneView.RepaintAll();
                }
                if (GUILayout.Button("定位", GUILayout.Width(48))) FrameBackground(structure.bounds, BackgroundLayer);
                if (region == null) continue;
                bool previous = region.landmarkIds.Contains(structure.id);
                bool linked = GUILayout.Toggle(previous, "当前区引用", GUILayout.Width(90));
                if (linked != previous)
                    EditBackgroundRegion(region, "更改共享巨构引用", () =>
                    {
                        if (linked) region.landmarkIds.Add(structure.id);
                        else region.landmarkIds.RemoveAll(id => id == structure.id);
                    });
            }
        }

        private void DrawBackgroundRegionPieces()
        {
            var region = BackgroundRegion;
            if (region == null || result == null) return;
            var layer = BackgroundLayer;
            var pieces = result.Parts.Where(part => part.Art?.Image != null && part.BackgroundRegionId == region.id &&
                map.Layer(part.Layer, part.LayerId) == layer).GroupBy(part => part.Key).Select(group => group.First())
                .OrderBy(part => part.BackgroundFullBounds.center.x).ThenByDescending(part => part.BackgroundFullBounds.center.y)
                .ToArray();

            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            int perPage = Mathf.Clamp(Mathf.FloorToInt((EditorGUIUtility.currentViewWidth - 62) / 100), 1, 10);
            int pages = Mathf.Max(1, (pieces.Length + perPage - 1) / perPage);
            backgroundPiecePage = Mathf.Clamp(backgroundPiecePage, 0, pages - 1);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField($"「{region.label}」本层图件 · {pieces.Length} 件", EditorStyles.boldLabel);
                if (pages > 1)
                {
                    using (new EditorGUI.DisabledScope(backgroundPiecePage == 0))
                        if (GUILayout.Button("‹", GUILayout.Width(28))) backgroundPiecePage--;
                    GUILayout.Label($"{backgroundPiecePage + 1}/{pages}", GUILayout.Width(44));
                    using (new EditorGUI.DisabledScope(backgroundPiecePage == pages - 1))
                        if (GUILayout.Button("›", GUILayout.Width(28))) backgroundPiecePage++;
                }
            }
            if (pieces.Length == 0)
            {
                GUILayout.Label("此构图区在当前层没有景物。", EditorStyles.miniLabel);
                return;
            }
            using var row = new EditorGUILayout.HorizontalScope();
            foreach (var piece in pieces.Skip(backgroundPiecePage * perPage).Take(perPage))
            {
                using var card = new EditorGUILayout.VerticalScope(GUILayout.Width(94));
                var thumbnail = GUILayoutUtility.GetRect(94, 54);
                TerrainWorkshopShelf.DrawArt(thumbnail, piece.Art, false, 0);
                if (piece.Key == backgroundPieceKey)
                    EditorGUI.DrawRect(new Rect(thumbnail.x, thumbnail.yMax - 2, thumbnail.width, 2), Color.cyan);
                var center = piece.BackgroundFullBounds.center;
                if (GUI.Button(thumbnail, new GUIContent("", $"{piece.Art.name} · ({center.x:0.#}, {center.y:0.#})"), GUIStyle.none))
                {
                    ClearBackgroundPiece();
                    backgroundPieceKey = piece.Key;
                    FrameBackground(piece.BackgroundFullBounds, layer);
                    status = null;
                    SceneView.RepaintAll();
                    GUIUtility.ExitGUI();
                }
                GUILayout.Label($"({center.x:0.#}, {center.y:0.#})", EditorStyles.miniLabel, GUILayout.Width(94));
            }
            GUILayout.FlexibleSpace();
        }

        private void DrawBackgroundSelection(TerrainBackground data)
        {
            var structure = BackgroundLandmark;
            var piece = BackgroundPiece;
            if (piece == null && structure == null) return;
            var art = structure != null ? structure.art ?? data.theme.landmark : piece.Art;
            var record = piece != null ? data.edits.Find(e => e != null && e.key == piece.Key) : null;
            bool locked = structure != null ? structure.locked : record?.locked == true;
            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            EditorGUILayout.LabelField(structure != null ? "共享巨构 · " + structure.label :
                $"{BackgroundLayer.label} · {piece.Art?.name} · {data.regions.Find(r => r.id == piece.BackgroundRegionId)?.label}", EditorStyles.boldLabel);
            if (art != null && art.Image != null)
            {
                using var row = new EditorGUILayout.HorizontalScope();
                TerrainWorkshopShelf.DrawArt(GUILayoutUtility.GetRect(96, 58, GUILayout.Width(96)), art, true, 0);
                using var description = new EditorGUILayout.VerticalScope();
                var crop = art.Pixels;
                EditorGUILayout.LabelField($"{art.name}    裁片 {crop.width:0} × {crop.height:0} px，左下 ({crop.x:0}, {crop.y:0})", EditorStyles.miniLabel);
                EditorGUILayout.LabelField(string.IsNullOrWhiteSpace(art.origin) ? AssetDatabase.GetAssetPath(art.Image) : art.origin,
                    EditorStyles.wordWrappedMiniLabel);
                if (piece != null && !string.IsNullOrWhiteSpace(piece.Reason)) GUILayout.Label(piece.Reason, EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button("定位原图", EditorStyles.miniButton, GUILayout.Width(84))) EditorGUIUtility.PingObject(art.Image);
            }
            bool nextLocked = EditorGUILayout.ToggleLeft("锁定此件的位置与素材", locked);
            if (nextLocked != locked)
            {
                if (structure != null) EditLandmark(structure, "更改巨构锁定", () => structure.locked = nextLocked);
                else EditPiece(piece, "更改背景单件锁定", () =>
                {
                    var change = data.Edit(piece);
                    if (nextLocked) change.Capture(piece);
                    change.locked = nextLocked;
                });
            }
            using (new EditorGUI.DisabledScope(locked))
            {
                if (structure != null)
                {
                    string name = EditorGUILayout.DelayedTextField("巨构名", structure.label);
                    if (!string.IsNullOrWhiteSpace(name) && name != structure.label) EditLandmark(structure, "命名共享巨构", () => structure.label = name);
                    var next = EditorGUILayout.RectField("地图位置与尺寸（格）", structure.bounds);
                    if (next != structure.bounds && ValidBackgroundRect(next)) EditLandmark(structure, "调整共享巨构", () => structure.bounds = next);
                }
                if (piece != null)
                {
                    Rect previous = piece.BackgroundFullBounds;
                    Rect next = EditorGUILayout.RectField("本件位置与尺寸（格）", previous);
                    if (next != previous && ValidBackgroundRect(next))
                        EditPiece(piece, "调整背景单件位置与尺寸", () =>
                        {
                            var edit = data.Edit(piece);
                            edit.offset += next.position - previous.position;
                            if (next.size != previous.size) edit.sizeOverride = next.size;
                        });
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("定位本件", EditorStyles.miniButton))
                        FrameBackground(structure != null ? structure.bounds : piece.BackgroundFullBounds, BackgroundLayer);
                    bool replace = GUILayout.Toggle(showBackgroundReplacement, "替换图件", EditorStyles.miniButton);
                    if (replace && !showBackgroundReplacement)
                    {
                        backgroundReplacementScroll = Vector2.zero;
                        backgroundProjectArt = null;
                    }
                    showBackgroundReplacement = replace;
                    if (GUILayout.Button(structure != null ? "删除共享巨构…" : "删除并留白"))
                    {
                        if (structure != null) RemoveBackgroundLandmark(data, structure);
                        else
                        {
                            EditPiece(piece, "删除背景单件并留白", () => data.Edit(piece).hidden = true);
                            ClearBackgroundPiece();
                            showBackgroundEdits = true;
                        }
                        GUIUtility.ExitGUI();
                    }
                    if (record != null && GUILayout.Button("恢复自动"))
                        EditPiece(piece, "恢复自动背景件", () => data.edits.Remove(record));
                }
                if (showBackgroundReplacement)
                {
                    var theme = data.theme;
                    var themeChoices = farBackground
                        ? BackgroundThemeArtItems(theme, BackgroundThemeArtRole.Distant)
                            .Concat(BackgroundThemeArtItems(theme, BackgroundThemeArtRole.LandmarkParts)).Append(theme.landmark)
                        : BackgroundThemeArtItems(theme, BackgroundThemeArtRole.Walls)
                            .Concat(BackgroundThemeArtItems(theme, BackgroundThemeArtRole.Columns));
                    void Replace(TerrainArt choice)
                    {
                        if (choice?.Image == null || choice == art) return;
                        if (structure != null) EditLandmark(structure, "替换共享巨构图件", () => structure.art = choice);
                        else EditPiece(piece, "替换背景图件", () => data.Edit(piece).replacement = choice);
                        showBackgroundReplacement = false;
                        GUIUtility.ExitGUI();
                    }

                    EditorGUILayout.LabelField("点击缩略图替换本件", EditorStyles.boldLabel);
                    DrawFamilyArtGrid(BackgroundArtChoices(themeChoices), choice => choice, choice => choice == art, Replace,
                        ref backgroundReplacementScroll, "先在原始素材库收录所需图件。", true);
                }
            }

            if (structure != null)
            {
                foreach (var r in data.regions.Where(r => r != null && r.landmarkIds.Contains(structure.id)))
                {
                    if (!GUILayout.Button("定位引用区 · " + r.label, EditorStyles.miniButton)) continue;
                    backgroundRegionId = r.id;
                    FrameBackground(r.bounds, map.Layer(TerrainLayerKind.Near));
                }
            }
        }

        private void EditPiece(TerrainPart piece, string label, Action action)
        {
            var region = map.background.regions.Find(r => r != null && r.id == piece.BackgroundRegionId);
            if (region != null) EditBackgroundRegion(region, label, action);
        }

        private void EditLandmark(TerrainBackgroundLandmark structure, string label, Action action)
            => EditRegion(label, action, () => TerrainAssembly.SolveBackgroundLandmark(map, result, structure.id));

        private void RemoveBackgroundLandmark(TerrainBackground data, TerrainBackgroundLandmark structure)
        {
            var owners = data.regions.Where(r => r != null && r.landmarkIds.Contains(structure.id)).ToArray();
            string names = owners.Length == 0 ? "尚无构图区引用。" : "将一并解除引用：" + string.Join("、", owners.Select(r => r.label));
            if (!EditorUtility.DisplayDialog("删除共享巨构", $"删除「{structure.label}」？{names} 可撤销。", "删除", "取消")) return;
            EditLandmark(structure, "删除共享巨构及其引用", () =>
            {
                data.landmarks.Remove(structure);
                foreach (var region in owners) region.landmarkIds.RemoveAll(id => id == structure.id);
            });
            ClearBackgroundPiece();
        }

        private void DrawBackgroundOverrides(TerrainBackground data)
        {
            var region = BackgroundRegion;
            if (region == null) return;
            var edits = data.edits.Where(e => e != null && e.regionId == region.id && e.layer == BackgroundLayer.kind).ToArray();
            if (edits.Length == 0) return;
            showBackgroundEdits = EditorGUILayout.Foldout(showBackgroundEdits, $"本区手调与删除记录（{edits.Length}）", true);
            if (!showBackgroundEdits) return;
            foreach (var change in edits)
            {
                var part = result?.Parts.FirstOrDefault(p => p.Key == change.key);
                using var row = new EditorGUILayout.HorizontalScope();
                string state = change.hidden ? "删除留白" : part == null ? "原规则位置已失配" : change.locked ? "锁定" : "手调";
                var art = change.replacement ?? part?.Art ?? change.originalArt;
                if (art != null && art.Image != null)
                    TerrainWorkshopShelf.DrawArt(GUILayoutUtility.GetRect(48, 32, GUILayout.Width(48)), art, false, 0);
                var label = art != null ? art.name : change.key;
                EditorGUILayout.LabelField($"{state} · {label}", EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button("定位", GUILayout.Width(48)))
                {
                    backgroundLandmarkId = null;
                    backgroundPieceKey = part?.Key;
                    backgroundTool = BackgroundTool.Select;
                    var bounds = part?.BackgroundFullBounds ?? change.capturedBounds;
                    if (part == null) bounds.position += change.offset;
                    FrameBackground(bounds, BackgroundLayer);
                }
                if (GUILayout.Button("恢复自动", GUILayout.Width(74)))
                {
                    EditBackgroundRegion(region, "恢复自动背景件", () => data.edits.Remove(change));
                    GUIUtility.ExitGUI();
                }
            }
        }
    }
}

