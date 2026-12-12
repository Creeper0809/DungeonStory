using System;
using System.Collections.Generic;
using DungeonStory.World.Intelligence;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class PartySightingContractTests
    {
        private static HexWorld Map() => HexWorld.Generate(new HexWorldDefinition(3, 2, 1, "plain",
            new[] { new HexTerrain("plain", "평지", 1, 1, true, 0x669944) },
            new[] { new HexSiteRule("goal", "목표", 1, 2, true) }), 52);
        private static PartySighting Sighting(HexCoord cell, double observed, double expires) =>
            new("observed-party", "관측한 부대", "foreign", cell, observed, expires, true);

        [Test]
        public void LatestSightingReplacesPartyRejectsOlderReportAndPreservesReadOnlySnapshots()
        {
            var archive = new KnowledgeArchive(Map(), 0); archive.Advance(10);
            var firstCell = new HexCoord(1, 0); var lastCell = new HexCoord(2, 0);
            Assert.That(archive.TryObserveParty(Sighting(firstCell, 2, 12), out var reason), Is.True, reason);
            var snapshot = archive.KnownParties; long revision = archive.PartyRevision;
            Assert.That(snapshot.Count, Is.EqualTo(1));
            Assert.That(snapshot is PartySighting[], Is.False);
            var list = (IList<PartySighting>)snapshot;
            Assert.That(list.IsReadOnly, Is.True);
            Assert.Throws<NotSupportedException>(() => list[0] = Sighting(lastCell, 8, 20));
            Assert.That(archive.KnownParties[0].Cell, Is.EqualTo(firstCell));
            Assert.That(archive.TryObserveParty(Sighting(lastCell, 8, 20), out reason), Is.True, reason);
            Assert.That(archive.PartyRevision, Is.GreaterThan(revision));
            Assert.That(archive.KnownParties.Count, Is.EqualTo(1));
            Assert.That(archive.KnownParties[0].Cell, Is.EqualTo(lastCell));
            Assert.That(snapshot[0].Cell, Is.EqualTo(firstCell));
            var latestSnapshot = archive.KnownParties; revision = archive.PartyRevision;
            Assert.That(archive.TryObserveParty(Sighting(firstCell, 7, 20), out reason), Is.False);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            Assert.That(archive.PartyRevision, Is.EqualTo(revision));
            Assert.That(archive.KnownParties, Is.SameAs(latestSnapshot));
            Assert.That(archive.KnownParties[0].ObservedAt, Is.EqualTo(8));
        }

        [Test]
        public void TimeKeepsExpiredLastKnownCellWithoutInventingUnobservedParties()
        {
            var archive = new KnowledgeArchive(Map(), 0);
            Assert.That(archive.KnownParties, Is.Empty);
            var lastKnown = new HexCoord(2, 0);
            Assert.That(archive.TryObserveParty(Sighting(lastKnown, 0, 2), out var reason), Is.True, reason);
            var snapshot = archive.KnownParties; long revision = archive.PartyRevision;
            archive.Advance(30);
            Assert.That(archive.KnownParties, Is.SameAs(snapshot));
            Assert.That(archive.PartyRevision, Is.EqualTo(revision));
            Assert.That(archive.KnownParties.Count, Is.EqualTo(1));
            var observed = archive.KnownParties[0];
            Assert.That(observed.Party, Is.EqualTo("observed-party"));
            Assert.That(observed.Cell, Is.EqualTo(lastKnown));
            Assert.That(observed.ExpiresAt, Is.LessThanOrEqualTo(archive.Now));
            Assert.That(archive.IsKnown(lastKnown), Is.True);
            Assert.That(archive.IsKnown(new HexCoord(-2, 0)), Is.False);
        }

        [Test]
        public void JsonRoundtripAndVersionOneRestoreWorkAndInvalidPartiesRejectAtomically()
        {
            var map = Map(); var source = new KnowledgeArchive(map, 0); source.Advance(10);
            var cell = new HexCoord(2, 0);
            Assert.That(source.TryObserveParty(Sighting(cell, 8, 20), out var reason), Is.True, reason);
            var saved = JsonUtility.FromJson<KnowledgeCheckpoint>(JsonUtility.ToJson(source.Capture()));
            Assert.That(saved.Version, Is.EqualTo(2));
            var restored = new KnowledgeArchive(map, 0); restored.Restore(saved);
            Assert.That(restored.Now, Is.EqualTo(source.Now));
            Assert.That(restored.KnownParties.Count, Is.EqualTo(1));
            var party = restored.KnownParties[0];
            Assert.That(party.Party, Is.EqualTo("observed-party"));
            Assert.That(party.Label, Is.EqualTo("관측한 부대"));
            Assert.That(party.Faction, Is.EqualTo("foreign"));
            Assert.That(party.Cell, Is.EqualTo(cell));
            Assert.That(party.ObservedAt, Is.EqualTo(8));
            Assert.That(party.ExpiresAt, Is.EqualTo(20));
            Assert.That(party.Hostile, Is.True);
            var snapshot = restored.KnownParties; long revision = restored.Revision, partyRevision = restored.PartyRevision;
            var future = restored.Capture(); future.Parties[0].observedAt = future.Now + 1;
            Assert.Throws<ArgumentException>(() => restored.Restore(future));
            var unknown = restored.Capture(); unknown.Parties[0].q = -2; unknown.Parties[0].r = 0;
            Assert.That(map.TryGetCell(new HexCoord(-2, 0), out _), Is.True);
            Assert.That(restored.IsKnown(new HexCoord(-2, 0)), Is.False);
            Assert.Throws<ArgumentException>(() => restored.Restore(unknown));
            Assert.That(restored.KnownParties, Is.SameAs(snapshot));
            Assert.That(restored.Revision, Is.EqualTo(revision));
            Assert.That(restored.PartyRevision, Is.EqualTo(partyRevision));
            Assert.That(restored.Now, Is.EqualTo(10));
            Assert.That(restored.IsKnown(cell), Is.True);
            Assert.That(restored.IsKnown(new HexCoord(-2, 0)), Is.False);
            var legacy = source.Capture(); legacy.Version = 1; legacy.Parties = null;
            var restoredLegacy = new KnowledgeArchive(map, 0); restoredLegacy.Restore(legacy);
            Assert.That(restoredLegacy.KnownParties, Is.Empty);
            Assert.That(restoredLegacy.Now, Is.EqualTo(source.Now));
            Assert.That(restoredLegacy.IsKnown(cell), Is.True);
        }
    }
}
