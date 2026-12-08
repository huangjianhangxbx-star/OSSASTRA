using Ossastra.CharacterLighting.Rendering;
using Ossastra.Characters.Rendering;
using UnityEngine;

namespace Ossastra.WorldRendering.SideView
{
    public sealed partial class SideViewOSLightControls
    {
        private static readonly string[] ContourViews = { "最终成片", "覆盖", "形状", "外部空气", "边界", "纯白边带" };
        private bool contourExpanded;
        private bool highlightExpanded;
        private bool previewBeforeSharedGrade;
        private CharacterExteriorContourView contourView;

        internal bool PreviewBeforeSharedGrade => previewBeforeSharedGrade;

        private void ApplyLook03(int actor, SideViewOSLightSettings.SourceLook look)
        {
            characters.SetExteriorContour(actor, look.exteriorContour,
                actor == slot && look.exteriorContour ? contourView : CharacterExteriorContourView.Final);
            characters.SetLook03Highlight(actor, look.softHighlight ? look.softHighlightStrength : 0,
                look.softHighlight ? look.brightColorProtection : 0);
        }

        private void DrawLook03Contour(SideViewOSLightSettings.SourceLook look)
        {
            if (GUILayout.Button(contourExpanded ? "▾ 整体轮廓边光" : "▸ 整体轮廓边光"))
            {
                contourExpanded = !contourExpanded;
                if (!contourExpanded) ResetContourView();
            }
            if (!contourExpanded) return;

            look.exteriorContour = GUILayout.Toggle(look.exteriorContour, "整体外轮廓候选");
            GUILayout.Label("宽度按 1080p 像素设定，宽边推荐整体外轮廓。");
            DrawRimSettings(look);
            float backlightWidth = look.backlightRimWidth > 0
                ? look.backlightRimWidth : SideViewCharacterRendering.DNewDefaultBacklightWidth;
            float backlightStrength = look.backlightRimWidth > 0 ? look.backlightRimStrength : 1f;
            look.backlightRimWidth = Field("逆光边宽", backlightWidth, 1f, SideViewCharacterRendering.DNewMaximumRimWidth);
            look.backlightRimStrength = Field("逆光边强", backlightStrength, 0f, 2f);
            float innerPixels = characters.ActualRimPixels(look.innerWidth);
            float backlightPixels = characters.ActualRimPixels(look.backlightRimWidth);
            if (innerPixels > 0)
                GUILayout.Label($"当前像素宽度上限 · 内光 {innerPixels:0.0} / 逆光 {backlightPixels:0.0}");
            if (!look.exteriorContour)
            {
                contourView = CharacterExteriorContourView.Final;
                return;
            }

            bool ready = characters.ExteriorContourReady(slot);
            GUILayout.Label(ready
                ? $"缓存 {characters.ExteriorContourBytes / 1048576f:0.0} MiB"
                : "候选等待 · " + characters.ExteriorContourStatus);
            contourView = (CharacterExteriorContourView)GUILayout.SelectionGrid((int)contourView, ContourViews, 3);
            if (contourView == CharacterExteriorContourView.Final || contourView == CharacterExteriorContourView.WhiteBand)
                return;

            Texture preview = characters.ExteriorContourPreview;
            if (!ready || !preview) return;
            Rect display = GUILayoutUtility.GetRect(80f, 130f, GUILayout.ExpandWidth(true));
            GUI.DrawTextureWithTexCoords(display, preview, characters.ExteriorContourPreviewUv(slot), false);
        }

        private void DrawLook03Highlight(SideViewOSLightSettings.SourceLook look)
        {
            if (GUILayout.Button(highlightExpanded ? "▾ 亮部与肤色" : "▸ 亮部与肤色"))
            {
                highlightExpanded = !highlightExpanded;
                if (!highlightExpanded) previewBeforeSharedGrade = false;
            }
            if (!highlightExpanded) return;

            look.highlightEnabled = GUILayout.Toggle(look.highlightEnabled, "亮部保护");
            if (look.highlightEnabled)
            {
                look.highlightProtection = Field("原补光约束", look.highlightProtection, 0, 1);
                look.softHighlight = GUILayout.Toggle(look.softHighlight, "高亮柔压候选");
                if (look.softHighlight)
                {
                    look.softHighlightStrength = Field("高亮柔压", look.softHighlightStrength, 0, 1);
                    look.brightColorProtection = Field("高亮保色", look.brightColorProtection, 0, 1);
                }
            }
            GUILayout.Label(ActorName(slot) + (look.highlightEnabled && look.softHighlight
                ? $" · 高亮柔压 {look.softHighlightStrength:0.00} / 保色 {look.brightColorProtection:0.00}"
                : look.highlightEnabled ? " · 原补光约束" : " · 亮部保护关闭"));
            previewBeforeSharedGrade = GUILayout.Toggle(previewBeforeSharedGrade, "查看共同成片前（暂停 Bloom 和颜色曲线）");
        }

        private void ResetContourView()
        {
            if (contourView == CharacterExteriorContourView.Final) return;
            contourView = CharacterExteriorContourView.Final;
            if (characters && profiles[slot])
                characters.SetExteriorContour(slot, profiles[slot].newLook.exteriorContour);
        }

        private void RestoreLook03Diagnostics()
        {
            ResetContourView();
            previewBeforeSharedGrade = false;
            RestoreLocalAtmosphereComparison();
        }
    }
}
