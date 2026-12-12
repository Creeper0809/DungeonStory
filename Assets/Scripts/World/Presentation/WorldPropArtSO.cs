using System;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    internal enum WorldPropKind
    {
        BasketEmpty, BasketFull, Package, Coin, DishFull, DishHalf, DishLow, DishEmpty,
        Spoon, Ladle, EquipmentBundle, Cart, Spring, Deposit, Rubble0, Rubble1,
        Tablecloth, Vase, Keepsake, ShoreCollector
    }

    // Presentation definitions only; stock, meals and ownership remain in their domain modules.
    [CreateAssetMenu(menuName = "DungeonStory/World/Appearance/World Props")]
    internal sealed class WorldPropArtSO : ScriptableObject
    {
        [Serializable] private struct Entry
        {
            [SerializeField] internal WorldPropKind kind;
            [SerializeField] internal Sprite sprite;
        }
        [SerializeField, Min(1)] private float pixelsPerCell = 64;
        [SerializeField, Range(.1f,1)] private float eatingUtensilScale = .5f;
        [SerializeField, Tooltip("Offset of the spoon bowl contact point from its sprite pivot, in native pixels.")]
        private Vector2 spoonTipPixels = new(7.5f, 10);
        [SerializeField] private Entry[] entries = Array.Empty<Entry>();
        internal float PixelSize => 1 / pixelsPerCell;
        internal float EatingUtensilScale => eatingUtensilScale;
        internal Vector2 SpoonTipPixels => spoonTipPixels;
        // The native prop atlas retains two transparent source pixels below each contact edge.
        internal Vector2 SurfaceAnchor(Sprite sprite, Vector2 surface) =>
            surface + Vector2.up * ((sprite.pivot.y - 2) * PixelSize);
        internal Sprite Read(WorldPropKind kind)
        {
            foreach (var entry in entries) if (entry.kind == kind && entry.sprite) return entry.sprite;
            throw new InvalidOperationException($"Missing world prop art: {kind} in {name}.");
        }
        internal static WorldPropArtSO Load()
        {
            var art = Resources.Load<WorldPropArtSO>("WorldPropArt");
            if (!art) throw new InvalidOperationException("Missing WorldPropArt asset; import the authored world props.");
            if (!float.IsFinite(art.eatingUtensilScale) || art.eatingUtensilScale < .1f || art.eatingUtensilScale > 1 ||
                !float.IsFinite(art.spoonTipPixels.x) || !float.IsFinite(art.spoonTipPixels.y))
                throw new InvalidOperationException("Invalid eating utensil artwork settings.");
            return art;
        }
    }
}
