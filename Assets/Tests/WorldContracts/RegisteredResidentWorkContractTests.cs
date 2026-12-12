using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class RegisteredResidentWorkContractTests
    {
        private const string Person="registered-worker", Kind="work:carving", Other="ritual:binding", Station="registered-station";
        private const string Folder="Assets/Settings/World/SandboxContent/";

        [Test]
        public void ProviderRegistrationAppearsInPoliciesAndRemainsLocalToItsSimulation()
        {
            var provider=new Provider((Kind,new StationDutyOptions(false,true,"조각 중","조각",2)),
                (Other,new StationDutyOptions(false,true,"봉합 중","봉합",0)));
            var simulation=Create(provider);
            var definitions=simulation.Residents.WorkDefinitions;
            Assert.That(definitions.Single(d=>d.Id==Kind).DisplayName,Is.EqualTo("조각"));
            Assert.That(definitions.Single(d=>d.Id==Other).DefaultPriority,Is.Zero);
            Assert.That(simulation.Residents.WorkPriority(Person,Kind),Is.EqualTo(2));
            Assert.That(simulation.Residents.WorkPriority(Person,Other),Is.Zero);
            Assert.That(simulation.Residents.TrySetWorkPriority(Person,Other,1),Is.True);
            Assert.That(simulation.Residents.TrySetWorkPriority(Person,"unregistered",1),Is.False);
            Assert.That(simulation.Residents.TrySetWorkPriority(Person,Kind,ResidentWorkKinds.MaximumPriority+1),Is.False);
            var other=Create(null);
            Assert.That(other.Residents.WorkDefinitions.Any(d=>d.Id==Kind),Is.False);
            Assert.That(other.Residents.TrySetWorkPriority(Person,Kind,1),Is.False);
            if(definitions is IList<ResidentWorkDefinition> list)
                Assert.Throws<NotSupportedException>(()=>list[0]=default);
        }

        [Test]
        public void RegisteredDutyActuallyClaimsAndReleasesThroughTheExistingExecutor()
        {
            var provider=new Provider((Other,new StationDutyOptions(false,true," 봉합 작업 ","봉합",0)));
            var simulation=Create(provider);
            Advance(simulation,20);
            Assert.That(provider.Claims,Is.Zero,"A registered but disabled duty must not be claimed.");
            Assert.That(simulation.Residents.TrySetWorkPriority(Person,Other,1),Is.True);
            Advance(simulation,20);
            Assert.That(provider.Claims,Is.EqualTo(1));
            Assert.That(provider.Presences,Is.GreaterThan(0));
            Assert.That(provider.Owner,Is.EqualTo(Person));
            Assert.That(simulation.Residents.TrySetWorkPriority(Person,Other,0),Is.True);
            Assert.That(provider.Owner,Is.Null,"Disabling the current new kind uses the ordinary release command.");
            Advance(simulation,20);
            Assert.That(provider.Claims,Is.EqualTo(1));
            Assert.That(simulation.Residents.TrySetWorkPriority(Person,Other,1),Is.True);
            Advance(simulation,20);
            Assert.That(provider.Claims,Is.EqualTo(2));
        }

        [Test]
        public void CustomPrioritiesSurviveJsonAndUnknownSavedKindsRejectWithoutTouchingTheOriginal()
        {
            var options=new StationDutyOptions(false,true,"조각 중","조각",0);
            var simulation=Create(new Provider((Kind,options)));
            Assert.That(simulation.Residents.TrySetWorkPriority(Person,Kind,4),Is.True);
            var saved=JsonUtility.FromJson<ResidentCheckpoint>(JsonUtility.ToJson(simulation.Capture()));
            var loaded=Create(new Provider((Kind,options)),enroll:false);
            loaded.Restore(saved,GridWorldPersistence.CurrentVersion);
            Assert.That(loaded.Residents.WorkPriority(Person,Kind),Is.EqualTo(4));
            Assert.That(loaded.Residents.WorkPriority(Person,ResidentWorkKinds.Hauling),Is.EqualTo(2));
            saved.actors.Single().workPriorities.Single(p=>p.kind==Kind).kind="missing-work";
            Assert.Throws<ArgumentException>(()=>Create(new Provider((Kind,options)),enroll:false).Restore(saved,GridWorldPersistence.CurrentVersion));
            Assert.That(simulation.Residents.WorkPriority(Person,Kind),Is.EqualTo(4));
            Assert.That(loaded.Residents.WorkPriority(Person,Kind),Is.EqualTo(4));
        }

        [Test]
        public void InvalidAndDuplicateProviderDefinitionsAreRejectedAtAssembly()
        {
            var valid=new StationDutyOptions(false,true,"조각 중","조각");
            Assert.Throws<ArgumentException>(()=>Create(new Provider((Kind,valid),(Kind,valid))));
            Assert.Throws<ArgumentException>(()=>Create(new Provider((ResidentWorkKinds.Construction,valid))));
            Assert.Throws<ArgumentException>(()=>Create(new Provider((Kind,new StationDutyOptions(false,true,"조각 중")))));
            Assert.Throws<ArgumentException>(()=>Create(new Provider((" ",valid))));
            Assert.Throws<ArgumentException>(()=>Create(new Provider((Kind,default))));
        }

        private static void Advance(ResidentSimulation simulation,int count)
        {for(int i=0;i<count;i++)simulation.Advance(.1);}

        private static ResidentSimulation Create(Provider provider,bool enroll=true)
        {
            var routine=Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(Folder+"Daily resident routine.asset"));
            try
            {
                using var data=new SerializedObject(routine);
                ResidentNeedTests.HoldNeedsAtFraction(data);
                foreach(string field in new[]{"hazards","sustainedNeeds","traits","startingTraitGroups"})data.FindProperty(field).ClearArray();
                var activities=data.FindProperty("activities");
                ResidentActivitySO work=null;
                for(int i=0;i<activities.arraySize;i++)
                {
                    var action=(ResidentActivitySO)activities.GetArrayElementAtIndex(i).objectReferenceValue;
                    using var entry=new SerializedObject(action);
                    if(entry.FindProperty("action").objectReferenceValue is ResidentWorkSO){work=action;break;}
                }
                Assert.That(work,Is.Not.Null);
                activities.arraySize=1;activities.GetArrayElementAtIndex(0).objectReferenceValue=work;
                data.ApplyModifiedPropertiesWithoutUndo();
                var definition=routine.Compile(_=>true,_=>throw new InvalidOperationException("No hazards in this work contract."),
                    Array.Empty<KeyValuePair<string,ResidentNeedSO>>(),hasPerformance:_=>true);
                var grid=new WorldGridSimulation(3,1,new CellData(TerrainKind.Ground,CellArea.Interior),ContractFacilityContent.CompileGases()).Grid;
                var simulation=new ResidentSimulation(new Work(true),new Services(),grid,null,(_,_,_)=>null,stationWork:provider);
                simulation.Configure(definition);
                if(enroll)
                {
                    Assert.That(simulation.Residents.TryEnroll(Person),Is.True);
                    Assert.That(simulation.Residents.TrySetSchedule(Person,0,24,ResidentScheduleSlot.Work),Is.True);
                }
                return simulation;
            }
            finally{Object.DestroyImmediate(routine);}
        }

        private sealed class Provider : IResidentStationWork
        {
            public IReadOnlyList<(string kind,StationDutyOptions options)> Duties { get; }
            internal string Owner { get; private set; }
            private string activeKind;
            internal int Claims { get; private set; }
            internal int Presences { get; private set; }
            internal Provider(params (string kind,StationDutyOptions options)[] duties)=>Duties=Array.AsReadOnly((ValueTuple<string,StationDutyOptions>[])duties.Clone());
            public bool HasStationWork=>true;
            public bool TryGetCommittedWorkKind(string resident,out string kind){kind=Owner==resident?activeKind:null;return kind!=null;}
            public bool TryClaimStation(string resident,string kind,Func<string,bool> canReach)
            {
                if(Owner!=null || !Duties.Any(d=>d.kind==kind) || !canReach(Station))return false;
                Owner=resident;activeKind=kind;Claims++;return true;
            }
            public void ReleaseStationClaim(string resident){if(Owner==resident){Owner=null;activeKind=null;}}
            public bool TryGetAssignedStation(string resident,out string facility){facility=Owner==resident?Station:null;return facility!=null;}
            public void ReportPresence(string resident,string facility,CellCoord? stand){if(Owner==resident && facility==Station && stand.HasValue)Presences++;}
            public void ReportUnreachable(string resident,string facility)=>throw new AssertionException("The contract station is reachable.");
        }
        private sealed class Worker : IRoutineWorker
        {
            public void PauseForItemHandling() { }
            public string Id => Person;
            public CellCoord Cell => new(1, 0);
            public ResidentAutonomy Autonomy => ResidentAutonomy.Move | ResidentAutonomy.Eat | ResidentAutonomy.Sleep | ResidentAutonomy.Play | ResidentAutonomy.Work;
            public float TravelFraction => 0;
            public string WorkTarget => null;
            public bool HasCargo => false;
            public bool Paused => false;
            public bool AwaitsDispatch => true;
            public bool HasAssignedWork => false;
            public bool CanResumeWork => true;
            public bool CanMoveForActivity => true;
            public bool CanYieldForCare => true;
            public bool CanYieldForSurvivalCare => true;
            public bool CanResumeLocalActivity(bool acceptHeldCargo) => true;
            public bool CanApproachActivity(bool holdingCargo) => true;
            public bool CanTraverse(TraversalStep step) => true;
            public bool TryGetStepDuration(TraversalStep step, out double duration) { duration = 1; return true; }
            public void LearnProficiency(string skill, double xp, double ceiling) { }
        }

        private sealed class Work : IResidentWork
        {
            public bool TryPlanActivityPositionAvoiding(string actor, CellCoord destination, Predicate<CellCoord> allowed, out long cost, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) =>
                throw new NotSupportedException("This work fixture has no restricted-path navigation.");
            private readonly Worker worker = new();
            private readonly bool hasWorker;
            internal Work(bool hasWorker) => this.hasWorker = hasWorker;
            public bool ContainsWorker(string id) => hasWorker && id == Person;
            public bool HasWork => false;
            public long ExpandedNodes => 0;
            public bool TryObserveForRoutine(string id, out IRoutineWorker view) { view = ContainsWorker(id) ? worker : null; return view != null; }
            public bool ClaimForRoutine(string id, bool restoring, Func<bool> acceptsCommands, Func<bool> mayBuildAfterDelivery) => id == Person;
            public bool ReleaseFromRoutine(string id) => true;
            public bool InterruptForRoutine(string id) => true;
            public bool TryAssignAvailableWork(string id, FieldWork allowed) => false;
            public void ClearEvacuationRoutes() { }
            public bool TryPlanEvacuation(string id, Predicate<CellCoord> safe, bool allowSearch, out CellCoord destination, out bool deferred) { destination = default; deferred = false; return false; }
            public MovementResult MoveForEvacuation(string id, CellCoord destination, double seconds) => MovementResult.Unreachable;
            public bool TryFindActivityPosition(string actor, Predicate<CellCoord> matches, out CellCoord cell, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) { cell = default; return false; }
            public MovementResult TryMoveForActivity(string id, CellCoord destination, double seconds, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) => MovementResult.Unreachable;
            public bool TryPlanActivityFacility(string id, string facility, out long cost, bool requireSameRoom = false, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) { cost = 0; return facility == Station; }
            public void ReadActivityFacilityCosts(string workerId, IReadOnlyList<string> facilities, IList<long?> costs, bool requireSameRoom = false, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
            {
                costs.Clear();
                for (int i = 0; i < facilities.Count; i++)
                    costs.Add(TryPlanActivityFacility(workerId, facilities[i], out long cost, requireSameRoom, acceptHeldCargo) ? cost : (long?)null);
            }
            public bool TrySelectActivityFacility(string workerId, IReadOnlyList<string> facilities, out int selected, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
            {
                selected = -1;
                long best = long.MaxValue;
                for (int i = 0; i < facilities.Count; i++)
                    if (TryPlanActivityFacility(workerId, facilities[i], out long cost, acceptHeldCargo: acceptHeldCargo) && cost < best)
                    { selected = i; best = cost; }
                return selected >= 0;
            }
            public bool TryBeginActivityFacility(string id, string facility, out long cost, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) { cost = 0; return facility == Station; }
            public MovementResult TryApproachFacilityForActivity(string id, string facility, double seconds, bool acceptHeldCargo = false, bool requireSameRoom = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) => facility == Station ? MovementResult.Arrived : MovementResult.Unreachable;
            public MovementResult ApproachStationInRoom(string id, string facility, double seconds) => facility == Station ? MovementResult.Arrived : MovementResult.Unreachable;
            public void StopActivityMovement(string id) { }
        }

        private sealed class Services : IResidentServices
        {
            public long LayoutRevision => 0;
            public long AvailabilityRevision => LayoutRevision;
            public void ReadLocations(string tag, List<ServiceLocation> locations) => locations.Clear();
            public bool HoldsSeat(string actor) => false;
            public string SeatHolder(string service, int slot) => null;
            public bool TrySwitchVisit(string actor, Func<bool> replacement) => replacement();
            public bool TryOffer(string service, ResidentServiceRequest request, out string item) { item = null; return false; }
            public bool TryBook(string service, string actor, ResidentServiceRequest request, string item, bool restoring = false, bool resumingUse = false) => false;
            public bool TryBeginUse(string service, string actor) => false;
            public bool EndVisit(string service, string actor, bool consume) => false;
        }
    }
}
