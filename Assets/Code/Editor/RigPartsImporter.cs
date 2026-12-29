using UnityEditor;
using UnityEngine;

namespace AiRougue.Editor
{
    /// <summary>
    /// 自动导入器：当 Unity 导入 Assets/Resources/RigParts/ 下的分件 2D 骨骼贴图时，
    /// 自动设置为无压缩透明 Sprite（Center Pivot、PPU=256、关闭 Mipmap），无需任何手动配置。
    /// </summary>
    public sealed class RigPartsImporter : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            if (string.IsNullOrEmpty(assetPath)) return;
            string normalized = assetPath.Replace('\\', '/');
            if (!normalized.Contains("/RigParts/") || !normalized.EndsWith(".png"))
            {
                return;
            }

            TextureImporter importer = assetImporter as TextureImporter;
            if (importer == null) return;

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 256f;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.maxTextureSize = 512;

            TextureImporterSettings settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteAlignment = (int)SpriteAlignment.Center;
            settings.spritePivot = new Vector2(0.5f, 0.5f);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            importer.SetTextureSettings(settings);
        }
    }
}
