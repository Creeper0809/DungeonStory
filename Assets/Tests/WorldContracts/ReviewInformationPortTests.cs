using System.Collections.Generic;
using DungeonStory.World.Intelligence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ReviewInformationPortTests
    {
        private static HexWorld Region() => HexWorld.Generate(new HexWorldDefinition(3, 3, 1, "plain",
            new[] { new HexTerrain("plain", "Plain", 1, 1, true, 0xffffff) },
            new[] { new HexSiteRule("target", "Target", 3, 3, true) }), 4242);
        private static InformationOffice Create(HexWorld region)
        {
            var owner = new InformationOffice(() => true, (_, _) => { }, new Source());
            owner.Configure(region, new[] { new InformationMethod("method", "Gather", InformationChannel.Guest, 4, 0, 0, 3, 100) }, 0);
            return owner;
        }

        [Test]
        public void WorldInformationExposesCommandsAndQueriesWithoutExecutionOwnerCasts()
        {
            var world = HexCampaignTests.NewGame(111);
            IInformationOffice access = world.Information;
            Assert.That((object)access, Is.Not.InstanceOf<InformationOffice>());
            Assert.That((object)access, Is.Not.InstanceOf<IResidentStationWork>());
            Assert.That((object)access.Knowledge, Is.Not.InstanceOf<KnowledgeArchive>());
            Assert.That(access.Knowledge.IsEnabled, Is.True);
            Assert.That(access.Knowledge.IsKnown(world.Campaign.Region.Home), Is.True);
        }

        [Test]
        public void RequestAndCancelThroughPortReleaseTheActualWorkerClaim()
        {
            var owner = Create(Region()); IInformationOffice access = owner.Access;
            Assert.That(access.Methods.Count, Is.EqualTo(1));
            Assert.That(access.Offers("method").Count, Is.EqualTo(1));
            Assert.That(access.TryRequest("method", "contact", "raid", out var reason), Is.True, reason);
            Assert.That(access.IsInterviewing("contact"), Is.True);
            IResidentStationWork work = owner;
            Assert.That(work.TryClaimStation("worker", ResidentWorkKinds.Intelligence, _ => true), Is.True);
            work.ReportPresence("worker", "station", new CellCoord(0, 0)); owner.Advance(1);
            Assert.That(access.Requests[0].Progress, Is.EqualTo(.25));
            Assert.That(access.TryCancel(access.Requests[0].Id, out reason), Is.True, reason);
            Assert.That(access.Requests, Is.Empty);
            Assert.That(access.IsInterviewing("contact"), Is.False);
            Assert.That(work.TryGetAssignedStation("worker", out _), Is.False);
            Assert.That(access.Knowledge.Reports, Is.Empty);
            Assert.That(access.TryCancel(1, out _), Is.False);
        }

        [Test]
        public void ExistingAccessReadsRestoredArchiveAndCanCancelAndCompleteNewInquiry()
        {
            var region = Region(); var owner = Create(region);
            Assert.That(owner.Access.TryRequest("method", "contact", "raid", out var reason), Is.True, reason);
            owner.Advance(2);
            var saved = JsonUtility.FromJson<InformationCheckpoint>(JsonUtility.ToJson(owner.Capture()));
            var restored = Create(region); IInformationOffice access = restored.Access;
            restored.Restore(saved, region);
            Assert.That(access.Knowledge.Now, Is.EqualTo(2));
            Assert.That(access.Requests.Count, Is.EqualTo(1));
            Assert.That(access.TryCancel(access.Requests[0].Id, out reason), Is.True, reason);
            Assert.That(access.TryRequest("method", "contact", "raid", out reason), Is.True, reason);
            IResidentStationWork work = restored;
            Assert.That(work.TryClaimStation("worker", ResidentWorkKinds.Intelligence, _ => true), Is.True);
            work.ReportPresence("worker", "station", new CellCoord(0, 0));
            var query = access.Knowledge; restored.Advance(4);
            Assert.That(access.Requests, Is.Empty);
            Assert.That(query.Now, Is.EqualTo(6));
            Assert.That(query.Reports.Count, Is.EqualTo(1));
            Assert.That(query.TryReadForecast("raid", out var forecast), Is.True);
            Assert.That(forecast.Subject, Is.EqualTo("raid"));
            Assert.That((object)query, Is.Not.InstanceOf<KnowledgeArchive>());
        }

        private sealed class Source : IInformationSource
        {
            public InformationChannel Channel => InformationChannel.Guest;
            public IReadOnlyList<InformationOffer> Offers(InformationMethod method) =>
                new[] { new InformationOffer("contact", "Contact", "raid", "Raid") };
            public bool TryPrepare(InformationMethod method, string source, string subject, double now, out InformationBrief brief, out string reason)
            { brief = new InformationBrief("origin", subject, "Contact", "station", new HexCoord(0, 0), arrival: 30); reason = null; return true; }
            public bool IsAvailable(string source, string station) => true;
            public bool TryComplete(string source, string station, int price, out string reason) { reason = null; return true; }
        }
    }
}
