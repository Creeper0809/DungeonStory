using System;
using System.Collections;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Presentation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace DungeonStory.Tests.WorldContracts
{
    [TestFixture]
    public sealed class PresentationAuditTests
    {
        [UnitySetUp]
        public IEnumerator EnterSandbox() => new GridHostPublicContractTests().EnterSandbox();

        [UnityTearDown]
        public IEnumerator ExitSandbox() => new GridHostPublicContractTests().ExitSandbox();

        [Test]
        public void SwappingSceneWorldsIsAtomicAndClearsFormerInputAndMotion() =>
            Verify(UnityEngine.Object.FindFirstObjectByType<GridWorldBehaviour>());

        // The isolated Play verifier supplies its initialized scene host. Keep the active scene intact.
        public static void Verify(GridWorldBehaviour host)
        {
            var original = host.World;
            var mapping = host.Coordinates;
            var inputs = host.EnvironmentInputs;
            var overlay = host.GetComponent<GridGasOverlay>();
            var channel = overlay.Channel;
            var mover = host.GetComponent<GridNavigationView>();
            var savedMover = mover.CaptureCheckpoint();
            var selected = host.Selection.SelectedCell;
            var enabled = host.enabled;
            var view = host.GetComponent<GridView>();
            bool viewEnabled = view.enabled;
            var toolbar = host.GetComponent<UIDocument>().rootVisualElement.Q("toolbar");
            bool openToolsForTest = !toolbar.ClassListContains("map-tools-open");
            void ToggleTools()
            {
                var button = toolbar.Q<Button>("map-tools-toggle");
                using var submit = NavigationSubmitEvent.GetPooled();
                submit.target = button;
                button.SendEvent(submit);
            }
            try
            {
                view.enabled = true;
                if (openToolsForTest) ToggleTools();
                const string fog = "audit.fog";
                var former = new GridWorld(3, 1, new CellData(TerrainKind.Ground, CellArea.Interior),
                    new[] { new GasDefinition(fog, .1f, 1) });
                var next = World();
                var one = new CellCoord(1, 0);
                var shape = new Footprint(new[] { new CellCoord(0, 0) }, OccupancyLayer.FloorOverlay);
                var fixture = new PlacementRequest("producer", one, shape);
                Assert.That(former.TryPlace(fixture, out _, out _), Is.True);
                Assert.That(next.TryPlace(fixture, out _, out _), Is.True);
                bool renew = true;
                next.Changed += change =>
                {
                    if (!renew || change.Kind != GridChangeKind.Removal) return;
                    renew = false;
                    next.TryPlace(fixture, out _, out _);
                    host.SetProducerOutputs("producer", new[] { new EnvironmentSource(one, EnvironmentChannels.Smoke, 15) });
                };
                var rotated = new GridCoordinates(1, 1, Matrix4x4.TRS(new Vector3(4, -2, 0),
                    Quaternion.Euler(14, 17, 37), Vector3.one));
                // This listener precedes the host's listener in the old world's invocation list.
                former.Changed += change =>
                {
                    if (change.Kind != GridChangeKind.Removal) return;
                    host.ReplaceWorld(next, rotated);
                    host.SetProducerOutputs("producer", new[] { new EnvironmentSource(one, EnvironmentChannels.Smoke, 9) });
                };
                host.SetEnvironmentInputs(new EnvironmentStepInputs(20, 70));
                host.ReplaceWorld(former, mapping);
                overlay.ShowChannel(fog);
                Assert.That(mover.PlaceMover(one), Is.True);
                Assert.That(mover.MoveTo(new CellCoord(2, 0)).Steps.Count, Is.EqualTo(1));
                Assert.That(host.Selection.TrySelect(mapping.GetCellCenterWorld(one)), Is.True);
                Assert.That(() => host.ReplaceWorld(next, new GridCoordinates(float.MaxValue, 1, Matrix4x4.identity)),
                    Throws.InstanceOf<ArgumentException>());
                Assert.That(host.World, Is.SameAs(former));
                Assert.That(host.Selection.SelectedCell, Is.EqualTo(one));
                Assert.That(mover.IsMoving, Is.True);
                Assert.That(() => overlay.ShowChannel(EnvironmentChannels.Temperature), Throws.InstanceOf<ArgumentException>());
                Assert.That(overlay.Channel, Is.EqualTo(fog));
                host.ReplaceWorld(former, rotated);
                Assert.That(host.Selection.SelectedCell, Is.EqualTo(one));
                Assert.That(mover.IsMoving, Is.True);
                Assert.That(overlay.Channel, Is.EqualTo(fog));

                Assert.That(former.TryRemove("producer", out _, out _), Is.True);
                Assert.That(host.World, Is.SameAs(next));
                Assert.That(overlay.Channel, Is.EqualTo(EnvironmentChannels.Smoke));
                Assert.That(host.EnvironmentInputs.SourceCount, Is.EqualTo(1));
                Assert.That(host.EnvironmentInputs.GetSource(0).Value, Is.EqualTo(9));
                Assert.That(host.Selection.SelectedCell, Is.Null);
                Assert.That(mover.CurrentCell, Is.Null);
                Assert.That(mover.IsMoving, Is.False);
                Assert.That(mover.CaptureCheckpoint().hasCell, Is.False);
                var placement = view.GetComponentsInChildren<MeshFilter>().Single(f => f.sharedMesh.name == "World Grid Placements");
                var vertices = placement.sharedMesh.vertices;
                Assert.That(vertices.Length, Is.EqualTo(4));
                var right = rotated.GetCellOriginWorld(new CellCoord(1, 0)) - rotated.Origin;
                var up = rotated.GetCellOriginWorld(new CellCoord(0, 1)) - rotated.Origin;
                var origin = rotated.GetCellOriginWorld(one) + rotated.Normal * .02f;
                var offsets = new[] {new Vector2(.12f,.12f), new Vector2(.88f,.12f),
                    new Vector2(.88f,.88f), new Vector2(.12f,.88f)};
                for (int i = 0; i < vertices.Length; i++)
                {
                    var expected = origin + right * offsets[i].x + up * offsets[i].y;
                    Assert.That(Vector3.Distance(placement.transform.TransformPoint(vertices[i]), expected), Is.LessThan(.0001f));
                }
                view.enabled = false;
                Assert.That(placement.gameObject.activeInHierarchy, Is.False);
                view.enabled = true;
                Assert.That(placement.gameObject.activeInHierarchy, Is.True);
                Assert.That(next.TryRemove("producer", out _, out _), Is.True);
                Assert.That(next.Grid.TryGetPlacement("producer", out _), Is.True);
                Assert.That(host.EnvironmentInputs.SourceCount, Is.EqualTo(1));
                Assert.That(host.EnvironmentInputs.GetSource(0).Value, Is.EqualTo(15));
                Assert.That(next.TryRemove("producer", out _, out _), Is.True);
                Assert.That(host.EnvironmentInputs.SourceCount, Is.Zero);
            }
            finally
            {
                if (openToolsForTest && toolbar.ClassListContains("map-tools-open")) ToggleTools();
                host.SetEnvironmentInputs(new EnvironmentStepInputs(20, 70));
                host.ReplaceWorld(original, mapping);
                host.SetEnvironmentInputs(inputs);
                mover.RestoreCheckpoint(savedMover);
                overlay.ShowChannel(channel);
                if (selected.HasValue) host.Selection.TrySelect(mapping.GetCellCenterWorld(selected.Value));
                view.enabled = viewEnabled;
                host.enabled = enabled;
            }
        }

        private static GridWorld World() => new GridWorld(3, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
    }
}
