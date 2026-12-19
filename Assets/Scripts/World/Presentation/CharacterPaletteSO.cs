using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Appearance/Character Palette")]
    public sealed class CharacterPaletteSO : ScriptableObject
    {
        [SerializeField] private Texture2D baseColors;
        [SerializeField] private Texture2D dyeColors;
        [SerializeField] private string[] dyeNames = Array.Empty<string>();
        private Color32[] basis, dyes;
        private void OnValidate() { basis = null; dyes = null; }
        internal int RowCount => dyeNames.Length;
        internal string DyeName(int index) => dyeNames[index];
        internal Color DyeColor(int index) { Prepare(); return dyes[index * 3 + 1]; }
        private void Prepare()
        {
            if (basis != null) return;
            if (!baseColors || !dyeColors || baseColors.width != 32 || baseColors.height != 1 ||
                dyeColors.width != dyeNames.Length * 3 || dyeColors.height != 1 || dyeNames.Length == 0)
                throw new ArgumentException("Invalid base/dye palette: " + name);
            basis = baseColors.GetPixels32(); dyes = dyeColors.GetPixels32();
        }
        internal Color32 Resolve(Color32 original, Color32 data, in CharacterDyes selection)
        {
            Prepare();
            int row = data.g switch
            {
                0 => -1, 1 => selection.Cloth, 2 => selection.Metal, 3 => selection.Leather,
                4 => selection.Hair, 5 => selection.Trousers, 6 => selection.Accent,
                _ => throw new ArgumentException("Unknown dye material on " + name)
            };
            if (data.r != 255 && data.r >= basis.Length || data.b > 2 || row < -1 || row >= RowCount)
                throw new ArgumentException("Invalid character palette index on " + name);
            Color32 result = row >= 0 && data.g > 0 ? dyes[row * 3 + data.b] : data.r < basis.Length ? basis[data.r] : original;
            result.a = original.a; return result;
        }
    }
}
