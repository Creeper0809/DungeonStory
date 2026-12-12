#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
namespace DungeonStory.World.Presentation
{
    // Scene input compiled from the selected actual SO roster by the Editor build step.
    public sealed class CombatCompositionPerformanceInput : MonoBehaviour
    {
        [SerializeField] private WorldContentCatalogSO catalog;
        [SerializeField] private RaidRosterSO roster;
        [SerializeField] private string rosterAssetPath;
        [SerializeField] private int admissionCapacity;
        [Serializable] private struct SupplyRow
        {
            [SerializeField] internal string kind,item;
            [SerializeField] internal int units;
        }
        [SerializeField] private SupplyRow[] supplies=Array.Empty<SupplyRow>();
        [SerializeField] private string[] kinds=Array.Empty<string>();
        [SerializeField] private int[] counts=Array.Empty<int>();
        private readonly List<string> events=new();
        private readonly HashSet<string> moved=new(StringComparer.Ordinal);
        internal static bool Requested=>Array.IndexOf(System.Environment.GetCommandLineArgs(),"-gridCombatComposition")>=0;
        internal static CombatCompositionPerformanceInput RequireInput()
        {
            var input=FindFirstObjectByType<CombatCompositionPerformanceInput>();
            if(!input||!input.catalog||!input.roster||input.kinds.Length==0||input.counts.Length!=input.kinds.Length)
                throw new InvalidOperationException("Combat composition requires the explicitly built Demo catalog/roster QA scene.");
            return input;
        }
        internal GridWorld CreateWorld(int width,int height,CellData terrain,int speed)
        {
            events.Clear();moved.Clear();
            var waterSources=new DungeonStory.World.ResourceSites.ResourceSitePlacement[4];
            for(int i=0;i<waterSources.Length;i++)waterSources[i]=new DungeonStory.World.ResourceSites.ResourceSitePlacement("qa-water-"+i,"qa-water-source",new CellCoord(153+i*9,140));
            var environment=new NaturalEnvironmentSetup(new DungeonStory.World.Liquids.LiquidDefinition("water"),null,
                new[]{new DungeonStory.World.ResourceSites.ResourceSiteDefinition("qa-water-source","water",50,true)},waterSources);
            var world=catalog.CreateWorld(width,height,terrain,naturalEnvironment:environment);
            foreach(var kind in kinds)if(!world.Defense.InvaderKinds.Contains(kind))throw new InvalidOperationException("Roster references an unregistered Demo kind: "+kind);
            events.Add("kind\tserial\tdefinition\tactor\tx\ty\tdetail");
            events.Add("input\tno-explicit-world-seed\t"+catalog.name+"\t"+roster.name+"\t"+width+"\t"+height+"\t100 residents / 200 roster actors; repeated authored counts; speed="+speed+"; controlled constructed benchmark, not Demo progression acceptance; roster is the explicitly built scene snapshot (scripts-only seed retains this snapshot)");
            events.Add("capacity\t\t\t\t\t\tcontrolled direct-admission personal capacity="+admissionCapacity+"kg; maximum selected recruitment profile; original Demo catalog unchanged");
            for(int i=0;i<kinds.Length;i++)events.Add("roster-row\t"+i+"\t"+kinds[i]+"\t\t\t\tcount="+counts[i]+"; source="+rosterAssetPath);
            return world;
        }
        internal void ObserveWorld(GridWorld world)
        {
            world.Defense.Moved+=(actor,from,to)=>
            {
                if(moved.Add(actor))events.Add(FormattableString.Invariant($"first-moved\t\t\t{actor}\t{to.X}\t{to.Y}\tfrom={from.X},{from.Y}"));
            };
        }
        internal void Admit(GridWorld world,int serial,CellCoord entry,CellCoord goal)
        {
            int total=0;foreach(int count in counts){if(count<=0)throw new InvalidOperationException("Invalid compiled SO roster count.");total=checked(total+count);}
            int rank=serial%total;string kind=null;
            for(int i=0;i<counts.Length;i++){if(rank<counts[i]){kind=kinds[i];break;}rank-=counts[i];}
            if(!world.Defense.TryEnter(kind,entry,goal))throw new InvalidOperationException("Demo roster admission rejected: "+kind+" at "+entry);
            var actor=world.Defense.ReadInvader(world.Defense.ActiveCount-1);
            foreach(var supply in supplies)if(supply.kind==kind)
            {
                if(!world.TryReceiveCountedPossessionForSetup(actor.CharacterId,supply.item,supply.units))
                    throw new InvalidOperationException("Controlled roster bag rejected its authored finite supply: "+kind+" / "+supply.item);
                events.Add(FormattableString.Invariant($"initial-supply\t{serial}\t{kind}\t{actor.CharacterId}\t\t\t{supply.item}={supply.units}; controlled initial bag, not origin-depot transport evidence"));
            }
            events.Add(FormattableString.Invariant($"admitted\t{serial}\t{kind}\t{actor.CharacterId}\t{actor.X:R}\t{actor.Y:R}\t{actor.Activity}; goal={goal.X},{goal.Y}"));
        }
        internal void WriteEvidence(GridWorld world,int speed)
        {
            for(int i=0;i<world.Defense.ActiveCount;i++)
            {
                var actor=world.Defense.ReadInvader(i);
                events.Add(FormattableString.Invariant($"observed\t{i}\t\t{actor.CharacterId}\t{actor.X:R}\t{actor.Y:R}\t{actor.Activity}; down={actor.IsDowned}; readiness={actor.Readiness:R}"));
            }
            string output=Path.GetDirectoryName(Application.consoleLogPath);
            File.WriteAllLines(Path.Combine(output,"combat-composition-"+speed+"x.tsv"),events);
        }
    }
}
#endif
