using UnityEditor;
using UnityEngine;

namespace ExamCards.Editor
{
    /// <summary>
    /// Imports the board's sprites in <c>Assets/UI/Board/Sprites/</c>: the white square the floor tiles and the
    /// grid lines are tinted from. 4 pixels per unit make its 4 × 4 pixels one unit, which the floor stretches to a
    /// cell.
    /// </summary>
    sealed class BoardSpriteImport : AssetPostprocessor
    {
        public const string Folder = "Assets/UI/Board/Sprites/";
        public const int PixelsPerUnit = 4;

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Folder) || !assetPath.EndsWith(".png"))
                return;
            var importer = (TextureImporter)assetImporter;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.textureType = TextureImporterType.Sprite;
            settings.spriteMode = (int)SpriteImportMode.Single;
            settings.spritePixelsPerUnit = PixelsPerUnit;
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.alphaIsTransparency = true;
            settings.mipmapEnabled = false;
            settings.filterMode = FilterMode.Bilinear;
            settings.wrapMode = TextureWrapMode.Clamp;
            settings.npotScale = TextureImporterNPOTScale.None;
            settings.spriteAlignment = (int)SpriteAlignment.Center;
            importer.SetTextureSettings(settings);
            importer.textureCompression = TextureImporterCompression.Uncompressed;
        }
    }
}
