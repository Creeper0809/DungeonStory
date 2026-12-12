using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Intelligence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class PaidInformationWorkTests
    {
        private const string Method = "paid-inquiry", Contact = "broker", Alias = "broker-alias", OtherAlias = "broker-other-alias";
        private const string Station = "broker-desk", Worker = "information-worker", Subject = "raid";
        private const int Price = 7;

        [Test]
        public void PendingContactLocationStaysLiveWhilePaymentAndWorkWaitForMatchingPresence()
        {
            var source = new FakeSource(); var records = new List<string>();
            var office = Create(source, Region(), records);
            Request(office);
            Assert.That(office.TryReadApproach(Station, out var waiting), Is.True, "Unclaimed work must expose its real contact location.");
            Assert.That(waiting.Origin, Is.EqualTo(source.Cell));
            Assert.That(office.IsCurrent(waiting), Is.True);
            Assert.That(office.TryReadApproach("different-station", out _), Is.False);
            source.Cell = new CellCoord(7, 1);
            Assert.That(office.IsCurrent(waiting), Is.False);
            Assert.That(office.TryReadApproach(Station, out var moved), Is.True);
            Assert.That(moved.Origin, Is.EqualTo(source.Cell));
            Assert.That(office.IsCurrent(moved), Is.True);
            office.Advance(1);
            AssertPending(office, 0);
            Claim(office);
            office.Advance(1);
            AssertPending(office, 0);
            IResidentStationWork work = office;
            work.ReportPresence(Worker, "different-station", source.Cell);
            office.Advance(1);
            AssertPending(office, 0);
            work.ReportPresence(Worker, Station, null);
            office.Advance(1);
            AssertPending(office, 0);
            AssertUnpaid(office, source, records, 20);
            work.ReportPresence(Worker, Station, source.Cell);
            office.Advance(1);
            AssertPending(office, .25);
            AssertUnpaid(office, source, records, 20);
            source.Available = false;
            Assert.That(office.TryReadApproach(Station, out _), Is.False);
            Assert.That(office.IsCurrent(moved), Is.False);
            Assert.That(office.Requests.Count, Is.EqualTo(1));
        }

        [Test]
        public void PartialPaidWorkJsonNeedsRearrivalAndCompletesOnePaymentReportAndActivity()
        {
            var region = Region(); var source = new FakeSource(); var records = new List<string>();
            var original = Create(source, region, records);
            original.Advance(2);
            Request(original);
            Start(original, source);
            original.Advance(1);
            AssertPending(original, .25);
            var saved = Json(original.Capture());
            Assert.That(saved.sessions.Single().source, Is.EqualTo(Contact));
            AssertUnpaid(original, source, records, 20);
            var restored = Create(source, region, records);
            restored.Restore(saved, region);
            AssertPending(restored, .25);
            Assert.That(restored.Knowledge.Now, Is.EqualTo(3));
            IResidentStationWork work = restored;
            Assert.That(work.TryGetAssignedStation(Worker, out var assigned), Is.True);
            Assert.That(assigned, Is.EqualTo(Station));
            restored.Advance(2);
            AssertPending(restored, .25);
            AssertUnpaid(restored, source, records, 20);
            work.ReportPresence(Worker, Station, source.Cell);
            restored.Advance(3);
            AssertCompleted(restored, source, records);
            Assert.That(restored.Knowledge.Reports.Single().ObservedAt, Is.EqualTo(2));
            Assert.That(restored.Knowledge.Reports.Single().EarliestArrival, Is.EqualTo(27));
            Assert.That(restored.Knowledge.Reports.Single().LatestArrival, Is.EqualTo(33));
            Assert.That(restored.HoldsAssignment(Worker, null), Is.False);
            Assert.That(restored.TryReadApproach(Station, out _), Is.False);
            var completed = Create(source, region, records);
            completed.Restore(Json(restored.Capture()), region);
            completed.Advance(10);
            AssertCompleted(completed, source, records);
            Assert.That(completed.Access.TryRequest(Method, OtherAlias, Subject, out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            AssertCompleted(completed, source, records);
        }

        [Test]
        public void CancellationReleasesTheWorkerAndContactWithoutChargingOrReceivingEvidence()
        {
            var source = new FakeSource(); var records = new List<string>();
            var office = Create(source, Region(), records);
            Request(office); Start(office, source); office.Advance(1);
            AssertPending(office, .25);
            Assert.That(office.TryReadApproach(Station, out var before), Is.True);
            Assert.That(office.Access.TryCancel(office.Requests.Single().Id, out var reason), Is.True, reason);
            Assert.That(office.HoldsAssignment(Worker, null), Is.False);
            Assert.That(((IResidentStationWork)office).TryGetAssignedStation(Worker, out _), Is.False);
            Assert.That(office.IsCurrent(before), Is.False);
            office.Advance(10);
            Assert.That(office.Requests, Is.Empty);
            AssertUnpaid(office, source, records, 20);
            Request(office, OtherAlias);
            Claim(office);
            AssertUnpaid(office, source, records, 20);
        }

        [Test]
        public void DepartedContactStopsPartialPaidWorkAndReleasesTheClaimWithoutPaymentOrReport()
        {
            var source = new FakeSource(); var records = new List<string>();
            var office = Create(source, Region(), records);
            Request(office); Start(office, source); office.Advance(1);
            source.Available = false;
            office.Advance(10);
            AssertPending(office, .25);
            Assert.That(office.Requests.Single().Problem, Is.Not.Empty);
            Assert.That(office.Requests.Single().Worker, Is.Null);
            Assert.That(office.HoldsAssignment(Worker, null), Is.False);
            Assert.That(((IResidentStationWork)office).TryClaimStation("another-worker", ResidentWorkKinds.Intelligence, _ => true), Is.False);
            Assert.That(office.TryReadApproach(Station, out _), Is.False);
            AssertUnpaid(office, source, records, 20);
        }

        [Test]
        public void InsufficientBalanceAtCompletionKeepsTheCompletedWorkUnpaidAndUnreported()
        {
            var source = new FakeSource(); var records = new List<string>();
            var office = Create(source, Region(), records);
            Request(office); Start(office, source); office.Advance(1);
            source.Balance = Price - 1; // The producer's wallet can change while the conversation is running.
            office.Advance(3);
            AssertPending(office, 1);
            Assert.That(office.Requests.Single().Problem, Is.Not.Empty);
            Assert.That(office.HoldsAssignment(Worker, null), Is.False);
            AssertUnpaid(office, source, records, Price - 1);
            office.Advance(10);
            AssertUnpaid(office, source, records, Price - 1);
            Assert.That(office.Access.TryCancel(office.Requests.Single().Id, out var reason), Is.True, reason);
            AssertUnpaid(office, source, records, Price - 1);
        }

        [Test]
        public void AliasesNormalizeToOneContactBeforePendingAndCompletedDuplicateChecks()
        {
            var source = new FakeSource(); var records = new List<string>();
            var office = Create(source, Region(), records);
            Assert.That(office.Access.Offers(Method).Select(row => row.SourceId), Is.EquivalentTo(new[] { Alias, OtherAlias }));
            Request(office);
            long id = office.Requests.Single().Id;
            Assert.That(office.Capture().sessions.Single().source, Is.EqualTo(Contact));
            Assert.That(office.Access.TryRequest(Method, OtherAlias, "another-raid", out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(office.Access.TryRequest(Method, Contact, Subject, out reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(office.Requests.Single().Id, Is.EqualTo(id));
            AssertUnpaid(office, source, records, 20);
            Start(office, source); office.Advance(4);
            AssertCompleted(office, source, records);
            Assert.That(office.Access.TryRequest(Method, OtherAlias, Subject, out reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            AssertCompleted(office, source, records);
        }

        [Test]
        public void ReceiptCollisionsAndDuplicatePendingCheckpointsRejectWithoutReplacingTheLiveOffice()
        {
            var region = Region(); var source = new FakeSource(); var records = new List<string>();
            var office = Create(source, region, records);
            Request(office); Start(office, source); office.Advance(4);
            AssertCompleted(office, source, records);
            Request(office, OtherAlias, "another-raid"); Start(office, source); office.Advance(1);
            var valid = Json(office.Capture());
            long pendingId = office.Requests.Single().Id;
            var corruptions = new Action<InformationCheckpoint>[]
            {
                saved => saved.sessions[0].id = 1, // report:1 has already been paid and received.
                saved => saved.sessions = new[] { saved.sessions[0], saved.sessions[0] },
                saved =>
                {
                    var second = JsonUtility.FromJson<SavedInformationSession>(JsonUtility.ToJson(saved.sessions[0]));
                    second.id = ++saved.nextId;
                    saved.sessions = new[] { saved.sessions[0], second }; // Different IDs cannot own the same canonical contact.
                },
                saved => saved.knowledge.Reports = saved.knowledge.Reports.Concat(saved.knowledge.Reports).ToArray()
            };
            foreach (var corrupt in corruptions)
            {
                var invalid = Json(valid);
                corrupt(invalid);
                Assert.Throws<ArgumentException>(() => office.Restore(invalid, region));
                Assert.That(office.Requests.Single().Id, Is.EqualTo(pendingId));
                AssertPending(office, .25);
                Assert.That(office.HoldsAssignment(Worker, Station), Is.True);
                Assert.That(office.Knowledge.Reports.Count, Is.EqualTo(1));
                Assert.That(office.Knowledge.Now, Is.EqualTo(valid.knowledge.Now));
                Assert.That(source.Balance, Is.EqualTo(20 - Price));
                Assert.That(records.Count, Is.EqualTo(1));
            }
            office.Advance(3);
            Assert.That(office.Requests, Is.Empty);
            Assert.That(office.Knowledge.Reports.Count, Is.EqualTo(2));
            Assert.That(source.Balance, Is.EqualTo(20 - 2 * Price));
            Assert.That(records.Count, Is.EqualTo(2), "Rejected restore must preserve the original in-person work session.");
        }

        private static HexWorld Region() => HexWorld.Generate(new HexWorldDefinition(3, 3, 1, "plain",
            new[] { new HexTerrain("plain", "Plain", 1, 1, true, 0xffffff) },
            new[] { new HexSiteRule("target", "Target", 3, 3, true) }), 4242);
        private static InformationOffice Create(FakeSource source, HexWorld region, List<string> records)
        {
            var office = new InformationOffice(() => true, (worker, entry) => records.Add(worker + ":" + entry), source);
            office.Configure(region, new[] { new InformationMethod(Method, "Paid inquiry", InformationChannel.Purchase, 4, Price, 0, 3, 100) }, 0);
            return office;
        }
        private static void Request(InformationOffice office, string source = Alias, string subject = Subject) =>
            Assert.That(office.Access.TryRequest(Method, source, subject, out var reason), Is.True, reason);
        private static void Claim(InformationOffice office) => Assert.That(((IResidentStationWork)office)
            .TryClaimStation(Worker, ResidentWorkKinds.Intelligence, station => station == Station), Is.True);
        private static void Start(InformationOffice office, FakeSource source)
        {
            Claim(office);
            ((IResidentStationWork)office).ReportPresence(Worker, Station, source.Cell);
        }
        private static void AssertPending(InformationOffice office, double progress) =>
            Assert.That(office.Requests.Single().Progress, Is.EqualTo(progress));
        private static void AssertUnpaid(InformationOffice office, FakeSource source, List<string> records, int balance)
        {
            Assert.That(source.Balance, Is.EqualTo(balance));
            Assert.That(office.Knowledge.Reports, Is.Empty);
            Assert.That(records, Is.Empty);
        }
        private static void AssertCompleted(InformationOffice office, FakeSource source, List<string> records)
        {
            Assert.That(office.Requests, Is.Empty);
            Assert.That(source.Balance, Is.EqualTo(20 - Price));
            Assert.That(office.Knowledge.Reports.Count, Is.EqualTo(1));
            Assert.That(records.Count, Is.EqualTo(1));
            Assert.That(records.Single(), Does.StartWith(Worker + ":"));
        }
        private static InformationCheckpoint Json(InformationCheckpoint saved) =>
            JsonUtility.FromJson<InformationCheckpoint>(JsonUtility.ToJson(saved));

        // Contract producer only. The Office owns sessions, progress, claims and receipts.
        // These three inputs represent the external source's wallet, availability and current position.
        private sealed class FakeSource : IInformationSource, IInformationContactLocation
        {
            internal int Balance = 20;
            internal bool Available = true;
            internal CellCoord Cell = new(4, 0);
            public InformationChannel Channel => InformationChannel.Purchase;
            public IReadOnlyList<InformationOffer> Offers(InformationMethod method) => Array.AsReadOnly(new[]
            {
                new InformationOffer(Alias, "Broker", Subject, "Raid"),
                new InformationOffer(OtherAlias, "The same broker", Subject, "Raid")
            });
            public bool TryPrepare(InformationMethod method, string source, string subject, double now,
                out InformationBrief brief, out string reason)
            {
                brief = new InformationBrief("original-witness", subject, "Frozen broker observation", Station,
                    new HexCoord(0, 0), arrival: 30, sourceId: Contact);
                bool valid = Available && (source == Alias || source == OtherAlias || source == Contact)
                    && (subject == Subject || subject == "another-raid");
                reason = valid ? null : "The requested contact or subject is unavailable.";
                return valid;
            }
            public bool IsAvailable(string source, string station) => Available && source == Contact && station == Station;
            public bool TryComplete(string source, string station, int price, out string reason)
            {
                if (!IsAvailable(source, station)) { reason = "The contact has left."; return false; }
                if (price < 0 || Balance < price) { reason = "Insufficient balance."; return false; }
                Balance -= price;
                reason = null;
                return true;
            }
            public bool TryReadContactCell(string source, string station, out CellCoord cell)
            {
                cell = Cell;
                return IsAvailable(source, station);
            }
        }
    }
}
