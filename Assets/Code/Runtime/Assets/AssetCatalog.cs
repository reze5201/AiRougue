using System;
using System.Collections.Generic;
using UnityEngine;

namespace AiRougue.Runtime.Assets
{
    /// <summary>
    /// 轻量资源映射表：统一通过字符串 ID 查找 Sprite / Prefab / AudioClip，缺失时回退灰盒占位。
    /// </summary>
    [CreateAssetMenu(fileName = "AssetCatalog", menuName = "AiRougue/Asset Catalog")]
    public class AssetCatalog : ScriptableObject
    {
        [Serializable]
        public class SpriteEntry
        {
            public string id;
            public Sprite sprite;
        }

        [Serializable]
        public class PrefabEntry
        {
            public string id;
            public GameObject prefab;
        }

        [Serializable]
        public class AudioEntry
        {
            public string id;
            public AudioClip clip;
        }

        [Serializable]
        public class MaterialEntry
        {
            public string id;
            public Material material;
        }

        [SerializeField] private List<SpriteEntry> characterAndEntitySprites = new List<SpriteEntry>();
        [SerializeField] private List<SpriteEntry> iconSprites = new List<SpriteEntry>();
        [SerializeField] private List<PrefabEntry> prefabs = new List<PrefabEntry>();
        [SerializeField] private List<AudioEntry> audioClips = new List<AudioEntry>();
        [SerializeField] private List<MaterialEntry> materials = new List<MaterialEntry>();

        private readonly Dictionary<string, Sprite> visualSpriteIndex = new Dictionary<string, Sprite>();
        private readonly Dictionary<string, Sprite> iconSpriteIndex = new Dictionary<string, Sprite>();
        private readonly Dictionary<string, GameObject> prefabIndex = new Dictionary<string, GameObject>();
        private readonly Dictionary<string, AudioClip> audioIndex = new Dictionary<string, AudioClip>();
        private readonly Dictionary<string, Material> materialIndex = new Dictionary<string, Material>();
        private bool indexDirty = true;

        private void OnEnable()
        {
            MarkIndexDirty();
        }

        private void OnValidate()
        {
            MarkIndexDirty();
        }

        public Sprite GetVisualSprite(string visualId, bool fallbackToPlaceholder = true)
        {
            string key = NormalizeId(visualId);
            if (key != null)
            {
                EnsureIndexes();
                Sprite configured;
                if (visualSpriteIndex.TryGetValue(key, out configured) && configured != null)
                {
                    return configured;
                }
            }

            if (!fallbackToPlaceholder)
            {
                return null;
            }

            return PlaceholderVisualFactory.GetStandingPlaceholder(key ?? string.Empty);
        }

        public Sprite GetIconSprite(string iconId, bool fallbackToPlaceholder = true)
        {
            string key = NormalizeId(iconId);
            if (key != null)
            {
                EnsureIndexes();
                Sprite configured;
                if (iconSpriteIndex.TryGetValue(key, out configured) && configured != null)
                {
                    return configured;
                }
            }

            if (!fallbackToPlaceholder)
            {
                return null;
            }

            return PlaceholderVisualFactory.GetIconPlaceholder(key ?? string.Empty);
        }

        public bool TryGetPrefab(string prefabId, out GameObject prefab)
        {
            string key = NormalizeId(prefabId);
            if (key != null)
            {
                EnsureIndexes();
                GameObject configured;
                if (prefabIndex.TryGetValue(key, out configured) && configured != null)
                {
                    prefab = configured;
                    return true;
                }
            }

            prefab = null;
            return false;
        }

        public bool TryGetAudio(string audioId, out AudioClip clip)
        {
            string key = NormalizeId(audioId);
            if (key != null)
            {
                EnsureIndexes();
                AudioClip configured;
                if (audioIndex.TryGetValue(key, out configured) && configured != null)
                {
                    clip = configured;
                    return true;
                }
            }

            clip = null;
            return false;
        }

        public bool TryGetMaterial(string materialId, out Material material)
        {
            string key = NormalizeId(materialId);
            if (key != null)
            {
                EnsureIndexes();
                Material configured;
                if (materialIndex.TryGetValue(key, out configured) && configured != null)
                {
                    material = configured;
                    return true;
                }
            }

            material = null;
            return false;
        }

        public bool HasVisualSprite(string visualId)
        {
            string key = NormalizeId(visualId);
            if (key == null)
            {
                return false;
            }

            EnsureIndexes();
            Sprite configured;
            return visualSpriteIndex.TryGetValue(key, out configured) && configured != null;
        }

        public bool HasIconSprite(string iconId)
        {
            string key = NormalizeId(iconId);
            if (key == null)
            {
                return false;
            }

            EnsureIndexes();
            Sprite configured;
            return iconSpriteIndex.TryGetValue(key, out configured) && configured != null;
        }

        public void SetVisualSprite(string id, Sprite sprite)
        {
            string key = NormalizeId(id);
            if (key == null)
            {
                return;
            }

            if (characterAndEntitySprites == null)
            {
                characterAndEntitySprites = new List<SpriteEntry>();
            }

            bool found = false;
            for (int i = characterAndEntitySprites.Count - 1; i >= 0; i--)
            {
                SpriteEntry entry = characterAndEntitySprites[i];
                if (entry == null || NormalizeId(entry.id) != key)
                {
                    continue;
                }

                if (sprite == null)
                {
                    characterAndEntitySprites.RemoveAt(i);
                }
                else
                {
                    entry.id = key;
                    entry.sprite = sprite;
                    found = true;
                }
            }

            if (sprite == null)
            {
                EnsureIndexes();
                visualSpriteIndex.Remove(key);
                return;
            }

            if (!found)
            {
                SpriteEntry entry = new SpriteEntry();
                entry.id = key;
                entry.sprite = sprite;
                characterAndEntitySprites.Add(entry);
            }

            EnsureIndexes();
            visualSpriteIndex[key] = sprite;
        }

        public void SetIconSprite(string id, Sprite sprite)
        {
            string key = NormalizeId(id);
            if (key == null)
            {
                return;
            }

            if (iconSprites == null)
            {
                iconSprites = new List<SpriteEntry>();
            }

            bool found = false;
            for (int i = iconSprites.Count - 1; i >= 0; i--)
            {
                SpriteEntry entry = iconSprites[i];
                if (entry == null || NormalizeId(entry.id) != key)
                {
                    continue;
                }

                if (sprite == null)
                {
                    iconSprites.RemoveAt(i);
                }
                else
                {
                    entry.id = key;
                    entry.sprite = sprite;
                    found = true;
                }
            }

            if (sprite == null)
            {
                EnsureIndexes();
                iconSpriteIndex.Remove(key);
                return;
            }

            if (!found)
            {
                SpriteEntry entry = new SpriteEntry();
                entry.id = key;
                entry.sprite = sprite;
                iconSprites.Add(entry);
            }

            EnsureIndexes();
            iconSpriteIndex[key] = sprite;
        }

        public void SetPrefab(string id, GameObject prefab)
        {
            string key = NormalizeId(id);
            if (key == null)
            {
                return;
            }

            if (prefabs == null)
            {
                prefabs = new List<PrefabEntry>();
            }

            bool found = false;
            for (int i = prefabs.Count - 1; i >= 0; i--)
            {
                PrefabEntry entry = prefabs[i];
                if (entry == null || NormalizeId(entry.id) != key)
                {
                    continue;
                }

                if (prefab == null)
                {
                    prefabs.RemoveAt(i);
                }
                else
                {
                    entry.id = key;
                    entry.prefab = prefab;
                    found = true;
                }
            }

            if (prefab == null)
            {
                EnsureIndexes();
                prefabIndex.Remove(key);
                return;
            }

            if (!found)
            {
                PrefabEntry entry = new PrefabEntry();
                entry.id = key;
                entry.prefab = prefab;
                prefabs.Add(entry);
            }

            EnsureIndexes();
            prefabIndex[key] = prefab;
        }

        public void SetAudio(string id, AudioClip clip)
        {
            string key = NormalizeId(id);
            if (key == null)
            {
                return;
            }

            if (audioClips == null)
            {
                audioClips = new List<AudioEntry>();
            }

            bool found = false;
            for (int i = audioClips.Count - 1; i >= 0; i--)
            {
                AudioEntry entry = audioClips[i];
                if (entry == null || NormalizeId(entry.id) != key)
                {
                    continue;
                }

                if (clip == null)
                {
                    audioClips.RemoveAt(i);
                }
                else
                {
                    entry.id = key;
                    entry.clip = clip;
                    found = true;
                }
            }

            if (clip == null)
            {
                EnsureIndexes();
                audioIndex.Remove(key);
                return;
            }

            if (!found)
            {
                AudioEntry entry = new AudioEntry();
                entry.id = key;
                entry.clip = clip;
                audioClips.Add(entry);
            }

            EnsureIndexes();
            audioIndex[key] = clip;
        }

        public void SetMaterial(string id, Material material)
        {
            string key = NormalizeId(id);
            if (key == null)
            {
                return;
            }

            if (materials == null)
            {
                materials = new List<MaterialEntry>();
            }

            bool found = false;
            for (int i = materials.Count - 1; i >= 0; i--)
            {
                MaterialEntry entry = materials[i];
                if (entry == null || NormalizeId(entry.id) != key)
                {
                    continue;
                }

                if (material == null)
                {
                    materials.RemoveAt(i);
                }
                else
                {
                    entry.id = key;
                    entry.material = material;
                    found = true;
                }
            }

            if (material == null)
            {
                EnsureIndexes();
                materialIndex.Remove(key);
                return;
            }

            if (!found)
            {
                MaterialEntry entry = new MaterialEntry();
                entry.id = key;
                entry.material = material;
                materials.Add(entry);
            }

            EnsureIndexes();
            materialIndex[key] = material;
        }

        private void MarkIndexDirty()
        {
            indexDirty = true;
        }

        private void EnsureIndexes()
        {
            if (!indexDirty)
            {
                return;
            }

            RebuildIndexes();
        }

        private void RebuildIndexes()
        {
            visualSpriteIndex.Clear();
            iconSpriteIndex.Clear();
            prefabIndex.Clear();
            audioIndex.Clear();
            materialIndex.Clear();

            if (characterAndEntitySprites != null)
            {
                for (int i = 0; i < characterAndEntitySprites.Count; i++)
                {
                    SpriteEntry entry = characterAndEntitySprites[i];
                    if (entry == null || entry.sprite == null)
                    {
                        continue;
                    }

                    string key = NormalizeId(entry.id);
                    if (key != null)
                    {
                        visualSpriteIndex[key] = entry.sprite;
                    }
                }
            }

            if (iconSprites != null)
            {
                for (int i = 0; i < iconSprites.Count; i++)
                {
                    SpriteEntry entry = iconSprites[i];
                    if (entry == null || entry.sprite == null)
                    {
                        continue;
                    }

                    string key = NormalizeId(entry.id);
                    if (key != null)
                    {
                        iconSpriteIndex[key] = entry.sprite;
                    }
                }
            }

            if (prefabs != null)
            {
                for (int i = 0; i < prefabs.Count; i++)
                {
                    PrefabEntry entry = prefabs[i];
                    if (entry == null || entry.prefab == null)
                    {
                        continue;
                    }

                    string key = NormalizeId(entry.id);
                    if (key != null)
                    {
                        prefabIndex[key] = entry.prefab;
                    }
                }
            }

            if (audioClips != null)
            {
                for (int i = 0; i < audioClips.Count; i++)
                {
                    AudioEntry entry = audioClips[i];
                    if (entry == null || entry.clip == null)
                    {
                        continue;
                    }

                    string key = NormalizeId(entry.id);
                    if (key != null)
                    {
                        audioIndex[key] = entry.clip;
                    }
                }
            }

            if (materials != null)
            {
                for (int i = 0; i < materials.Count; i++)
                {
                    MaterialEntry entry = materials[i];
                    if (entry == null || entry.material == null)
                    {
                        continue;
                    }

                    string key = NormalizeId(entry.id);
                    if (key != null)
                    {
                        materialIndex[key] = entry.material;
                    }
                }
            }

            indexDirty = false;
        }

        private static string NormalizeId(string id)
        {
            return string.IsNullOrWhiteSpace(id) ? null : id.Trim();
        }
    }
}
