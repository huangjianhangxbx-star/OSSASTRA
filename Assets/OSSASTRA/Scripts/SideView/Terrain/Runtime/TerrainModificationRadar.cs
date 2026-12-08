/* 可选的横版兴趣点雷达。只查询当前改造地图的登记目标，并显示它们与主控角色的方向、距离。 */
using System;
using System.Linq;
using Ossastra.Characters;
using UnityEngine;
using SideViewCharacter = Ossastra.Characters.CharacterRoot;

namespace Ossastra.SideView.TerrainWorkshop
{
    [DisallowMultipleComponent]
    public sealed class TerrainModificationRadar : MonoBehaviour
    {
        public RuntimeTerrainStudy terrain;
        public SideViewCharacter[] actors = Array.Empty<SideViewCharacter>();
        [Tooltip("仅供样板验证。主控到达登记点时将目标标记为完成。")]
        public bool completeOnArrival;
        [Min(.05f)] public float arrivalRadius = .62f;
        private string category;
        private string[] categories = Array.Empty<string>();
        private string feedback;
        private TerrainInterestPoint target;
        private Vector2 offset;
        private CharacterInputHandler input;
        private static Rect Panel => new Rect(Mathf.Max(12, Screen.width - 232), 242, 218, 92);

        private void Start()
        {
            if (terrain == null || !terrain.TryGetComponent<TerrainWorkshopRoot>(out var root)) return;
            categories = root.map?.modification?.interests
                .Where(point => point != null && !string.IsNullOrWhiteSpace(point.category))
                .Select(point => point.category).Distinct().ToArray() ?? Array.Empty<string>();
            category = categories.FirstOrDefault();
        }

        private void Update()
        {
            target = null;
            var state = terrain != null ? terrain.State : null;
            var actor = state == null || category == null ? null :
                actors.FirstOrDefault(candidate => candidate != null && candidate.HasPlayerInput && candidate.IsAlive);
            var source = actor != null ? actor.GetComponent<CharacterInputHandler>() : null;
            if (input != source)
            {
                ReleasePointer();
                input = source;
            }
            if (input != null) input.RegisterPointerRegion(this, Panel);
            if (actor == null) return;
            if (!terrain.TryGetComponent<TerrainWorkshopRoot>(out var root)) return;
            float size = TerrainScale.Cell(root.map);
            var position = (Vector2)root.transform.InverseTransformPoint(actor.transform.position) / size;
            target = state.FindInterest(category, position);
            if (target == null) return;
            offset = new Vector2(target.point.x + .5f, target.point.y + .5f) - position;
            if (completeOnArrival && offset.sqrMagnitude <= arrivalRadius * arrivalRadius)
            {
                state.CompleteInterest(target.id);
                feedback = "已到达 · " + target.label;
                target = null;
            }
        }

        private void OnGUI()
        {
            if (terrain == null || terrain.State == null || categories.Length == 0) return;
            GUILayout.BeginArea(Panel, GUI.skin.box);
            int index = Array.IndexOf(categories, category);
            int selection = GUILayout.SelectionGrid(index, categories, Mathf.Min(categories.Length, 3));
            if (selection >= 0 && selection != index)
            {
                category = categories[selection];
                feedback = null;
                target = null;
            }
            if (target == null) GUILayout.Label(feedback ?? "此类型暂无可用信号");
            else
            {
                string horizontal = offset.x > .5f ? "右" : offset.x < -.5f ? "左" : "";
                string vertical = offset.y > .5f ? "上" : offset.y < -.5f ? "下" : "";
                string direction = horizontal + vertical;
                GUILayout.Label(target.label + "    " + (direction.Length > 0 ? direction : "近处") + $" · {offset.magnitude:F1} 格");
            }
            GUILayout.EndArea();
        }

        private void OnDisable() => ReleasePointer();

        private void ReleasePointer()
        {
            if (input != null) input.RemovePointerRegion(this);
            input = null;
        }
    }
}
