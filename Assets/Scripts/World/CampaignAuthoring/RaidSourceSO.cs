using System;
using DungeonStory.World.Campaign;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Campaign/Raid Source")]
    public sealed class RaidSourceSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private RaidRouteSO route;
        [SerializeField] private InvaderBlueprintSO invader;
        [SerializeField] private RaidRosterSO roster;
        [SerializeField] private RaiderSupplySO supplies;
        [Tooltip("Ordered from lowest to highest precedence. Last eligible stage wins.")]
        [SerializeField] private RaidStageSO[] stages=Array.Empty<RaidStageSO>();
        [SerializeField] private RaidObjectiveSO objective;
        [SerializeField] private FortRecruitmentProfileSO recruitment;
        [SerializeField] private Vector2Int entry;
        [SerializeField, Min(1)] private int count = 1;
        [SerializeField, Min(0)] private double preparationWork = 60;
        [SerializeField, Min(.01f)] private double admissionInterval = 1;
        [SerializeField, Min(0)] private double initialDelay = 120;
        [SerializeField, Min(.01f)] private double repeatInterval = 120;
        [SerializeField, Min(.01f)] private double retryInterval = 1;
        [SerializeField, Min(.01f)] private double basePreparationRate = 1;
        [SerializeField, Min(.01f)] private double maximumPreparationRate = 1;
        [SerializeField, Min(0)] private int retainedGuards = 1;

        public string Id => WorldContentKey.Require(id, name);
        internal RaidRouteSO Route => route;

        internal RaidSourceDefinition Compile(Predicate<string> knownParty, Predicate<string> knownKind,
            Predicate<string> knownObjective, Predicate<WorldSiteSO> knownSite = null, Predicate<WorldItemSO> knownItem = null,
            RaidRosterSO rosterOverride = null)
        {
            var selectedRoster = rosterOverride ? rosterOverride : roster;
            if (!route || (!invader && !roster) || !objective)
                throw new ArgumentException("Missing raid route, invader or objective on " + name);
            var origin = route.CompileOrigin();
            if (!knownParty(origin.PartyDefinition))
                throw new ArgumentException("Unregistered travel party " + origin.PartyDefinition + " on raid source " + name);
            if (invader && !knownKind(invader.Id))
                throw new ArgumentException("Unregistered invader " + invader.Id + " on raid source " + name);
            if (!knownObjective(objective.Id))
                throw new ArgumentException("Unregistered raid objective " + objective.Id + " on raid source " + name);
            var entries=selectedRoster?selectedRoster.Compile(knownKind):new[]{new RaidRosterEntry(invader.Id,count,recruitment?recruitment.Id:null)};
            var plan=new RaidPlanDefinition(objective.Id,entries,new CellCoord(entry.x,entry.y),preparationWork,admissionInterval,supplies?supplies.Compile(knownKind,knownItem):null);
            if(stages==null)throw new ArgumentException("Missing stage list on "+name);
            var compiledStages=new RaidStageDefinition[stages.Length];
            for(int i=0;i<stages.Length;i++)
            { if(!stages[i] || knownSite==null)throw new ArgumentException("Missing stage or progression site catalog on "+name);compiledStages[i]=stages[i].Compile(knownKind,knownSite); }
            return new RaidSourceDefinition(Id, origin.Site, origin.PartyDefinition, plan,
                initialDelay, repeatInterval, retryInterval, basePreparationRate, maximumPreparationRate,retainedGuards, recruitment ? recruitment.Id : null, compiledStages);
        }
    }
}
