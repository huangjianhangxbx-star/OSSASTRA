using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Ossastra.WorldRendering.SideView.Editor
{
    [CustomEditor(typeof(SideViewHybridLighting))]
    internal sealed class SideViewHybridLightingEditor : UnityEditor.Editor
    {
        private static readonly string[] Views =
            { "正常画面", "体素底色", "体素世界法线", "体素主光漫反射", "主灯阴影", "可见表面", "场景深度" };
        private SideViewHybridDiagnosticsPreset draft;
        private SideViewHybridDiagnosticsPreset source;
        private SerializedObject draftObject;

        private void OnDisable()
        {
            if (!draft) return;
            var hybrid = target as SideViewHybridLighting;
            if (hybrid != null && ReferenceEquals(hybrid.Diagnostics, draft.settings)) hybrid.SetDiagnostics(null);
            DestroyImmediate(draft);
        }

        public override bool RequiresConstantRepaint() => EditorApplication.isPlaying;

        public override void OnInspectorGUI()
        {
            if (!EditorApplication.isPlaying)
            {
                DrawDefaultInspector();
                EditorGUILayout.HelpBox("进入本场 Play，检查当前相机的三维受光、角色边光和实际遮挡。", MessageType.Info);
                return;
            }

            var hybrid = (SideViewHybridLighting)target;
            if (!draft)
            {
                draft = CreateInstance<SideViewHybridDiagnosticsPreset>();
                draft.hideFlags = HideFlags.HideAndDontSave;
                draftObject = new SerializedObject(draft);
            }
            draftObject.Update();
            var values = draftObject.FindProperty(nameof(SideViewHybridDiagnosticsPreset.settings));
            EditorGUILayout.LabelField("混合光照诊断", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("URP 主灯和补光",
                (hybrid.KeyValid ? "主灯命中" : "主灯未命中") + "  /  补光索引 " + hybrid.FillIndex);
            EditorGUILayout.LabelField("登记的可见三维渲染器",
                hybrid.LastSurfaceRendererCount + " 个  /  豁免 " + hybrid.LastSurfaceExemptCount + " 个");
            var view = values.FindPropertyRelative(nameof(SideViewHybridDiagnostics.view));
            view.enumValueIndex = EditorGUILayout.Popup("游戏画面", view.enumValueIndex, Views);
            if (view.enumValueIndex == (int)SideViewHybridDiagnosticView.Coverage)
                EditorGUILayout.HelpBox("绿色参与共同效果，红色为豁免，灰蓝色为未登记的不透明面。", MessageType.None);

            EditorGUILayout.LabelField("三维灯和阴影", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                Toggle(values, nameof(SideViewHybridDiagnostics.key), "主光");
                Toggle(values, nameof(SideViewHybridDiagnostics.fill), "补光");
                Toggle(values, nameof(SideViewHybridDiagnostics.local), "局部灯");
                Toggle(values, nameof(SideViewHybridDiagnostics.shadows), "真实阴影");
            }
            EditorGUILayout.PropertyField(values.FindPropertyRelative(nameof(SideViewHybridDiagnostics.keyAngle)), new GUIContent("主光转角"));
            EditorGUILayout.PropertyField(values.FindPropertyRelative(nameof(SideViewHybridDiagnostics.localOffset)), new GUIContent("局部灯偏移"));
            EditorGUILayout.LabelField("OSLight", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                Toggle(values, nameof(SideViewHybridDiagnostics.roleLights), "角色局部灯");
                Toggle(values, nameof(SideViewHybridDiagnostics.roleEdges), "角色边光");
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                Toggle(values, nameof(SideViewHybridDiagnostics.spot), "背景光斑");
                Toggle(values, nameof(SideViewHybridDiagnostics.groundMask), "地形暗部");
                Toggle(values, nameof(SideViewHybridDiagnostics.air), "背景空气");
                Toggle(values, nameof(SideViewHybridDiagnostics.beams), "光束");
            }
            Toggle(values, nameof(SideViewHybridDiagnostics.grade), "最终调色与泛光");
            if (draftObject.ApplyModifiedProperties()) Apply(hybrid);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(EditorApplication.isPaused ? "继续播放" : "暂停以便对照"))
                    EditorApplication.isPaused = !EditorApplication.isPaused;
                if (GUILayout.Button("恢复场景预设"))
                {
                    draft.settings = new SideViewHybridDiagnostics();
                    source = null;
                    hybrid.SetDiagnostics(null);
                    RepaintGameView();
                }
            }
            var input = (SideViewHybridDiagnosticsPreset)EditorGUILayout.ObjectField("读取候选", source,
                typeof(SideViewHybridDiagnosticsPreset), false);
            if (input != source)
            {
                source = input;
                if (source != null)
                {
                    draft.settings = JsonUtility.FromJson<SideViewHybridDiagnostics>(JsonUtility.ToJson(source.settings));
                    Apply(hybrid);
                }
            }
            if (GUILayout.Button("另存为独立候选")) SaveCandidate();
        }

        private static void Toggle(SerializedProperty settings, string property, string label)
        {
            var entry = settings.FindPropertyRelative(property);
            entry.boolValue = GUILayout.Toggle(entry.boolValue, label, GUILayout.ExpandWidth(false));
        }

        private void Apply(SideViewHybridLighting hybrid)
        {
            hybrid.SetDiagnostics(draft.settings);
            RepaintGameView();
        }

        private void SaveCandidate()
        {
            string path = EditorUtility.SaveFilePanelInProject("另存混合光照候选", "混合光照候选", "asset",
                "将当前诊断设置另存为独立资产。");
            if (string.IsNullOrEmpty(path)) return;
            var candidate = Instantiate(draft);
            candidate.hideFlags = HideFlags.None;
            AssetDatabase.CreateAsset(candidate, AssetDatabase.GenerateUniqueAssetPath(path));
            AssetDatabase.SaveAssetIfDirty(candidate);
            source = candidate;
            EditorGUIUtility.PingObject(candidate);
        }

        private static void RepaintGameView()
        {
            EditorApplication.QueuePlayerLoopUpdate();
            InternalEditorUtility.RepaintAllViews();
        }
    }
}
