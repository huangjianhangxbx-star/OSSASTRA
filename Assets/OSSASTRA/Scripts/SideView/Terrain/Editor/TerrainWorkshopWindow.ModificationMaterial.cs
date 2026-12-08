/* 地下双网格和外壳填黑标记的原图对照，以及原场改造存档操作。 */
using System;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private int shellPreviewMode = 1;
        private Vector2? shellMarkStart;
        private TerrainShellMark shellMarkGesture;

        private void DrawModificationInterior(TerrainModificationConfig config)
        {
            var style = config.interior;
            EditorGUI.BeginChangeCheck();
            var texture = (Texture2D)EditorGUILayout.ObjectField("基础地下纹理", style.texture, typeof(Texture2D), false);
            var tint = EditorGUILayout.ColorField("内部材质色", style.tint);
            float reveal = EditorGUILayout.Slider("向实体显露（格）", style.revealCells, 1, 10);
            float softness = EditorGUILayout.Slider("暗部过渡（格）", style.softness, 0, Mathf.Min(5, reveal - 1));
            if (EditorGUI.EndChangeCheck())
                EditModification("调整地下显露", () =>
                {
                    style.texture = texture;
                    style.tint = tint;
                    style.revealCells = reveal;
                    style.softness = softness;
                });

            EditorGUILayout.LabelField("双网格形状", EditorStyles.boldLabel);
            for (int row = 0; row < 2; row++)
                using (new EditorGUILayout.HorizontalScope())
                    for (int i = row * 8; i < (row + 1) * 8; i++)
                    {
                        var tile = GUILayoutUtility.GetRect(34, 45, GUILayout.ExpandWidth(true));
                        if (GUI.Button(tile, GUIContent.none)) maskNumber = i;
                        DrawInteriorShape(new Rect(tile.center.x - 16, tile.y + 3, 32, 32), style, i);
                        if (maskNumber == i) EditorGUI.DrawRect(new Rect(tile.x + 3, tile.yMax - 4, tile.width - 6, 2), Color.cyan);
                    }
            using (new EditorGUI.DisabledScope(maskNumber == 0))
            {
                var variants = style.maskArt;
                var variant = variants != null && maskNumber < variants.Length ? variants[maskNumber] : null;
                var next = (TerrainArt)EditorGUILayout.ObjectField(maskNumber == 0 ? "全空 · 不绘制" : "此形状专用图（可选）",
                    variant, typeof(TerrainArt), false);
                if (maskNumber != 0 && next != variant)
                    EditModification("替换双网格图件", () =>
                    {
                        if (style.maskArt == null) style.maskArt = new TerrainArt[16];
                        else if (style.maskArt.Length != 16) Array.Resize(ref style.maskArt, 16);
                        style.maskArt[maskNumber] = next;
                    });
            }

            EditorGUILayout.Space(5);
            EditorGUILayout.LabelField("外壳填黑标记", EditorStyles.boldLabel);
            if (style.shellMarks.Count > 0)
            {
                shellIndex = Mathf.Clamp(shellIndex, 0, style.shellMarks.Count - 1);
                using (new EditorGUILayout.HorizontalScope())
                    for (int i = 0; i < Mathf.Min(7, style.shellMarks.Count); i++)
                    {
                        var thumb = GUILayoutUtility.GetRect(46, 42, GUILayout.ExpandWidth(true));
                        if (GUI.Button(thumb, GUIContent.none)) shellIndex = i;
                        TerrainWorkshopShelf.DrawArt(new Rect(thumb.x + 3, thumb.y + 3, thumb.width - 6, thumb.height - 6),
                            style.shellMarks[i]?.art, true, 0);
                        if (shellIndex == i) EditorGUI.DrawRect(new Rect(thumb.x + 3, thumb.yMax - 4, thumb.width - 6, 2), Color.cyan);
                    }
                if (style.shellMarks.Count > 7)
                    shellIndex = EditorGUILayout.IntSlider("标记序号", shellIndex + 1, 1, style.shellMarks.Count) - 1;
                var mark = style.shellMarks[shellIndex];
                if (mark != null) DrawShellMark(style, mark);
            }
            if (GUILayout.Button("添加外壳填黑标记"))
                EditModification("添加填黑标记", () =>
                {
                    style.shellMarks.Add(new TerrainShellMark());
                    shellIndex = style.shellMarks.Count - 1;
                });
        }

        private static void DrawInteriorShape(Rect screen, TerrainInteriorStyle style, int mask)
        {
            if (Event.current.type != EventType.Repaint) return;
            EditorGUI.DrawRect(screen, new Color(.09f, .12f, .15f));
            var art = style.maskArt != null && mask < style.maskArt.Length ? style.maskArt[mask] : null;
            foreach (var tile in TerrainInteriorGeometry.Quarters(mask, new TerrainPoint(0, 0)))
            {
                Rect area = tile.bounds;
                var target = new Rect(screen.x + (area.x + .5f) * screen.width, screen.y + (.5f - area.yMax) * screen.height,
                    area.width * screen.width, area.height * screen.height);
                var tex = art != null ? art.Image : style.texture;
                if (tex == null) EditorGUI.DrawRect(target, style.tint);
                else
                {
                    var uv = tile.uv;
                    if (art != null)
                    {
                        Rect source = art.UV;
                        uv = new Rect(source.x + (area.x + .5f) * source.width, source.y + (area.y + .5f) * source.height,
                            area.width * source.width, area.height * source.height);
                    }
                    var old = GUI.color;
                    GUI.color *= style.tint;
                    GUI.DrawTextureWithTexCoords(target, tex, uv, true);
                    GUI.color = old;
                }
            }
        }

        private void DrawShellMark(TerrainInteriorStyle style, TerrainShellMark mark)
        {
            EditorGUI.BeginChangeCheck();
            var art = (TerrainArt)EditorGUILayout.ObjectField("地表原图", mark.art, typeof(TerrainArt), false);
            var fill = EditorGUILayout.RectField("可替代填黑（归一化 UV）", mark.fill);
            float strength = EditorGUILayout.Slider("让位程度", mark.strength, 0, 1);
            if (EditorGUI.EndChangeCheck())
                EditModification("标定外壳让位范围", () =>
                {
                    mark.art = art;
                    mark.fill = Rect.MinMaxRect(Mathf.Clamp01(fill.xMin), Mathf.Clamp01(fill.yMin),
                        Mathf.Clamp01(fill.xMax), Mathf.Clamp01(fill.yMax));
                    mark.strength = strength;
                });
            if (art != null && art.Image != null)
            {
                shellPreviewMode = GUILayout.Toolbar(shellPreviewMode, new[] { "原图", "填黑标记", "显露预览" });
                var row = GUILayoutUtility.GetRect(250, 110, GUILayout.ExpandWidth(true));
                float ratio = art.PixelSize.x / Mathf.Max(1, art.PixelSize.y);
                float width = Mathf.Min(row.width, row.height * ratio);
                var fitted = new Rect(row.center.x - width * .5f, row.center.y - width / ratio * .5f, width, width / ratio);
                if (shellPreviewMode == 2)
                    DrawShellComposite(fitted, art, fill, strength, style);
                else
                {
                    GUI.DrawTextureWithTexCoords(fitted, art.Image, art.UV, true);
                    if (shellPreviewMode == 1)
                    {
                        fill = EditShellMarkFromImage(mark, fitted, fill);
                        EditorGUI.DrawRect(ImageRegion(fitted, fill), new Color(.1f, .8f, .78f, .35f));
                    }
                }
            }
            if (GUILayout.Button("移除此标记"))
                EditModification("移除外壳填黑标记", () => style.shellMarks.Remove(mark));
        }

        private Rect EditShellMarkFromImage(TerrainShellMark mark, Rect image, Rect saved)
        {
            var e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && image.Contains(e.mousePosition))
            {
                shellMarkGesture = mark;
                shellMarkStart = ImagePoint(image, e.mousePosition);
                e.Use();
            }
            if (shellMarkGesture != mark || !shellMarkStart.HasValue) return saved;
            if (e.type == EventType.MouseLeaveWindow || e.type == EventType.Ignore)
            {
                shellMarkGesture = null;
                shellMarkStart = null;
                return saved;
            }
            var a = shellMarkStart.Value;
            var b = ImagePoint(image, e.mousePosition);
            var region = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
            if (e.type == EventType.MouseDrag)
            {
                Repaint();
                e.Use();
            }
            if (e.type == EventType.MouseUp && e.button == 0)
            {
                shellMarkGesture = null;
                shellMarkStart = null;
                if (region.width > .005f && region.height > .005f)
                    EditModification("从原图框选可替换填黑", () => mark.fill = region);
                e.Use();
            }
            return region;
        }

        private static Vector2 ImagePoint(Rect image, Vector2 cursor) =>
            new Vector2(Mathf.Clamp01((cursor.x - image.x) / image.width), Mathf.Clamp01(1 - (cursor.y - image.y) / image.height));

        private static Rect ImageRegion(Rect image, Rect uv) =>
            new Rect(image.x + uv.xMin * image.width, image.y + (1 - uv.yMax) * image.height,
                uv.width * image.width, uv.height * image.height);

        private static void DrawShellComposite(Rect frame, TerrainArt art, Rect fill, float strength, TerrainInteriorStyle style)
        {
            if (Event.current.type != EventType.Repaint) return;
            EditorGUI.DrawRect(frame, new Color(.10f, .12f, .15f));
            Rect inner = ImageRegion(frame, fill);
            var previous = GUI.color;
            GUI.color *= style.tint;
            if (style.texture != null) GUI.DrawTexture(inner, style.texture, ScaleMode.ScaleAndCrop);
            else EditorGUI.DrawRect(inner, style.tint);
            GUI.color = previous;
            Draw(Rect.MinMaxRect(0, 0, fill.xMin, 1));
            Draw(Rect.MinMaxRect(fill.xMax, 0, 1, 1));
            Draw(Rect.MinMaxRect(fill.xMin, 0, fill.xMax, fill.yMin));
            Draw(Rect.MinMaxRect(fill.xMin, fill.yMax, fill.xMax, 1));
            GUI.color = new Color(previous.r, previous.g, previous.b, previous.a * (1 - strength));
            Draw(fill);
            GUI.color = previous;

            void Draw(Rect piece)
            {
                if (piece.width <= 0 || piece.height <= 0) return;
                var source = art.UV;
                var uv = new Rect(source.position + Vector2.Scale(piece.position, source.size),
                    Vector2.Scale(piece.size, source.size));
                GUI.DrawTextureWithTexCoords(ImageRegion(frame, piece), art.Image, uv, true);
            }
        }

        private void DrawModificationRun()
        {
            var active = root != null ? root.GetComponent<RuntimeTerrainStudy>() : null;
            if (active == null || active.State == null)
            {
                EditorGUILayout.HelpBox("此试玩场尚未启用地块改造。", MessageType.Info);
                return;
            }
            var state = active.State;
            EditorGUILayout.LabelField(map.name + " · 当前试玩", EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"已改动 {state.Snapshot.Changed.Count} 格");
            EditorGUILayout.SelectableLabel(state.SampleSavePath, EditorStyles.wordWrappedMiniLabel, GUILayout.Height(35));
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("保存改造")) status = active.SaveModification().Detail;
                if (GUILayout.Button("重载改造")) status = active.LoadModification().Detail;
                if (GUILayout.Button("重置试玩")) status = active.ResetModification().Detail;
            }
        }
    }
}
