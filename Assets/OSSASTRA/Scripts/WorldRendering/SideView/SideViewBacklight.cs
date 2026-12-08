using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ossastra.WorldRendering.SideView
{
    [AddComponentMenu("OSSASTRA/OSLight/角色逆光")]
    public sealed class SideViewBacklight : MonoBehaviour
    {
        public enum Scope { Map, Region, Cue }
        public Scope scope = Scope.Region;
        [Tooltip("同层优先级较大的设置最后应用")] public int priority;
        [Range(0, 1)] public float weight = 1;
        public Vector2 size = new Vector2(6, 5);
        [Min(0.01f)] public float feather = 1;
        public Transform lightSource;
        public Vector2 worldDirection = new Vector2(1, .65f);
        [Min(0)] public float fadeSeconds = .35f;

        private static readonly List<SideViewBacklight> sources = new List<SideViewBacklight>();
        private float cueBlend;
        private bool playing;

        private void OnEnable() => sources.Add(this);
        private void OnDisable()
        {
            sources.Remove(this);
            playing = false;
            cueBlend = 0;
        }

        public void BeginCue() => playing = true;
        public void EndCue() => playing = false;

        private void Update()
        {
            if (scope != Scope.Cue) return;
            float target = playing ? 1 : 0;
            cueBlend = fadeSeconds <= 0 ? target : Mathf.MoveTowards(cueBlend, target, Time.deltaTime / fadeSeconds);
        }

        private float Influence(Vector3 position)
        {
            if (scope == Scope.Map) return 1;
            if (scope == Scope.Cue) return cueBlend;
            Vector3 local = transform.InverseTransformPoint(position);
            Vector2 half = size * .5f;
            float depth = Mathf.Min(half.x - Mathf.Abs(local.x), half.y - Mathf.Abs(local.y));
            return Mathf.SmoothStep(0, 1, depth / Mathf.Max(.01f, Mathf.Min(feather, half.x, half.y)));
        }

        private static int Compare(SideViewBacklight a, SideViewBacklight b)
        {
            int order = a.scope.CompareTo(b.scope);
            if (order == 0) order = a.priority.CompareTo(b.priority);
            if (order == 0) order = a.GetInstanceID().CompareTo(b.GetInstanceID());
            return order;
        }

        // xy 是世界空间光向，z 是角色逆光权重。每个角色在每次出图时独立求值。
        public static Vector4 Sample(Scene scene, Vector3 position)
        {
            if (sources.Count > 1) sources.Sort(Compare);
            Vector4 result = Vector4.zero;
            foreach (var source in sources)
            {
                if (!source || source.gameObject.scene != scene) continue;
                float influence = source.Influence(position);
                if (influence <= 0) continue;
                Vector2 direction = source.lightSource ? (Vector2)(source.lightSource.position - position) : source.worldDirection;
                if (direction.sqrMagnitude < .0001f) direction = source.worldDirection;
                direction.Normalize();
                float strength = Mathf.Clamp01(source.weight);
                result = Vector4.Lerp(result, new Vector4(direction.x * strength, direction.y * strength, strength, 0), influence);
            }
            return result;
        }

        private void OnDrawGizmosSelected()
        {
            if (scope != Scope.Region) return;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(size.x, size.y, .1f));
        }
    }
}
