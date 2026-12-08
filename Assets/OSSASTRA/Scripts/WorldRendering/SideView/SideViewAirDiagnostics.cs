using System.Collections.Generic;
using Ossastra.SideView.TerrainWorkshop;
using UnityEngine;

namespace Ossastra.WorldRendering.SideView
{
    [DisallowMultipleComponent, AddComponentMenu("")]
    public sealed class SideViewAirDiagnostics : MonoBehaviour
    {
        private TerrainWorkshopRoot root;
        private int cardFrame = -1;
        private int lampFrame = -1;
        private readonly List<LocalArea> lampAreas = new();
        private LocalArea? outlinedArea;
        private Camera view;

        internal IReadOnlyList<LocalArea> LampAreas => lampAreas;
        internal void ShowArea(LocalArea? area) => outlinedArea = area;

        internal TerrainWorkshopRoot Root => root;
        internal bool ShowAirCards { get; private set; } = true;
        internal bool IncludeLinkedLamps { get; private set; } = true;
        internal float AirOpacityScale { get; set; } = 1f;
        internal Vector3Int AirDraws { get; private set; }
        internal int LinkedLamps { get; private set; }
        internal bool HasCardSample => cardFrame >= Time.frameCount - 1 && cardFrame >= 0;
        internal bool HasLampSample => lampFrame >= Time.frameCount - 1 && lampFrame >= 0;

        internal static SideViewAirDiagnostics Find(Camera camera, TerrainWorkshopRoot owner)
        {
            if (camera == null || owner == null || !camera.TryGetComponent<SideViewAirDiagnostics>(out var state))
                return null;
            return state.root == owner ? state : null;
        }

        internal void Bind(TerrainWorkshopRoot owner)
        {
            if (root == owner) return;
            Restore();
            root = owner;
            cardFrame = lampFrame = -1;
            AirDraws = Vector3Int.zero;
            LinkedLamps = 0;
            lampAreas.Clear();
        }

        internal void SetChannels(bool showAirCards, bool includeLinkedLamps)
        {
            ShowAirCards = showAirCards;
            IncludeLinkedLamps = includeLinkedLamps;
        }

        internal void Restore()
        {
            SetChannels(true, true);
            AirOpacityScale = 1f;
            outlinedArea = null;
        }

        internal void BeginCards()
        {
            cardFrame = Time.frameCount;
            AirDraws = Vector3Int.zero;
        }

        internal void RecordAir(TerrainAtmosphereSpace space)
        {
            var counts = AirDraws;
            counts[(int)space]++;
            AirDraws = counts;
        }

        internal void BeginLampTable() => lampAreas.Clear();

        internal void RecordLampArea(string name, SideViewAceLight lamp)
        {
            if (lamp.Intensity > 0)
                lampAreas.Add(new LocalArea(name, lamp.Matrix, true, (lamp.Groups & SideViewAceLightGroups.Character) != 0));
        }

        public readonly struct LocalArea
        {
            internal readonly string name;
            internal readonly bool lamp, affectsCharacters;
            private readonly Matrix4x4 matrix;

            public LocalArea(string name, Matrix4x4 matrix, bool lamp, bool affectsCharacters)
            {
                this.name = name;
                this.matrix = matrix;
                this.lamp = lamp;
                this.affectsCharacters = affectsCharacters;
            }

            internal Vector3 Center => matrix.MultiplyPoint3x4(Vector3.zero);

            public bool ContainsProjection(Camera camera, Vector3 point)
            {
                Vector3 reference = camera.WorldToViewportPoint(point);
                if (reference.z <= 0) return false;
                Ray ray = camera.ViewportPointToRay(reference);
                Matrix4x4 inverse = matrix.inverse;
                Vector3 origin = inverse.MultiplyPoint3x4(ray.origin);
                Vector3 direction = inverse.MultiplyVector(ray.direction);
                if (Mathf.Abs(direction.z) < 1e-6f) return false;
                float distance = -origin.z / direction.z;
                if (distance < 0) return false;
                Vector3 local = origin + direction * distance;
                return lamp ? local.x * local.x + local.y * local.y < .25f :
                    Mathf.Abs(local.x) <= .5f && Mathf.Abs(local.y) <= .5f;
            }

            public bool IsOnScreen(Camera camera)
            {
                Vector2 min = Vector2.one * float.PositiveInfinity;
                Vector2 max = Vector2.one * float.NegativeInfinity;
                for (int i = 0; i < 4; i++)
                {
                    var corner = new Vector3(i == 0 || i == 3 ? -.5f : .5f, i < 2 ? -.5f : .5f, 0);
                    var projected = camera.WorldToViewportPoint(matrix.MultiplyPoint3x4(corner));
                    if (projected.z <= 0) continue;
                    min = Vector2.Min(min, projected);
                    max = Vector2.Max(max, projected);
                }
                return min.x <= 1 && min.y <= 1 && max.x >= 0 && max.y >= 0;
            }

            internal Vector3 OutlinePoint(int index, int count)
            {
                if (lamp)
                {
                    float radians = index * 2f * Mathf.PI / count;
                    return matrix.MultiplyPoint3x4(new Vector3(Mathf.Cos(radians) * .5f, Mathf.Sin(radians) * .5f, 0));
                }
                return matrix.MultiplyPoint3x4(new Vector3(index == 0 || index == 3 ? -.5f : .5f, index < 2 ? -.5f : .5f, 0));
            }
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || !outlinedArea.HasValue) return;
            if (view == null) view = GetComponent<Camera>();
            if (view == null) return;

            LocalArea area = outlinedArea.Value;
            Color previousColor = GUI.color;
            var previousMatrix = GUI.matrix;
            GUI.color = area.lamp ? new Color(1f, .75f, .29f) : new Color(.34f, 1f, .94f);
            int count = area.lamp ? 32 : 4;
            for (int i = 0; i < count; i++)
            {
                Vector3 a = view.WorldToScreenPoint(area.OutlinePoint(i, count));
                Vector3 b = view.WorldToScreenPoint(area.OutlinePoint((i + 1) % count, count));
                if (a.z <= 0 || b.z <= 0) continue;
                Vector2 start = new Vector2(a.x, Screen.height - a.y);
                Vector2 end = new Vector2(b.x, Screen.height - b.y);
                Vector2 segment = end - start;
                if (segment.sqrMagnitude < .25f) continue;
                GUIUtility.RotateAroundPivot(Mathf.Atan2(segment.y, segment.x) * Mathf.Rad2Deg, start);
                GUI.DrawTexture(new Rect(start.x, start.y, segment.magnitude, 1.5f), Texture2D.whiteTexture);
                GUI.matrix = previousMatrix;
            }
            GUI.color = previousColor;
        }

        internal void RecordLampTable(int count)
        {
            lampFrame = Time.frameCount;
            LinkedLamps = count;
        }
    }
}
