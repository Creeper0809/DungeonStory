using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Appearance/Equipment Appearance")]
    public sealed class EquipmentAppearanceSO : ScriptableObject
    {
        [Serializable]
        private sealed class Piece
        {
            [SerializeField] private BodySlotSO slot;
            [SerializeField] private Sprite sprite;
            [SerializeField] private Vector2 offset;
            [SerializeField] private Vector2 scale = Vector2.one;
            [SerializeField] private int band;
            [SerializeField] private bool selectedMountOnly;
            [SerializeField] private int mountIndex = -1;
            internal AppearancePiece Compile(CharacterRenderRigSO.CompiledRig rig, string owner, int index)
            {
                if (mountIndex < -1) throw new ArgumentException($"Invalid mount index at {owner}[{index}].");
                var anchor = mountIndex >= 0 ? Vector2.zero : rig.RequireAnchor(slot, owner);
                if (sprite == null) throw new ArgumentException($"Missing equipment sprite at {owner}[{index}].");
                CharacterRenderRigSO.RequireTransform(anchor + offset, scale, owner);
                return new AppearancePiece(slot == null ? null : slot.Id, sprite, anchor + offset, scale, band, selectedMountOnly, mountIndex);
            }
        }

        [SerializeField] private EquipmentDefinitionSO equipment;
        [SerializeField] private CharacterRenderRigSO rig;
        [SerializeField] private Piece[] pieces = Array.Empty<Piece>();
        internal EquipmentDefinitionSO Equipment => equipment;
        internal CharacterRenderRigSO Rig => rig;

        internal IReadOnlyList<AppearancePiece> Compile(CharacterRenderRigSO.CompiledRig compiledRig)
        {
            if (equipment == null || rig == null || compiledRig.Source != rig || pieces == null || pieces.Length == 0)
                throw new ArgumentException($"Missing equipment appearance relationships or pieces on {name}.");
            var result = new AppearancePiece[pieces.Length];
            for (int i = 0; i < result.Length; i++)
            {
                if (pieces[i] == null) throw new ArgumentException($"Missing equipment piece at {name}[{i}].");
                result[i] = pieces[i].Compile(compiledRig, name, i);
            }
            return Array.AsReadOnly(result);
        }

        internal readonly struct AppearancePiece
        {
            internal string Slot { get; }
            internal Sprite Sprite { get; }
            internal Vector2 Position { get; }
            internal Vector2 Scale { get; }
            internal int Band { get; }
            internal bool SelectedMountOnly { get; }
            internal int MountIndex { get; }
            internal AppearancePiece(string slot, Sprite sprite, Vector2 position, Vector2 scale, int band, bool selectedMountOnly, int mountIndex)
            { Slot = slot; Sprite = sprite; Position = position; Scale = scale; Band = band; SelectedMountOnly = selectedMountOnly; MountIndex = mountIndex; }
        }
    }
}
