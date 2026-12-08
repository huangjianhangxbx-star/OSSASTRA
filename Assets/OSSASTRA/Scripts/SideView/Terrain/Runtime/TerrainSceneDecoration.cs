using UnityEngine;
using UnityEngine.SceneManagement;
using Ossastra.WorldRendering.SideView;

namespace Ossastra.SideView.TerrainWorkshop
{
    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(SpriteRenderer))]
    [AddComponentMenu("OSSASTRA/地图/手摆装饰图层")]
    public sealed class TerrainSceneDecoration : MonoBehaviour
    {
        [SerializeField, HideInInspector] private TerrainWorkshopRoot owner;
        [SerializeField, HideInInspector] private string layerId;
        [InspectorName("层内顺序偏移")] public int orderOffset;
        [InspectorName("接触阴影")] public TerrainContactShadow contactShadow = new TerrainContactShadow();
        [HideInInspector] public Transform fxContainer;
        private int FxCount => fxContainer ? fxContainer.childCount : 0;
        [HideInInspector] public bool layerFx;
        [HideInInspector] public float fxDepthOffset;
        private SpriteRenderer image;
        private readonly System.Collections.Generic.List<SpriteRenderer> shadows = new System.Collections.Generic.List<SpriteRenderer>();
        private UnityEngine.Rendering.SortingGroup contactGroup;
        private static Sprite gradient;
        private void GroupContactShadow(bool active)
        {
            if ((active || contactGroup) && GetComponentInParent<TerrainPrefabPiece>(true) is TerrainPrefabPiece piece &&
                piece.ControlsSorting(transform))
            {
                // The item or split subtree already keeps the sprite and its shadow together.
                contactGroup = null;
                return;
            }
            if (!active)
            {
                if (contactGroup) contactGroup.enabled = false;
                return;
            }
            if (!contactGroup)
            {
                const HideFlags generatedFlags = HideFlags.HideInInspector | HideFlags.DontSave;
                if (TryGetComponent<UnityEngine.Rendering.SortingGroup>(out var existing))
                {
                    // Moving the preview snapshot can retain this transient component while
                    // clearing its managed owner. Reattach it before drawing the shadow.
                    if (existing.hideFlags != generatedFlags) return;
                    contactGroup = existing;
                }
                else
                {
                    contactGroup = gameObject.AddComponent<UnityEngine.Rendering.SortingGroup>();
                    contactGroup.hideFlags = generatedFlags;
                }
            }
            contactGroup.sortingLayerID = image.sortingLayerID;
            contactGroup.sortingOrder = image.sortingOrder;
            contactGroup.enabled = true;
        }
        private static Sprite Gradient()
        {
            if (gradient) return gradient;
            var texture = new Texture2D(32, 32, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            for (int y = 0; y < 32; y++)
                for (int x = 0; x < 32; x++)
                {
                    float ends = Mathf.SmoothStep(0, 1, Mathf.Min(x, 31 - x) / 3f);
                    texture.SetPixel(x, y, new Color(0, 0, 0, ends * y / 31f));
                }
            texture.Apply(false, true);
            gradient = Sprite.Create(texture, new Rect(0,0,32,32), new Vector2(.5f,1f), 32, 0, SpriteMeshType.FullRect);
            gradient.hideFlags = HideFlags.HideAndDontSave;
            return gradient;
        }

        private readonly RaycastHit[] floorHits = new RaycastHit[16];
        private Vector3 GroundContact(Vector2 anchor)
        {
            var plane = owner.transform;
            var point = plane.InverseTransformPoint(transform.TransformPoint(anchor));
            float cell = TerrainScale.Cell(owner.map);
            var above = plane.TransformPoint(new Vector3(point.x, point.y + cell, 0));
            var down = plane.TransformVector(Vector3.down * cell);
            var physics = owner.gameObject.scene.GetPhysicsScene();
            if (!physics.IsValid() || down.sqrMagnitude < .000001f) return anchor;
            int count = physics.Raycast(above, down.normalized, floorHits, down.magnitude * 2,
                Physics.AllLayers, QueryTriggerInteraction.Ignore);
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < count; ++i)
            {
                var hit = floorHits[i];
                if (!hit.collider.transform.IsChildOf(plane) || Vector3.Dot(hit.normal, -down.normalized) < .7f) continue;
                float y = plane.InverseTransformPoint(hit.point).y;
                float distance = Mathf.Abs(y - plane.InverseTransformPoint(transform.TransformPoint(anchor)).y);
                if (distance >= nearest) continue;
                nearest = distance;
                point.y = y;
            }
            return float.IsPositiveInfinity(nearest) ? (Vector3)anchor : transform.InverseTransformPoint(plane.TransformPoint(point));
        }

        private void ApplyContactShadow()
        {
            if (contactShadow == null || !contactShadow.enabled || !image.enabled || !image.sprite)
            {
                GroupContactShadow(FxCount > 0);
                foreach (var renderer in shadows) renderer.enabled = false;
                return;
            }
            GroupContactShadow(true);
            while (shadows.Count > contactShadow.EdgeCount)
            {
                var last = shadows[shadows.Count - 1];
                shadows.RemoveAt(shadows.Count - 1);
                last.enabled = false;
                if (Application.IsPlaying(gameObject)) Destroy(last.gameObject); else DestroyImmediate(last.gameObject);
            }
            while (shadows.Count < contactShadow.EdgeCount)
            {
                var child = new GameObject("接触阴影") { hideFlags = HideFlags.HideAndDontSave };
                child.transform.SetParent(transform, false);
                var shadow = child.AddComponent<SpriteRenderer>();
                shadow.sprite = Gradient();
                shadows.Add(shadow);
            }
            for (int i = 0; i < shadows.Count; i++)
                ApplyEdge(shadows[i], contactShadow.EdgeAt(i));
        }

        private void ApplyEdge(SpriteRenderer shadow, TerrainShadowEdge edge)
        {
            shadow.enabled = edge != null && edge.opacity > 0;
            if (!shadow.enabled) return;
            shadow.gameObject.layer = gameObject.layer;
            shadow.sortingLayerID = image.sortingLayerID;
            // Draw after the caster inside its group. Higher groups composite over both.
            shadow.sortingOrder = Mathf.Min(short.MaxValue, image.sortingOrder + 1);
            bool followFloor = edge.side == TerrainContactShadow.Side.底边 &&
                edge.direction == TerrainContactShadow.Extension.向外 && owner && owner.map;
            shadow.maskInteraction = image.maskInteraction;
            shadow.color = new Color(1,1,1,edge.opacity * image.color.a);
            var bounds = image.localBounds;
            edge.Edge(new Rect(bounds.min, bounds.size), out var start, out var end);
            var n = edge.Normal;
            var t = shadow.transform;
            var anchor = (start + end) * .5f;
            Vector3 contact = followFloor ? GroundContact(anchor) : (Vector3)anchor;
            t.localPosition = contact + (Vector3)(n * edge.offset);
            t.localRotation = Quaternion.Euler(0,0,Vector2.SignedAngle(Vector2.down,n * edge.DirectionSign));
            float reach = edge.reach;
            if (followFloor)
            {
                // Keep a floor contact legible at the map's authored pixel density.
                float localUnit = owner.transform.InverseTransformVector(transform.TransformVector(n)).magnitude;
                float minimum = 8f * TerrainScale.Cell(owner.map) / TerrainScale.PixelsPerCell(owner.map);
                reach = Mathf.Max(reach, minimum / Mathf.Max(.0001f, localUnit));
            }
            t.localScale = new Vector3(Vector2.Distance(start,end), reach, 1);
        }
        public TerrainWorkshopRoot Owner => owner;
        public string LayerId => layerId;

        public void Bind(TerrainWorkshopRoot target, TerrainLayer layer)
        {
            owner = target;
            layerId = layer?.Id;
            Apply();
        }

        public TerrainLayer AssignedLayer => owner != null && owner.map != null ? owner.map.Layer(layerId) : null;
        private SideViewComparisonCardCatalog catalog;
        private TerrainLayer registeredLayer;
        private int registeredShadowCount = -1;
        private Material imageSource, shadowSource;

        internal bool RegistersComparisonRenderer(SpriteRenderer renderer)
        {
            return isActiveAndEnabled && AssignedLayer != null &&
                (renderer.transform == transform || shadows.Contains(renderer) ||
                 (fxContainer && renderer.transform.parent == fxContainer));
        }

        public SideViewComparisonCardCatalog.Entry[] ComparisonCards(TerrainLayer layer)
        {
            if (!image) image = GetComponent<SpriteRenderer>();
            ApplyContactShadow();
            if (!imageSource) imageSource = image.sharedMaterial;
            var card = TerrainWorkshopCardPolicy.Describe(layer.kind, layer.light, image, imageSource);
            var cards = new SideViewComparisonCardCatalog.Entry[1 + shadows.Count + FxCount];
            cards[0] = card;
            for (int i = 0; i < shadows.Count; i++)
            {
                if (!shadowSource) shadowSource = shadows[i].sharedMaterial;
                cards[i + 1] = TerrainWorkshopCardPolicy.Describe(layer.kind, layer.light, shadows[i], shadowSource);
            }
            int count = 1 + shadows.Count;
            for (int i = 0; i < FxCount; i++)
                if (fxContainer.GetChild(i).TryGetComponent<SpriteRenderer>(out var fx))
                    cards[count++] = TerrainWorkshopCardPolicy.Describe(layer.kind, layer.light, fx, fx.sharedMaterial);
            if (count != cards.Length) System.Array.Resize(ref cards, count);
            return cards;
        }
        private void OnDisable()
        {
            if (catalog != null) catalog.SetRuntimeCards(this, null);
            registeredLayer = null;
            registeredShadowCount = -1;
            shadowSource = null;

            if (contactGroup)
            {
                contactGroup.enabled = false;
                if (Application.IsPlaying(gameObject)) Destroy(contactGroup); else DestroyImmediate(contactGroup);
                contactGroup = null;
            }
            foreach (var shadow in shadows)
                if (shadow) { if (Application.IsPlaying(gameObject)) Destroy(shadow.gameObject); else DestroyImmediate(shadow.gameObject); }
            shadows.Clear();
        }
        private void OnEnable() => Apply();
        private void Update() => Apply();

        private void Apply()
        {
            if (image == null) image = GetComponent<SpriteRenderer>();
            var layer = AssignedLayer;
            if (layer == null)
            {
                if (registeredLayer != null)
                {
                    if (catalog) catalog.SetRuntimeCards(this, null);
                    registeredLayer = null;
                    registeredShadowCount = -1;
                }
                ApplyContactShadow();
                return;
            }
            if (layer.SupportsDepth && (layer.spaceMode == TerrainSpaceMode.TrueDepth || layer.Id == TerrainMap.PropLayerId && layer.spaceMode == TerrainSpaceMode.GameplayPlane))
            {
                var root = owner.transform;
                var point = root.InverseTransformPoint(transform.position);
                float depth = (layer.spaceMode == TerrainSpaceMode.GameplayPlane ? 0f : layer.DecorationDepth(layerFx ? 0 : orderOffset)) + (layerFx ? fxDepthOffset : 0f);
                if (Mathf.Abs(point.z - depth) > .00001f)
                {
                    point.z = depth;
                    transform.position = root.TransformPoint(point);
                }
            }
            int order = (int)Mathf.Clamp(layer.order + (float)orderOffset, short.MinValue, short.MaxValue);
            int sortingId = SortingLayer.NameToID(TerrainLayer.SortingName(layer.kind));
            if (image.sortingLayerID != sortingId) image.sortingLayerID = sortingId;
            for (int i = 0; i < FxCount; i++)
                if (fxContainer.GetChild(i).TryGetComponent<SpriteRenderer>(out var fx) && fx.sortingLayerID != sortingId) fx.sortingLayerID = sortingId;
            if (image.sortingOrder != order) image.sortingOrder = order;
            ApplyContactShadow();
            if (Application.isPlaying && (registeredLayer != layer || registeredShadowCount != shadows.Count + FxCount) && image.sharedMaterial != null)
            {
                if (catalog == null)
                    foreach (var sceneRoot in gameObject.scene.GetRootGameObjects())
                    {
                        catalog = sceneRoot.GetComponentInChildren<SideViewComparisonCardCatalog>(true);
                        if (catalog != null) break;
                    }
                if (catalog != null)
                {
                    catalog.SetRuntimeCards(this, ComparisonCards(layer), new Renderer[] { image });
                    registeredShadowCount = shadows.Count + FxCount;
                    registeredLayer = layer;
                }
            }
        }
    }
}
