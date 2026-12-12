using System;
using System.Linq;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Spatial;
using DungeonStory.World.Runtime;
using DungeonStory.World.Persistence;
using NUnit.Framework;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class LiquidContractTests
    {
        private static CellCoord At(int x, int y = 0) => new CellCoord(x, y);
        private static WorldGridSimulation Space(int w, int h, CellData[] cells = null) =>
            new WorldGridSimulation(w, h, cells ?? Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior), w * h).ToArray(),
                Array.Empty<BoundaryEdit>(), Array.Empty<PlacementRequest>(), ContractFacilityContent.CompileGases());
        private static LiquidSimulation Water(WorldGridSimulation space, params LiquidCellVolume[] cells)
        {
            var result = new LiquidSimulation(space.Grid, new LiquidDefinition("water"), cells);
            space.RegisterEnvironmentModule(result); return result;
        }
        [Test] public void GravityAndClosedDoorConserveEveryUnit()
        {
            var space = Space(3, 3);
            Assert.That(space.TryChangeBoundaries(new[] {
                new BoundaryEdit(new BoundaryCoord(1, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.ClosedDoor)),
                new BoundaryEdit(new BoundaryCoord(1, 1, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)),
                new BoundaryEdit(new BoundaryCoord(1, 2, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)) }, out _, out _), Is.True);
            var water = Water(space, new LiquidCellVolume(At(0, 2), "water", 999));
            for (int i = 0; i < 100; i++) { water.Step(.1); Assert.That(water.TotalUnits, Is.EqualTo(999)); }
            Assert.That(water.UnitsAt(At(0)), Is.GreaterThan(995));
            Assert.That(water.UnitsAt(At(1)), Is.Zero);
            Assert.That(space.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(1, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.OpenDoor)) }, out _, out _), Is.True);
            for (int i = 0; i < 100; i++) water.Step(.1);
            Assert.That(water.UnitsAt(At(2)), Is.GreaterThan(300));
            Assert.That(water.TotalUnits, Is.EqualTo(999));
        }
        [Test] public void ConnectedBottomPassageRaisesOppositeArmOfUTube()
        {
            var cells = Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Blocked, false, true), 25).ToArray();
            for (int x = 0; x < 5; x++) cells[x] = new CellData(TerrainKind.Ground, CellArea.Interior, false, true);
            for (int y = 1; y < 5; y++) { cells[y * 5] = cells[y * 5 + 4] = new CellData(TerrainKind.Ground, CellArea.Interior, false, true); }
            var space = Space(5, 5, cells);
            var water = Water(space, Enumerable.Range(0, 5).Select(x => new LiquidCellVolume(At(x), "water", 1000))
                .Concat(Enumerable.Range(1, 3).Select(y => new LiquidCellVolume(At(0, y), "water", 1000))).ToArray());
            for (int i = 0; i < 300; i++) water.Step(.1);
            Assert.That(water.TotalUnits, Is.EqualTo(8000));
            Assert.That(water.UnitsAt(At(4, 1)), Is.EqualTo(1000));
            Assert.That(water.UnitsAt(At(4, 2)), Is.InRange(495, 505));
            Assert.That(water.UnitsAt(At(0, 2)), Is.InRange(495, 505));
        }
        [Test] public void TransferRejectsBeforeDebitAndCannotReenterOrCheckpoint()
        {
            var water = Water(Space(2, 1), new LiquidCellVolume(At(0), "water", 600));
            Assert.That(water.TryWithdraw(At(0), "water", 200, () => false), Is.False);
            Assert.That(water.TotalUnits, Is.EqualTo(600));
            Assert.Throws<InvalidOperationException>(() => water.TryWithdraw(At(0), "water", 200, () => { water.CaptureCheckpoint(); return true; }));
            Assert.Throws<InvalidOperationException>(() => water.TryWithdraw(At(0), "water", 200, () => water.TryDeposit(At(1), "water", 200)));
            int tank = 0;
            Assert.That(water.TryWithdraw(At(0), "water", 200, () => { tank += 200; return true; }), Is.True);
            Assert.That(tank + water.TotalUnits, Is.EqualTo(600));
            Assert.That(water.TryMove(At(0), At(1), 300), Is.True);
            Assert.That(water.UnitsAt(At(0)), Is.EqualTo(100));
            Assert.That(water.UnitsAt(At(1)), Is.EqualTo(300));
            Assert.That(water.Query is ILiquidTransfer, Is.False);
        }
        [Test] public void InvalidCheckpointCannotPartiallyReplaceWater()
        {
            var water = Water(Space(2, 1), new LiquidCellVolume(At(0), "water", 600));
            string saved = water.CaptureCheckpoint();
            Assert.That(water.TryMove(At(0), At(1), 200), Is.True);
            Assert.Throws<ArgumentException>(() => water.RestoreCheckpoint(saved.Replace("\"units\":600", "\"units\":1001")));
            Assert.That(water.UnitsAt(At(1)), Is.EqualTo(200));
            water.RestoreCheckpoint(saved);
            Assert.That(water.UnitsAt(At(0)), Is.EqualTo(600)); Assert.That(water.UnitsAt(At(1)), Is.Zero);
        }
        [Test] public void OccupiedQueryStaysReadOnlyAndTracksFlowDrainageAndRestore()
        {
            var water = Water(Space(3, 1), new LiquidCellVolume(At(0), "water", 600));
            var cells = water.Query.OccupiedCells;
            Assert.That(cells is System.Collections.Generic.IList<CellCoord>, Is.False);
            string saved = water.CaptureCheckpoint();
            Assert.That(water.TryMove(At(0), At(1), 600), Is.True);
            Assert.That(cells.ToArray(), Is.EquivalentTo(new[] { At(1) }));
            water.Step(.1);
            Assert.That(cells.Sum(cell => water.UnitsAt(cell)), Is.EqualTo(600));
            foreach (var cell in cells.ToArray()) Assert.That(water.TryWithdraw(cell, "water", water.UnitsAt(cell), () => true), Is.True);
            Assert.That(cells.Count, Is.Zero);
            water.RestoreCheckpoint(saved);
            Assert.That(cells.ToArray(), Is.EquivalentTo(new[] { At(0) }));
        }
        [Test] public void DryWasteWashesIntoFiniteWaterAndTravelsWithFlowAndDrainage()
        {
            var water = Water(Space(3, 1));
            Assert.That(water.TryAddPollution(At(0), 12), Is.True);
            Assert.That(water.PollutionConcentrationAt(At(0)), Is.Zero);
            water.Step(.1);
            Assert.That(water.PollutionMassAt(At(0)), Is.EqualTo(12));
            Assert.That(water.TryDeposit(At(0), "water", 600), Is.True);
            Assert.That(water.TryMove(At(0), At(1), 200), Is.True);
            Assert.That(water.PollutionMassAt(At(1)), Is.EqualTo(4).Within(1e-10));
            water.Step(.1);
            Assert.That(water.TotalPollutionMass, Is.EqualTo(12).Within(1e-10));
            double exported = 0;
            foreach (var cell in water.OccupiedCells.ToArray())
                Assert.That(water.TryWithdraw(cell, "water", water.UnitsAt(cell), mass => { exported += mass; return true; }), Is.True);
            Assert.That(exported, Is.EqualTo(12).Within(1e-10));
            Assert.That(water.TotalPollutionMass, Is.EqualTo(0).Within(1e-10));
            Assert.That(water.PollutedCells, Is.Empty);
        }
        [Test] public void PollutionReceiverRejectionAndInvalidCheckpointLeaveBothQuantitiesUnchanged()
        {
            var water = Water(Space(2, 1));
            Assert.That(water.TryDeposit(At(0), "water", 400, 8), Is.True);
            Assert.That(water.TryAddPollution(At(1), 3), Is.True);
            string saved = water.CaptureCheckpoint();
            Assert.That(water.TryWithdraw(At(0), "water", 100, mass => { Assert.That(mass, Is.EqualTo(2)); return false; }), Is.False);
            Assert.That(water.TotalUnits, Is.EqualTo(400));
            Assert.That(water.TotalPollutionMass, Is.EqualTo(11));
            Assert.Throws<InvalidOperationException>(() => water.TryWithdraw(At(0), "water", 100,
                mass => water.TryAddPollution(At(1), 2)));
            Assert.Throws<ArgumentException>(() => water.RestoreCheckpoint(saved.Replace("\"mass\":8", "\"mass\":-8")));
            Assert.That(water.TotalPollutionMass, Is.EqualTo(11));
            Assert.That(water.TryRemovePollution(At(1), 3), Is.True);
            water.RestoreCheckpoint(saved);
            Assert.That(water.PollutionMassAt(At(1)), Is.EqualTo(3));
            Assert.That(water.UnitsAt(At(1)), Is.Zero);
            Assert.That(water.Query is ILiquidPollutionQuery, Is.True);
            Assert.That(water.Query is ILiquidPollutionTransfer, Is.False);
        }
        [Test] public void LegacyCheckpointRejectsAndInvalidPollutionCommandsDoNotChangeState()
        {
            var water = Water(Space(2, 1));
            Assert.That(water.TryAddPollution(At(0), double.NaN), Is.False);
            Assert.That(water.TryAddPollution(At(-1), 2), Is.False);
            Assert.That(water.TryDeposit(At(0), "water", 1001, 3), Is.False);
            Assert.That(water.TryDeposit(At(0), "water", 100, double.PositiveInfinity), Is.False);
            Assert.That(water.TotalUnits, Is.Zero);
            Assert.That(water.TotalPollutionMass, Is.Zero);
            Assert.That(water.TryAddPollution(At(1), 5), Is.True);
            Assert.That(water.TryRemovePollution(At(1), 6), Is.False);
            Assert.Throws<ArgumentException>(() => water.RestoreCheckpoint("{\"version\":1,\"capacity\":1000,\"width\":2,\"height\":1,\"kind\":\"water\",\"cells\":[{\"index\":0,\"units\":100}]}"));
            Assert.That(water.TotalUnits, Is.Zero);
            Assert.That(water.TotalPollutionMass, Is.EqualTo(5));
            Assert.That(water.PollutedCells, Is.EqualTo(new[] { At(1) }));
        }
        [Test] public void WholeWorldRestoresFiniteLakeSpringAndNaturalGeometry()
        {
            var cells = Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior, false, true), 6).ToArray();
            var waterItem = ScriptableObject.CreateInstance<WorldItemSO>();
            var catalog = ScriptableObject.CreateInstance<WorldContentCatalogSO>();
            try
            {
                using (var item = new SerializedObject(waterItem))
                { item.FindProperty("id").stringValue = "water"; item.ApplyModifiedPropertiesWithoutUndo(); }
                using (var data = new SerializedObject(catalog))
                {
                    var items = data.FindProperty("items"); items.arraySize = 1;
                    items.GetArrayElementAtIndex(0).objectReferenceValue = waterItem;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = catalog.CreateWorld(3, 2, cells[0], null, Array.Empty<BuilderProfileSO>(), initialCells: cells);
                world.InitializeNaturalEnvironment(new LiquidDefinition("water"), new[] { new LiquidCellVolume(At(0), "water", 400) },
                    new[] { new ResourceSiteDefinition("spring", "water", 5, true) }, new[] { new ResourceSitePlacement("s", "spring", At(2)) });
                var before = GridWorldPersistence.Capture(world);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(before, world, out var loaded, out var reason), Is.True, reason);
                Assert.That(loaded.Liquids.TotalUnits, Is.EqualTo(400));
                Assert.That(loaded.NaturalResourceSites.Count, Is.EqualTo(1));
                Assert.That(loaded.Grid.TryGetCell(At(0), out var cell) && cell.IsNaturalCavity, Is.True);
                loaded.Tick(1, new DungeonStory.World.Environment.EnvironmentStepInputs(20, 70));
                Assert.That(loaded.Liquids.TotalUnits, Is.EqualTo(405));
                before.naturalEnvironment.capacityPerCell = 1;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(before, world, out _, out _), Is.False);
                Assert.That(world.Liquids.TotalUnits, Is.EqualTo(400));
            }
            finally { UnityEngine.Object.DestroyImmediate(catalog); UnityEngine.Object.DestroyImmediate(waterItem); }
        }
    }
}
