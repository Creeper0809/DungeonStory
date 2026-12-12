using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.ResourceSitesContracts
{
    public sealed class DrainageContractTests
    {
        private readonly List<UnityEngine.Object> assets = new();
        private T Asset<T>() where T : ScriptableObject
        { var asset = ScriptableObject.CreateInstance<T>(); assets.Add(asset); return asset; }
        private static void Configure(UnityEngine.Object asset, Action<SerializedObject> edit)
        { using var serialized = new SerializedObject(asset); edit(serialized); serialized.ApplyModifiedPropertiesWithoutUndo(); }
        [TearDown] public void Cleanup()
        { foreach (var asset in assets) UnityEngine.Object.DestroyImmediate(asset); assets.Clear(); }

        private sealed class World : IFacilityWorld
        {
            public double WorkStepRemainder => 0;
            public double SimulatedWorkSeconds => 0;
            public bool CanIntroduceItem(string item, bool individual) => true;
            public bool HasEnvironmentChannel(string channel) => true;
            public bool RemoveRegisteredPlacement(string id, out GridChange change, out GridFailure failure)
            { change = default; failure = default; return true; }
            public bool CanPlace(PlacementRequest request, out GridFailure failure, bool allowResourceClearance = false) { failure = default; return true; }
            public bool TryPlaceFootprint(PlacementRequest request, out GridChange change, out GridFailure failure, bool allowResourceClearance = false)
            { change = default; failure = default; return true; }
            public void Publish(GridChange change) { }
        }

        private sealed class Liquid : ILiquidTransfer
        {
            private readonly Dictionary<CellCoord, int> cells = new();
            public bool RejectDeposit;
            private static readonly IReadOnlyList<LiquidMaterialDefinition> materials=Array.AsReadOnly(new[]{new LiquidMaterialDefinition("water",1)});
            public IReadOnlyList<LiquidMaterialDefinition> Materials => materials;
            public string FluidAt(CellCoord cell) => UnitsAt(cell)>0 ? "water" : null;
            public bool TryReadMaterial(string kind,out LiquidMaterialDefinition material)
            { material=kind=="water" ? materials[0] : null; return material!=null; }
            public int CapacityPerCell => 100;
            public long Revision { get; private set; }
            public long TotalUnits => cells.Values.Sum(value => (long)value);
            public IReadOnlyList<CellCoord> OccupiedCells => cells.Where(row => row.Value > 0).Select(row => row.Key).ToArray();
            public void Set(CellCoord cell, int units) { cells[cell] = units; Revision++; }
            public int UnitsAt(CellCoord cell) => cells.TryGetValue(cell, out int units) ? units : 0;
            public float DepthAt(CellCoord cell) => (float)UnitsAt(cell) / CapacityPerCell;
            public int DepositCapacity(CellCoord cell,string kind) => kind=="water" ? CapacityPerCell - UnitsAt(cell) : 0;
            public bool TryDeposit(CellCoord cell,string kind, int units)
            {
                if (RejectDeposit || units <= 0 || units > DepositCapacity(cell,kind)) return false;
                Set(cell, UnitsAt(cell) + units); return true;
            }
            public bool TryWithdraw(CellCoord cell,string expectedKind, int units, Func<bool> commit)
            {
                if (FluidAt(cell)!=expectedKind || units <= 0 || units > UnitsAt(cell) || !commit()) return false;
                Set(cell, UnitsAt(cell) - units); return true;
            }
            public bool TryMove(CellCoord from, CellCoord to, int units)
            {
                if (from == to || RejectDeposit || units <= 0 || units > UnitsAt(from) || units > DepositCapacity(to,FluidAt(from))) return false;
                Set(from, UnitsAt(from) - units); Set(to, UnitsAt(to) + units); return true;
            }
        }

        private WorldItemSO Item(string id)
        { var item = Asset<WorldItemSO>(); Configure(item, s => s.FindProperty("id").stringValue = id); return item; }
        private ContentRelations Relations(params WorldItemSO[] items) =>
            new(_ => true, (_, _, _) => { }, new HashSet<WorldItemSO>(items), null, null, null, null, null, null, null, null);
        private FacilityBlueprintSO Blueprint(string id, WorldItemSO material, params FacilityFeatureSO[] features)
        {
            var blueprint = Asset<FacilityBlueprintSO>(); Configure(blueprint, s =>
            {
                s.FindProperty("id").stringValue = id;
                s.FindProperty("allowsWaterPlacement").boolValue = features.Any(feature => feature is FacilityLiquidTransferSO);
                var materials = s.FindProperty("materials"); materials.arraySize = 1;
                materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = material;
                materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                var rows = s.FindProperty("features"); rows.arraySize = features.Length;
                for (int i = 0; i < features.Length; i++) rows.GetArrayElementAtIndex(i).objectReferenceValue = features[i];
            }); return blueprint;
        }
        private FacilityInventorySO Inventory(int fluidCapacity, TransportRole role = TransportRole.Storage, int input = 0, int output = 0, int capacity = 0)
        {
            var inventory = Asset<FacilityInventorySO>(); Configure(inventory, s =>
            {
                s.FindProperty("fluidCapacity").intValue = fluidCapacity;
                s.FindProperty("capacity").intValue = capacity;
                s.FindProperty("transport").intValue = (int)role;
                s.FindProperty("fluidIn").intValue = input;
                s.FindProperty("fluidOut").intValue = output;
            }); return inventory;
        }
        private FacilityLiquidTransferSO Transfer(WorldItemSO water, FacilityLiquidSource source = FacilityLiquidSource.Terrain,
            bool terrainOutlet = false, Vector2Int sourceOffset = default, Vector2Int outletOffset = default)
        {
            var transfer = Asset<FacilityLiquidTransferSO>(); Configure(transfer, s =>
            {
                s.FindProperty("fluid").objectReferenceValue = water;
                s.FindProperty("unitsPerSecond").floatValue = 10;
                s.FindProperty("source").enumValueIndex = (int)source;
                s.FindProperty("terrainOutlet").boolValue = terrainOutlet;
                s.FindProperty("sourceOffset").vector2IntValue = sourceOffset;
                s.FindProperty("outletOffset").vector2IntValue = outletOffset;
            }); return transfer;
        }
        private FacilityDrainageControlSO Control()
        {
            var control = Asset<FacilityDrainageControlSO>(); Configure(control, s =>
            { s.FindProperty("startDepth").doubleValue = .6; s.FindProperty("stopDepth").doubleValue = .2; }); return control;
        }
        private FacilitySimulation Simulation(bool registerItems = true)
        {
            var simulation = new FacilitySimulation(new World(), _ => false, (_, _, _) => true);
            if (!registerItems) return simulation;
            foreach (var group in assets.OfType<WorldItemSO>().GroupBy(item => item.Id))
            {
                var definition = group.First().Compile(_ => true);
                foreach (var item in group.Skip(1))
                {
                    var duplicate = item.Compile(_ => true);
                    Assert.That(duplicate.tags, Is.EqualTo(definition.tags), group.Key);
                    Assert.That(duplicate.unitMassGrams, Is.EqualTo(definition.unitMassGrams), group.Key);
                    Assert.That(duplicate.requiresIdentity, Is.EqualTo(definition.requiresIdentity), group.Key);
                }
                Assert.That(simulation.TryRegisterItem(group.Key, definition.tags, definition.unitMassGrams, definition.requiresIdentity), Is.True, group.Key);
            }
            return simulation;
        }
        private static void Install(FacilitySimulation simulation, string id, string definition, CellCoord cell = default)
        { Assert.That(simulation.TryInstallInitial(id, definition, cell, 0, out var error), Is.True, error); }
        private static FacilitySnapshot Read(FacilitySimulation simulation, string id = "pump") => simulation.Facilities.Snapshots.Single(row => row.Id == id);
        private static DrainageControlView Drainage(FacilitySimulation simulation) => Read(simulation).Drainage.Value;
        private (FacilitySimulation simulation, Liquid liquid) Pump(int units = 50, bool powered = false)
        {
            var water = Item("water"); var features = new List<FacilityFeatureSO> { Inventory(100), Transfer(water), Control() };
            if (powered)
            {
                var power = Asset<FacilityPowerSO>(); Configure(power, s => s.FindProperty("demand").intValue = 1); features.Add(power);
            }
            var simulation = Simulation(); Blueprint("drainage-pump", water, features.ToArray()).Register(simulation, Relations(water));
            if (powered)
            {
                var generator = Asset<FacilityPowerSO>(); Configure(generator, p => p.FindProperty("generation").intValue = 8);
                Blueprint("generator", water, generator).Register(simulation, Relations(water));
            }
            var liquid = new Liquid(); liquid.Set(default, units); simulation.BindNaturalResources(new ResourceSiteSystem(), liquid);
            Install(simulation, "pump", "drainage-pump");
            if (powered) Install(simulation, "power", "generator", new CellCoord(-1, 0));
            return (simulation, liquid);
        }

        [Test]
        public void DrainageKeepsItsLatchInsideTheBandAndStopsAtTheSelectedVolume()
        {
            var (simulation, liquid) = Pump();
            simulation.Step(1);
            Assert.That(liquid.UnitsAt(default), Is.EqualTo(50)); Assert.That(Drainage(simulation).Calling, Is.False);
            liquid.Set(default, 60); simulation.Step(1);
            Assert.That(liquid.UnitsAt(default), Is.EqualTo(50)); Assert.That(Drainage(simulation).Calling, Is.True);
            Assert.That(Drainage(simulation).Source, Is.EqualTo(default(CellCoord)));
            Assert.That(Drainage(simulation).Depth, Is.EqualTo(.5));
            simulation.Step(1);
            Assert.That(liquid.UnitsAt(default), Is.EqualTo(40)); Assert.That(Drainage(simulation).Calling, Is.True);
            simulation.Step(10);
            Assert.That(liquid.UnitsAt(default), Is.EqualTo(20)); Assert.That(Drainage(simulation).Calling, Is.False);
            Assert.That(Read(simulation).FluidUnits, Is.EqualTo(40));
            liquid.Set(default, 50); simulation.Step(1);
            Assert.That(liquid.UnitsAt(default), Is.EqualTo(50)); Assert.That(Drainage(simulation).Calling, Is.False);
            Assert.That(simulation.Facilities.TrySetDrainageLevels("pump", .6, .205), Is.True);
            liquid.Set(default, 60); simulation.Step(10);
            Assert.That(liquid.UnitsAt(default), Is.EqualTo(21), "Fractional stop volumes round upward to avoid over-draining.");
        }

        [TestCase(.2, .2)]
        [TestCase(.2, .3)]
        [TestCase(1.01, .2)]
        [TestCase(.6, -.01)]
        [TestCase(double.NaN, .2)]
        [TestCase(.6, double.PositiveInfinity)]
        public void InvalidLevelCommandPreservesSettingsLatchAndWater(double start, double stop)
        {
            var (simulation, liquid) = Pump(60); simulation.Step(1);
            var before = Drainage(simulation); int tank = Read(simulation).FluidUnits; long terrain = liquid.TotalUnits;
            Assert.That(simulation.Facilities.TrySetDrainageLevels("pump", start, stop), Is.False);
            Assert.That(simulation.Facilities.TrySetDrainageLevels("missing", .8, .3), Is.False);
            var after = Drainage(simulation);
            Assert.That(after.StartDepth, Is.EqualTo(before.StartDepth)); Assert.That(after.StopDepth, Is.EqualTo(before.StopDepth));
            Assert.That(after.Calling, Is.EqualTo(before.Calling)); Assert.That(after.Depth, Is.EqualTo(before.Depth));
            Assert.That(Read(simulation).FluidUnits, Is.EqualTo(tank)); Assert.That(liquid.TotalUnits, Is.EqualTo(terrain));
        }

        [Test]
        public void PowerLossPausesCallingPumpAndPowerRestorationResumesInsideTheBand()
        {
            var (simulation, liquid) = Pump(60, powered: true);
            void Step(double seconds)
            {
                simulation.AdvanceOperatingSources(seconds, new EnvironmentStepInputs(20, 70));
                simulation.Step(seconds, true);
            }
            Step(1);
            Assert.That(liquid.TotalUnits, Is.EqualTo(50)); Assert.That(Drainage(simulation).Calling, Is.True);
            simulation.Removed("power"); Step(2);
            Assert.That(Drainage(simulation).PowerFraction, Is.Zero); Assert.That(Drainage(simulation).Calling, Is.True);
            Assert.That(liquid.TotalUnits, Is.EqualTo(50)); Assert.That(Read(simulation).FluidUnits, Is.EqualTo(10));
            Install(simulation, "restored-power", "generator", new CellCoord(-1, 0)); Step(1);
            Assert.That(Drainage(simulation).PowerFraction, Is.GreaterThan(0)); Assert.That(liquid.TotalUnits, Is.EqualTo(40));
            Assert.That(liquid.TotalUnits + Read(simulation).FluidUnits, Is.EqualTo(60));
        }

        [Test]
        public void TerrainWaterTraversesPumpAndExistingPipeIntoTankOutletWithoutLoss()
        {
            var water = Item("water"); var relations = Relations(water); var simulation = Simulation();
            var pipeBlueprint = Blueprint("pipe", water, Inventory(8, TransportRole.Pipe, input: 14, output: 1));
            Configure(pipeBlueprint, p => p.FindProperty("layer").enumValueIndex = (int)OccupancyLayer.Utility);
            pipeBlueprint.Register(simulation, relations);
            Blueprint("network-pump", water, Inventory(20, TransportRole.FluidSource, output: 1),
                Transfer(water, sourceOffset: new Vector2Int(0, 1)), Control()).Register(simulation, relations);
            Blueprint("network-outlet", water, Inventory(20, TransportRole.FluidSink, input: 4),
                Transfer(water, FacilityLiquidSource.Tank, true, outletOffset: new Vector2Int(1, 1))).Register(simulation, relations);
            var source = new CellCoord(0, 1); var outlet = new CellCoord(3, 1); var liquid = new Liquid(); liquid.Set(source, 60);
            simulation.BindNaturalResources(new ResourceSiteSystem(), liquid);
            Install(simulation, "pump", "network-pump"); Install(simulation, "pipe", "pipe", new CellCoord(1, 0));
            Install(simulation, "outlet", "network-outlet", new CellCoord(2, 0));
            bool pipeUsed = false;
            for (int i = 0; i < 80; i++)
            {
                simulation.Step(.1); pipeUsed |= Read(simulation, "pipe").FluidUnits > 0;
                Assert.That(liquid.TotalUnits + simulation.Facilities.Snapshots.Sum(row => row.FluidUnits), Is.EqualTo(60));
            }
            Assert.That(pipeUsed, Is.True); Assert.That(liquid.UnitsAt(outlet), Is.GreaterThan(0));
            Assert.That(liquid.UnitsAt(source), Is.EqualTo(20)); Assert.That(Drainage(simulation).Calling, Is.False);
        }

        [Test]
        public void PollutedTerrainWaterTraversesPumpPipeAndTankOutletWithoutLosingMass()
        {
            var water = Item("water"); var relations = Relations(water); var simulation = Simulation();
            var pipeBlueprint = Blueprint("pipe", water, Inventory(8, TransportRole.Pipe, input: 14, output: 1));
            Configure(pipeBlueprint, p => p.FindProperty("layer").enumValueIndex = (int)OccupancyLayer.Utility);
            pipeBlueprint.Register(simulation, relations);
            Blueprint("polluted-network-pump", water, Inventory(20, TransportRole.FluidSource, output: 1),
                Transfer(water, sourceOffset: new Vector2Int(0, 1)), Control()).Register(simulation, relations);
            Blueprint("polluted-network-outlet", water, Inventory(20, TransportRole.FluidSink, input: 4),
                Transfer(water, FacilityLiquidSource.Tank, true, outletOffset: new Vector2Int(1, 1))).Register(simulation, relations);
            var space = new WorldGridSimulation(4, 2, new CellData(TerrainKind.Ground, CellArea.Interior),
                System.Array.Empty<DungeonStory.World.Environment.GasDefinition>());
            var source = new CellCoord(0, 1); var outlet = new CellCoord(3, 1);
            var liquid = new LiquidSimulation(space.Grid, new LiquidDefinition("water", 100, 10),
                new[] { new LiquidCellVolume(source, "water", 60) });
            Assert.That(liquid.TryAddPollution(source, 45), Is.True);
            simulation.BindNaturalResources(new ResourceSiteSystem(), liquid);
            Install(simulation, "pump", "polluted-network-pump");
            Install(simulation, "pipe", "pipe", new CellCoord(1, 0));
            Install(simulation, "outlet", "polluted-network-outlet", new CellCoord(2, 0));
            bool pollutedPipeUsed = false;
            for (int i = 0; i < 80; i++)
            {
                // Only the facility network advances: terrain flow is deliberately isolated from pipe transfer.
                simulation.Step(.1);
                var pipe = Read(simulation, "pipe");
                pollutedPipeUsed |= pipe.FluidUnits > 0 && FluidPollutionMass(pipe) > 0;
                Assert.That(liquid.TotalUnits + simulation.Facilities.Snapshots.Sum(row => row.FluidUnits), Is.EqualTo(60));
                Assert.That(liquid.TotalPollutionMass + simulation.Facilities.Snapshots.Sum(FluidPollutionMass),
                    Is.EqualTo(45).Within(1e-8));
            }
            Assert.That(pollutedPipeUsed, Is.True, "Actual polluted lots must pass through the existing pipe stock.");
            Assert.That(liquid.UnitsAt(source), Is.EqualTo(20));
            Assert.That(liquid.PollutionMassAt(source), Is.EqualTo(15).Within(1e-8));
            Assert.That(liquid.UnitsAt(outlet), Is.GreaterThan(0));
            Assert.That(liquid.PollutionConcentrationAt(outlet), Is.EqualTo(.75).Within(1e-8));
        }

        [Test]
        public void PollutedPumpTankJsonCheckpointPreservesMassAndResumesIntakeWithoutDuplication()
        {
            var water = Item("water"); var simulation = Simulation();
            Blueprint("saved-polluted-pump", water, Inventory(100),
                Transfer(water, sourceOffset: new Vector2Int(0, 1)), Control()).Register(simulation, Relations(water));
            var space = new WorldGridSimulation(1, 2, new CellData(TerrainKind.Ground, CellArea.Interior),
                System.Array.Empty<DungeonStory.World.Environment.GasDefinition>());
            var source = new CellCoord(0, 1);
            var liquid = new LiquidSimulation(space.Grid, new LiquidDefinition("water", 100, 10),
                new[] { new LiquidCellVolume(source, "water", 60) });
            Assert.That(liquid.TryAddPollution(source, 45), Is.True);
            simulation.BindNaturalResources(new ResourceSiteSystem(), liquid);
            Install(simulation, "pump", "saved-polluted-pump"); simulation.Step(1);
            var before = Read(simulation);
            Assert.That(before.FluidUnits, Is.EqualTo(10));
            Assert.That(FluidPollutionMass(before), Is.EqualTo(7.5).Within(1e-8));
            var saved = JsonUtility.FromJson<FacilityCheckpoint>(JsonUtility.ToJson(simulation.Capture()));
            Assert.That(saved.facilities.Single().fluidLots, Has.Length.EqualTo(1),
                "An untagged lot with pollution cannot use the legacy quantity-only encoding.");
            Assert.That(saved.facilities.Single().fluidLots[0].pollutionMass, Is.EqualTo(7.5).Within(1e-8));
            var restored = Simulation(registerItems: false); simulation.CopyDefinitionsTo(restored);
            restored.BindNaturalResources(new ResourceSiteSystem(), liquid);
            var shape = simulation.Facilities.Definitions.Single(row => row.Id == "saved-polluted-pump").ShapeAt(0);
            Assert.That(space.TryPlace(new PlacementRequest("pump", default, shape), out _, out var placementFailure), Is.True, placementFailure.ToString());
            restored.Restore(saved, space.Grid, WorldCheckpoint.CurrentVersion);
            Assert.That(Read(restored).FluidUnits, Is.EqualTo(before.FluidUnits));
            Assert.That(FluidPollutionMass(Read(restored)), Is.EqualTo(FluidPollutionMass(before)).Within(1e-8));
            restored.Step(1);
            Assert.That(Read(restored).FluidUnits, Is.EqualTo(20));
            Assert.That(liquid.TotalUnits + Read(restored).FluidUnits, Is.EqualTo(60));
            Assert.That(liquid.TotalPollutionMass + FluidPollutionMass(Read(restored)), Is.EqualTo(45).Within(1e-8));
        }

        private static double FluidPollutionMass(FacilitySnapshot snapshot)
        {
            double mass = 0;
            for (int i = 0; i < snapshot.FluidLots.Count; i++) mass += snapshot.FluidLots[i].PollutionMass;
            return mass;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FullOrRejectingOutletKeepsTankStockUntilDepositCanCommit(bool reject)
        {
            var water = Item("water"); var simulation = Simulation();
            Blueprint("tank-outlet", water, Inventory(10), Transfer(water, FacilityLiquidSource.Tank, true)).Register(simulation, Relations(water));
            var liquid = new Liquid { RejectDeposit = reject }; liquid.Set(default, reject ? 0 : 100);
            simulation.BindNaturalResources(new ResourceSiteSystem(), liquid); Install(simulation, "outlet", "tank-outlet");
            Assert.That(simulation.Facilities.TryFillFluid("outlet", "water", 6), Is.True);
            long total = liquid.TotalUnits + 6; simulation.Step(1);
            Assert.That(Read(simulation, "outlet").FluidUnits, Is.EqualTo(6)); Assert.That(liquid.TotalUnits + 6, Is.EqualTo(total));
            liquid.RejectDeposit = false;
            if (!reject) Assert.That(liquid.TryWithdraw(default, "water", 10, () => true), Is.True);
            total = liquid.TotalUnits + 6; simulation.Step(1);
            Assert.That(Read(simulation, "outlet").FluidUnits, Is.Zero); Assert.That(liquid.TotalUnits, Is.EqualTo(total));
        }

        [Test]
        public void TankOutletPreservesFluidHeldByProductionUntilTheBatchIsCancelled()
        {
            var water = Item("water"); var bottle = Item("bottle"); var recipe = Asset<FacilityRecipeSO>();
            Configure(recipe, s =>
            {
                s.FindProperty("fluid").objectReferenceValue = water; s.FindProperty("fluidUnits").intValue = 4;
                s.FindProperty("seconds").floatValue = 2;
                var rows = s.FindProperty("outputs"); rows.arraySize = 1;
                rows.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = bottle;
                rows.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
            });
            var blueprint = Blueprint("reserved-outlet", bottle, Inventory(10, capacity: 2),
                Transfer(water, FacilityLiquidSource.Tank, true), recipe);
            Configure(blueprint, s => s.FindProperty("productionStaffing").enumValueIndex = 1);
            var simulation = Simulation(); blueprint.Register(simulation, Relations(water, bottle));
            var liquid = new Liquid(); simulation.BindNaturalResources(new ResourceSiteSystem(), liquid);
            Install(simulation, "outlet", "reserved-outlet"); Assert.That(simulation.Facilities.TryFillFluid("outlet", "water", 6), Is.True);
            Assert.That(simulation.Facilities.TryQueueProduction("outlet", 1), Is.True);
            IResidentStationWork work = simulation.ProductionStations;
            Assert.That(work.TryClaimStation("worker", ResidentWorkKinds.Production, _ => true), Is.True);
            simulation.Step(1);
            Assert.That(liquid.TotalUnits, Is.EqualTo(2)); Assert.That(Read(simulation, "outlet").FluidUnits, Is.EqualTo(4));
            Assert.That(Read(simulation, "outlet").Inventory.Count("bottle"), Is.Zero);
            Assert.That(simulation.Facilities.TryCancelProduction("outlet"), Is.True); simulation.Step(1);
            Assert.That(liquid.TotalUnits, Is.EqualTo(6)); Assert.That(Read(simulation, "outlet").FluidUnits, Is.Zero);
            Assert.That(Read(simulation, "outlet").Inventory.Count("bottle"), Is.Zero);
        }

        [Test]
        public void StaffedIntakeClaimsOnlyWaterAvailableAboveTheDrainageStopWithoutChangingTheLatch()
        {
            var water = Item("water"); var bottle = Item("bottle"); var recipe = Asset<FacilityRecipeSO>();
            Configure(recipe, s =>
            {
                s.FindProperty("fluid").objectReferenceValue = water; s.FindProperty("fluidUnits").intValue = 50;
                s.FindProperty("seconds").floatValue = 2;
                var rows = s.FindProperty("outputs"); rows.arraySize = 1;
                rows.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = bottle;
                rows.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
            });
            var blueprint = Blueprint("controlled-intake", bottle, Inventory(100, capacity: 2), Transfer(water), Control(), recipe);
            Configure(blueprint, s => s.FindProperty("productionStaffing").enumValueIndex = 1);
            var simulation = Simulation(); blueprint.Register(simulation, Relations(water, bottle));
            var liquid = new Liquid(); liquid.Set(default, 50);
            simulation.BindNaturalResources(new ResourceSiteSystem(), liquid); Install(simulation, "pump", "controlled-intake");
            Assert.That(simulation.Facilities.TryQueueProduction("pump", 1), Is.True);
            IResidentStationWork work = simulation.ProductionStations;
            Assert.That(work.TryClaimStation("worker", ResidentWorkKinds.Production, _ => true), Is.False,
                "A dormant controller cannot promise intake below its starting level.");
            Assert.That(Drainage(simulation).Calling, Is.False); Assert.That(liquid.TotalUnits, Is.EqualTo(50));
            liquid.Set(default, 60);
            Assert.That(work.TryClaimStation("worker", ResidentWorkKinds.Production, _ => true), Is.False,
                "Sixty source units leave only forty available above the twenty-unit stopping volume.");
            Assert.That(Drainage(simulation).Calling, Is.False, "Availability checks must preserve the controller latch.");
            Assert.That(Read(simulation).FluidUnits, Is.Zero); Assert.That(liquid.TotalUnits, Is.EqualTo(60));
            liquid.Set(default, 100);
            Assert.That(work.TryClaimStation("worker", ResidentWorkKinds.Production, _ => true), Is.True);
            Assert.That(Drainage(simulation).Calling, Is.False, "Claiming work does not advance the drainage controller.");
            work.ReportPresence("worker", "pump", default(CellCoord)); simulation.Step(5);
            Assert.That(liquid.TotalUnits, Is.EqualTo(50)); Assert.That(Read(simulation).FluidUnits, Is.Zero);
            Assert.That(Read(simulation).Inventory.Count("bottle"), Is.EqualTo(1));
            Assert.That(simulation.Facilities.ReadProductionQueue("pump"), Is.Empty);
            simulation.Step(5);
            Assert.That(liquid.TotalUnits, Is.EqualTo(50)); Assert.That(Read(simulation).Inventory.Count("bottle"), Is.EqualTo(1));
        }

        [Test]
        public void WorldCheckpointPreservesMidbandSettingsLatchAndQuantityAndRejectsMalformedLevels()
        {
            var water = Item("water"); var pump = Blueprint("saved-drainage", water, Inventory(100), Transfer(water), Control());
            var catalog = Asset<WorldContentCatalogSO>(); Configure(catalog, s =>
            {
                var items = s.FindProperty("items"); items.arraySize = 1; items.GetArrayElementAtIndex(0).objectReferenceValue = water;
                var facilities = s.FindProperty("facilities"); facilities.arraySize = 1; facilities.GetArrayElementAtIndex(0).objectReferenceValue = pump;
            });
            var world = catalog.CreateWorld(1, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            world.InitializeNaturalEnvironment(new LiquidDefinition("water", 100, 10), new[] { new LiquidCellVolume(default, "water", 60) },
                Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>());
            Assert.That(world.Facilities.TryPlaceForSetup("pump", pump.Id, default, 0, out var error), Is.True, error);
            var ambient = new EnvironmentStepInputs(20, 70); world.Tick(.1, ambient);
            Assert.That(world.Facilities.TrySetDrainageLevels("pump", .8, .3), Is.True);
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(world.CaptureCheckpoint(false)));
            var before = world.Facilities.Snapshots.Single();
            Assert.That(before.Drainage.Value.Calling, Is.True); Assert.That(before.Drainage.Value.Depth, Is.InRange(.3, .8));
            Assert.That(GridWorld.TryRecreate(saved, world, null, out var restored, out var failure), Is.True, failure);
            var after = restored.Facilities.Snapshots.Single();
            Assert.That(after.Drainage.Value.StartDepth, Is.EqualTo(.8)); Assert.That(after.Drainage.Value.StopDepth, Is.EqualTo(.3));
            Assert.That(after.Drainage.Value.Calling, Is.True); Assert.That(after.FluidUnits, Is.EqualTo(before.FluidUnits));
            Assert.That(restored.Liquids.TotalUnits, Is.EqualTo(world.Liquids.TotalUnits));
            restored.Tick(.1, ambient);
            Assert.That(restored.Liquids.TotalUnits, Is.LessThan(world.Liquids.TotalUnits));
            Assert.That(restored.Liquids.TotalUnits + restored.Facilities.Snapshots.Single().FluidUnits, Is.EqualTo(60));
            var malformed = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(saved));
            malformed.industry.facilities.Single().drainageStopDepth = .9;
            Assert.That(GridWorld.TryRecreate(malformed, world, null, out _, out _), Is.False);
            Assert.That(world.Facilities.Snapshots.Single().Drainage.Value.StopDepth, Is.EqualTo(.3));
            Assert.That(world.Liquids.TotalUnits + world.Facilities.Snapshots.Single().FluidUnits, Is.EqualTo(60));
            var original = world.Facilities.Snapshots.Single();
            long originalWater = world.Liquids.TotalUnits;
            saved.version = 94;
            Assert.That(GridWorld.TryRecreate(saved, world, null, out _, out failure), Is.False);
            Assert.That(failure, Does.Contain("Unsupported"));
            var unchanged = world.Facilities.Snapshots.Single();
            Assert.That(unchanged.Drainage.Value.StartDepth, Is.EqualTo(.8));
            Assert.That(unchanged.Drainage.Value.StopDepth, Is.EqualTo(.3));
            Assert.That(unchanged.Drainage.Value.Calling, Is.EqualTo(original.Drainage.Value.Calling));
            Assert.That(unchanged.FluidUnits, Is.EqualTo(original.FluidUnits));
            Assert.That(world.Liquids.TotalUnits, Is.EqualTo(originalWater));
        }
    }
}
