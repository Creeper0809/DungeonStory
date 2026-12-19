using System.IO;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    // Every HUD image uses the same 32px cell at all resolutions, including inline icons.
    internal sealed class HudIconSheetImporter : AssetPostprocessor
    {
        private const string Folder = "Assets/Scripts/World/Presentation/Resources/";
        private const string Palette = "Assets/Art/Characters/Aseprite/shared/Palettes/base32.png";
        private const int Cell = 32;
        private bool IsIconSheet => assetPath == Folder + "HudIcons.png" || assetPath == Folder + "StockIcons.png";

        private void OnPreprocessTexture()
        {
            if (!IsIconSheet) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Default;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.filterMode = FilterMode.Point;
            importer.mipmapEnabled = false;
            importer.ignoreMipmapLimit = false;
            importer.mipMapBias = 0;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.alphaIsTransparency = false;
        }

        private void OnPostprocessTexture(Texture2D texture)
        {
            if (!IsIconSheet) return;
            int width = texture.width, height = texture.height;
            if (width % Cell != 0 || height % Cell != 0)
                throw new InvalidDataException($"{assetPath} requires complete {Cell}px cells.");

            context.DependsOnSourceAsset(Palette);
            var ink = ReadPalette()[0];
            var source = texture.GetPixels32();
            var result = (Color32[])source.Clone();

            // A two-texel contour survives point sampling at half size. Straddle the
            // original boundary, moving the extra texel inside at the edge of a cell.
            for (int i = 0; i < source.Length; ++i)
            {
                int x = i % width % Cell, y = i / width % Cell;
                bool left = x > 0 && source[i - 1].a != 0;
                bool right = x < Cell - 1 && source[i + 1].a != 0;
                bool down = y > 0 && source[i - width].a != 0;
                bool up = y < Cell - 1 && source[i + width].a != 0;
                if (source[i].a == 0)
                {
                    if (left || right || down || up) result[i] = ink;
                }
                else if (!left || !right || !down || !up || x < 2 || y < 2 || x >= Cell - 2 || y >= Cell - 2)
                    result[i] = ink;
            }
            texture.SetPixels32(result);
            texture.Apply(false);
        }

        private static Color32[] ReadPalette()
        {
            var swatches = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!swatches.LoadImage(File.ReadAllBytes(Palette)) || swatches.width != 32 || swatches.height != 1)
                    throw new InvalidDataException(Palette);
                return swatches.GetPixels32();
            }
            finally { UnityEngine.Object.DestroyImmediate(swatches); }
        }
    }
}
