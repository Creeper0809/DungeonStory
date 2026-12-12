using System;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Invader Blueprint")]
    public sealed class InvaderBlueprintSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private InvaderMovementSO movement;
        [SerializeField] private InvaderEnvironmentSourceSO[] environmentSources=Array.Empty<InvaderEnvironmentSourceSO>();
        [SerializeField] private InvaderBreachSO breach;
        [SerializeField] private SiegePlanPolicySO siege;
        [SerializeField] private HostileCaptureSO capture;
        [SerializeField, Tooltip("Optional immutable health scale for importing legacy saves only.")] private InvaderDurabilitySO durability;
        [SerializeField] private BuilderProfileSO humanTraining;
        [SerializeField] private RaidRiskPolicySO risk;
        [SerializeField] private CharacterSpeciesSO species;
        [SerializeField] private WorldItemSO[] equipment = Array.Empty<WorldItemSO>();
        public string Id => WorldContentKey.Require(id, name);

        public InvaderDefinition Compile(Func<WorldItemSO, string> equipmentItem, Converter<ConstructionSkillSO, string> resolveSkill,
            Converter<CharacterSpeciesSO, string> resolveSpecies = null, Func<EnvironmentChannelSO,string> resolveChannel = null, Func<WorldItemSO,string> siegeMaterial = null)
        {
            if (movement == null)
                throw new ArgumentException($"Assign movement to {name}.");
            if (equipment == null) throw new ArgumentException("Missing starting equipment list on " + name);
            if (!species) throw new ArgumentException("Missing invader species on " + name);
            string speciesId = species.Id;
            if (resolveSpecies != null) speciesId = resolveSpecies(species);
            if (string.IsNullOrWhiteSpace(speciesId)) throw new ArgumentException("Invalid registered invader species on " + name);
            if(environmentSources==null)throw new ArgumentException("Missing invader environment source list on "+name);
            var sources=new InvaderEnvironmentSource[environmentSources.Length];
            for(int i=0;i<sources.Length;i++)sources[i]=environmentSources[i]?environmentSources[i].Compile(equipmentItem,resolveChannel):throw new ArgumentException("Missing invader environment source on "+name);
            return new InvaderDefinition(Id, movement.CellsPerSecond, movement.CreatePolicy(),
                humanTraining ? humanTraining.CreateQualifications(resolveSkill) : null, Array.ConvertAll(equipment, item => equipmentItem(item)), legacyHitPoints: durability ? durability.LegacyHitPoints : 0, species: speciesId,
                breach:breach?breach.CreateDefinition():null,siege:siege?siege.Compile(siegeMaterial??throw new ArgumentException("Siege materials require a registered counted-item resolver."),resolveSkill,equipmentItem):null,environmentSources:sources,capture:capture?capture.Compile():null,risk:risk?risk.Compile():null);
        }
    }
}
