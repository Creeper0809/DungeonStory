using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class BreakdownFollowupContractTests
    {
        private const string Person=ResidentBreakdownEpisodeTests.ScenarioActor;
        private const string SelectedId="breakdown:specified-withdrawal", SelectedLabel="지정된 사고 후 위축";
        private const string OtherLabel="다른 사고 후 위축";
        private static readonly EnvironmentStepInputs Ambient=new(20,70);

        [Test]
        public void AccidentFollowsTheSpecifiedDefinitionInsteadOfTheFirstMatchingKind()
        {
            using var definitions=new Definitions();
            var world=Create(definitions);
            var origin=Worker(world).Cell;
            double pollution=Pollution(world);
            int food=Food(world);
            WaitForAccident(world,pollution);
            WaitForFollowupMovement(world,origin);
            Assert.That(Episode(world).definition,Is.EqualTo(SelectedId));
            Assert.That(Starts(world,SelectedLabel),Is.EqualTo(1));
            Assert.That(Starts(world,OtherLabel),Is.Zero);
            Assert.That(Food(world),Is.EqualTo(food));
            Assert.That(Pollution(world),Is.EqualTo(pollution+8).Within(1e-8));
            definitions.AssertUnchanged();
        }

        [Test]
        public void CommittedAccidentAndSelectedFollowupSurviveJsonReloadWithoutDuplicateEffects()
        {
            using var definitions=new Definitions();
            var world=Create(definitions);
            var origin=Worker(world).Cell;
            double pollution=Pollution(world);
            int food=Food(world);
            WaitForAccident(world,pollution);
            Assert.That(Episode(world).definition,Is.EqualTo("breakdown:ReliefPanic"));
            Assert.That(Episode(world).hadAccident,Is.True);
            double relieved=Need(world,"need:excretion");
            Assert.That(relieved,Is.EqualTo(.93).Within(1e-5));
            world=ReloadJson(world);
            Assert.That(Need(world,"need:excretion"),Is.EqualTo(relieved).Within(1e-9));
            WaitForFollowupMovement(world,origin);
            Assert.That(Episode(world).definition,Is.EqualTo(SelectedId));
            world=ReloadJson(world);
            Assert.That(Episode(world).definition,Is.EqualTo(SelectedId));
            for(int i=0;i<7000 && Read(world).FixationCause!=null;i++)world.Tick(.1,Ambient);
            Assert.That(Read(world).FixationCause,Is.Null,Read(world).Action);
            Assert.That(Accidents(world),Is.EqualTo(1));
            Assert.That(Starts(world,SelectedLabel),Is.EqualTo(1));
            Assert.That(Starts(world,OtherLabel),Is.Zero);
            Assert.That(Pollution(world),Is.EqualTo(pollution+8).Within(1e-8));
            Assert.That(Food(world),Is.EqualTo(food));
            definitions.AssertUnchanged();
        }

        [Test]
        public void UnregisteredReferenceWithARegisteredIdIsRejectedWithoutChangingDefinitions()
        {
            using var definitions=new Definitions();
            var failure=Assert.Throws<ArgumentException>(()=>Create(definitions,cause=>{
                // Equal IDs cannot turn another SO into a registered typed reference.
                var unregistered=definitions.Clone(definitions.Selected);
                definitions.SetFollowup(unregistered);
            }));
            Assert.That(failure.Message,Does.Contain("breakdown:ReliefPanic"));
            definitions.AssertUnchanged();
        }

        [Test]
        public void LegacyKindFollowupIsRejectedEvenWhenTheTypedReferenceIsValid()
        {
            using var definitions=new Definitions();
            var failure=Assert.Throws<ArgumentException>(()=>Create(definitions,cause=>{
                using var edit=new SerializedObject(definitions.Panic);
                edit.FindProperty("followup").enumValueIndex=(int)ResidentBreakdownKind.AccidentWithdrawal;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }));
            Assert.That(failure.Message,Does.Contain("breakdown:ReliefPanic"));
            definitions.AssertUnchanged();
        }

        [Test]
        public void MissingSavedFollowupDefinitionIsRejectedWithoutChangingTheLiveEpisode()
        {
            using var definitions=new Definitions();
            var world=Create(definitions);
            double pollution=Pollution(world);
            WaitForAccident(world,pollution);
            WaitForFollowupMovement(world,Worker(world).Cell);
            var saved=GridWorldPersistence.CaptureForSceneReload(world);
            saved.residents.actors.Single(a=>a.id==Person).breakdown.definition="breakdown:missing-followup";
            var before=Episode(world);
            var worker=Worker(world);
            double excretion=Need(world,"need:excretion"), committedPollution=Pollution(world);
            int food=Food(world), accidents=Accidents(world), starts=Starts(world,SelectedLabel);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var rejected,out var error),Is.False);
            Assert.That(rejected,Is.Null);
            Assert.That(error,Is.Not.Null.And.Not.Empty);
            Assert.That(Episode(world).definition,Is.EqualTo(SelectedId));
            Assert.That(Episode(world).phase,Is.EqualTo(before.phase));
            Assert.That(Episode(world).elapsed,Is.EqualTo(before.elapsed));
            Assert.That(Worker(world).Cell,Is.EqualTo(worker.Cell));
            Assert.That(Worker(world).NextCell,Is.EqualTo(worker.NextCell));
            Assert.That(Need(world,"need:excretion"),Is.EqualTo(excretion));
            Assert.That(Pollution(world),Is.EqualTo(committedPollution));
            Assert.That(Food(world),Is.EqualTo(food));
            Assert.That(Accidents(world),Is.EqualTo(accidents));
            Assert.That(Starts(world,SelectedLabel),Is.EqualTo(starts));
            definitions.AssertUnchanged();
        }

        private static GridWorld Create(Definitions definitions,Action<ResidentDistressSO> change=null)
        {
            var world=ResidentBreakdownEpisodeTests.Create(ResidentBreakdownKind.ReliefPanic,configureEpisodes:cause=>{
                definitions.Configure(cause);
                change?.Invoke(cause);
                definitions.CaptureAuthoredCopies();
            });
            // Keep the real initial crowd in place so withdrawal must physically leave it.
            foreach(var worker in world.Construction.Workforce.WorkerSnapshots)
                if(worker.Id!=Person)Assert.That(world.Construction.Workforce.SetPaused(worker.Id,true),Is.True);
            return world;
        }

        private static void WaitForAccident(GridWorld world,double pollution)
        {
            for(int i=0;i<1000 && Pollution(world)==pollution;i++)world.Tick(.1,Ambient);
            Assert.That(Pollution(world),Is.EqualTo(pollution+8).Within(1e-8));
            Assert.That(Accidents(world),Is.EqualTo(1));
        }

        private static void WaitForFollowupMovement(GridWorld world,DungeonStory.World.Spatial.CellCoord origin)
        {
            for(int i=0;i<1000;i++)
            {
                world.Tick(.1,Ambient);
                if(Read(world).BreakdownKind==ResidentBreakdownKind.AccidentWithdrawal &&
                    (Worker(world).NextCell.HasValue || Worker(world).Cell!=origin))return;
            }
            Assert.Fail("The committed accident must transition to withdrawal and move away from the real crowd: "+Read(world).Action);
        }

        private static GridWorld ReloadJson(GridWorld world)
        {
            var saved=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            int food=Food(world), accidents=Accidents(world);
            double pollution=Pollution(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var loaded,out var error),Is.True,error);
            Assert.That(Food(loaded),Is.EqualTo(food));
            Assert.That(Pollution(loaded),Is.EqualTo(pollution).Within(1e-8));
            Assert.That(Accidents(loaded),Is.EqualTo(accidents));
            return loaded;
        }

        private sealed class Definitions : IDisposable
        {
            private readonly List<ResidentBreakdownSO> copies=new();
            private readonly Dictionary<ResidentBreakdownSO,string> originals=new();
            internal ResidentBreakdownSO Panic { get; private set; }
            internal ResidentBreakdownSO Selected { get; private set; }

            internal ResidentBreakdownSO Clone(ResidentBreakdownSO source)
            {
                var copy=Object.Instantiate(source);
                copies.Add(copy);
                return copy;
            }

            internal void Configure(ResidentDistressSO cause)
            {
                using var edit=new SerializedObject(cause);
                var entries=edit.FindProperty("breakdowns");
                var sources=Enumerable.Range(0,entries.arraySize)
                    .Select(i=>(ResidentBreakdownSO)entries.GetArrayElementAtIndex(i).objectReferenceValue).ToArray();
                foreach(var source in sources)originals.Add(source,JsonUtility.ToJson(source));
                ResidentBreakdownSO Source(ResidentBreakdownKind kind)=>sources.Single(source=>{
                    using var data=new SerializedObject(source);
                    return data.FindProperty("kind").enumValueIndex==(int)kind;
                });
                Panic=Clone(Source(ResidentBreakdownKind.ReliefPanic));
                var first=Clone(Source(ResidentBreakdownKind.AccidentWithdrawal));
                Selected=Clone(first);
                SetIdentity(first,"breakdown:other-withdrawal",OtherLabel);
                SetIdentity(Selected,SelectedId,SelectedLabel);
                SetFollowup(Selected);
                entries.arraySize=3;
                entries.GetArrayElementAtIndex(0).objectReferenceValue=Panic;
                entries.GetArrayElementAtIndex(1).objectReferenceValue=first;
                entries.GetArrayElementAtIndex(2).objectReferenceValue=Selected;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }

            internal void SetFollowup(ResidentBreakdownSO target)
            {
                using var edit=new SerializedObject(Panic);
                edit.FindProperty("followup").enumValueIndex=(int)ResidentBreakdownKind.None;
                edit.FindProperty("followupDefinition").objectReferenceValue=target;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }

            private static void SetIdentity(ResidentBreakdownSO definition,string id,string label)
            {
                using var edit=new SerializedObject(definition);
                edit.FindProperty("id").stringValue=id;
                edit.FindProperty("displayName").stringValue=label;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }

            internal void AssertUnchanged()
            {
                foreach(var original in originals)
                    Assert.That(JsonUtility.ToJson(original.Key),Is.EqualTo(original.Value),"Compilation and execution preserve the source SO: "+original.Key.name);
            }

            internal void CaptureAuthoredCopies()
            {
                foreach(var copy in copies)originals.Add(copy,JsonUtility.ToJson(copy));
            }

            public void Dispose()
            {
                foreach(var copy in copies)Object.DestroyImmediate(copy);
            }
        }

        private static ResidentSnapshot Read(GridWorld world){Assert.That(world.Residents.TryRead(Person,out var row),Is.True);return row;}
        private static DungeonStory.World.Construction.ConstructionWorkerSnapshot Worker(GridWorld world){Assert.That(world.Construction.Workforce.TryReadWorker(Person,out var row),Is.True);return row;}
        private static SavedResidentBreakdown Episode(GridWorld world)=>GridWorldPersistence.CaptureForSceneReload(world).residents.actors.Single(a=>a.id==Person).breakdown;
        private static double Need(GridWorld world,string id){Assert.That(world.Residents.TryReadNeed(Person,id,out var value),Is.True);return value;}
        private static double Pollution(GridWorld world)=>((ILiquidPollutionQuery)world.Liquids).TotalPollutionMass;
        private static int Food(GridWorld world)=>world.Construction.Ground.PileSnapshots.Sum(p=>p.Inventory.Count("food:grain"))+world.Facilities.Snapshots.Sum(f=>f.Inventory.Count("food:grain"))+world.Construction.Workforce.WorkerSnapshots.Sum(w=>w.Bag.Count("food:grain"));
        private static int Accidents(GridWorld world)=>world.Residents.GetRecentActivity(Person).Where(row=>row.Description.EndsWith("배변 사고",StringComparison.Ordinal)).Sum(row=>row.Count);
        private static int Starts(GridWorld world,string label)=>world.Residents.GetRecentActivity(Person).Where(row=>row.Description.EndsWith(label+" 시작",StringComparison.Ordinal)).Sum(row=>row.Count);
    }
}
