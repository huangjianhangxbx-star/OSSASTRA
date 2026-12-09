using Ossastra.Characters;
using UnityEngine;

namespace Ossastra.Interaction
{
    public enum PickupFlameStyle
    {
        [InspectorName("随物品稀有度")] FromItem,
        [InspectorName("普通 · 银白")] Common,
        [InspectorName("稀有 · 冰蓝")] Rare,
        [InspectorName("珍贵 · 琥珀金")] Precious,
        [InspectorName("隐藏")] Hidden
    }

    [AddComponentMenu("")]
    public sealed class ScenePickupFlame : MonoBehaviour
    {
        private const float Height = 2.4f;
        private SpriteRenderer image;
        private Material material;
        private Sprite sprite;
        private PickupFlameStyle loadedStyle;
        private int lastOfferedFrame;

        internal static ScenePickupFlame Create(Transform point)
        {
            var child = new GameObject("拾取圣火");
            child.layer = point.gameObject.layer;
            child.transform.SetParent(point, false);
            var flame = child.AddComponent<ScenePickupFlame>();
            flame.image = child.AddComponent<SpriteRenderer>();
            // 玩家站在拾取点上时，细窄的焰芯仍要能被看见；近景遮挡继续画在它前面。
            flame.image.sortingLayerName = "角色前特效";
            var shader = Resources.Load<Shader>("ScenePickup/FlameSway");
            if (shader == null)
                Debug.LogError("找不到拾取圣火着色器 ScenePickup/FlameSway。", point);
            else
            {
                flame.material = new Material(shader) { hideFlags = HideFlags.DontSave };
                flame.image.sharedMaterial = flame.material;
            }
            return flame;
        }

        internal static PickupFlameStyle ResolveStyle(PickupFlameStyle selection, ItemRarity rarity)
        {
            if (selection != PickupFlameStyle.FromItem) return selection;
            return rarity switch
            {
                ItemRarity.Blue or ItemRarity.Purple => PickupFlameStyle.Rare,
                ItemRarity.Gold or ItemRarity.RedGold => PickupFlameStyle.Precious,
                _ => PickupFlameStyle.Common
            };
        }

        internal void Show(Vector3 contact, PickupFlameStyle selection, ItemRarity rarity)
        {
            var style = ResolveStyle(selection, rarity);
            if (style != loadedStyle)
            {
                loadedStyle = style;
                string path = "ScenePickup/Flame" + style;
                var texture = Resources.Load<Texture2D>(path);
                if (sprite != null) Destroy(sprite);
                sprite = texture == null ? null : Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                    new Vector2(.5f, .12f), texture.height / Height, 0, SpriteMeshType.FullRect);
                if (texture == null) Debug.LogError("找不到拾取圣火图像 " + path, this);
                image.sprite = sprite;
            }
            lastOfferedFrame = Time.frameCount;
            transform.SetPositionAndRotation(contact + Vector3.up * .45f, Quaternion.identity);
            if (!gameObject.activeSelf) gameObject.SetActive(true);
        }

        // 仲裁器本帧没有收到此点的可用候选时，收起光苗。包含超距、切场、窗口捕获及已取空等情况。
        private void LateUpdate()
        {
            if (lastOfferedFrame != Time.frameCount) Hide();
        }

        internal void Hide() => gameObject.SetActive(false);

        private void OnDestroy()
        {
            if (sprite != null) Destroy(sprite);
            if (material != null) Destroy(material);
        }
    }
}
