using System;
using System.Collections.Generic;
using DungeonStory.World.Equipment;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Presentation-only water film. The item key follows a real garment through removal/re-equipping.
    // A shared R8 lookup supplies scalar wetness; the colour atlases never change while clothes soak.
    internal sealed class CharacterClothingWetness : IDisposable
    {
        internal const int Channels = 256;
        internal sealed class Row
        {
            internal int Index;
            internal IReadOnlyList<EquippedItemView> Equipment;
            internal CharacterVisualStyleSO.CompiledStyle Style;
            internal IReadOnlyList<float> Exposure = Array.Empty<float>();
        }
        private sealed class ExposureSet
        {
            internal CharacterVisualStyleSO.CompiledStyle Style;
            internal EquipmentDefinition[] Definitions;
            internal IReadOnlyList<float> Values;
        }
        private readonly List<ExposureSet> exposures = new();
        private sealed class Garment
        {
            internal float Water, DrySeconds;
            internal double Time;
        }
        private readonly Dictionary<(string instance, string surface), Garment> garments = new();
        private readonly List<(string instance, string surface)> dry = new();
        private readonly Stack<int> available = new();
        private int rows;
        private byte[] values = new byte[Channels * 16];
        private bool dirty = true;
        internal Texture2D Texture { get; private set; }

        internal Row Allocate()
        {
            int index = available.Count > 0 ? available.Pop() : rows++;
            if (rows * Channels > values.Length) Array.Resize(ref values, values.Length * 2);
            return new Row { Index = index };
        }
        internal void Release(Row row) { Array.Clear(values, row.Index * Channels, Channels); available.Push(row.Index); dirty = true; }
        internal float Observe(Row row, IReadOnlyList<EquippedItemView> equipment,
            CharacterVisualStyleSO.CompiledStyle style, double now, float elapsed, float rain, Vector3 body)
        {
            if (!ReferenceEquals(row.Equipment, equipment) || !ReferenceEquals(row.Style, style))
            {
                if (style != null) style.WetChannelCount(equipment);
                else if (equipment.Count > Channels - 3) throw new InvalidOperationException("Character wet atlas supports at most 253 garment surfaces.");
                row.Equipment = equipment; row.Style = style;
                row.Exposure = ReadExposure(style, equipment);
                Array.Clear(values, row.Index * Channels, Channels); dirty = true;
            }
            Set(row, 1, body.x); Set(row, 2, body.z);
            float maximum = 0;
            int channel = 3;
            for (int i = 0; i < equipment.Count; i++)
            {
                int count = style?.WetSurfaceCount(equipment[i].Definition.Id) ?? 1;
                for (int surface = 0; surface < count; surface++, channel++)
                {
                    var id = (equipment[i].Instance, style?.WetSurfaceKey(equipment[i].Definition.Id, surface) ?? string.Empty);
                    if (!garments.TryGetValue(id, out var garment))
                        garments.Add(id, garment = new Garment { Time = now });
                    var profile = style?.Wetness;
                    float drying = profile ? profile.Drying.y : 30;
                    // Time spent off this body dries the same real garment, instead of resetting it.
                    float gap = (float)Math.Max(0, now - garment.Time - elapsed);
                    garment.Water = Mathf.Max(0, garment.Water - gap / drying);
                    float dt = (float)Math.Min(elapsed, Math.Max(0, now - garment.Time));
                    float exposure = style != null ? row.Exposure[channel - 3] : 1;
                    float contact = style?.BodyContactWetness(equipment[i].Definition.Id) ?? 0;
                    if (rain > 0 && profile)
                        garment.Water = Mathf.Max(Mathf.Clamp01(garment.Water + dt * rain * exposure / profile.Soaking.y),
                            Mathf.MoveTowards(garment.Water, contact, dt / profile.Soaking.y));
                    else
                        garment.Water = Mathf.MoveTowards(garment.Water, contact,
                            dt / (garment.Water < contact && profile ? profile.Soaking.y : drying));
                    garment.Time = now; garment.DrySeconds = drying;
                    maximum = Mathf.Max(maximum, garment.Water);
                    Set(row, channel, garment.Water);
                }
            }
            return maximum;
        }
        private IReadOnlyList<float> ReadExposure(CharacterVisualStyleSO.CompiledStyle style,
            IReadOnlyList<EquippedItemView> equipment)
        {
            if (style == null || equipment.Count == 0) return Array.Empty<float>();
            foreach (var cached in exposures)
            {
                if (!ReferenceEquals(cached.Style, style) || cached.Definitions.Length != equipment.Count) continue;
                int i = 0;
                while (i < equipment.Count && ReferenceEquals(cached.Definitions[i], equipment[i].Definition)) i++;
                if (i == equipment.Count) return cached.Values;
            }
            // Coverage depends on authored layers and their order, never on the real
            // garment's identity, condition or water film. Keep those states per item.
            var result = new List<float>(equipment.Count);
            style.RainExposure(equipment, result);
            var definitions = new EquipmentDefinition[equipment.Count];
            for (int i = 0; i < definitions.Length; i++) definitions[i] = equipment[i].Definition;
            var values = Array.AsReadOnly(result.ToArray());
            exposures.Add(new ExposureSet { Style = style, Definitions = definitions, Values = values });
            return values;
        }
        private void Set(Row row, int channel, float value)
        {
            int index = row.Index * Channels + channel;
            byte encoded = (byte)Mathf.RoundToInt(Mathf.Clamp01(value) * 255);
            if (values[index] == encoded) return;
            values[index] = encoded; dirty = true;
        }
        internal bool Publish(double now)
        {
            // Expired detached water films need no permanent item history.
            dry.Clear();
            foreach (var pair in garments)
                // Keep an expired entry across the bounded visual sampling gap.
                // Rewear still subtracts all elapsed drying time in Observe.
                if (now - pair.Value.Time >= Math.Max(1, pair.Value.Water * pair.Value.DrySeconds))
                    dry.Add(pair.Key);
            foreach (var id in dry) garments.Remove(id);
            bool replaced = !Texture || Texture.height * Channels != values.Length;
            if (replaced)
            {
                if (Texture) UnityEngine.Object.Destroy(Texture);
                Texture = new Texture2D(Channels, values.Length / Channels, TextureFormat.R8, false, true)
                { name = "Character garment wetness", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                dirty = true;
            }
            if (dirty) { Texture.SetPixelData(values, 0); Texture.Apply(false, false); dirty = false; }
            return replaced;
        }
        internal void Clear() { garments.Clear(); exposures.Clear(); available.Clear(); rows = 0; Array.Clear(values, 0, values.Length); dirty = true; }
        public void Dispose() { if (Texture) UnityEngine.Object.Destroy(Texture); garments.Clear(); exposures.Clear(); }
    }
}
