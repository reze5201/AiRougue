using System.Collections.Generic;
using UnityEngine;

namespace AiRougue.Runtime.Assets
{
    /// <summary>
    /// 根据字符串 ID 确定性地生成并缓存灰盒占位 Sprite，供缺少美术资源时自动回退。
    /// </summary>
    public static class PlaceholderVisualFactory
    {
        public const int TextureSize = 32;
        public const float PixelsPerUnit = 32f;
        private const int BorderThickness = 1;

        private static readonly Vector2 StandingPivot = new Vector2(0.5f, 0f);
        private static readonly Vector2 IconPivot = new Vector2(0.5f, 0.5f);

        private static readonly Dictionary<string, Texture2D> TextureCache = new Dictionary<string, Texture2D>();
        private static readonly Dictionary<string, Sprite> StandingCache = new Dictionary<string, Sprite>();
        private static readonly Dictionary<string, Sprite> IconCache = new Dictionary<string, Sprite>();
        private static readonly List<Sprite> CreatedSprites = new List<Sprite>();
        private static readonly List<Texture2D> CreatedTextures = new List<Texture2D>();

        /// <summary>
        /// 获取脚底中心锚点（0.5, 0）的站立纸片人占位 Sprite。
        /// </summary>
        public static Sprite GetStandingPlaceholder(string id)
        {
            string key = NormalizeId(id);
            Sprite cached;
            if (StandingCache.TryGetValue(key, out cached) && cached != null)
            {
                return cached;
            }

            Texture2D texture = GetOrCreateTexture(key);
            Sprite sprite = CreateSprite(texture, StandingPivot, "Placeholder_Standing_" + GetDisplayName(key));
            StandingCache[key] = sprite;
            return sprite;
        }

        /// <summary>
        /// 获取中心锚点（0.5, 0.5）的 UI 图标占位 Sprite。
        /// </summary>
        public static Sprite GetIconPlaceholder(string id)
        {
            string key = NormalizeId(id);
            Sprite cached;
            if (IconCache.TryGetValue(key, out cached) && cached != null)
            {
                return cached;
            }

            Texture2D texture = GetOrCreateTexture(key);
            Sprite sprite = CreateSprite(texture, IconPivot, "Placeholder_Icon_" + GetDisplayName(key));
            IconCache[key] = sprite;
            return sprite;
        }

        /// <summary>
        /// 创建一个使用纯色占位 Sprite 的 2D 灰盒物体。
        /// </summary>
        public static GameObject CreatePlaceholderQuad(string name, Color color)
        {
            string safeName = string.IsNullOrWhiteSpace(name) ? "PlaceholderQuad" : name.Trim();
            Texture2D texture = CreatePlaceholderTexture("Placeholder_Quad_Tex_" + safeName, color);
            Sprite sprite = CreateSprite(texture, IconPivot, "Placeholder_Quad_" + safeName);
            GameObject quad = new GameObject(safeName);
            SpriteRenderer renderer = quad.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            return quad;
        }

        /// <summary>
        /// 清理所有已生成的临时 Texture2D 与 Sprite。
        /// </summary>
        public static void ClearCache()
        {
            for (int i = 0; i < CreatedSprites.Count; i++)
            {
                DestroyObject(CreatedSprites[i]);
            }

            for (int i = 0; i < CreatedTextures.Count; i++)
            {
                DestroyObject(CreatedTextures[i]);
            }

            CreatedSprites.Clear();
            CreatedTextures.Clear();
            TextureCache.Clear();
            StandingCache.Clear();
            IconCache.Clear();
        }

        private static string NormalizeId(string id)
        {
            return string.IsNullOrWhiteSpace(id) ? string.Empty : id.Trim();
        }

        private static string GetDisplayName(string key)
        {
            return string.IsNullOrEmpty(key) ? "Empty" : key;
        }

        private static Texture2D GetOrCreateTexture(string key)
        {
            Texture2D cached;
            if (TextureCache.TryGetValue(key, out cached) && cached != null)
            {
                return cached;
            }

            Color fillColor = string.IsNullOrEmpty(key)
                ? new Color(0.5f, 0.5f, 0.5f, 1f)
                : CreateColorFromId(key);
            Texture2D texture = CreatePlaceholderTexture("Placeholder_Tex_" + GetDisplayName(key), fillColor);
            TextureCache[key] = texture;
            return texture;
        }

        private static Color CreateColorFromId(string key)
        {
            uint hash = ComputeStableHash(key);
            float hue = (hash % 360u) / 360f;
            float saturation = 0.65f + ((hash >> 9) % 26u) / 100f;
            float value = 0.75f + ((hash >> 17) % 21u) / 100f;
            return Color.HSVToRGB(hue, saturation, value);
        }

        private static uint ComputeStableHash(string value)
        {
            const uint offsetBasis = 2166136261u;
            const uint prime = 16777619u;
            uint hash = offsetBasis;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                hash ^= (byte)(c & 0xFF);
                hash *= prime;
                hash ^= (byte)(c >> 8);
                hash *= prime;
            }

            return hash;
        }

        private static Texture2D CreatePlaceholderTexture(string name, Color fillColor)
        {
            Texture2D texture = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false);
            texture.name = name;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;

            Color borderColor = new Color(fillColor.r * 0.25f, fillColor.g * 0.25f, fillColor.b * 0.25f, fillColor.a);
            Color32 fill32 = fillColor;
            Color32 border32 = borderColor;
            Color32[] pixels = new Color32[TextureSize * TextureSize];
            for (int y = 0; y < TextureSize; y++)
            {
                bool borderY = y < BorderThickness || y >= TextureSize - BorderThickness;
                for (int x = 0; x < TextureSize; x++)
                {
                    bool borderX = x < BorderThickness || x >= TextureSize - BorderThickness;
                    pixels[y * TextureSize + x] = borderX || borderY ? border32 : fill32;
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            CreatedTextures.Add(texture);
            return texture;
        }

        private static Sprite CreateSprite(Texture2D texture, Vector2 pivot, string name)
        {
            Sprite sprite = Sprite.Create(
                texture,
                new Rect(0f, 0f, texture.width, texture.height),
                pivot,
                PixelsPerUnit,
                0,
                SpriteMeshType.FullRect);
            sprite.name = name;
            CreatedSprites.Add(sprite);
            return sprite;
        }

        private static void DestroyObject(UnityEngine.Object obj)
        {
            if (obj == null)
            {
                return;
            }

#if UNITY_EDITOR
            UnityEngine.Object.DestroyImmediate(obj);
#else
            UnityEngine.Object.Destroy(obj);
#endif
        }
    }
}
