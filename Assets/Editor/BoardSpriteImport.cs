using UnityEditor;
using UnityEngine;

namespace ExamCards.Editor
{
    /// <summary>
    /// Imports the board's sprites in <c>Assets/UI/Board/Sprites/</c>. Crates are exports of the Figma nodes at 4×,
    /// so with 4 pixels per unit one unit is one design pixel. Their pivot is the centre of the crate's body: the
    /// hard shadow adds 3 design pixels to the right and bottom, which mustn't push the crate off centre.
    /// </summary>
    sealed class BoardSpriteImport : AssetPostprocessor
    {
        public const string Folder = "Assets/UI/Board/Sprites/";
        public const int PixelsPerUnit = 4;

        /// <summary>A crate's body in design pixels, without its shadow.</summary>
        public const float CrateWidth = 61.75f;
        public const float CrateHeight = 101.75f;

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
            // Drawn at about a third of its size, so the captions need mipmaps.
            settings.mipmapEnabled = true;
            settings.filterMode = FilterMode.Trilinear;
            settings.wrapMode = TextureWrapMode.Clamp;
            settings.npotScale = TextureImporterNPOTScale.None;
            var crate = System.IO.Path.GetFileName(assetPath).StartsWith("crate-");
            settings.spriteAlignment = (int)(crate ? SpriteAlignment.Custom : SpriteAlignment.Center);
            if (crate)
            {
                importer.GetSourceTextureWidthAndHeight(out var width, out var height);
                settings.spritePivot = new Vector2(
                    CrateWidth * PixelsPerUnit / 2 / width,
                    1 - CrateHeight * PixelsPerUnit / 2 / height);
            }
            importer.SetTextureSettings(settings);
            importer.textureCompression = TextureImporterCompression.Uncompressed;
        }
    }
}
