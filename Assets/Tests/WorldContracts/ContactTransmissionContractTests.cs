using System;
using System.Collections.Generic;
using DungeonStory.World.Epidemiology;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ContactTransmissionContractTests
    {
        [Test]
        public void Window_AccruesDoseAndSamplesBeforeApplyingNewInfectors()
        {
            var world = new ContactWorld();
            world.Add("a", "home", 0, 0);
            world.Add("b", "home", 1, 0);
            world.Add("c", "home", 2, 0);
            world.Infectious.Add("a");
            var transmission = new ContactTransmission(world, 1);
            transmission.Tick(.4);
            Assert.That(world.Doses, Is.Empty);
            transmission.Tick(.6);
            Assert.That(world.Doses.Count, Is.EqualTo(1));
            Assert.That(world.Doses[0], Is.EqualTo(2).Within(1e-12));
            Assert.That(world.Targets[0], Is.EqualTo("b"));
            transmission.Tick(1);
            Assert.That(world.Targets, Does.Contain("c"));
        }

        [Test]
        public void Window_RejectsOtherSitesWallsAndOutOfRadiusAcrossNegativeBuckets()
        {
            var world = new ContactWorld();
            world.Add("a", "home", -1, 0);
            world.Add("near", "home", 0, 0);
            world.Add("far", "home", 2, 0);
            world.Add("wall", "home", -1, 1);
            world.Add("remote", "other", -1, 0);
            world.Infectious.Add("a");
            world.BlockedTarget = "wall";
            new ContactTransmission(world, 1, 1).Tick(1);
            Assert.That(world.Targets, Is.EqualTo(new[] { "near" }));
        }

        [Test]
        public void Flush_CommitsPartialWindowOnceAndResamplesNextTick()
        {
            var world = new ContactWorld();
            world.Add("a", "home", 0, 0);
            world.Add("b", "home", 1, 0);
            world.Infectious.Add("a");
            var transmission = new ContactTransmission(world, 1);
            transmission.Tick(.25);
            transmission.Flush();
            transmission.Flush();
            Assert.That(world.Doses, Is.EqualTo(new[] { .5 }));
            world.Infectious.Clear();
            transmission.Tick(10);
            Assert.That(world.Doses.Count, Is.EqualTo(1));
        }

        [Test]
        public void Application_RechecksLiveEligibilityAndLongTickDoesNotCatchUpSpread()
        {
            var world = new ContactWorld();
            world.Add("a", "home", 0, 0);
            world.Add("b", "home", 1, 0);
            world.Add("c", "home", 2, 0);
            world.Infectious.Add("a");
            var transmission = new ContactTransmission(world);
            transmission.Tick(10);
            Assert.That(world.Targets, Is.EqualTo(new[] { "b" }));
            Assert.That(world.Doses[0], Is.EqualTo(20));
            transmission.Tick(.25);
            world.RejectExposure = true;
            transmission.Flush();
            Assert.That(world.Doses.Count, Is.EqualTo(1));
        }

        [Test]
        public void InvalidInputs_AreRejectedBeforeExposure()
        {
            var world = new ContactWorld();
            Assert.Throws<ArgumentOutOfRangeException>(() => new ContactTransmission(world, double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => new InfectiousSource("p", double.PositiveInfinity, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ContactTransmission(world).Tick(-1));
            world.Add("a", "home", 0, 0);
            world.Add("a", "home", 1, 0);
            Assert.Throws<InvalidOperationException>(() => new ContactTransmission(world).Tick(1));
            Assert.That(world.Doses, Is.Empty);
        }

        private sealed class ContactWorld : ITransmissionWorld
        {
            internal readonly List<TransmissionParticipant> Participants = new List<TransmissionParticipant>();
            internal readonly HashSet<string> Infectious = new HashSet<string>();
            internal readonly List<double> Doses = new List<double>();
            internal readonly List<string> Targets = new List<string>();
            internal string BlockedTarget;
            internal bool RejectExposure;
            internal void Add(string id, string site, int x, int y) => Participants.Add(new TransmissionParticipant(id, site, new CellCoord(x, y)));
            public void CollectParticipants(List<TransmissionParticipant> destination) => destination.AddRange(Participants);
            public void CollectInfectiousSources(string characterId, List<InfectiousSource> destination)
            {
                if (Infectious.Contains(characterId)) destination.Add(new InfectiousSource("pathogen", 2, 1));
            }
            public bool HasLineOfContact(TransmissionParticipant source, TransmissionParticipant target) => target.CharacterId != BlockedTarget;
            public bool TryApplyExposure(string sourceCharacterId, string targetCharacterId, string pathogenId, double dose)
            {
                if (RejectExposure) return false;
                Doses.Add(dose);
                Targets.Add(targetCharacterId);
                Infectious.Add(targetCharacterId);
                return true;
            }
        }
    }
}
