using System;
using System.Collections.Generic;
using DungeonStory.World.Intelligence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class InformationOfficeTests
    {
        public static void Verify()
        {
            QueuedInquiryRequiresClaimAndActualPresence();
            OneContactAndWorkerCannotBeClaimedTwice();
            CancelReleasesClaimWithoutReceivingAReport();
            DepartedContactStopsProgressAndReleasesWorker();
            PurchaseFailureAndRetryChargeOnlyOnce();
            PendingJsonRoundtripPreservesFrozenEvidenceAndDoesNotDuplicate();
            EditGateRejectsRequestsAndCancellation();
            BetterReportFromSameOriginRefinesWithoutInventingAnIndependentSource();
        }
        private static HexWorld Region() => HexWorld.Generate(new HexWorldDefinition(3, 3, 1, "plain",
            new[] { new HexTerrain("plain", "Plain", 1, 1, true, 0xffffff) },
            new[] { new HexSiteRule("target", "Target", 3, 3, true) }), 4242);
        private static InformationMethod Method(InformationChannel channel = InformationChannel.Guest) =>
            new InformationMethod("method", "Gather", channel, channel == InformationChannel.Purchase ? 0 : 4,
                channel == InformationChannel.Purchase ? 7 : 0, 0, 3, 100);
        private static InformationOffice Create(FakeSource source, HexWorld region,
            Action<string, string> record = null, Func<bool> canEdit = null)
        {
            var office = new InformationOffice(canEdit ?? (() => true), record ?? ((_, _) => { }), source);
            office.Configure(region, new[] { Method(source.Channel) }, 0); return office;
        }
        private static bool Claim(IResidentStationWork work, string worker) =>
            work.TryClaimStation(worker, ResidentWorkKinds.Intelligence, station => station == "contact-station");

        [Test]
        public static void ResumeTokenRetainsSessionAndRejectsReplacementRequest()
        {
            var office = Create(new FakeSource(), Region());
            IResidentStationWork work = office;
            IResidentResumableStationWork resumable = office;
            Assert.That(office.TryRequest("method", "contact", "raid", out _), Is.True);
            Assert.That(Claim(work, "one"), Is.True);
            work.ReportPresence("one", "contact-station", new CellCoord(0, 0)); office.Advance(1);
            Assert.That(resumable.TryCaptureWork("one", out var token), Is.True);
            work.ReleaseStationClaim("one");
            Assert.That(Claim(work, "two"), Is.True);
            Assert.That(resumable.HasWork("one", token), Is.True);
            Assert.That(resumable.TryResumeWork("one", token, _ => true), Is.False);
            work.ReleaseStationClaim("two");
            Assert.That(resumable.TryResumeWork("one", token, _ => true), Is.True);
            Assert.That(office.Requests[0].Progress, Is.EqualTo(.25));
            work.ReleaseStationClaim("one");
            var restored = Create(new FakeSource(), Region());
            restored.Restore(office.Capture(), Region());
            Assert.That(((IResidentResumableStationWork)restored).HasWork("one", token), Is.True);
            Assert.That(((IResidentResumableStationWork)restored).TryResumeWork("one", token, _ => true), Is.True);
            Assert.That(office.TryCancel(office.Requests[0].Id, out _), Is.True);
            Assert.That(office.TryRequest("method", "contact", "raid", out _), Is.True);
            Assert.That(resumable.HasWork("one", token), Is.False);
            Assert.That(resumable.TryResumeWork("one", token, _ => true), Is.False);
        }

        [Test]
        public static void QueuedInquiryRequiresClaimAndActualPresence()
        {
            var records = new List<string>(); var source = new FakeSource();
            var office = Create(source, Region(), (worker, entry) => records.Add(worker + ":" + entry));
            IResidentStationWork work = office;
            Assert.That(office.TryRequest("method", "contact", "raid", out _), Is.True);
            office.Advance(2);
            Assert.That(office.Requests[0].Progress, Is.Zero);
            Assert.That(Claim(work, "resident"), Is.True);
            office.Advance(2);
            Assert.That(office.Requests[0].Progress, Is.Zero);
            work.ReportPresence("resident", "different-station", new CellCoord(0, 0));
            office.Advance(1);
            Assert.That(office.Requests[0].Progress, Is.Zero);
            work.ReportPresence("resident", "contact-station", new CellCoord(0, 0));
            office.Advance(2);
            Assert.That(office.Requests[0].Progress, Is.EqualTo(.5));
            work.ReportPresence("resident", "contact-station", null);
            office.Advance(1);
            Assert.That(office.Requests[0].Progress, Is.EqualTo(.5));
            work.ReportPresence("resident", "contact-station", new CellCoord(0, 0));
            office.Advance(2);
            Assert.That(office.Requests.Count, Is.Zero);
            Assert.That(office.Knowledge.Reports.Count, Is.EqualTo(1));
            Assert.That(records.Count, Is.EqualTo(1));
            Assert.That(records[0], Does.StartWith("resident:"));
            Assert.That(office.HoldsAssignment("resident", null), Is.False);
        }

        [Test]
        public static void OneContactAndWorkerCannotBeClaimedTwice()
        {
            var office = Create(new FakeSource(), Region()); IResidentStationWork work = office;
            Assert.That(office.TryRequest("method", "contact", "raid", out _), Is.True);
            Assert.That(office.TryRequest("method", "contact", "other", out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(Claim(work, "one"), Is.True);
            Assert.That(Claim(work, "two"), Is.False);
            Assert.That(Claim(work, "one"), Is.False);
            Assert.That(work.TryGetAssignedStation("one", out var station), Is.True);
            Assert.That(station, Is.EqualTo("contact-station"));
            Assert.That(work.TryGetCommittedWorkKind("one", out var kind), Is.True);
            Assert.That(kind, Is.EqualTo(ResidentWorkKinds.Intelligence));
            Assert.That(office.Requests.Count, Is.EqualTo(1));
        }

        [Test]
        public static void CancelReleasesClaimWithoutReceivingAReport()
        {
            var records = new List<string>(); var office = Create(new FakeSource(), Region(), (worker, entry) => records.Add(entry));
            IResidentStationWork work = office;
            office.TryRequest("method", "contact", "raid", out _); Claim(work, "one");
            work.ReportPresence("one", "contact-station", new CellCoord(0, 0)); office.Advance(1);
            long id = office.Requests[0].Id;
            Assert.That(office.TryCancel(id, out _), Is.True);
            Assert.That(office.HoldsAssignment("one", null), Is.False);
            Assert.That(work.TryGetAssignedStation("one", out _), Is.False);
            office.Advance(20);
            Assert.That(office.Knowledge.Reports.Count, Is.Zero);
            Assert.That(records.Count, Is.Zero);
            Assert.That(office.TryRequest("method", "contact", "raid", out _), Is.True);
            Assert.That(Claim(work, "two"), Is.True);
        }

        [Test]
        public static void DepartedContactStopsProgressAndReleasesWorker()
        {
            var source = new FakeSource(); var office = Create(source, Region()); IResidentStationWork work = office;
            office.TryRequest("method", "contact", "raid", out _); Claim(work, "one");
            work.ReportPresence("one", "contact-station", new CellCoord(0, 0)); office.Advance(1);
            source.Available = false; office.Advance(20);
            Assert.That(office.Requests[0].Progress, Is.EqualTo(.25));
            Assert.That(office.Requests[0].Problem, Is.Not.Empty);
            Assert.That(office.HoldsAssignment("one", null), Is.False);
            Assert.That(Claim(work, "two"), Is.False);
            Assert.That(office.Knowledge.Reports.Count, Is.Zero);
        }

        [Test]
        public static void PurchaseFailureAndRetryChargeOnlyOnce()
        {
            var source = new FakeSource(InformationChannel.Purchase) { CanPay = false };
            var office = Create(source, Region());
            Assert.That(office.TryRequest("method", "contact", "raid", out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(source.TotalPaid, Is.Zero);
            Assert.That(office.Knowledge.Reports.Count, Is.Zero);
            source.CanPay = true;
            Assert.That(office.TryRequest("method", "contact", "raid", out _), Is.True);
            Assert.That(source.TotalPaid, Is.EqualTo(7));
            Assert.That(source.SuccessfulPayments, Is.EqualTo(1));
            Assert.That(office.Knowledge.Reports.Count, Is.EqualTo(1));
            Assert.That(office.TryRequest("method", "contact", "raid", out _), Is.False);
            office.Advance(5);
            Assert.That(source.TotalPaid, Is.EqualTo(7));
            Assert.That(source.SuccessfulPayments, Is.EqualTo(1));
            Assert.That(office.Knowledge.Reports.Count, Is.EqualTo(1));
        }

        [Test]
        public static void PendingJsonRoundtripPreservesFrozenEvidenceAndDoesNotDuplicate()
        {
            var region = Region(); var source = new FakeSource(); var original = Create(source, region);
            original.Advance(2);
            Assert.That(original.TryRequest("method", "contact", "raid", out _), Is.True);
            IResidentStationWork work = original; Claim(work, "one");
            work.ReportPresence("one", "contact-station", new CellCoord(0, 0)); original.Advance(1);
            string json = JsonUtility.ToJson(original.Capture());
            source.Arrival = 90;
            var records = new List<string>(); var restored = Create(source, region, (worker, entry) => records.Add(entry));
            restored.Restore(JsonUtility.FromJson<InformationCheckpoint>(json), region);
            Assert.That(source.Preparations, Is.EqualTo(1));
            Assert.That(restored.Requests[0].Progress, Is.EqualTo(.25));
            Assert.That(restored.Knowledge.Now, Is.EqualTo(3));
            restored.Advance(1);
            Assert.That(restored.Requests[0].Progress, Is.EqualTo(.25));
            IResidentStationWork restoredWork = restored;
            restoredWork.ReportPresence("one", "contact-station", new CellCoord(0, 0)); restored.Advance(3);
            Assert.That(restored.Requests.Count, Is.Zero);
            Assert.That(restored.Knowledge.Reports.Count, Is.EqualTo(1));
            var report = restored.Knowledge.Reports[0];
            Assert.That(report.ObservedAt, Is.EqualTo(2));
            Assert.That(report.EarliestArrival, Is.EqualTo(27));
            Assert.That(report.LatestArrival, Is.EqualTo(33));
            Assert.That(records.Count, Is.EqualTo(1));
            restored.Advance(10);
            Assert.That(restored.Knowledge.Reports.Count, Is.EqualTo(1));
            Assert.That(records.Count, Is.EqualTo(1));
            var completed = Create(source, region);
            completed.Restore(JsonUtility.FromJson<InformationCheckpoint>(JsonUtility.ToJson(restored.Capture())), region);
            completed.Advance(10);
            Assert.That(completed.Knowledge.Reports.Count, Is.EqualTo(1));
            Assert.That(completed.TryRequest("method", "contact", "raid", out _), Is.False);
            Assert.That(source.Preparations, Is.EqualTo(2));
        }

        [Test]
        public static void EditGateRejectsRequestsAndCancellation()
        {
            bool allowed = false; var source = new FakeSource(); var office = Create(source, Region(), canEdit: () => allowed);
            Assert.That(office.TryRequest("method", "contact", "raid", out _), Is.False);
            Assert.That(source.Preparations, Is.Zero);
            allowed = true; Assert.That(office.TryRequest("method", "contact", "raid", out _), Is.True);
            long id = office.Requests[0].Id; allowed = false;
            Assert.That(office.TryCancel(id, out _), Is.False);
            Assert.That(office.Requests.Count, Is.EqualTo(1));
            allowed = true; Assert.That(office.TryCancel(id, out _), Is.True);
            Assert.That(office.Knowledge.Reports.Count, Is.Zero);
        }

        [Test]
        public static void BetterReportFromSameOriginRefinesWithoutInventingAnIndependentSource()
        {
            var source=new FakeSource();
            var office=new InformationOffice(()=>true,(_,_)=>{},source);
            office.Configure(Region(),new[]{
                new InformationMethod("coarse","Coarse",InformationChannel.Guest,4,0,0,10,60),
                new InformationMethod("precise","Precise",InformationChannel.Guest,4,0,0,2,60)});
            var work=(IResidentStationWork)office;
            foreach(var method in new[]{"coarse","precise"})
            {
                Assert.That(office.TryRequest(method,"contact","raid",out var reason),Is.True,reason);
                Assert.That(work.TryClaimStation("resident",ResidentWorkKinds.Intelligence,_=>true),Is.True);
                work.ReportPresence("resident","contact-station",new CellCoord(0,0)); office.Advance(4);
            }
            Assert.That(office.Knowledge.TryReadForecast("raid",out var forecast),Is.True);
            Assert.That(forecast.IndependentSources,Is.EqualTo(1));
            Assert.That(forecast.LatestArrival-forecast.EarliestArrival,Is.EqualTo(4));
            Assert.That(office.TryRequest("precise","contact","raid",out _),Is.False);
            Assert.That(office.Knowledge.Reports.Count,Is.EqualTo(2));
        }
        private sealed class FakeSource : IInformationSource
        {
            public InformationChannel Channel { get; }
            internal bool Available = true, CanPay = true;
            internal double Arrival = 30;
            internal int Preparations, SuccessfulPayments, TotalPaid;
            internal FakeSource(InformationChannel channel = InformationChannel.Guest) { Channel = channel; }
            public IReadOnlyList<InformationOffer> Offers(InformationMethod method) =>
                new[] { new InformationOffer("contact", "Contact", "raid", "Raid") };
            public bool TryPrepare(InformationMethod method, string source, string subject, double now,
                out InformationBrief brief, out string reason)
            {
                Preparations++;
                brief = new InformationBrief("original-observer", subject, "Frozen observation", "contact-station",
                    new HexCoord(0, 0), arrival: Arrival);
                reason = Available ? null : "Contact departed."; return Available;
            }
            public bool IsAvailable(string source, string station) => Available && station == "contact-station";
            public bool TryComplete(string source, string station, int price, out string reason)
            {
                reason = CanPay ? null : "Insufficient funds.";
                if (!CanPay) return false;
                SuccessfulPayments++; TotalPaid += price; return true;
            }
        }
    }
}
