using System;
using System.Collections.Generic;
using System.Linq;
using Ossastra.Characters.Rendering;
using Ossastra.WorldRendering.SideView;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Ossastra.SideView.TerrainWorkshop
{
    internal sealed class TerrainMapPreviewWindow : EditorWindow
    {
        private RenderTexture image;
        private string status;
        private string snapshot;
        private int sceneHandle;
        private bool awaitingEditMode;
        private SideViewAceLighting sourceLighting;
        private Camera sourceCamera;
        internal const string SnapshotPrefix = "Assets/__OssastraMapPreview_";
        private Scene previewScene;
        private Camera previewCamera;
        private SideViewRenderComparison comparison;
        private SideViewCharacterRendering characters;
        private TerrainWorkshopRoot[] workshopRoots = Array.Empty<TerrainWorkshopRoot>();
        [SerializeField] private bool previewPaused;
        private double nextFrame;
        private double refreshAt = double.PositiveInfinity;

        [MenuItem("OSSASTRA/正式地图/地图成片预览")]
        public static void Open() => GetWindow<TerrainMapPreviewWindow>("地图成片预览");

        private void OnEnable()
        {
            ObjectChangeEvents.changesPublished += Changed;
            Undo.postprocessModifications += Modified;
            Undo.undoRedoPerformed += Schedule;
            awaitingEditMode = EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode;
            EditorApplication.playModeStateChanged += PlayModeChanged;
            EditorApplication.update += Tick;
            Schedule();
        }

        private UndoPropertyModification[] Modified(UndoPropertyModification[] changes)
        {
            if (changes.Any(change => change.currentValue.target != sourceLighting ||
                (change.currentValue.propertyPath != "worldAmbient" && change.currentValue.propertyPath != "characterAmbient" &&
                 change.currentValue.propertyPath != "resolutionScale"))) Schedule();
            return changes;
        }

        private void Schedule() => refreshAt = Math.Min(refreshAt, EditorApplication.timeSinceStartup + .08);

        private void Changed(ref ObjectChangeEventStream changes)
        {
            var source = SceneManager.GetActiveScene();
            for (int i = 0; i < changes.length; i++)
            {
                switch (changes.GetEventType(i))
                {
                    case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                        changes.GetChangeGameObjectOrComponentPropertiesEvent(i, out var properties);
                        if (properties.scene == source && (!sourceLighting || properties.instanceId != sourceLighting.GetInstanceID())) Schedule();
                        break;
                    case ObjectChangeKind.CreateGameObjectHierarchy:
                        changes.GetCreateGameObjectHierarchyEvent(i, out var created);
                        if (created.scene == source) Schedule();
                        break;
                    case ObjectChangeKind.DestroyGameObjectHierarchy:
                        changes.GetDestroyGameObjectHierarchyEvent(i, out var destroyed);
                        if (destroyed.scene == source) Schedule();
                        break;
                    case ObjectChangeKind.ChangeGameObjectParent:
                        changes.GetChangeGameObjectParentEvent(i, out var parent);
                        if (parent.newScene == source || parent.previousScene == source) Schedule();
                        break;
                    case ObjectChangeKind.ChangeGameObjectStructure:
                        changes.GetChangeGameObjectStructureEvent(i, out var structure);
                        if (structure.scene == source) Schedule();
                        break;
                    case ObjectChangeKind.ChangeAssetObjectProperties:
                        changes.GetChangeAssetObjectPropertiesEvent(i, out var asset);
                        var obj = EditorUtility.InstanceIDToObject(asset.instanceId);
                        if (EditorUtility.IsPersistent(obj) && (obj is ScriptableObject || obj is Material || obj is Texture)) Schedule();
                        break;
                }
            }
        }

        private void PlayModeChanged(PlayModeStateChange state)
        {
            awaitingEditMode = state != PlayModeStateChange.EnteredEditMode;
            refreshAt = double.PositiveInfinity;
            status = null;
            ReleasePreview();
            if (!awaitingEditMode) Schedule();
            Repaint();
        }

        private void Tick()
        {
            if (previewPaused || awaitingEditMode || EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
            var scene = SceneManager.GetActiveScene();
            if (scene.handle != sceneHandle)
            {
                sceneHandle = scene.handle;
                Schedule();
            }
            double now = EditorApplication.timeSinceStartup;
            if (now < nextFrame) return;
            nextFrame = now + 1.0 / 30;
            try
            {
                if (now >= refreshAt)
                {
                    refreshAt = double.PositiveInfinity;
                    ReleasePreview();
                    Capture(scene);
                }
                if (!previewCamera) return;
                var owner = comparison.LightMapOwner;
                owner.CopyPreviewAmbientFrom(sourceLighting);
                characters.PrepareEditorPreviewMeshes();
                RenderPreview();
                status = null;
            }
            catch (Exception ex)
            {
                ReleasePreview();
                status = ex.Message;
                Debug.LogException(ex);
            }
            Repaint();
        }

        private void OnGUI()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { EditorGUILayout.HelpBox("Play 中请查看 Game 视图。", MessageType.Info); return; }
            if (GUILayout.Button(previewPaused ? "继续实时预览" : "暂停实时预览", EditorStyles.toolbarButton))
            {
                previewPaused = !previewPaused;
                if (previewPaused) ReleasePreview();
                else Schedule();
            }
            if (status != null) { EditorGUILayout.HelpBox(status, MessageType.Warning); return; }
            if (image) GUI.DrawTexture(GUILayoutUtility.GetRect(1, 10000, 1, 10000), image, ScaleMode.ScaleToFit, false);
        }

        private void Capture(Scene source)
        {
            var sourceComparison = source.isLoaded
                ? source.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<SideViewRenderComparison>()).FirstOrDefault()
                : null;
            if (!sourceComparison) throw new InvalidOperationException("当前地图缺少 OSLight 相机。");
            sourceLighting = sourceComparison.LightMapOwner;
            sourceCamera = sourceComparison.GetComponent<Camera>();
            // 保存临时副本以保留未保存属性及跨根引用，所有运行材质只绑定到预览场景。
            if (string.IsNullOrEmpty(snapshot)) snapshot = AssetDatabase.GenerateUniqueAssetPath(SnapshotPrefix + Guid.NewGuid().ToString("N") + ".unity");
            if (!EditorSceneManager.SaveScene(source, snapshot, true)) throw new InvalidOperationException("地图预览快照写入失败。");
            previewScene = EditorSceneManager.NewPreviewScene();
            var staging = EditorSceneManager.OpenScene(snapshot, OpenSceneMode.Additive);
            try
            {
                foreach (var root in staging.GetRootGameObjects())
                    SceneManager.MoveGameObjectToScene(root, previewScene);
            }
            finally { EditorSceneManager.CloseScene(staging, true); }
            var roots = previewScene.GetRootGameObjects();
            workshopRoots = roots.SelectMany(r => r.GetComponentsInChildren<TerrainWorkshopRoot>()).ToArray();
            foreach (var workshop in workshopRoots) workshop.RegisterPreviewAtmosphere();
            comparison = roots.SelectMany(r => r.GetComponentsInChildren<SideViewRenderComparison>()).First();
            var camera = comparison.GetComponent<Camera>();
            // Only explicit offscreen requests should render cameras from the snapshot.
            foreach (var root in roots)
                foreach (var snapshotCamera in root.GetComponentsInChildren<Camera>(true))
                    snapshotCamera.enabled = false;
            previewCamera = camera;
            camera.scene = previewScene;
            camera.overrideSceneCullingMask = EditorSceneManager.GetSceneCullingMask(previewScene);
            var catalog = camera.GetComponent<SideViewComparisonCardCatalog>();
            var entries = new List<SideViewComparisonCardCatalog.Entry>();
            foreach (var decor in roots.SelectMany(r => r.GetComponentsInChildren<TerrainSceneDecoration>()))
                if (decor.isActiveAndEnabled && decor.AssignedLayer is TerrainLayer layer)
                    entries.AddRange(decor.ComparisonCards(layer));
            foreach (var piece in roots.SelectMany(r => r.GetComponentsInChildren<TerrainPrefabPiece>()))
                if (piece.isActiveAndEnabled && piece.AssignedLayer is TerrainLayer pieceLayer)
                {
                    piece.Apply();
                    entries.AddRange(piece.ComparisonCards(pieceLayer));
                }
            foreach (var card in roots.SelectMany(r => r.GetComponentsInChildren<TerrainWorkshopCardPolicy>()))
            {
                var map = card.GetComponentInParent<TerrainWorkshopRoot>()?.map;
                var layer = map?.Layer(card.LayerId);
                var renderer = card.GetComponent<Renderer>();
                if (layer != null && renderer && renderer.sharedMaterial)
                    entries.Add(TerrainWorkshopCardPolicy.Describe(layer.kind, layer.light, renderer));
            }
            if (catalog && entries.Count > 0) catalog.SetRuntimeCards(comparison, entries.ToArray(), entries.Select(e => e.Renderer).ToArray());
            characters = camera.GetComponent<SideViewCharacterRendering>();
            var hero = characters.actors.FirstOrDefault(a => a && a.name.Contains("Blue")) ?? characters.actors.First(a => a);
            characters.BeginEditorPreview();
            comparison.BeginEditorPreview(hero.transform.position);
        }

        private void RenderPreview()
        {
            int width = Mathf.Max(1, sourceCamera.pixelWidth);
            int height = Mathf.Max(1, sourceCamera.pixelHeight);
            if (!image || image.width != width || image.height != height)
            {
                if (image) DestroyImmediate(image);
                image = new RenderTexture(width, height, 24) { hideFlags = HideFlags.HideAndDontSave };
            }
            try
            {
                RenderPipeline.SubmitRenderRequest(previewCamera, new RenderPipeline.StandardRequest { destination = image });
            }
            finally
            {
                SideViewRenderComparison.FinishEditorPreviewFrame();
            }
        }

        private void ReleasePreview()
        {
            if (!previewScene.IsValid()) return;
            try
            {
                foreach (var workshop in workshopRoots) if (workshop) workshop.UnregisterPreviewAtmosphere();
                try { if (comparison) comparison.EndEditorPreview(); }
                finally { if (characters) characters.EndEditorPreview(); }
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(previewScene);
                previewScene = default;
                previewCamera = null;
                comparison = null;
                characters = null;
                workshopRoots = Array.Empty<TerrainWorkshopRoot>();
            }
        }
        private void OnDisable()
        {
            ObjectChangeEvents.changesPublished -= Changed;
            Undo.postprocessModifications -= Modified;
            Undo.undoRedoPerformed -= Schedule;
            EditorApplication.playModeStateChanged -= PlayModeChanged;
            EditorApplication.update -= Tick;
            ReleasePreview();
            if (image) DestroyImmediate(image);
            if (!string.IsNullOrEmpty(snapshot)) AssetDatabase.DeleteAsset(snapshot);
        }
    }
}
