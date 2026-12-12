using System;
using System.Collections.Generic;
using DungeonStory.World.Expeditions;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Campaign/Garrison Profile")]
    public sealed class GarrisonProfileSO : ScriptableObject
    {
        [Serializable]
        private sealed class Unit
        {
            [Tooltip("Stable unit key within this garrison profile.")]
            [SerializeField] private string id;
            [Tooltip("Stable entrance/post key on each fortress using this profile.")]
            [SerializeField] private string postEntryId;
            [SerializeField, Min(1)] private int count;
            [SerializeField] private WorldItemSO[] equipment;
            [SerializeField, Min(1)] private int equipmentCapacity = 8;
            [SerializeField] private FortRecruitmentProfileSO recruitment;
            [SerializeField] private CharacterSpeciesSO species;

            internal GarrisonUnitDefinition Compile(Predicate<WorldItemSO> knownItems, string profileName, int index,
                Converter<CharacterSpeciesSO, string> resolveSpecies = null)
            {
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(postEntryId) || count < 1)
                    throw new ArgumentException("Missing unit/post key or invalid count at garrison unit " + index + " on " + profileName);
                if (equipment == null)
                    throw new ArgumentException("Missing equipment list for garrison unit " + id + " on " + profileName);
                var items = new string[equipment.Length];
                for (int i = 0; i < items.Length; i++)
                {
                    var item = equipment[i];
                    if (!item || !knownItems(item))
                        throw new ArgumentException("Missing or unregistered equipment at " + i + " for garrison unit " + id + " on " + profileName);
                    items[i] = item.Id;
                }
                return new GarrisonUnitDefinition(id, postEntryId, count, items, recruitment ? recruitment.Id : null, equipmentCapacity,
                    species: CampaignContentCompiler.RequireSpecies(species, resolveSpecies, profileName + "/" + id));
            }
        }

        [SerializeField] private Unit[] units = Array.Empty<Unit>();

        internal GarrisonUnitDefinition[] Compile(Predicate<WorldItemSO> knownItems, Converter<CharacterSpeciesSO, string> resolveSpecies = null)
        {
            if (knownItems == null) throw new ArgumentNullException(nameof(knownItems));
            if (units == null) throw new ArgumentException("Missing garrison units on " + name);
            var result = new GarrisonUnitDefinition[units.Length];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < result.Length; i++)
            {
                if (units[i] == null) throw new ArgumentException("Missing garrison unit at " + i + " on " + name);
                result[i] = units[i].Compile(knownItems, name, i, resolveSpecies);
                if (!ids.Add(result[i].Id))
                    throw new ArgumentException("Duplicate garrison unit key " + result[i].Id + " on " + name);
            }
            return result;
        }
    }
}
