/*
 * 蓝花存档点的演出时钟。接收交互开始和存档结果，等待确认后才允许花瓣打开。
 * 地形花簇由地图独立摆放。仅驱动邻近同材质蓝花的显示，不改地图、仲裁或存档数据。
 */
using UnityEngine;

namespace Ossastra.Interaction
{
    [DisallowMultipleComponent, AddComponentMenu("OSSASTRA/场景交互/蓝花存档点表现")]
    public sealed class SaveFlowerView : MonoBehaviour
    {
        [SerializeField, InspectorName("主花与光效")] private MeshRenderer flower;
        [SerializeField, Min(.1f), InspectorName("双藤与星露（秒）")] private float gather = 3.18f;
        [SerializeField, Min(.1f), InspectorName("花瓣舒展（秒）")] private float bloom = .87f;
        [SerializeField, Min(.1f), InspectorName("余光消退（秒）")] private float settle = 2.8f;
        [SerializeField, Min(.1f), InspectorName("再次存档回光（秒）")] private float pulse = .75f;
        [Header("光环与花带")]
        [SerializeField, InspectorName("联动花丛材质"), Tooltip("仅影响同一场景、根部高度差不超过 0.65 米的这种花丛。留空不联动。")]
        private Material flowerBedMaterial;
        [SerializeField, Range(0, 12), InspectorName("左右联动距离（米）")] private float bedRadius = 6.5f;
        [SerializeField, Range(0, 2), InspectorName("光环亮度")] private float haloStrength = 1;
        [SerializeField, Range(0, 1), InspectorName("淡金比例")] private float gold = .72f;
        [SerializeField, Range(0, 2), InspectorName("飞散微尘亮度")] private float dust = 1;
        [Header("主花随风摆动")]
        [SerializeField, Range(0, 2), InspectorName("摇曳幅度")] private float windStrength = 1;
        [SerializeField, Range(0, 2), InspectorName("风速倍率")] private float windSpeed = 1;

        private static readonly int Phase = Shader.PropertyToID("_Phase");
        private static readonly int Resonance = Shader.PropertyToID("_Resonance");
        private static readonly int WindStrength = Shader.PropertyToID("_WindStrength");
        private static readonly int WindSpeed = Shader.PropertyToID("_WindSpeed");
        private static readonly int Glint = Shader.PropertyToID("_Glint");
        private static readonly int RingSpan = Shader.PropertyToID("_RingSpan");
        private static readonly int Tide = Shader.PropertyToID("_Tide");
        private MaterialPropertyBlock block;
        private SaveFlowerBed bed;
        private bool bound;
        // 以下时间点以八秒试片的时间轴为准，音效的尾声可独立播完。
        public const float BudTime = 3.18f, OpenTime = 4.05f, FinishTime = 6.85f;
        private float Radius => Mathf.Clamp(bedRadius, 0, 12);
        internal float BedDistance(Vector3 pos, Material material)
        {
            var delta = pos - transform.position;
            float d = Mathf.Abs(delta.x);
            return material == flowerBedMaterial && Radius > 0 && d <= Radius && Mathf.Abs(delta.y) <= .65f
                ? d : float.PositiveInfinity;
        }

        private void BindBed()
        {
            bed ??= new SaveFlowerBed();
            bed.Bind(this, flowerBedMaterial, Radius);
            bound = gameObject.scene.isLoaded;
        }

        private void OnDisable()
        {
            bed?.Release();
            bound = false;
            IsPlaying = false;
            if (Application.isPlaying && TryGetComponent(out SaveFlowerAmbience audio)) audio.StopActivation();
        }

        private void OnValidate()
        {
            gather = Mathf.Max(.1f, gather);
            bloom = Mathf.Max(.1f, bloom);
            settle = Mathf.Max(.1f, settle);
        }
        private float elapsed;
        private bool previousOpen, confirmed;
        public bool IsPlaying { get; private set; }
        public bool Configured => flower != null && flower.sharedMaterial != null && flower.sharedMaterial.HasProperty(Phase);

        public void Restore(bool open)
        {
            if (!bound) BindBed();
            IsPlaying = false;
            previousOpen = open;
            Apply(open ? 3 : 0, 0);
        }

        public void Begin(bool alreadyOpen)
        {
            if (!bound || !alreadyOpen) BindBed();
            previousOpen = alreadyOpen;
            IsPlaying = true;
            confirmed = false;
            elapsed = 0;
            Apply(alreadyOpen ? 3 : 0, 0);
        }

        public void Resolve(bool success)
        {
            if (!IsPlaying || confirmed) return;
            if (!success) { Restore(previousOpen); return; }
            confirmed = true;
            if (!previousOpen && TryGetComponent(out SaveFlowerAmbience audio))
                audio.PlayActivation(elapsed * BudTime / gather);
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

        private void OnEnable()
        {
            RefreshWind();
            if (Application.isPlaying && gameObject.scene.isLoaded) Restore(previousOpen);
        }

        // 首次加载时 OnEnable 可能早于花带实例化，进入场景后再核对一次。
        private void Start()
        {
            BindBed();
            if (!IsPlaying) Apply(previousOpen ? 3 : 0, 0);
        }

        public void RefreshWind()
        {
            if (flower == null) return;
            block ??= new MaterialPropertyBlock();
            flower.GetPropertyBlock(block);
            block.SetFloat(WindStrength, windStrength);
            block.SetFloat(WindSpeed, windSpeed);
            flower.SetPropertyBlock(block);
        }

        internal void SetGlint(float intensity)
        {
            if (flower == null) return;
            block ??= new MaterialPropertyBlock();
            flower.GetPropertyBlock(block);
            block.SetFloat(Glint, intensity);
            flower.SetPropertyBlock(block);
        }

        private void Apply(float phase, float light)
        {
            if (flower == null) return;
            block ??= new MaterialPropertyBlock();
            flower.GetPropertyBlock(block);
            float seconds = phase < 1 ? BudTime * phase :
                phase < 2 ? Mathf.Lerp(BudTime, OpenTime, phase - 1) :
                Mathf.Lerp(OpenTime, FinishTime, phase - 2);
            // 保留主花原有尺寸。光环按米计，独立于地图作者对主花的缩放。
            float width = Mathf.Max(.01f, Mathf.Abs(flower.transform.lossyScale.x));
            block.SetVector(Tide, new Vector4(seconds, haloStrength, gold, dust));
            block.SetFloat(RingSpan, (Radius > 0 ? Radius : 6.5f) * 1.52f / width);
            block.SetFloat(Phase, phase);
            block.SetFloat(Resonance, light);
            block.SetFloat(WindStrength, windStrength);
            block.SetFloat(WindSpeed, windSpeed);
            flower.SetPropertyBlock(block);
            if (!previousOpen || !IsPlaying) bed?.Show(seconds);
        }

#if UNITY_EDITOR
        public void Preview(float phase)
        {
            if (Application.isPlaying) return;
            if (!bound) BindBed();
            Apply(Mathf.Clamp(phase, 0, 3), 0);
        }

        public void EndPreview()
        {
            if (Application.isPlaying) return;
            Apply(0, 0);
            bed?.Release();
            bound = false;
        }
#endif
    }
}
