using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        [SerializeField] private bool showFocusHighlight = true;
        private string focusedLayerId;
        private Bounds? focusAnchor;
        private int[] focusedRenderers = Array.Empty<int>();
        private bool placingLayerStamp;

        private bool IsUniqueLayer(TerrainLayer layer) => layer != null && map != null &&
            ReferenceEquals(map.Layer(layer.Id),layer) && !map.layers.Any(other =>
                other != null && other != layer && other.Id == layer.Id);

        private void ScanSceneLayers()
        {
            if (sceneLayers != null && scannedLayerRoot == root && EditorApplication.timeSinceStartup < nextLayerScan) return;
            scannedLayerRoot = root;
            nextLayerScan = EditorApplication.timeSinceStartup + 1;
            var baked = root != null ? root.transform.Find(TerrainWorkshopBake.OutputName) : null;
            var renderers = root == null ? Enumerable.Empty<Renderer>() : root.gameObject.scene.GetRootGameObjects()
                .SelectMany(go => go.GetComponentsInChildren<Renderer>(true))
                .Where(r => (baked == null || !r.transform.IsChildOf(baked)) &&
                    (r.GetComponentInParent<TerrainWorkshopRoot>() is not TerrainWorkshopRoot owner || owner == root));
            sceneLayers = renderers.ToLookup(SceneLayer);
            if (!string.IsNullOrEmpty(focusedLayerId)) UpdateFocusRenderers(map?.Layer(focusedLayerId));
        }

        private void UpdateFocusRenderers(TerrainLayer layer)
        {
            var ids = new List<int>();
            if (IsUniqueLayer(layer) && root != null && root.map == map)
            {
                var baked = root.transform.Find(TerrainWorkshopBake.OutputName);
                if (layer.presentation == TerrainPresentation.Mesh3D)
                    ids.AddRange(SceneMeshes(layer).SelectMany(instance => instance.Renderers)
                        .Where(renderer => renderer != null && renderer.enabled && renderer.gameObject.activeInHierarchy)
                        .Select(renderer => renderer.GetInstanceID()));
                if (baked != null)
                    foreach (Transform child in baked)
                    {
                        var policy = child.GetComponent<TerrainWorkshopCardPolicy>();
                        bool matches = !string.IsNullOrEmpty(policy?.LayerId) ? policy.LayerId == layer.Id :
                            layer.Id == TerrainMap.DefaultLayerId(layer.kind) &&
                            child.name.StartsWith("画片 " + layer.kind + " ",StringComparison.Ordinal);
                        if (matches && child.TryGetComponent<Renderer>(out var renderer) && renderer.enabled && child.gameObject.activeInHierarchy)
                            ids.Add(renderer.GetInstanceID());
                    }
                if (sceneLayers != null)
                    ids.AddRange(sceneLayers[layer].Where(r => r != null && r.enabled && r.gameObject.activeInHierarchy).Select(r => r.GetInstanceID()));
            }
            focusedRenderers = ids.ToArray();
        }

        private Bounds PartWorldBounds(TerrainPart p)
        {
            var matrix = TerrainWorkshopBake.DisplayPlane(root.transform, map, p);
            var bounds = new Bounds(matrix.MultiplyPoint3x4(p.A),Vector3.zero);
            bounds.Encapsulate(matrix.MultiplyPoint3x4(p.B));
            bounds.Encapsulate(matrix.MultiplyPoint3x4(p.C));
            bounds.Encapsulate(matrix.MultiplyPoint3x4(p.D));
            return bounds;
        }

        private bool FindFocusAnchor(TerrainLayer layer, SceneView view, TerrainPart part, Renderer external, out Bounds bounds)
        {
            bounds = default;
            if (!IsUniqueLayer(layer) || root == null || root.map != map) return false;
            if (external != null)
            {
                if (sceneLayers == null || !sceneLayers[layer].Contains(external)) return false;
                bounds = external.bounds;
                return true;
            }
            if (part != null)
            {
                if (map.Layer(part.Layer,part.LayerId) != layer || result == null || !result.Parts.Contains(part)) return false;
                bounds = PartWorldBounds(part);
                return true;
            }
            var pivot = view != null ? view.pivot : root.transform.position;
            var pieces = layer.presentation == TerrainPresentation.Mesh3D
                ? SceneMeshes(layer).SelectMany(instance => instance.Renderers).Where(renderer => renderer != null).Select(renderer => renderer.bounds)
                : result?.Parts.Where(p => map.Layer(p.Layer,p.LayerId) == layer).Select(PartWorldBounds) ?? Enumerable.Empty<Bounds>();
            var found = sceneLayers == null ? Enumerable.Empty<Bounds>() : sceneLayers[layer].Where(r => r != null).Select(r => r.bounds);
            float nearest = float.PositiveInfinity;
            foreach (var item in pieces.Concat(found))
            {
                float distance = (item.center - pivot).sqrMagnitude;
                if (distance >= nearest) continue;
                bounds = item;
                nearest = distance;
            }
            return nearest < float.PositiveInfinity;
        }

        private void FocusSceneLayer(TerrainLayer layer, TerrainPart part = null, Renderer external = null)
        {
            CancelStroke();
            DismissRegionGuides();
            placingLayerStamp = false;
            captureBrush = false;
            ClearLayerFocus();
            if (!IsUniqueLayer(layer) || root == null || root.map != map)
            {
                status = "请连接当前场景，并确认目标层有唯一标识。";
                return;
            }
            if (TerrainMap.IsDecorSide(layer.kind)) FocusFamilyLayerForPainting(layer);
            captureBrush = false;
            focusedLayerId = layer.Id;
            layerFoldouts[layer.Id] = true;
            layerArtPicker = null;
            ScanSceneLayers();
            UpdateFocusRenderers(layer);
            var view = SceneView.lastActiveSceneView;
            if (FindFocusAnchor(layer,view,part,external,out var anchor))
            {
                focusAnchor = anchor;
                var frame = anchor;
                float margin = Mathf.Max(.1f,map.cellSize * root.transform.lossyScale.magnitude * 1.6f);
                frame.Expand(new Vector3(margin,margin,0));
                if (view != null) view.Frame(frame,false);
                status = null;
            }
            else status = "「" + layer.label + "」目前没有可定位的场景内容。";
            SceneView.RepaintAll();
            Repaint();
        }

        private void ClearLayerFocus()
        {
            piecePlacement = null;
            pickedMeshKey = placedMeshLayer = null;
            placedMeshArt = null;
            showMeshPicker = false;
            focusedLayerId = null;
            focusAnchor = null;
            focusedRenderers = Array.Empty<int>();
            placingLayerStamp = false;
        }

        private bool CanStampFocusedLayer() => placingLayerStamp && brush == Brush.Stamp &&
            !string.IsNullOrEmpty(focusedLayerId) && stampLayerId == focusedLayerId && IsUniqueLayer(map?.Layer(focusedLayerId));

        private bool InspectingFocusedLayer => tab == 1 && brush == Brush.Inspect && captureBrush &&
            IsUniqueLayer(map?.Layer(focusedLayerId));

        private void ToggleLayerInspect()
        {
            piecePlacement = null;
            fxPlacement = null;
            bool wasInspecting = InspectingFocusedLayer;
            CancelStroke(); placingLayerStamp = false; picked = null;
            brush = Brush.Inspect; captureBrush = !wasInspecting;
            SceneView.RepaintAll();
        }

        private void DrawFocusedSceneLayer(SceneView scene)
        {
            bool paintingDecor = tab == DecorTab && decorPage < 2 && selectedOutput == focusedLayerId && MatchesDecorTarget(ActiveDecor);
            if ((tab != LayersTab && tab != MapTab && !paintingDecor) || string.IsNullOrEmpty(focusedLayerId) || root == null || root.map != map) return;
            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape && !EditorGUIUtility.editingTextField)
            {
                ClearLayerFocus();
                if (!paintingDecor) captureBrush = false;
                status = null;
                Event.current.Use();
                Repaint();
                SceneView.RepaintAll();
                return;
            }
            if (Event.current.type != EventType.Repaint) return;
            var layer = map?.Layer(focusedLayerId);
            if (!IsUniqueLayer(layer)) return;
            if (showFocusHighlight) DrawFocusHighlight(layer);
            DrawFocusLabel(scene, layer, paintingDecor);
        }

        private void DrawFocusHighlight(TerrainLayer layer)
        {
            ScanSceneLayers();
            var highlight = new Color(.2f, 1f, .83f);
            if (focusedRenderers.Length > 0)
                Handles.DrawOutline(focusedRenderers, Array.Empty<int>(), highlight, Color.clear, .20f);
            var previousDepthTest = Handles.zTest;
            try
            {
                Handles.zTest = UnityEngine.Rendering.CompareFunction.Always;
                using (new Handles.DrawingScope(highlight))
                {
                    foreach (int id in focusedRenderers)
                    {
                        if (EditorUtility.InstanceIDToObject(id) is Renderer renderer &&
                            renderer.enabled && renderer.gameObject.activeInHierarchy &&
                            !SceneVisibilityManager.instance.IsHidden(renderer.gameObject))
                            Handles.DrawWireCube(renderer.bounds.center, renderer.bounds.size);
                    }
                    if (focusedRenderers.Length == 0 && focusAnchor.HasValue)
                    {
                        var bounds = focusAnchor.Value;
                        Handles.DrawWireCube(bounds.center, bounds.size);
                        Handles.Label(bounds.center, layer.label, EditorStyles.helpBox);
                    }
                }
            }
            finally { Handles.zTest = previousDepthTest; }
        }

        private void DrawFocusLabel(SceneView scene, TerrainLayer layer, bool paintingDecor)
        {
            Handles.BeginGUI();
            var label = new GUIContent((paintingDecor ? "修饰目标 · " : CanStampFocusedLayer() && captureBrush ? "正在摆放 · " : "图层聚焦 · ") +
                layer.label + "   /   顺序 " + layer.order + DuplicateLayerSuffix(layer));
            var size = EditorStyles.helpBox.CalcSize(label);
            GUI.Label(new Rect(12,12,Mathf.Min(scene.position.width-24,size.x+12),size.y+4),label,EditorStyles.helpBox);
            Handles.EndGUI();
        }
    }
}
