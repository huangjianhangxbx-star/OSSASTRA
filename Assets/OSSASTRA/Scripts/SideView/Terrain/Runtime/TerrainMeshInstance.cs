/* 明确标记真实三维地形。共享光照和氛围只从这项元数据识别体块，不会把角色 Mesh 当作场景几何。 */
using System.Collections.Generic;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class TerrainMeshInstance : MonoBehaviour
    {
        [SerializeField] private string key, layerId;
        [SerializeField] private TerrainLayerKind kind;
        [SerializeField] private TerrainSlot slot;
        [SerializeField] private TerrainArt art;
        [SerializeField] private bool participatesInAtmosphere;
        [SerializeField] private bool fixedBody;
        private static readonly HashSet<TerrainMeshInstance> Active = new HashSet<TerrainMeshInstance>();
        private MeshRenderer[] renderers;

        public string Key => key;
        public string LayerId => layerId;
        public TerrainLayerKind Kind => kind;
        public TerrainSlot Slot => slot;
        public TerrainArt Art => art;
        public bool ParticipatesInAtmosphere => participatesInAtmosphere;
        public bool FixedBody => fixedBody;
        public IReadOnlyList<MeshRenderer> Renderers => renderers ??= GetComponentsInChildren<MeshRenderer>(true);
        public static IEnumerable<TerrainMeshInstance> ActiveInstances => Active;
        public static uint ActiveVersion { get; private set; }

        private void OnEnable()
        {
            if (Active.Add(this)) ActiveVersion++;
        }

        private void OnDisable()
        {
            if (Active.Remove(this)) ActiveVersion++;
        }

        internal static void Bind(GameObject instance, TerrainMeshPlacement part, bool runtime)
        {
            var info = instance.GetComponent<TerrainMeshInstance>() ?? instance.AddComponent<TerrainMeshInstance>();
            info.key = part.Key;
            info.layerId = part.Layer.Id;
            info.kind = part.Layer.kind;
            info.slot = part.Slot;
            info.art = part.Art;
            info.participatesInAtmosphere = part.Layer.meshAtmosphere && part.Art.meshAtmosphere;
            info.fixedBody = part.FixedBody;
            var transform = instance.transform;
            transform.localPosition = part.Position;
            transform.localRotation = part.Rotation * transform.localRotation;
            transform.localScale = Vector3.Scale(part.Scale, transform.localScale);
            // 视觉件独立实例化；占格碰撞由工坊生成。关掉模型自带的碰撞和物理体。
            foreach (var collider in instance.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            foreach (var collider in instance.GetComponentsInChildren<Collider2D>(true)) collider.enabled = false;
            foreach (var body in instance.GetComponentsInChildren<Rigidbody>(true))
            {
                body.detectCollisions = false;
                body.isKinematic = true;
            }
            foreach (var body in instance.GetComponentsInChildren<Rigidbody2D>(true)) body.simulated = false;
            if (runtime) instance.hideFlags = HideFlags.DontSave;
        }
    }
}
