using Ossastra.Commerce.Presentation;
using Ossastra.WorldRendering.SideView;
using UnityEditor;
using UnityEngine;

namespace Ossastra.Commerce.Editor
{
    [CustomEditor(typeof(CharacterPortraitProfile))]
    internal sealed class CharacterPortraitProfileEditor : UnityEditor.Editor
    {
        private static readonly string[] Modes = { "A 原色", "B 共享调色", "C 调色＋环境色" };
        public override bool RequiresConstantRepaint() => Application.isPlaying;

        public override void OnInspectorGUI()
        {
            var profile = (CharacterPortraitProfile)target;
            serializedObject.Update();
            DrawPropertiesExcluding(serializedObject, "m_Script", "atmosphere");
            serializedObject.ApplyModifiedProperties();
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("立绘场景调色", EditorStyles.boldLabel);

            bool playing = Application.isPlaying;
            if (playing)
                EditorGUILayout.LabelField("当前显示", profile.HasAtmospherePreview ? "本次试玩预览" : "已保存的配置");
            var value = profile.EffectiveAtmosphere;
            EditorGUI.BeginChangeCheck();
            value.mode = (PortraitAtmosphereMode)GUILayout.Toolbar((int)value.mode, Modes);
            using (new EditorGUI.DisabledScope(value.mode == PortraitAtmosphereMode.Original))
            {
                value.colorStrength = EditorGUILayout.Slider("颜色跟随强度", value.colorStrength, 0, 1);
                value.lightStrength = EditorGUILayout.Slider("明暗跟随强度", value.lightStrength, 0, 1);
            }
            using (new EditorGUI.DisabledScope(value.mode != PortraitAtmosphereMode.SharedWithAmbient))
                value.ambientStrength = EditorGUILayout.Slider("环境色跟随强度", value.ambientStrength, 0, 1);
            bool changed = EditorGUI.EndChangeCheck();
            if (GUILayout.Button("恢复推荐值（B 档）"))
            {
                value = PortraitAtmosphereResponse.Recommended;
                changed = true;
            }
            if (changed)
            {
                if (playing) profile.SetAtmospherePreview(value);
                else Assign(profile, value);
            }
            if (!playing) return;

            using (new EditorGUI.DisabledScope(!profile.HasAtmospherePreview))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("回到已保存的配置")) profile.ClearAtmospherePreview();
                    if (GUILayout.Button("将预览保存到此立绘"))
                    {
                        Assign(profile, value);
                        AssetDatabase.SaveAssetIfDirty(profile);
                        profile.ClearAtmospherePreview();
                    }
                }
            }
            var grade = SideViewPortraitGrade.Current;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("当前场景成片", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.ObjectField("来源相机", grade.Camera, typeof(Camera), true);
                EditorGUILayout.ObjectField("目标氛围预设", grade.TargetProfile, typeof(SceneAtmosphereProfileSO), false);
                EditorGUILayout.ObjectField("颜色曲线纹理", grade.Lut, typeof(Texture), false);
            }
            EditorGUILayout.LabelField("有效颜色来源", grade.Valid ? "有" : "无，使用立绘原色");
            EditorGUILayout.LabelField("成片状态", grade.Status ?? "等待主相机提交成片");
            if (!grade.Valid) return;
            EditorGUILayout.LabelField("渲染方案", grade.Recipe.ToString());
            EditorGUILayout.LabelField("过渡进度", grade.Progress.ToString("P0"));
            EditorGUILayout.LabelField("颜色曲线", grade.Curves ? "启用" : "跳过");
            EditorGUILayout.LabelField("饱和度／亮度／对比度",
                $"{grade.Saturation:0.###} ／ {grade.Brightness:0.###} ／ {grade.Contrast:0.###}");
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ColorField("环境色（Alpha 为权重）", grade.Ambient);
        }

        private static void Assign(CharacterPortraitProfile profile, PortraitAtmosphereResponse value)
        {
            Undo.RecordObject(profile, "设置立绘场景调色");
            profile.atmosphere = value;
            EditorUtility.SetDirty(profile);
        }
    }
}
