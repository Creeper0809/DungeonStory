using System;
using DungeonStory.World.Content;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Appearance/Production Workpiece")]
    internal sealed class WorkpieceVisualSO : ScriptableObject
    {
        [Serializable] private struct Stage
        {
            [SerializeField, Range(0, 1)] internal float progress;
            [SerializeField] internal Sprite sprite;
        }
        [SerializeField] private FacilityRecipeSO recipe;
        [SerializeField] private Stage[] stages = Array.Empty<Stage>();
        [SerializeField] private Sprite finished;
        [SerializeField, Min(1)] private float pixelsPerCell = 64;
        [SerializeField] private Vector2 offset;
        [SerializeField] private Vector2 outputOffset = new(.45f, 0);
        [SerializeField] private Vector2 storedOffset = new(-.65f, .22f);
        [SerializeField] private Vector2 storedStep = new(.38f, .16f);
        [SerializeField, Min(1)] private int storedColumns = 3;
        internal Vector2 StoredOffset(int index) => storedOffset + new Vector2(index % storedColumns * storedStep.x, index / storedColumns * storedStep.y);
        internal float PixelSize => 1 / pixelsPerCell;
        internal Vector2 Offset => offset;
        internal Vector2 OutputOffset => outputOffset;
        internal Sprite Finished => finished;
        internal string Key(FacilityBlueprintSO facility) => facility.RequireProductionKey(recipe);
        internal Sprite At(double progress)
        {
            for (int i = stages.Length - 1; i >= 0; i--)
                if (progress >= stages[i].progress) return stages[i].sprite;
            return null;
        }
        internal void Validate(FacilityBlueprintSO facility)
        {
            Key(facility);
            if (storedColumns < 1 || stages.Length == 0 || stages[0].progress != 0 || !finished ||
                !float.IsFinite(pixelsPerCell) || pixelsPerCell <= 0 ||
                !float.IsFinite(offset.x + offset.y + outputOffset.x + outputOffset.y + storedOffset.x + storedOffset.y + storedStep.x + storedStep.y))
                throw new InvalidOperationException("Incomplete workpiece visual: " + name);
            for (int i = 0; i < stages.Length; i++)
                if (!stages[i].sprite || !float.IsFinite(stages[i].progress) || stages[i].progress >= 1 ||
                    i > 0 && stages[i].progress <= stages[i - 1].progress)
                    throw new InvalidOperationException("Workpiece stages must begin at zero and increase below one: " + name);
        }
    }
}
