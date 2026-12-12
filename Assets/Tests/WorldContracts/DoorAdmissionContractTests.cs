using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class DoorAdmissionContractTests
    {
        [Test]
        public void AdmissionModesAndDefaultBoundaryPreserveVisitorAndResidentRules()
        {
            Assert.That(default(CellBoundary).Admission.Mode, Is.EqualTo(DoorAdmissionMode.Everyone));
            Assert.That(new CellBoundary(BoundaryKind.ClosedDoor).Admission.Allows(null), Is.True);
            var everyone = new DoorAdmission(DoorAdmissionMode.Everyone);
            var residents = new DoorAdmission(DoorAdmissionMode.Residents);
            var selected = new DoorAdmission(DoorAdmissionMode.SelectedResidents, new[] { "resident-a" });
            var nobody = new DoorAdmission(DoorAdmissionMode.Nobody);
            Assert.That(everyone.Allows(null), Is.True);
            Assert.That(residents.Allows(null), Is.False);
            Assert.That(residents.Allows("resident-b"), Is.True);
            Assert.That(selected.Allows("resident-a"), Is.True);
            Assert.That(selected.Allows("resident-b"), Is.False);
            Assert.That(selected.Allows(null), Is.False);
            Assert.That(nobody.Allows("resident-a"), Is.False);
            Assert.That(nobody.Allows(null), Is.False);
        }

        [Test]
        public void AdmissionSnapshotsCallerListAndRejectsMalformedSelections()
        {
            var ids = new List<string> { "resident-a" };
            var admission = new DoorAdmission(DoorAdmissionMode.SelectedResidents, ids);
            ids[0] = "resident-b";
            ids.Add("resident-c");
            Assert.That(admission.ResidentIds, Is.EqualTo(new[] { "resident-a" }));
            Assert.That(admission.Allows("resident-a"), Is.True);
            Assert.That(admission.Allows("resident-b"), Is.False);
            if (admission.ResidentIds is IList<string> exposed)
                Assert.Throws<NotSupportedException>(() => exposed[0] = "resident-b");
            Assert.That(admission.Allows("resident-a"), Is.True);
            Assert.Throws<ArgumentOutOfRangeException>(() => new DoorAdmission((DoorAdmissionMode)255));
            Assert.Throws<ArgumentException>(() => new DoorAdmission(DoorAdmissionMode.SelectedResidents, new[] { "resident-a", "resident-a" }));
            Assert.Throws<ArgumentException>(() => new DoorAdmission(DoorAdmissionMode.SelectedResidents, new[] { " " }));
            Assert.Throws<ArgumentException>(() => new DoorAdmission(DoorAdmissionMode.SelectedResidents, new string[] { null }));
        }

        [Test]
        public void ResidentPolicyClonesPreserveCapabilitiesWithoutChangingVisitorOrOtherResidents()
        {
            var visitor = new TraversalPolicy(canSwim: true, access: 3, walkCost: 123, doorCost: 456);
            var residentA = visitor.ForResident("resident-a");
            var residentB = residentA.ForResident("resident-b");
            var selected = new CellBoundary(BoundaryKind.OpenDoor, 1,
                new DoorAdmission(DoorAdmissionMode.SelectedResidents, new[] { "resident-a" }));
            Assert.That(residentA.CanPass(selected), Is.True);
            Assert.That(residentB.CanPass(selected), Is.False);
            Assert.That(visitor.CanPass(selected), Is.False);
            Assert.That(residentA.CanSwim, Is.True);
            Assert.That(residentA.Access, Is.EqualTo(3));
            Assert.That(residentA.WalkCost, Is.EqualTo(123));
            Assert.That(residentA.DoorCost, Is.EqualTo(456));
            Assert.That(residentA.ForMobility(0).CanPass(selected), Is.True);
            Assert.That(new TraversalPolicy(access: 2).ForResident("resident-a").CanPass(selected), Is.False);
            Assert.That(residentA.CanPass(new CellBoundary(BoundaryKind.OpenDoor, 1,
                new DoorAdmission(DoorAdmissionMode.Nobody))), Is.False);
        }

        [Test]
        public void OpeningAndClosingDoorPreservesAdmissionAndLegacyAccess()
        {
            var admission = new DoorAdmission(DoorAdmissionMode.SelectedResidents, new[] { "resident-a" });
            var closed = new CellBoundary(BoundaryKind.ClosedDoor, 5, admission);
            var open = closed.WithDoorOpen(true);
            var reclosed = open.WithDoorOpen(false);
            Assert.That(open.Kind, Is.EqualTo(BoundaryKind.OpenDoor));
            Assert.That(reclosed.Kind, Is.EqualTo(BoundaryKind.ClosedDoor));
            foreach (var boundary in new[] { closed, open, reclosed })
            {
                Assert.That(boundary.RequiredAccess, Is.EqualTo(5));
                Assert.That(boundary.Admission.Mode, Is.EqualTo(DoorAdmissionMode.SelectedResidents));
                Assert.That(boundary.Admission.ResidentIds, Is.EqualTo(new[] { "resident-a" }));
                Assert.That(boundary.Admission.Allows("resident-a"), Is.True);
                Assert.That(boundary.Admission.Allows("resident-b"), Is.False);
            }
            Assert.That(new TraversalPolicy(access: 5).CanPass(new CellBoundary(BoundaryKind.OpenDoor, 5)), Is.True);
            Assert.That(new TraversalPolicy(access: 1).CanPass(new CellBoundary(BoundaryKind.OpenDoor, 5)), Is.False);
        }

        [Test]
        public void NavigationChecksAdmissionForClosedAndOpenDoorsAndInvalidatesChangedRoutes()
        {
            var world = new WorldGridSimulation(4, 1,
                new CellData(TerrainKind.Ground, CellArea.Interior), ContractFacilityContent.CompileGases());
            var edge = new BoundaryCoord(2, 0, BoundaryAxis.Vertical);
            var from = new CellCoord(1, 0);
            var to = new CellCoord(2, 0);
            var visitor = new TraversalPolicy(access: 1);
            var residentA = visitor.ForResident("resident-a");
            var residentB = visitor.ForResident("resident-b");
            var admission = new DoorAdmission(DoorAdmissionMode.SelectedResidents, new[] { "resident-a" });
            foreach (var kind in new[] { BoundaryKind.ClosedDoor, BoundaryKind.OpenDoor })
            {
                Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(edge,
                    new CellBoundary(kind, 1, admission)) }, out _, out _), Is.True);
                var allowed = world.Navigation.FindPath(from, to, residentA);
                Assert.That(allowed.Status, Is.EqualTo(PathStatus.Success));
                Assert.That(world.Navigation.FindPath(from, to, residentB).Status, Is.EqualTo(PathStatus.Unreachable));
                Assert.That(world.Navigation.FindPath(from, to, visitor).Status, Is.EqualTo(PathStatus.Unreachable));
                Assert.That(world.Navigation.FindPath(from, to, new TraversalPolicy().ForResident("resident-a")).Status,
                    Is.EqualTo(PathStatus.Unreachable));
                Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(edge,
                    new CellBoundary(kind, 1, new DoorAdmission(DoorAdmissionMode.Nobody))) }, out _, out _), Is.True);
                Assert.That(world.Navigation.IsPathCurrent(allowed, residentA), Is.False);
                Assert.That(world.Navigation.FindPath(from, to, residentA).Status, Is.EqualTo(PathStatus.Unreachable));
            }
        }
    }
}
