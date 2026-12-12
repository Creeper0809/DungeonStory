using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Appearance/Character Appearance Catalog")]
    public sealed class CharacterAppearanceCatalogSO : ScriptableObject
    {
        [SerializeField] private CharacterPaletteSO palette;
        [SerializeField] private CharacterVisualStyleSO[] styles = Array.Empty<CharacterVisualStyleSO>();
        [SerializeField] private CharacterRenderRigSO[] rigs = Array.Empty<CharacterRenderRigSO>();
        [SerializeField] private EquipmentAppearanceSO[] appearances = Array.Empty<EquipmentAppearanceSO>();

        [Header("Pixel walk")]
        [SerializeField] private Vector2 contactShadowSize = new Vector2(.6f,.125f);
        [SerializeField,Range(0,1)] private float contactShadowOpacity = .7f;
        internal Vector2 ContactShadowSize => contactShadowSize;
        internal byte ContactShadowOpacity => (byte)Mathf.RoundToInt(contactShadowOpacity*255);
        [SerializeField] private Vector2 carriedItemPixelOffset = new Vector2(24,52);
        internal Vector2 CarriedItemPixelOffset => carriedItemPixelOffset;
        [SerializeField] private bool pixelWalkEnabled = true;
        [SerializeField, Min(.01f)] private float stepLengthCell = .5f;
        [SerializeField, Range(0, 2)] private int heightPixels = 1;
        [SerializeField, Range(0, 1)] private int swayPixels;
        [SerializeField, Min(0)] private float stopGraceSeconds = .15f;

        [Header("Pixel swim")]
        [SerializeField,Min(.3f)] private float swimStrokeSeconds=1.15f;
        [SerializeField,Range(0,28)] private int swimLeanPixels=22;
        [SerializeField,Range(0,6)] private int swimDipPixels=3;
        internal float SwimStrokeSeconds=>swimStrokeSeconds;
        internal int SwimLeanPixels=>swimLeanPixels;
        internal int SwimDipPixels=>swimDipPixels;

        internal bool PixelWalkEnabled => pixelWalkEnabled;
        internal float StepLengthCell => stepLengthCell;
        internal int HeightPixels => heightPixels;
        internal int SwayPixels => swayPixels;
        internal float StopGraceSeconds => stopGraceSeconds;

        internal void ValidatePixelWalk()
        {
            if(!float.IsFinite(swimStrokeSeconds)||swimStrokeSeconds<.3f||swimLeanPixels<0||swimLeanPixels>28||swimDipPixels<0||swimDipPixels>6)
                throw new ArgumentException($"Invalid pixel swimming settings on {name}.");
            if(!float.IsFinite(contactShadowSize.x)||!float.IsFinite(contactShadowSize.y)||contactShadowSize.x<0||contactShadowSize.y<0||
                !float.IsFinite(contactShadowOpacity)||contactShadowOpacity<0||contactShadowOpacity>1)
                throw new ArgumentException($"Invalid contact shadow settings on {name}.");
            if (!float.IsFinite(stepLengthCell) || stepLengthCell <= 0 ||
                heightPixels < 0 || heightPixels > 2 || swayPixels < 0 || swayPixels > 1 ||
                !float.IsFinite(stopGraceSeconds) || stopGraceSeconds < 0)
                throw new ArgumentException($"Invalid pixel walk settings on {name}.");
        }

        internal CompiledCatalog Compile()
        {
            ValidatePixelWalk();
            if (rigs == null || appearances == null) throw new ArgumentException($"Missing appearance catalog lists on {name}.");
            var byBody = new Dictionary<string, CharacterRenderRigSO.CompiledRig>(StringComparer.Ordinal);
            var byAsset = new Dictionary<CharacterRenderRigSO, CharacterRenderRigSO.CompiledRig>();
            foreach (var rig in rigs)
            {
                if (rig == null) throw new ArgumentException($"Missing character rig on {name}.");
                var compiled = rig.Compile();
                if (!byBody.TryAdd(compiled.BodyId, compiled) || !byAsset.TryAdd(rig, compiled))
                    throw new ArgumentException($"Duplicate body render rig {compiled.BodyId} on {name}.");
            }
            var equipment = new Dictionary<(string body, string equipment), IReadOnlyList<EquipmentAppearanceSO.AppearancePiece>>();
            var definitions = new Dictionary<string, DungeonStory.World.Content.EquipmentDefinitionSO>(StringComparer.Ordinal);
            foreach (var appearance in appearances)
            {
                if (appearance == null || appearance.Equipment == null || appearance.Equipment.Item == null || appearance.Rig == null)
                    throw new ArgumentException($"Missing equipment appearance relationship on {name}.");
                if (!byAsset.TryGetValue(appearance.Rig, out var rig))
                    throw new ArgumentException($"Unregistered render rig on {appearance.name} in {name}.");
                var definition = appearance.Equipment;
                if (definitions.TryGetValue(definition.Id, out var prior) && prior != definition)
                    throw new ArgumentException($"Duplicate equipment definition ID {definition.Id} on {name}.");
                definitions[definition.Id] = definition;
                if (!equipment.TryAdd((rig.BodyId, definition.Id), appearance.Compile(rig)))
                    throw new ArgumentException($"Duplicate appearance for {definition.Id} on {rig.BodyId} in {name}.");
            }
            var visuals = new Dictionary<(string species, string form), CharacterVisualStyleSO.CompiledStyle>();
            foreach (var style in styles)
            {
                if (!style) throw new ArgumentException("Missing character style.");
                var compiled = style.Compile();
                if (!byBody.ContainsKey(compiled.BodyPlan) || !visuals.TryAdd((compiled.Species, compiled.Form), compiled))
                    throw new ArgumentException("Invalid or duplicate character style.");
            }
            if (styles.Length > 0 && !palette) throw new ArgumentException("Missing character palette.");
            return new CompiledCatalog(byBody, equipment, visuals, palette);
        }

        internal sealed class CompiledCatalog
        {
            internal CharacterPaletteSO Palette { get; }
            private readonly Dictionary<(string species, string form), CharacterVisualStyleSO.CompiledStyle> styles;
            internal CharacterVisualStyleSO.CompiledStyle RequireStyle(string species, string form) =>
                styles.TryGetValue((species, form), out var value) ? value : throw new ArgumentException("Unsupported character appearance: " + species + "/" + form);
            private readonly Dictionary<string, CharacterRenderRigSO.CompiledRig> rigs;
            private readonly Dictionary<(string body, string equipment), IReadOnlyList<EquipmentAppearanceSO.AppearancePiece>> appearances;
            internal CompiledCatalog(Dictionary<string, CharacterRenderRigSO.CompiledRig> rigs,
                Dictionary<(string body, string equipment), IReadOnlyList<EquipmentAppearanceSO.AppearancePiece>> appearances,
                Dictionary<(string species, string form), CharacterVisualStyleSO.CompiledStyle> styles, CharacterPaletteSO palette)
            { this.rigs = rigs; this.appearances = appearances; this.styles = styles; Palette = palette; }
            internal CharacterRenderRigSO.CompiledRig RequireRig(string body)
            {
                if (body == null || !rigs.TryGetValue(body, out var rig))
                    throw new ArgumentException("Unsupported character render body: " + body);
                return rig;
            }
            internal IReadOnlyList<EquipmentAppearanceSO.AppearancePiece> RequireAppearance(string body, string equipment)
            {
                if (!appearances.TryGetValue((body, equipment), out var pieces))
                    throw new ArgumentException($"Missing equipment appearance {equipment} for body {body}.");
                return pieces;
            }
        }
    }
}
