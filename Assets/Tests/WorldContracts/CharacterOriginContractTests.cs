using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class CharacterOriginContractTests
    {
        private const string Skill = "proficiency:construction-engineering";
        private const string Resident = "origin-resident";

        private static GridWorld CreateWorld()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            return catalog.CreateWorld(8, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
        }

        private static void Add(GridWorld world, CharacterOriginProfile origin)
        {
            Assert.That(world.Construction.Workforce.TryAdd(Resident, new CellCoord(1, 0), 4, origin: origin), Is.True);
            Assert.That(world.Residents.TryEnroll(Resident, origin.Seed), Is.True);
        }

        [Test]
        public static void SameOriginPreservesCreationValuesAndCheckpoint()
        {
            var origin = new CharacterOriginProfile(7291, new[] { new InitialProficiency(Skill, 147.5) });
            var first = CreateWorld();
            var second = CreateWorld();
            Add(first, origin);
            Add(second, origin);
            Assert.That(first.Bodies.TryReadSex(Resident, out var firstSex), Is.True);
            Assert.That(second.Bodies.TryReadSex(Resident, out var secondSex), Is.True);
            Assert.That(secondSex, Is.EqualTo(firstSex));
            Assert.That(first.TryReadProficiency(Resident, Skill, out var xp), Is.True);
            Assert.That(xp, Is.EqualTo(147.5));
            Assert.That(second.TryReadProficiency(Resident, Skill, out xp), Is.True);
            Assert.That(xp, Is.EqualTo(147.5));
            var traits = first.Residents.GetTraits(Resident);
            var otherTraits = second.Residents.GetTraits(Resident);
            Assert.That(otherTraits.Count, Is.EqualTo(traits.Count));
            for (int i = 0; i < traits.Count; i++) Assert.That(otherTraits[i].Id, Is.EqualTo(traits[i].Id));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(GridWorldPersistence.CaptureForSceneReload(first), first,
                out var restored, out var reason), Is.True, reason);
            Assert.That(restored.TryReadProficiency(Resident, Skill, out xp), Is.True);
            Assert.That(xp, Is.EqualTo(147.5));
            Assert.That(restored.Bodies.TryReadSex(Resident, out var restoredSex), Is.True);
            Assert.That(restoredSex, Is.EqualTo(firstSex));
            Assert.That(restored.Residents.GetTraits(Resident).Count, Is.EqualTo(traits.Count));
            for (int i = 0; i < traits.Count; i++) Assert.That(restored.Residents.GetTraits(Resident)[i].Id, Is.EqualTo(traits[i].Id));
        }

        [Test]
        public static void UnknownSkillRejectsBeforeCreatingActorOrWorker()
        {
            var world = CreateWorld();
            var invalid = new CharacterOriginProfile(1, new[] { new InitialProficiency("proficiency:missing-origin-skill", 1) });
            Assert.That(world.Construction.Workforce.TryAdd(Resident, new CellCoord(1, 0), 4, origin: invalid), Is.False);
            Assert.That(world.TryReadActorCell(Resident, out _), Is.False);
            Assert.That(world.Construction.Workforce.TryReadWorker(Resident, out _), Is.False);
            Add(world, new CharacterOriginProfile(1, Array.Empty<InitialProficiency>()));
        }

        [Test]
        public static void OriginOwnsItsInputAndRejectsInvalidEntries()
        {
            var input = new[] { new InitialProficiency(Skill, 400) };
            var origin = new CharacterOriginProfile(4, input);
            input[0] = new InitialProficiency(Skill, 1);
            Assert.That(origin.Proficiencies[0].Experience, Is.EqualTo(400));
            Assert.That(origin.Proficiencies, Is.Not.InstanceOf<InitialProficiency[]>());
            Assert.Throws<NotSupportedException>(() => ((IList<InitialProficiency>)origin.Proficiencies)[0] = input[0]);
            Assert.Throws<ArgumentException>(() => new CharacterOriginProfile(4, new[] { default(InitialProficiency) }));
            Assert.Throws<ArgumentException>(() => new CharacterOriginProfile(4, new[] { input[0], input[0] }));
            Assert.Throws<ArgumentOutOfRangeException>(() => new InitialProficiency(Skill, double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => new InitialProficiency(Skill, 3061));
        }
    }
}
