/*
 * 蓝花存档点的演出时钟。接收交互开始和存档结果，等待确认后才允许花瓣打开。
 * 地形花簇由地图独立摆放。此组件不读输入、不写存档，不改变地形或角色状态。
 */
using UnityEngine;

namespace Ossastra.Interaction
{
    [DisallowMultipleComponent, AddComponentMenu("OSSASTRA/场景交互/蓝花存档点表现")]
    public sealed class SaveFlowerView : MonoBehaviour
    {
        [SerializeField, InspectorName("主花与光效")] private MeshRenderer flower;
        [SerializeField, Min(.1f), InspectorName("抽茎聚光（秒）")] private float gather = 2;
        [SerializeField, Min(.1f), InspectorName("花瓣舒展（秒）")] private float bloom = .6f;
        [SerializeField, Min(.1f), InspectorName("余光消退（秒）")] private float settle = .4f;
        [SerializeField, Min(.1f), InspectorName("再次存档回光（秒）")] private float pulse = .75f;

        private static readonly int Phase = Shader.PropertyToID("_Phase");
        private static readonly int Resonance = Shader.PropertyToID("_Resonance");
        private MaterialPropertyBlock block;
        private float elapsed;
        private bool previousOpen, confirmed;
        public bool IsPlaying { get; private set; }
        public bool Configured => flower != null && flower.sharedMaterial != null && flower.sharedMaterial.HasProperty(Phase);

        public void Restore(bool open)
        {
            IsPlaying = false;
            previousOpen = open;
            Apply(open ? 3 : 0, 0);
        }

        public void Begin(bool alreadyOpen)
        {
            previousOpen = alreadyOpen;
            IsPlaying = true;
            confirmed = false;
            elapsed = 0;
            Apply(alreadyOpen ? 3 : 0, 0);
        }

        public void Resolve(bool success)
        {
            if (!IsPlaying) return;
            if (!success) Restore(previousOpen);
            else confirmed = true;
        }

        private void Update()
        {
            if (!IsPlaying) return;
            if (previousOpen)
            {
                if (!confirmed) return;
                elapsed += Time.deltaTime;
                float progress = Mathf.Clamp01(elapsed / Mathf.Max(.1f, pulse));
                if (progress >= 1) Restore(true);
                else Apply(3, Mathf.Sin(Mathf.PI * progress));
                return;
            }
            elapsed += Time.deltaTime;
            if (!confirmed) elapsed = Mathf.Min(elapsed, gather);
            if (elapsed >= gather + bloom + settle) { Restore(true); return; }
            // 三段时间归一成着色器的 0–1、1–2、2–3，改时长不改变关键姿势。
            float phase = elapsed < gather ? elapsed / gather :
                elapsed < gather + bloom ? 1 + (elapsed - gather) / bloom :
                2 + (elapsed - gather - bloom) / settle;
            Apply(phase, 0);
        }

        private void Apply(float phase, float light)
        {
            if (flower == null) return;
            block ??= new MaterialPropertyBlock();
            flower.GetPropertyBlock(block);
            block.SetFloat(Phase, phase);
            block.SetFloat(Resonance, light);
            flower.SetPropertyBlock(block);
        }

#if UNITY_EDITOR
        public void Preview(float phase) { if (!Application.isPlaying) Apply(Mathf.Clamp(phase, 0, 3), 0); }
#endif
    }
}
