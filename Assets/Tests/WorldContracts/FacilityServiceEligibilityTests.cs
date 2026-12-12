using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FacilityServiceEligibilityTests
    {
        private const string Hygiene = "need:hygiene";

        public static void Verify()
        {
            SeatPositionsUseThePlacedFootprintAndRejectUnknownSlots();
            SupplyFreeVisitsUseOrdinarySeatsButCannotStartAtATap(false);
            SupplyFreeVisitsUseOrdinarySeatsButCannotStartAtATap(true);
            ResidentFacilityNeedTests.FacilityUseRestoresTheAuthoredNeedOverTime(Hygiene, "activity:wash", "wash-tub");
        }

        [Test]
        public static void SeatPositionsUseThePlacedFootprintAndRejectUnknownSlots()
        {
            var blueprint = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>("Assets/Settings/World/Demo/DemoCommons.asset");
            var world = ResidentNeedTests.World(_=>{}, configureCatalog: catalog =>
            {
                var definitions=catalog.FindProperty("facilities");
                definitions.GetArrayElementAtIndex(definitions.arraySize++).objectReferenceValue=blueprint;
            }, height: 3);
            Assert.That(world.Facilities.TryPlaceForSetup("seat-layout",blueprint.Id,
                new DungeonStory.World.Spatial.CellCoord(5,0),0,out var error),Is.True,error);
            Assert.That(world.Facilities.TryGetSnapshot("seat-layout",out var table),Is.True);
            var positions=new System.Collections.Generic.HashSet<float>();
            for(int slot=0;slot<table.Definition.Seats;slot++)
            {
                Assert.That(table.TryReadSeatPosition(slot,out var cell,out float residual),Is.True);
                Assert.That(cell.X,Is.InRange(5,7)); Assert.That(cell.Y,Is.Zero);
                Assert.That(residual,Is.InRange(-.5f,.5f));
                Assert.That(positions.Add(cell.X+.5f+residual),Is.True,"Each slot retains its own place.");
            }
            Assert.That(table.TryReadSeatPosition(-1,out _,out _),Is.False);
            Assert.That(table.TryReadSeatPosition(table.Definition.Seats,out _,out _),Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void SupplyFreeVisitsUseOrdinarySeatsButCannotStartAtATap(bool tap)
        {
            var blueprint = tap ? ResidentFacilityNeedTests.CreateTapTub("contract-service-tap") :
                Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>("Assets/Settings/World/PlumbedHygiene/Wash tub.asset"));
            try
            {
                using (var edit = new SerializedObject(blueprint))
                {
                    edit.FindProperty("id").stringValue = tap ? "contract-service-tap" : "contract-service-seat";
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = ResidentFacilityNeedTests.NeedWorld(Hygiene, "activity:wash", out _, out _, catalog =>
                {
                    var facilities = catalog.FindProperty("facilities");
                    facilities.GetArrayElementAtIndex(facilities.arraySize++).objectReferenceValue = blueprint;
                }, supplyFree: true);
                Assert.That(world.Facilities.TryPlaceForSetup("service", blueprint.Id,
                    new DungeonStory.World.Spatial.CellCoord(5, 0), 0, out var error), Is.True, error);
                var ambient = new EnvironmentStepInputs(20, 70);
                if (tap)
                {
                    for (int i = 0; i < 30; i++) world.Tick(.1, ambient);
                    Assert.That(world.Facilities.TryGetSnapshot("service", out var unavailable), Is.True);
                    Assert.That(unavailable.OccupiedSeats, Is.Zero);
                    Assert.That(unavailable.IsTapOpen, Is.False);
                    Assert.That(ResidentNeedTests.Read(world, ResidentNeedTests.Person, Hygiene), Is.Zero);
                    return;
                }
                for (int i = 0; i < 150 && ResidentNeedTests.Read(world, ResidentNeedTests.Person, Hygiene) == 0; i++)
                    world.Tick(.1, ambient);
                Assert.That(ResidentNeedTests.Read(world, ResidentNeedTests.Person, Hygiene), Is.GreaterThan(0));
                Assert.That(world.Facilities.TryGetSnapshot("service", out var before), Is.True);
                Assert.That(before.SeatHolder(0), Is.EqualTo(ResidentNeedTests.Person));
                Assert.That(before.Inventory.Total, Is.Zero);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world,
                    out var loaded, out error), Is.True, error);
                Assert.That(loaded.Facilities.TryGetSnapshot("service", out var restored), Is.True);
                Assert.That(restored.SeatHolder(0), Is.EqualTo(ResidentNeedTests.Person));
                double relief = ResidentNeedTests.Read(loaded, ResidentNeedTests.Person, Hygiene);
                loaded.Tick(.1, ambient);
                Assert.That(ResidentNeedTests.Read(loaded, ResidentNeedTests.Person, Hygiene), Is.GreaterThan(relief));
            }
            finally
            {
                Object.DestroyImmediate(blueprint);
            }
        }

    }
}
