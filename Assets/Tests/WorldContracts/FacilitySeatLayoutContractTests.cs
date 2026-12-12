using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class FacilitySeatLayoutContractTests
    {
        private readonly List<UnityEngine.Object> content = new();
        private T New<T>() where T : ScriptableObject
        { var value = ScriptableObject.CreateInstance<T>(); content.Add(value); return value; }
        [TearDown] public void Cleanup()
        { foreach (var value in content) UnityEngine.Object.DestroyImmediate(value); content.Clear(); }
        private static void Edit(UnityEngine.Object value, Action<SerializedObject> change)
        { using var data = new SerializedObject(value); change(data); data.ApplyModifiedPropertiesWithoutUndo(); }
        private WorldContentCatalogSO Catalog(int count, Vector2Int[] explicitCells)
        {
            var seats = New<FacilitySeatsSO>();
            Edit(seats, data =>
            {
                data.FindProperty("count").intValue = count;
                var cells = data.FindProperty("seatCells"); cells.arraySize = explicitCells.Length;
                for (int i = 0; i < explicitCells.Length; i++) cells.GetArrayElementAtIndex(i).vector2IntValue = explicitCells[i];
            });
            var wood = New<WorldItemSO>();
            Edit(wood, data => data.FindProperty("id").stringValue = "contract:wood");
            var blueprint = New<FacilityBlueprintSO>();
            Edit(blueprint, data =>
            {
                data.FindProperty("id").stringValue = "contract:tall-seats";
                var materials = data.FindProperty("materials"); materials.arraySize = 1;
                materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = wood;
                materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                var cells = data.FindProperty("cells"); cells.arraySize = 12;
                for (int y = 0; y < 4; y++) for (int x = 0; x < 3; x++)
                    cells.GetArrayElementAtIndex(y * 3 + x).vector2IntValue = new Vector2Int(x, y);
                var features = data.FindProperty("features"); features.arraySize = 1;
                features.GetArrayElementAtIndex(0).objectReferenceValue = seats;
            });
            var catalog = New<WorldContentCatalogSO>();
            Edit(catalog, data =>
            {
                var items = data.FindProperty("items"); items.arraySize = 1;
                items.GetArrayElementAtIndex(0).objectReferenceValue = wood;
                var list = data.FindProperty("facilities"); list.arraySize = 1;
                list.GetArrayElementAtIndex(0).objectReferenceValue = blueprint;
            });
            return catalog;
        }
        private static GridWorld Create(WorldContentCatalogSO catalog) =>
            catalog.CreateWorld(12, 9, new CellData(TerrainKind.Ground, CellArea.Interior));

        [Test]
        public void ActualThreeByTwoBedPlacesItsSeatOnTheBottomContour()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var bed = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>("Assets/Settings/World/SandboxContent/Bed.asset");
            Assert.That(bed.LocalBounds.size, Is.EqualTo(new Vector2Int(3, 2)));
            var world = Create(catalog); var origin = new CellCoord(3, 0);
            Assert.That(world.Facilities.TryPlaceForSetup("bed", bed.Id, origin, 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryGetSnapshot("bed", out var placed), Is.True);
            for (int slot = 0; slot < placed.Definition.Seats; slot++)
            {
                Assert.That(placed.TryReadSeatPosition(slot, out var cell, out _), Is.True);
                Assert.That(cell.Y, Is.EqualTo(origin.Y));
            }
        }

        [TestCase(0, 3)]
        [TestCase(1, 4)]
        public void DefaultTallSeatsUseTheRotatedBottomContour(int rotation, int width)
        {
            var world = Create(Catalog(4, Array.Empty<Vector2Int>())); var origin = new CellCoord(3, 0);
            Assert.That(world.Facilities.TryPlaceForSetup("seats", "contract:tall-seats", origin, rotation, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryGetSnapshot("seats", out var placed), Is.True);
            var positions = new HashSet<float>();
            for (int slot = 0; slot < 4; slot++)
            {
                double position = (slot + .5) * width / 4;
                Assert.That(placed.TryReadSeatPosition(slot, out var cell, out var offset), Is.True);
                Assert.That(cell, Is.EqualTo(new CellCoord(origin.X + (int)position, origin.Y)));
                Assert.That(offset, Is.EqualTo((float)(position - (int)position - .5)).Within(.00001));
                Assert.That(positions.Add(cell.X + offset), Is.True);
            }
            Assert.That(placed.TryReadSeatPosition(4, out _, out _), Is.False);
        }

        [TestCase(0, 1, 2)]
        [TestCase(1, 1, 1)]
        public void ExplicitRepeatedUpperSeatRotatesItsCellAndKeepsOffsetsAlongWorldX(int rotation, int x, int y)
        {
            var local = new Vector2Int(1, 2);
            var world = Create(Catalog(2, new[] { local, local })); var origin = new CellCoord(3, 0);
            var expected = new CellCoord(origin.X + x, origin.Y + y);
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(expected.X, expected.Y, BoundaryAxis.Horizontal),
                new CellBoundary(BoundaryKind.Floor), out _, out var failure), Is.True, failure.ToString());
            Assert.That(world.Facilities.TryPlaceForSetup("seats", "contract:tall-seats", origin, rotation, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryGetSnapshot("seats", out var placed), Is.True);
            for (int slot = 0; slot < 2; slot++)
            {
                Assert.That(placed.TryReadSeatPosition(slot, out var cell, out var offset), Is.True);
                Assert.That(cell, Is.EqualTo(expected));
                Assert.That(offset, Is.EqualTo(slot == 0 ? -.25f : .25f));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InvalidExplicitSeatCellsRejectCatalogCreationWithoutChangingAnExistingWorld(bool outside)
        {
            var valid = Create(Catalog(1, Array.Empty<Vector2Int>()));
            Assert.That(valid.Facilities.TryPlaceForSetup("existing", "contract:tall-seats", new CellCoord(3, 0), 0, out var reason), Is.True, reason);
            var invalid = Catalog(2, outside ? new[] { Vector2Int.zero, new Vector2Int(3, 0) } : new[] { Vector2Int.zero });
            Assert.Throws<ArgumentException>(() => Create(invalid));
            Assert.That(valid.Facilities.Definitions.Count(), Is.EqualTo(1));
            Assert.That(valid.Facilities.TryGetSnapshot("existing", out var placed), Is.True);
            Assert.That(placed.Definition.Seats, Is.EqualTo(1));
            Assert.That(placed.TryReadSeatPosition(0, out var cell, out _), Is.True);
            Assert.That(cell.Y, Is.Zero);
        }
    }
}
