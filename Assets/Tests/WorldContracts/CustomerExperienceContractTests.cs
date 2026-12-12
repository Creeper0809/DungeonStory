using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Production;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class CustomerExperienceContractTests
    {
        [Test]
        public void TravellerOfferPrecedesIdentityTransferAndDuplicateAdmissionIsRejected()
        {
            var fixture = new Fixture("test:observe", admit: false);
            fixture.Characters.RequireArrivalForWalking = true;
            Assert.That(fixture.Simulation.Shops.TryAdmitTraveller("traveller", new CellCoord(0, 0), 10, 1), Is.True);
            Assert.That(fixture.Characters.ReceiveCalls, Is.EqualTo(1));
            Assert.That(fixture.Simulation.Shops.TryReadTraversalPolicy("traveller", out _), Is.True);
            Assert.That(fixture.Simulation.Shops.TryAdmitTraveller("traveller", new CellCoord(0, 0), 10, 1), Is.False);
            Assert.That(fixture.Characters.ReceiveCalls, Is.EqualTo(1));
            Assert.That(fixture.Simulation.Shops.TotalAdmitted, Is.EqualTo(1));
        }

        [Test]
        public void TravellerWithoutOfferOrWithRejectedTransferDoesNotCreateAVisit()
        {
            var fixture = new Fixture("test:observe", admit: false);
            fixture.Characters.RequireArrivalForWalking = true;
            Assert.That(fixture.Simulation.Shops.TryAdmitTraveller("traveller", new CellCoord(0, 0), 0, 1), Is.False);
            Assert.That(fixture.Characters.ReceiveCalls, Is.Zero);
            fixture.Characters.AcceptTraveller = false;
            Assert.That(fixture.Simulation.Shops.TryAdmitTraveller("traveller", new CellCoord(0, 0), 10, 1), Is.False);
            Assert.That(fixture.Simulation.Shops.TotalAdmitted, Is.Zero);
            Assert.That(fixture.Simulation.Shops.Customers, Is.Empty);
            fixture.Characters.AcceptTraveller = true;
            Assert.That(fixture.Simulation.Shops.TryAdmitTraveller("traveller", new CellCoord(0, 0), 10, 1), Is.True);
            Assert.That(fixture.Simulation.Shops.TotalAdmitted, Is.EqualTo(1));
        }

        [TestCase("test:observe")]
        [TestCase("test:listen")]
        public void RoleSelectedExperienceWalksThenAccumulatesOnlyAtDestination(string key)
        {
            var fixture = new Fixture(key);
            fixture.Simulation.Advance(.1);
            Assert.That(fixture.Provider.Active, Is.True);
            Assert.That(fixture.Simulation.Shops.Customers[0].ActivityLabel, Is.EqualTo("Experience"));
            for (int ticks = 0; ticks < 1000 && fixture.Simulation.Shops.Customers[0].Cell != fixture.Provider.Offer.Cell; ticks++)
            {
                fixture.Simulation.Advance(.1);
                Assert.That(fixture.Provider.Elapsed, Is.Zero, "Movement time cannot count as experience time.");
            }
            Assert.That(fixture.Simulation.Shops.Customers[0].Cell, Is.EqualTo(fixture.Provider.Offer.Cell));
            fixture.Simulation.Advance(.25);
            Assert.That(fixture.Provider.Elapsed, Is.EqualTo(.25).Within(1e-9));
            fixture.Simulation.Advance(.75);
            Assert.That(fixture.Provider.Completed, Is.EqualTo(1));
            Assert.That(fixture.Simulation.Shops.CompletedSales, Is.Zero);
            Assert.That(fixture.Simulation.Shops.Customers[0].ExperienceId, Is.Null);
        }

        [Test]
        public void RoleTreeOrderingCanKeepShoppingAheadOfExperience()
        {
            var fixture = new Fixture("test:observe", shopFirst: true);
            fixture.Simulation.Advance(.1);
            Assert.That(fixture.Provider.Active, Is.False);
            Assert.That(fixture.Provider.Starts, Is.Zero);
        }

        [TestCase("downed")]
        [TestCase("evacuate")]
        [TestCase("unavailable")]
        [TestCase("recruit")]
        [TestCase("unreachable")]
        public void InterruptedExperienceReleasesSessionWithoutCompletion(string interruption)
        {
            var fixture = new Fixture("test:observe");
            fixture.Simulation.Advance(.1);
            if (interruption == "downed") fixture.Characters.Downed = true;
            if (interruption == "evacuate") fixture.Simulation.Shops.BeginEvacuation();
            if (interruption == "unavailable") fixture.Provider.Available = false;
            if (interruption == "unreachable") fixture.Provider.Offer = new CustomerExperience("experience", "test:observe", "Experience", new CellCoord(99, 0));
            if (interruption == "recruit")
            {
                Assert.That(fixture.Simulation.TryPrepareRecruitment("customer:1", out var settle, out var reason), Is.True, reason);
                settle();
            }
            else fixture.Simulation.Advance(.1);
            Assert.That(fixture.Provider.Active, Is.False);
            Assert.That(fixture.Provider.Cancellations, Is.EqualTo(1));
            Assert.That(fixture.Provider.Completed, Is.Zero);
        }

        [Test]
        public void ProviderSessionResumesWithRouteRebuiltAfterShopRestore()
        {
            var fixture = new Fixture("test:observe");
            fixture.Simulation.Advance(.1);
            fixture.Simulation.Advance(.1);
            var saved = fixture.Simulation.Capture();
            var resumed = new Fixture("test:observe", fixture.Provider, admit: false);
            resumed.Simulation.Restore(saved, WorldCheckpoint.CurrentVersion);
            for (int ticks = 0; ticks < 1000 && resumed.Provider.Completed == 0; ticks++) resumed.Simulation.Advance(.1);
            Assert.That(resumed.Provider.Completed, Is.EqualTo(1));
            Assert.That(resumed.Provider.Starts, Is.EqualTo(1), "Restoring movement must not start a second session.");
        }

        [Test]
        public void PatronExperienceCompletionIsPerVisitAndPersistsWithoutPurchases()
        {
            var visits = new PatronVisits();
            visits.ChooseIdentity("guest");
            Assert.That(visits.TryCompleteExperience("missing", "work", 1), Is.False);
            Assert.That(visits.TryCompleteExperience("guest", "work", double.NaN), Is.False);
            Assert.That(visits.TryCompleteExperience("guest", "work", 1), Is.True);
            Assert.That(visits.HasCompletedExperience("guest", "work"), Is.True);
            Assert.That(visits.HasCompletedExperience("guest", "other"), Is.False);
            Assert.That(visits.TryCompleteExperience("guest", "work", 1), Is.False);
            var save = visits.Capture();
            Assert.That(save.patrons[0].served, Is.False);
            var loaded = new PatronVisits();
            loaded.Restore(save); loaded.ResumeVisit("guest", false); loaded.ValidateVisits();
            Assert.That(loaded.HasCompletedExperience("guest", "work"), Is.True);
            Assert.That(loaded.TryCompleteExperience("guest", "work", 1), Is.False);
            Assert.That(loaded.TryRead("guest", out var patron), Is.True);
            Assert.That(patron.Favor, Is.EqualTo(1));
            Assert.That(loaded.Depart("guest", _ => true, _ => false), Is.True);
            Assert.That(loaded.HasCompletedExperience("guest", "work"), Is.False);
            Assert.That(loaded.TryCompleteExperience("guest", "other", 1), Is.False);
            save = loaded.Capture();
            Assert.That(save.patrons[0].completedExperiences, Is.Empty);
            save.patrons[0].visiting = true; save.patrons[0].visits++;
            var revisiting = new PatronVisits();
            revisiting.Restore(save); revisiting.ResumeVisit("guest", false); revisiting.ValidateVisits();
            Assert.That(revisiting.TryCompleteExperience("guest", "work", 1), Is.True);
        }

        [Test]
        public void ExperienceInvitationUsesExistingPolicyAndRejectsDuplicateSavedCompletion()
        {
            var visits = new PatronVisits(); visits.ChooseIdentity("guest");
            Assert.That(visits.TryCompleteExperience("guest", "work", 2), Is.True);
            var saved = visits.Capture();
            Assert.That(saved.patrons[0].rolledOffer, Is.True);
            Assert.That(saved.patrons[0].served, Is.False);
            Assert.DoesNotThrow(() => new PatronVisits().Restore(saved));
            saved.patrons[0].completedExperiences = new[] { "work", "work" };
            Assert.Throws<ArgumentException>(() => new PatronVisits().Restore(saved));
        }

        [TestCase(false)] [TestCase(true)]
        public void RemovedCustomerClimbPreservesCurrentPositionAcrossRestore(bool descending)
        {
            var geometry=new WorldGridSimulation(10,8,new CellData(TerrainKind.Ground,CellArea.Interior),ContractFacilityContent.CompileGases());
            for(int x=0;x<10;x++)Assert.That(geometry.TryChangeBoundaries(new[]{new BoundaryEdit(new BoundaryCoord(x,6,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor))},out _,out _),Is.True);
            var bottom=new CellCoord(0,0);var top=new CellCoord(0,6);
            Assert.That(geometry.TryAddTraversalLink(new TraversalLink("guest-climb",bottom,top,TraversalKind.Stairs,600,openingWidth:1),out _),Is.True);
            var provider=new Experiences("test:observe");provider.Offer=new CustomerExperience("experience","test:observe","Experience",descending?bottom:top);
            var fixture=new Fixture("test:observe",provider,suppliedGeometry:geometry,entry:descending?top:bottom);
            fixture.Simulation.Shops.ConfigureForcedMotion(new ForcedMotionProfile(10,30,4,1,.1,.3),(_,_)=>{});
            double y=descending?6:0;
            for(int i=0;i<200;i++)
            {
                fixture.Simulation.Advance(.1);var body=fixture.Simulation.Shops.Customers[0];
                y=body.Cell.Y+(body.NextCell.Y-body.Cell.Y)*body.TravelFraction+body.TravelLift;
                if(y>1&&y<5)break;
            }
            Assert.That(y,Is.GreaterThan(1).And.LessThan(5));var id=fixture.Simulation.Shops.Customers[0].CharacterId;
            fixture.Simulation.Shops.DetachRemovedTraversalLink("guest-climb");
            Assert.That(fixture.Simulation.Shops.TryReadMotion(id,out var untouched)&&!untouched.Active,Is.True);
            Assert.That(geometry.TryRemoveTraversalLink("guest-climb",out _),Is.True);
            fixture.Simulation.Shops.DetachRemovedTraversalLink("guest-climb");
            Assert.That(fixture.Simulation.Shops.TryReadMotion(id,out var motion)&&motion.Active,Is.True);
            Assert.That(motion.Y,Is.EqualTo(y).Within(1e-5));
            var saved=fixture.Simulation.Capture();var resumed=new Fixture("test:observe",provider,admit:false,suppliedGeometry:geometry);
            resumed.Simulation.Shops.ConfigureForcedMotion(new ForcedMotionProfile(10,30,4,1,.1,.3),(_,_)=>{});
            Assert.DoesNotThrow(()=>resumed.Simulation.Restore(saved,WorldCheckpoint.CurrentVersion));
            Assert.That(resumed.Simulation.Shops.TryReadMotion(id,out var restored)&&restored.Active,Is.True);
            Assert.That(restored.Y,Is.EqualTo(motion.Y));
            resumed.Simulation.Advance(.1);
            Assert.That(resumed.Simulation.Shops.TryReadMotion(id,out var falling),Is.True);Assert.That(falling.Y,Is.LessThan(restored.Y));
        }

        private sealed class Fixture
        {
            internal readonly Characters Characters;
            internal readonly Experiences Provider;
            internal readonly ShopSimulation Simulation;
            internal Fixture(string key, Experiences provider = null, bool admit = true, bool shopFirst = false, WorldGridSimulation suppliedGeometry = null, CellCoord? entry = null)
            {
                var geometry = suppliedGeometry ?? new WorldGridSimulation(10, 1, new CellData(TerrainKind.Ground, CellArea.Interior),
                    ContractFacilityContent.CompileGases());
                Characters = new Characters(key, shopFirst); Provider = provider ?? new Experiences(key);
                Simulation = new ShopSimulation(new Facilities(), geometry.Grid, geometry.Rooms, geometry.Navigation,
                    (_, _, _) => true, _ => false, (_, _, _) => { }, () => false, _ => null, (_, _) => { },
                    Characters, (_, _, _) => true, new Performance(), (_, _, _, goods) => goods.Consume(), null);
                Simulation.ConfigureExperiences(Provider);
                if (admit) Assert.That(Simulation.Shops.TryAdmit(entry??new CellCoord(0, 0), 10, 1), Is.True);
            }
        }

        private sealed class Experiences : ICustomerExperiences
        {
            internal CustomerExperience Offer;
            internal bool Active, Available = true;
            internal double Elapsed;
            internal int Starts, Cancellations, Completed;
            internal Experiences(string key) => Offer = new CustomerExperience("experience", key, "Experience", new CellCoord(7, 0));
            public bool TryOffer(string character, CellCoord origin, Func<CellCoord, long?> routeCost, out CustomerExperience offer)
            { offer = Offer; return Available && !Active && Completed == 0 && routeCost(Offer.Cell).HasValue; }
            public bool TryStart(string character, in CustomerExperience offer) { Starts++; return Active = Available && !Active; }
            public bool TryReadActive(string character, out CustomerExperience offer) { offer = Offer; return Active && Available; }
            public void Advance(string character, CellCoord location, bool arrived, double seconds)
            {
                if (!Active || !arrived || location != Offer.Cell) return;
                Elapsed += seconds;
                if (Elapsed >= 1) { Active = false; Completed++; }
            }
            public void Cancel(string character) { if (Active) Cancellations++; Active = false; }
        }

        private sealed class Performance : IShopPerformance
        {
            public double CookingRate(string id) => 1;
            public double CheckoutRate(string id) => 1;
            public double SpendingFraction(string id) => 1;
        }

        private sealed class Facilities : IShopFacilities
        {
            private readonly ShopStation shelf = ShopStation.Shelf("shelf", new CellCoord(3, 0),
                new Footprint(new[] { new CellCoord(0, 0) }, OccupancyLayer.FloorOverlay), "item", 1, 1);
            public long LayoutRevision => 0;
            public IEnumerable<ShopStation> Stations { get { yield return shelf; } }
            public bool TryGet(string id, out ShopStation station) { station = id == shelf.Id ? shelf : null; return station != null; }
            public bool HasStock(ShopStation station) => true;
            public bool TryTakeUnit(ShopStation station, StockInventory.TransferPort destination) => false;
            public bool IsRegisteredMerchandise(string item) => item == "item";
            public IReadOnlyList<DiningMenu> Menus(string kitchen) => Array.Empty<DiningMenu>();
            public bool IsMenuUnlocked(string kitchen, string menu) => false;
            public double CookingPowerFraction(string kitchen) => 0;
            public void ReportCookingWork(string kitchen, double seconds) { }
            public bool TryReserveMeal(string kitchen, string menu, string guest, out IMealReservation ingredients) { ingredients = null; return false; }
            public int ReadyServings(string kitchen, string menu) => 0;
            public int AvailableServings(string kitchen, string menu) => 0;
            public bool CanStockServing(string kitchen, string menu) => false;
            public int MaximumServings(string kitchen, string menu) => 0;
            public bool TryGetPreparationInputs(string kitchen, string menu, out ProductionBatchInputs inputs) { inputs = default; return false; }
            public bool TryReserveServing(string kitchen, string menu, string guest, out IMealReservation serving) { serving = null; return false; }
            public bool MatchesMenuItem(string item, string filter) => false;
            public bool TrySeat(string table, string guest) => false;
            public bool RestoreSeat(string table, string guest) => false;
            public bool HoldsSeat(string table, string guest) => false;
            public void ReleaseSeat(string table, string guest) { }
        }

        private sealed class Characters : IVisitingPatrons
        {
            private readonly CharacterRoleTree tree;
            internal bool Downed;
            internal bool RequireArrivalForWalking, AcceptTraveller = true;
            internal int ReceiveCalls;
            private bool travellerPresent;
            internal Characters(string key, bool shopFirst) => tree = new CharacterRoleTree(new CharacterRoleBehavior[] {
                new CharacterRoleAction(shopFirst ? CharacterActionKeys.VisitShop : key),
                new CharacterRoleAction(shopFirst ? key : CharacterActionKeys.VisitShop) });
            public string Arrive(int serial, Func<CellCoord> currentCell) => "customer:" + serial;
            public bool ReceiveTraveller(string id, Func<CellCoord> currentCell) { ReceiveCalls++; return travellerPresent = AcceptTraveller; }
            public string Resume(int serial, Func<CellCoord> currentCell, string savedId, string restoredRestService = null) => savedId;
            public void Depart(string id) { }
            public double Walking(string id) => !RequireArrivalForWalking || travellerPresent ? 1 : throw new InvalidOperationException("Visitor identity queried before transfer.");
            public bool IsDowned(string id) => Downed;
            public void AdvanceNeeds(string id, double elapsed, bool working) { }
            public string SelectAction(IReadOnlyList<string> available) => null;
            public bool ExecuteRoleAction(IReadOnlyList<CharacterActionOffer> offers) => tree.TryExecute(offers);
            public bool SupportsServing(string item, string activityId = null) => false;
            public bool TrySelectServing(string id, string item, bool urgent, out string activityId) { activityId = null; return false; }
            public bool ConsumeSelectedServing(string id, string item, string activityId) => false;
            public bool TryOfferRest(string id, Func<ServiceLocation, long?> routeCost, out string activity, out ServiceLocation place) { activity = null; place = default; return false; }
            public bool TryBookRest(string id, string activity, ServiceLocation place, out string supply) { supply = null; return false; }
            public bool ConsumeRestSupply(string id, string service) => false;
            public bool TryReadRestLocation(string service, out ServiceLocation place) { place = default; return false; }
            public bool HoldsRest(string id, string service) => false;
            public bool IsRestPlaceSafe(string service) => false;
            public bool RestoreRest(string id, string activity, string service, string supply, bool arrived) => false;
            public bool EndRest(string id, string service) => false;
            public bool AdvanceRest(string id, string activity, double seconds, ref double elapsed, out bool completed) { completed = false; return false; }
            public MovementResult EvacuateInjured(string id, CellCoord exit, double seconds, out CellCoord position) { position = default; return MovementResult.Unreachable; }
            public void EndEvacuationCarry(string id) { }
            public void Served(string id, string staffId, IReadOnlyList<string> items) { }
        }
    }
}
