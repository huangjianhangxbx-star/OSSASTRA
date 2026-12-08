/* 地形图件引用本工程的原图或 Sprite，并保留像素裁片和来源。工坊编辑映射时不改写媒体。 */
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    [System.Serializable]
    public class TerrainShadowEdge
    {
        public enum Side { 底边, 顶边, 左边, 右边 }

        public enum Extension { 向外, 向内 }
        [InspectorName("延伸方向")] public Extension direction;
        internal float DirectionSign => direction == Extension.向内 ? -1f : 1f;
        [InspectorName("接触边")] public Side side;
        [InspectorName("沿边宽度比例"), Min(.01f)] public float width = .92f;
        [InspectorName("向外延伸（本地单位）"), Min(.001f)] public float reach = .10f;
        [InspectorName("接触线向外偏移")] public float offset;
        [InspectorName("浓度"), Range(0, 1)] public float opacity = .48f;

        internal Vector2 Normal => side switch {
            Side.顶边 => Vector2.up, Side.左边 => Vector2.left,
            Side.右边 => Vector2.right, _ => Vector2.down };
        internal void Edge(Rect rect, out Vector2 start, out Vector2 end)
        {
            var n = Normal;
            var tangent = new Vector2(-n.y, n.x);
            var center = rect.center + Vector2.Scale(n, rect.size * .5f);
            float half = Mathf.Abs(Vector2.Dot(tangent, rect.size)) * Mathf.Max(.01f, width) * .5f;
            start = center - tangent * half;
            end = center + tangent * half;
        }

    }

    [System.Serializable]
    public sealed class TerrainContactShadow : TerrainShadowEdge
    {
        [InspectorName("启用")] public bool enabled;
        public TerrainShadowEdge[] extraEdges = System.Array.Empty<TerrainShadowEdge>();
        internal int EdgeCount => 1 + (extraEdges?.Length ?? 0);
        internal TerrainShadowEdge EdgeAt(int index) => index == 0 ? this : extraEdges[index - 1];

        internal static System.Collections.Generic.IEnumerable<TerrainPart> BrushStrips(TerrainPart part, TerrainSolution solution)
        {
            var settings = part.Art?.contactShadow;
            if (settings == null || !settings.enabled) yield break;
            for (int i = 0; i < settings.EdgeCount; i++)
                foreach (var strip in BrushEdge(part, solution, settings.EdgeAt(i))) yield return strip;
        }

        private static System.Collections.Generic.IEnumerable<TerrainPart> BrushEdge(TerrainPart part, TerrainSolution solution, TerrainShadowEdge settings)
        {
            if (settings == null || settings.opacity <= 0 || settings.reach <= 0) yield break;
            settings.Edge(part.Bounds, out var start, out var end);
            var n = settings.Normal;
            var tangent = (end - start).normalized;
            float length = Vector2.Distance(start, end);
            float cell = TerrainScale.Cell(solution.Source);
            bool ground = part.Layer == TerrainLayerKind.Body || part.Layer == TerrainLayerKind.Border;
            for (float at = 0; at < length;)
            {
                var a = start + tangent * at;
                float next = length;
                if (ground)
                {
                    float axis = Vector2.Dot(a, tangent) / cell;
                    next = Mathf.Min(length, at + (Mathf.Floor(axis + .0001f) + 1 - axis) * cell);
                    if (next <= at) yield break;
                }
                var b = start + tangent * next;
                at = next;
                var outside = ((a + b) * .5f + n * cell * .001f) / cell;
                if (ground && solution.Grid.TryGetKit(new TerrainPoint(Mathf.FloorToInt(outside.x), Mathf.FloorToInt(outside.y)), out _)) continue;
                var strip = part.Copy();
                strip.contactShadowOrder = -1;
                strip.Art = null;
                strip.Tint = new Color(0, 0, 0, settings.opacity);
                if (settings.direction == Extension.向内) (a, b) = (b, a);
                strip.A = a + n * (settings.offset + settings.DirectionSign * settings.reach);
                strip.B = a + n * settings.offset;
                strip.C = b + n * settings.offset;
                strip.D = b + n * (settings.offset + settings.DirectionSign * settings.reach);
                strip.Bounds = Rect.MinMaxRect(Mathf.Min(strip.A.x,strip.C.x),Mathf.Min(strip.A.y,strip.C.y),
                    Mathf.Max(strip.A.x,strip.C.x),Mathf.Max(strip.A.y,strip.C.y));
                strip.UV = new Rect(0,0,1,1);
                strip.FadeVertices = 9;
                yield return strip;
            }
        }
    }

    public sealed class TerrainArt : ScriptableObject
    {
        public string theme, purpose, origin;
        [InspectorName("接触阴影")] public TerrainContactShadow contactShadow = new TerrainContactShadow();
        public Sprite sprite;
        public Texture2D texture;
        public Rect crop;
        public GameObject meshPrefab;
        public Vector3 meshSize = Vector3.one;
        public Vector3 meshPivot = Vector3.one * .5f;
        public bool meshAtmosphere = true;
        // The workshop edits these together using the current map's cell size.
        [HideInInspector]
        public Vector2 stampSize;
        [HideInInspector]
        public TerrainSizeUnit stampSizeUnit;

        public Texture2D Image => sprite != null ? sprite.texture : texture;
        public Rect Pixels
        {
            get
            {
                if (Image == null) return default;
                if (crop.width > 0 && crop.height > 0)
                    return Rect.MinMaxRect(Mathf.Clamp(crop.xMin, 0, Image.width), Mathf.Clamp(crop.yMin, 0, Image.height),
                        Mathf.Clamp(crop.xMax, 0, Image.width), Mathf.Clamp(crop.yMax, 0, Image.height));
                return sprite != null ? sprite.rect : new Rect(0, 0, Image.width, Image.height);
            }
        }
        public Vector2 PixelSize => Pixels.size;
        public Rect UV
        {
            get
            {
                var image = Image;
                var pixels = Pixels;
                return image == null ? default : new Rect(pixels.x / image.width, pixels.y / image.height,
                    pixels.width / image.width, pixels.height / image.height);
            }
        }
    }
}
