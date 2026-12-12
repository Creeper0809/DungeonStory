using System;
using DungeonStory.World.Expeditions;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Campaign/Fort Recruitment Profile")]
    public sealed class FortRecruitmentProfileSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        internal string Id => WorldContentKey.Require(id, name);

        [Tooltip("Stable entrance/post key on each fortress using this profile.")]
        [SerializeField] private string postEntryId;
        [SerializeField] private WorldItemSO weapon;
        [SerializeField] private CharacterSpeciesSO species;
        [SerializeField] private WorldItemSO[] additionalEquipment = Array.Empty<WorldItemSO>();
        [SerializeField, Min(1)] private int equipmentCapacity = 8;
        [SerializeField, Min(0)] private int initialWeapons;
        [SerializeField, Min(0)] private int manpower;
        [SerializeField, Min(1)] private int foodPerRecruit = 1;
        [SerializeField, Min(.01f)] private float trainingSeconds = 60;
        [SerializeField, Min(1)] private int targetGarrison = 1;

        internal FortRecruitmentDefinition Compile(Predicate<WorldItemSO> knownItems, Converter<CharacterSpeciesSO, string> resolveSpecies = null)
        {
            if (knownItems == null) throw new ArgumentNullException(nameof(knownItems));
            if (!weapon || !knownItems(weapon))
                throw new ArgumentException("Missing or unregistered recruitment weapon on " + name);
            if (additionalEquipment == null) throw new ArgumentException("Missing recruitment equipment list on " + name);
            var extra = new string[additionalEquipment.Length];
            for (int i=0;i<extra.Length;i++)
            {
                if (!additionalEquipment[i] || !knownItems(additionalEquipment[i])) throw new ArgumentException("Unregistered recruitment equipment on " + name);
                extra[i] = additionalEquipment[i].Id;
            }
            return new FortRecruitmentDefinition(postEntryId, weapon.Id, initialWeapons, manpower,
                foodPerRecruit, trainingSeconds, targetGarrison, Id, equipmentCapacity,
                species: CampaignContentCompiler.RequireSpecies(species, resolveSpecies, name), additionalEquipment: extra);
        }
    }
}
