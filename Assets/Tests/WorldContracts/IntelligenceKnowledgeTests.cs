using System;
using DungeonStory.World.Intelligence;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Contracts.Tests
{
    public sealed class IntelligenceKnowledgeTests
    {
        private static HexWorld World() => HexWorld.Generate(new HexWorldDefinition(3, 3, 1, "plain",
            new[] { new HexTerrain("plain", "Plain", 1, 1, true, 0xffffff) },
            new[] { new HexSiteRule("near", "Near", 1, 1, false), new HexSiteRule("far", "Far", 3, 3, true) }), 42);

        private static InformationReport Report(string id, string origin, double earliest = 20, double latest = 30,
            double observed = 0, double received = 0, double expires = 10) =>
            new InformationReport(id, origin, "invasion", origin, observed, received, expires,
                new HexCoord(0, 0), 0, null, earliest, latest);

        [Test]
        public void Receive_DuplicateReceiptAndRelays_PreserveIndependentSourceCount()
        {
            var archive = new KnowledgeArchive(World());
            Assert.That(archive.TryReceive(Report("first", "observer"), out _), Is.True);
            long revision = archive.Revision;
            Assert.That(archive.TryReceive(Report("first", "another"), out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(archive.Revision, Is.EqualTo(revision));
            Assert.That(archive.Reports.Count, Is.EqualTo(1));
            Assert.That(archive.TryReceive(Report("relay", "observer"), out _), Is.True);
            Assert.That(archive.TryReadForecast("invasion", out var forecast), Is.True);
            Assert.That(forecast.IndependentSources, Is.EqualTo(1));
            Assert.That(forecast.Conflicting, Is.False);
        }

        [Test]
        public void Forecast_IndependentDisjointWindows_PreservesConflictAndExpiry()
        {
            var archive = new KnowledgeArchive(World());
            archive.TryReceive(Report("one", "north", 20, 30), out _);
            archive.TryReceive(Report("two", "south", 40, 50), out _);
            Assert.That(archive.TryReadForecast("invasion", out var forecast), Is.True);
            Assert.That(forecast.IndependentSources, Is.EqualTo(2));
            Assert.That(forecast.EarliestArrival, Is.EqualTo(20));
            Assert.That(forecast.LatestArrival, Is.EqualTo(50));
            Assert.That(forecast.Conflicting, Is.True);
            Assert.That(forecast.IsStale, Is.False);
            archive.Advance(10);
            Assert.That(archive.TryReadForecast("invasion", out forecast), Is.True);
            Assert.That(forecast.IsStale, Is.True);
            Assert.That(archive.Reports.Count, Is.EqualTo(2));
        }

        [Test]
        public void Discovery_InitialAreaAndExplicitSite_KeepTravelDistinctFromReportedSites()
        {
            var world = World(); var archive = new KnowledgeArchive(world);
            world.TryGetSite("near", out var near); world.TryGetSite("far", out var far);
            Assert.That(archive.IsKnown(near.Cell), Is.True);
            Assert.That(archive.HasSite("near"), Is.True);
            Assert.That(archive.IsKnown(far.Cell), Is.False);
            Assert.That(archive.HasSite("far"), Is.False);
            archive.RevealTravelCell(far.Cell, 0);
            Assert.That(archive.IsKnown(far.Cell), Is.True);
            Assert.That(archive.HasSite("far"), Is.False);
            var report = new InformationReport("site", "scout", "location", "Scout", 0, 0, 30, far.Cell, 1, "far");
            Assert.That(archive.TryReceive(report, out _), Is.True);
            Assert.That(archive.HasSite("far"), Is.True);
            foreach (var cell in world.Cells)
                if (far.Cell.DistanceTo(cell.Cell) <= 1) Assert.That(archive.IsKnown(cell.Cell), Is.True);
            var wrongSite = new InformationReport("wrong", "scout", "location", "Scout", 0, 0, 30, world.Home, 0, "far");
            long revision = archive.Revision;
            Assert.That(archive.TryReceive(wrongSite, out _), Is.False);
            Assert.That(archive.Revision, Is.EqualTo(revision));
        }

        [Test]
        public void Checkpoint_JsonRoundtripAndInvalidRestore_PreserveClockKnowledgeAndReceiptIds()
        {
            var world = World(); var archive = new KnowledgeArchive(world);
            archive.TryReceive(Report("saved", "scout"), out _);
            archive.RevealTravelCell(new HexCoord(2, 0), 0); archive.Advance(4);
            string json = JsonUtility.ToJson(archive.Capture());
            var restored = new KnowledgeArchive(world, 0);
            restored.Restore(JsonUtility.FromJson<KnowledgeCheckpoint>(json));
            Assert.That(restored.Now, Is.EqualTo(4));
            Assert.That(restored.IsKnown(new HexCoord(2, 0)), Is.True);
            Assert.That(restored.Reports.Count, Is.EqualTo(1));
            Assert.That(restored.TryReceive(Report("saved", "scout"), out _), Is.False);
            var invalid = JsonUtility.FromJson<KnowledgeCheckpoint>(json);
            invalid.KnownCells[0].Q = int.MaxValue;
            long revision = restored.Revision;
            Assert.Throws<ArgumentException>(() => restored.Restore(invalid));
            Assert.That(restored.Revision, Is.EqualTo(revision));
            Assert.That(restored.Now, Is.EqualTo(4));
            Assert.That(restored.IsKnown(new HexCoord(2, 0)), Is.True);
            Assert.That(restored.Reports.Count, Is.EqualTo(1));
            invalid = JsonUtility.FromJson<KnowledgeCheckpoint>(json);
            invalid.Reports[0].LatestArrival = double.NaN;
            Assert.Throws<ArgumentException>(() => restored.Restore(invalid));
            Assert.That(restored.Revision, Is.EqualTo(revision));
            Assert.That(restored.Reports[0].LatestArrival, Is.EqualTo(30));
        }

        [Test]
        public void Receive_FutureReceiptAndUnknownCell_RejectWithoutMutation()
        {
            var archive = new KnowledgeArchive(World());
            Assert.That(archive.TryReceive(Report("future", "scout", received: 1), out _), Is.False);
            var outside = new InformationReport("outside", "scout", "map", "Scout", 0, 0, 10,
                new HexCoord(int.MaxValue, int.MaxValue), 1);
            Assert.That(archive.TryReceive(outside, out _), Is.False);
            Assert.That(archive.Reports.Count, Is.Zero);
            Assert.That(archive.Now, Is.Zero);
        }

        [Test]
        public void LegacyWorld_DisablesAcquisitionAndPreservesExistingSiteVisibility()
        {
            var archive = new KnowledgeArchive(null);
            Assert.That(archive.IsEnabled, Is.False);
            Assert.That(archive.HasSite("existing"), Is.True);
            Assert.That(archive.TryReceive(Report("disabled", "scout"), out _), Is.False);
            archive.Advance(2);
            var restored = new KnowledgeArchive(null);
            restored.Restore(JsonUtility.FromJson<KnowledgeCheckpoint>(JsonUtility.ToJson(archive.Capture())));
            Assert.That(restored.Now, Is.EqualTo(2));
            Assert.Throws<ArgumentException>(() => new KnowledgeArchive(World()).Restore(archive.Capture()));
        }
    }
}
