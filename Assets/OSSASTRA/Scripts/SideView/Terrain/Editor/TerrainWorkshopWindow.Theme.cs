using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private void DrawThemeShelf()
        {
            using var edit = new EditorGUI.DisabledScope(!CanEdit);
            var theme = (TerrainMapTheme)EditorGUILayout.ObjectField("地形主题",map.theme,typeof(TerrainMapTheme),false);
            if (theme != map.theme)
            {
                Undo.RecordObject(map,"切换地形主题");
                map.theme = theme;
                EditorUtility.SetDirty(map);
                brushShelfOpen = true;
            }
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel("当前地形画笔");
            var art = kit && kit.themeLibrary ? kit.themeLibrary.items.FirstOrDefault(a=>a && a.Image) : null;
            var icon = art ? AssetPreview.GetAssetPreview(art.sprite ? (UnityEngine.Object)art.sprite : art.Image) : null;
            if (GUILayout.Button(new GUIContent(kit ? BrushName(kit) : "选择画笔",icon), GUILayout.Height(32)))
                brushShelfOpen = !brushShelfOpen;
            if (kit && GUILayout.Button("编辑画笔",GUILayout.Width(80))) materialView=MaterialView.Rules;
            EditorGUILayout.EndHorizontal();
            if (theme && theme.layerPresets.Length>0 && GUILayout.Button("将主题图层预设应用到本图"))
                Edit("应用主题图层预设",()=>
                {
                    foreach(var preset in theme.layerPresets.Where(l=>l!=null))
                    {
                        var existing=map.Layer(preset.Id);
                        if(existing==null) map.layers=map.layers.Append(preset.Copy()).ToArray();
                        else existing.CopyDrawingFrom(preset);
                    }
                });
            if (!brushShelfOpen) return;
            brushSearch=EditorGUILayout.TextField("搜索画笔",brushSearch);
            bool Matches(string title) => title.IndexOf(brushSearch,StringComparison.CurrentCultureIgnoreCase)>=0;
            EditorGUILayout.LabelField("基础地形",EditorStyles.boldLabel);
            var brushes=theme ? theme.terrainBrushes : map.kits.Where(k=>k && k.UsesLibrary).Select(k=>k.themeLibrary).ToArray();
            foreach(var library in brushes.Where(l=>l && Matches(l.name)).Distinct())
                if(BrushTile(library.name,library.items.FirstOrDefault(a=>a && a.Image))) SelectPlatformBrush(library);
            if (!theme)
            {
                foreach(var old in map.kits.Where(k=>k && !k.UsesLibrary && Matches(k.name)))
                    if(BrushTile(old.name,old.rules.FirstOrDefault(r=>r?.art)?.art))
                    {
                        kit=old;
                        Undo.RecordObject(map,"选择已有画笔");
                        map.sourceLibraryOverride=null;
                        EditorUtility.SetDirty(map);
                        captureBrush=true; brush=Brush.Paint;
                    }
                pendingTheme=(TerrainKit)EditorGUILayout.ObjectField("加入已有套件",pendingTheme,typeof(TerrainKit),false);
                if(pendingTheme && !map.kits.Contains(pendingTheme) && (EditingExperiment || !TerrainWorkshopScenes.IsExperimentalAsset(pendingTheme)))
                    if(GUILayout.Button("加入本图")) AddMapTheme(pendingTheme);
            }
            if(theme)
            {
                EditorGUILayout.LabelField("地形修饰",EditorStyles.boldLabel);
                foreach(var family in theme.decorBrushes.Where(f=>f && Matches(f.name)).Distinct())
                    if(BrushTile(family.name,family.members.FirstOrDefault(m=>m?.art)?.art))
                    {
                        tab=DecorTab; decorPage=0;
                        ChooseFamily(family,TerrainMap.FrontDecorId);
                    }
                var added=EditorGUILayout.ObjectField("拖入画笔加入主题",null,typeof(ScriptableObject),false);
                if(added is TerrainLibrary ground && !theme.terrainBrushes.Contains(ground))
                {
                    Undo.RecordObject(theme,"加入地形画笔");
                    theme.terrainBrushes=theme.terrainBrushes.Append(ground).ToArray();
                    EditorUtility.SetDirty(theme);
                    SelectPlatformBrush(ground);
                }
                else if(added is TerrainFamily decor && !theme.decorBrushes.Contains(decor))
                {
                    Undo.RecordObject(theme,"加入修饰画笔");
                    theme.decorBrushes=theme.decorBrushes.Append(decor).ToArray();
                    EditorUtility.SetDirty(theme);
                }
            }
            else
            {
                var ground=(TerrainLibrary)EditorGUILayout.ObjectField("拖入画笔用于本图",null,typeof(TerrainLibrary),false);
                if(ground) SelectPlatformBrush(ground);
            }
        }

        private static bool BrushTile(string title,TerrainArt art)
        {
            var rect=EditorGUILayout.GetControlRect(false,36);
            bool clicked=GUI.Button(rect,GUIContent.none);
            if(art && art.Image && art.PixelSize.y>0)
            {
                var size=art.PixelSize*Mathf.Min(72/ art.PixelSize.x,30/art.PixelSize.y);
                GUI.DrawTextureWithTexCoords(new Rect(new Vector2(rect.x+40,rect.center.y)-size/2,size),art.Image,art.UV);
            }
            rect.xMin+=82;
            GUI.Label(rect,title);
            return clicked;
        }
    }
}
