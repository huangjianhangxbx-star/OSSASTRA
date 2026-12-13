// 蓝花的本地姿态预览和新实例身份。预览只覆盖渲染参数，不接触游戏存档。
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Ossastra.Interaction.Editor
{
    [CustomEditor(typeof(SaveFlowerView))]
    internal sealed class SaveFlowerEditor : UnityEditor.Editor
    {
        private float phase;
        private bool preview;
        public override void OnInspectorGUI()
        {
            var flower = (SaveFlowerView)target;
            if (DrawDefaultInspector() && !EditorUtility.IsPersistent(flower))
            {
                flower.RefreshWind();
                if (preview) { flower.EndPreview(); flower.Preview(phase); }
                SceneView.RepaintAll();
            }
            if (Application.isPlaying || !flower.Configured || EditorUtility.IsPersistent(flower)) return;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("仅预览外观，不触发存档",EditorStyles.boldLabel);
            float previous = phase;
            phase = EditorGUILayout.Slider("开花进度",phase,0,3);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("地表蓝光")) phase=0;
                if (GUILayout.Button("双藤")) phase=.72f;
                if (GUILayout.Button("星露")) phase=.88f;
                if (GUILayout.Button("花苞")) phase=1;
                if (GUILayout.Button("光环")) phase=2.10f;
                if (GUILayout.Button("盛开")) phase=3;
            }
            if (previous != phase)
            {
                flower.Preview(phase);
                preview=true;
                SceneView.RepaintAll();
            }
        }

        private void OnDisable()
        {
            if (preview && target is SaveFlowerView view && view != null && !Application.isPlaying) view.EndPreview();
        }
    }

    [InitializeOnLoad]
    internal static class SaveFlowerPlacement
    {
        static SaveFlowerPlacement() => ObjectChangeEvents.changesPublished += OnChanges;
        private static void OnChanges(ref ObjectChangeEventStream changes)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer) return;
            for (int i = 0; i < changes.length; i++)
            {
                if (changes.GetEventType(i) != ObjectChangeKind.CreateGameObjectHierarchy) continue;
                changes.GetCreateGameObjectHierarchyEvent(i, out var created);
                if (!created.scene.IsValid() || !created.scene.isLoaded || EditorSceneManager.IsPreviewScene(created.scene)) continue;
                var root = EditorUtility.InstanceIDToObject(created.instanceId) as GameObject;
                if (root == null || PrefabStageUtility.GetPrefabStage(root) != null) continue;
                foreach (var view in root.GetComponentsInChildren<SaveFlowerView>(true))
                    EditorApplication.delayCall += () => Initialize(view);
            }
        }

        private static void Initialize(SaveFlowerView view)
        {
            if (view == null || EditorApplication.isPlayingOrWillChangePlaymode || EditorUtility.IsPersistent(view) ||
                !view.gameObject.scene.isLoaded || EditorSceneManager.IsPreviewScene(view.gameObject.scene) ||
                PrefabStageUtility.GetPrefabStage(view.gameObject) != null || !view.TryGetComponent<SceneInteractable>(out var point)) return;
            if (SceneInteractableEditor.HasInheritedId(point) || string.IsNullOrWhiteSpace(point.StableId) ||
                SceneInteractableEditor.HasDuplicate(point)) SceneInteractableEditor.AssignNewId(point);
        }
    }
}
