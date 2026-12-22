using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Construction;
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
        public static void ProficiencyLevelsFollowPracticeMilestones()
        {
            void Check(double xp, int level, ProficiencyTier tier, double? next)
            {
                var progress = new ProficiencyProgress(xp);
                Assert.That(progress.Level, Is.EqualTo(level), "Level at " + xp);
                Assert.That(progress.Tier, Is.EqualTo(tier), "Tier at " + xp);
                Assert.That(progress.NextLevelExperience, Is.EqualTo(next), "Next level at " + xp);
            }

            Check(0, 0, ProficiencyTier.Novice, 20);
            Check(.08, 0, ProficiencyTier.Novice, 20);
            Check(99.99, 4, ProficiencyTier.Novice, 100);
            Check(100, 5, ProficiencyTier.Apprentice, 160);
            Check(342, 9, ProficiencyTier.Apprentice, 400);
            Check(400, 10, ProficiencyTier.Skilled, 560);
            Check(1200, 15, ProficiencyTier.Expert, 1650);
            Check(2999.9, 18, ProficiencyTier.Expert, 3000);
            Check(3000, 19, ProficiencyTier.Master, 3060);
            Check(3060, 20, ProficiencyTier.Master, null);
            foreach (var invalid in new[] { -.01, 3060.01, double.NaN, double.PositiveInfinity })
                Assert.Throws<ArgumentOutOfRangeException>(() => new ProficiencyProgress(invalid));
        }

        [Test]
        public static void StartingConditionsAndProsthesisSurviveReload()
        {
            var slots = new[] { "torso", "eye-left", "eye-right", "hand-left", "leg-left", "leg-right" };
            BodyPlan Plan(string illness, params string[] sites) => new BodyPlan("person", slots, slots,
                new[] { -1, 0, 0, 0, 0, 0 }, new[] { 10d, 6d, 6d, 12d, 10d, 10d },
                new[] { "walk", "vision", "grip" }, new[] { 2d, 2d, 1d },
                new[] { new[] { 0d, 0d, 0d }, new[] { 0d, 1d, 0d }, new[] { 0d, 1d, 0d },
                    new[] { 0d, 0d, 1d }, new[] { 1d, 0d, 0d }, new[] { 1d, 0d, 0d } },
                physiology: new BodyPhysiologyRule(new[] { "walk" }, .16, .005, .25, .4, .45, .6, .1, .3),
                illnesses: new[] {
                    WoundIllnessRule.FromCondition("joint", "관절 질환", "walk", 60, .85, chronic: true),
                    WoundIllnessRule.FromCondition("blind", "실명", "vision", 60, 0, chronic: true, local: true) },
                implants: new[] { new BodyImplantRule("work-hand", "의수", new[] { "hand-left" }, true, "grip", .8) },
                illnessSites: new[] { (illness, sites) });
            Assert.Throws<ArgumentException>(() => Plan("joint", "leg-left", "leg-left"));
            Assert.Throws<ArgumentException>(() => Plan("joint", "unknown"));
            Assert.Throws<ArgumentException>(() => Plan("blind", "eye-right"));
            Assert.Throws<ArgumentException>(() => Plan("unknown", "leg-left"));
            var plan = Plan("joint", "leg-left", "leg-right");
            var people = new ActorPopulation();
            people.ConfigureBodies(new[] { plan }, "person", "walk");
            CharacterOriginProfile Origin(params InitialHealthCondition[] states) =>
                new CharacterOriginProfile(1, Array.Empty<InitialProficiency>(), startingHealth: states);
            var joint = new InitialHealthCondition("joint");
            var blind = new InitialHealthCondition("blind", "eye-left");
            var hand = new InitialHealthCondition("work-hand", "hand-left", true);
            Assert.Throws<ArgumentException>(() => Origin(blind, new InitialHealthCondition("blind", "eye-right")));
            Assert.Throws<ArgumentException>(() => Origin(blind, new InitialHealthCondition("work-hand", "eye-left", true)));
            foreach (var invalid in new[] { new InitialHealthCondition("unknown"), new InitialHealthCondition("blind"),
                new InitialHealthCondition("blind", "hand-left"), new InitialHealthCondition("work-hand", "eye-right", true) })
            {
                Assert.That(people.TrySpawn(Resident, default, null, out _, Origin(joint, invalid)), Is.False);
                Assert.That(people.TryFind(Resident, out _), Is.False);
            }

            void Check(ActorPopulation population, WorldActor person)
            {
                Assert.That(person.TryReadCapacity("walk", out var walk), Is.True);
                Assert.That(walk, Is.EqualTo(.85).Within(1e-10));
                Assert.That(person.TryReadCapacity("vision", out var vision), Is.True);
                Assert.That(vision, Is.EqualTo(.5).Within(1e-10));
                Assert.That(person.TryReadCapacity("grip", out var grip), Is.True);
                Assert.That(grip, Is.EqualTo(.8).Within(1e-10));
                Assert.That(population.Bodies.TryReadPart(Resident, "hand-left", out var part), Is.True);
                Assert.That(part.ImplantId, Is.EqualTo("work-hand"));
                Assert.That(part.Missing, Is.False);
                var body = person.CaptureBody();
                Assert.That(body.bloodLoss, Is.Zero);
                Assert.That(body.illnesses.Select(i => i.id), Is.EquivalentTo(new[] { "joint", "blind" }));
                Assert.That(body.illnesses.Single(i => i.id == "blind").slot, Is.EqualTo("eye-left"));
                Assert.That(body.illnesses.Single(i => i.id == "joint").slot, Is.Null.Or.Empty);
                Assert.That(population.Bodies.GetIllnessCount(Resident), Is.EqualTo(2));
                for (int i = 0; i < 2; ++i)
                {
                    Assert.That(population.Bodies.TryReadIllness(Resident, i, out var state), Is.True);
                    Assert.That(state.SymptomSlots.ToArray(), Is.EqualTo(state.Id == "joint"
                        ? new[] { "leg-left", "leg-right" } : new[] { "eye-left" }));
                }
                Assert.That(body.illnesses.All(i => i.active && i.progress == 0), Is.True);
            }
            Assert.That(people.TrySpawn(Resident, default, null, out var actor, Origin(joint, blind, hand)), Is.True);
            Check(people, actor);
            people.AdvancePhysiology(120);
            var restored = new ActorPopulation();
            people.CopyDefinitionsTo(restored);
            var corrupt = actor.CaptureBody();
            corrupt.illnesses.Single(i => i.id == "blind").slot = "torso";
            Assert.Throws<ArgumentException>(() => restored.TryRestore(Resident, default, corrupt, true, out _));
            Assert.That(restored.TryFind(Resident, out _), Is.False);
            Assert.That(restored.TryRestore(Resident, default, actor.CaptureBody(), true, out var resumed), Is.True);
            Check(restored, resumed);
        }

        [Test]
        public static void AgeScalesNewPracticeAndPreservesInitialExperience()
        {
            foreach (var (years, rate) in new[] { (8d, 1d), (18d, 1.30), (21.5, 1.225), (25d, 1.15),
                (30d, 1.075), (35d, 1d), (45d, .90), (55d, .80), (65d, .70), (80d, .70) })
                Assert.That(BodyAgingRule.LearningMultiplier(years), Is.EqualTo(rate).Within(1e-12), years.ToString());
            foreach (double invalid in new[] { -1, double.NaN, double.PositiveInfinity })
                Assert.Throws<ArgumentOutOfRangeException>(() => BodyAgingRule.LearningMultiplier(invalid));

            var aging = new BodyAgingRule(18, 10, new[] { 0d, 35d }, new[] { "early", "later" },
                new[] { new[] { 1d }, new[] { 1d } });
            var chronic = WoundIllnessRule.FromCondition("joint", "관절 질환", "walk", 60, .85, chronic: true);
            var plan = new BodyPlan("person", new[] { "leg" }, new[] { "leg" }, new[] { -1 }, new[] { 10d },
                new[] { "walk" }, new[] { 1d }, new[] { new[] { 1d } }, aging: aging, illnesses: new[] { chronic });
            var people = new ActorPopulation();
            people.ConfigureBodies(new[] { plan }, "person", "walk");
            new ActorPerformance(people).Configure(new Dictionary<string, CharacterPerformance>(), new[] { Skill }, null);
            var initial = new[] { new InitialProficiency(Skill, 147.5) };
            var invalidOrigin = new CharacterOriginProfile(1, initial, startingAge: 30, startingIllness: "missing");
            Assert.That(people.TrySpawn(Resident, default, null, out _, invalidOrigin), Is.False);
            Assert.That(people.TryFind(Resident, out _), Is.False);
            Assert.That(people.CapturePractice(), Is.Empty);

            var origin = new CharacterOriginProfile(1, initial, startingAge: 30, startingIllness: "joint");
            Assert.That(people.TrySpawn(Resident, default, null, out var actor, origin), Is.True);
            Assert.That(actor.TryReadCapacity("walk", out var walking), Is.True);
            Assert.That(walking, Is.EqualTo(.85).Within(1e-10));
            void Check(WorldActor who, double expected)
            {
                Assert.That(who.TryReadProficiency(Skill, out var xp), Is.True);
                Assert.That(xp, Is.EqualTo(expected).Within(1e-10));
            }
            Check(actor, 147.5);
            Assert.That(people.CreditCompletedWork(Resident, Skill, 12.5), Is.True);
            Check(actor, 147.5 + 1.075);
            people.AdvancePhysiology(100);
            Assert.That(people.Bodies.TryReadAge(Resident, out var age), Is.True);
            Assert.That(age.Years, Is.EqualTo(40));
            Assert.That(age.Stage, Is.EqualTo("later"));
            actor.LearnProficiency(Skill, 2, 200);
            Check(actor, 147.5 + 1.075 + 2 * .95);

            var restored = new ActorPopulation();
            people.CopyDefinitionsTo(restored);
            var finish = restored.PreparePracticeRestore(people.CapturePractice());
            var invalidSave = actor.CaptureBody();
            invalidSave.illnesses.Single().progress = 1;
            Assert.Throws<ArgumentException>(() => restored.TryRestore(Resident, default, invalidSave, true, out _));
            Assert.That(restored.TryFind(Resident, out _), Is.False);
            Assert.That(restored.TryRestore(Resident, default, actor.CaptureBody(), true, out var resumed), Is.True);
            finish();
            Assert.That(restored.Bodies.TryReadIllness(Resident, 0, out var illness), Is.True);
            Assert.That(illness.Id, Is.EqualTo("joint"));
            Assert.That(illness.Active, Is.True);
            Assert.That(illness.Progress, Is.Zero);
            Check(resumed, 147.5 + 1.075 + 2 * .95);
            Assert.That(restored.CreditCompletedWork(Resident, Skill, 12.5), Is.True);
            Check(resumed, 147.5 + 1.075 + 3 * .95);
            resumed.LearnProficiency(Skill, 4, 152);
            Check(resumed, 152);

            var ageless = new ActorPopulation();
            new ActorPerformance(ageless).Configure(new Dictionary<string, CharacterPerformance>(), new[] { Skill }, null);
            Assert.That(ageless.TrySpawn(Resident, default, null, out _,
                new CharacterOriginProfile(1, initial, startingAge: 30)), Is.False);
            Assert.That(ageless.TrySpawn(Resident, default, null, out var plain), Is.True);
            Assert.That(ageless.CreditCompletedWork(Resident, Skill, 12.5), Is.True);
            Check(plain, 1);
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

        // Exercise the configured demo pool without adding test actors to the running game.
        public static void CheckStartingTraitRolls(GridWorld world)
        {
            GridWorld Restore(GridWorldSaveData checkpoint)
            {
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, world, out var copy, out var reason),
                    Is.True, reason);
                return copy;
            }

            var original = GridWorldPersistence.CaptureForSceneReload(world);
            var first = Restore(original);
            var repeat = Restore(original);
            var spawn = first.Construction.Workforce.WorkerSnapshots[0].Cell;
            var axes = new Dictionary<string, double>();
            var signs = new HashSet<(string axis, int sign)>();
            var personalities = new int[3];
            var visible = new int[4];
            string[] Check(string id)
            {
                var traits = first.Residents.GetTraits(id);
                var ids = traits.Select(t => t.Id).ToArray();
                Assert.That(ids, Is.Unique, id);
                Assert.That(ids, Does.Not.Contain("trait:modular:gloomy"), id);
                Assert.That(ids.Count(x => x == "trait:modular:fragile-nerves" || x == "trait:modular:steel-nerves" ||
                    x == "trait:rare:unbreakable-will"), Is.LessThanOrEqualTo(1), id);
                Assert.That(ids.Count(x => x == "trait:modular:day-crafter" || x == "trait:modular:night-crafter"),
                    Is.LessThanOrEqualTo(1), id);
                Assert.That(ids.Count(x => x == "trait:same-sex-romance" || x == "trait:bisexual-romance"),
                    Is.LessThanOrEqualTo(1), id);

                var direct = traits.SelectMany(t => t.PersonalityAxes).ToArray();
                Assert.That(direct, Is.Unique, id);
                Assert.That(first.Residents.CopyPersonalityAxes(id, axes), Is.True, id);
                Assert.That(axes.Keys, Is.EquivalentTo(direct), id);
                Assert.That(axes.Count, Is.InRange(1, 2), id);
                foreach (var axis in axes) signs.Add((axis.Key, Math.Sign(axis.Value)));
                int count = traits.Count(t => t.PersonalityAxes.Count == 0);
                Assert.That(count, Is.InRange(1, 3), id);
                personalities[axes.Count]++;
                visible[count]++;
                return ids;
            }

            foreach (var row in original.residents.actors)
                Assert.That(Check(row.id), Is.EquivalentTo(row.traits), row.id);

            const int samples = 128;
            var random = new Random(93817);
            var seeds = Enumerable.Range(0, samples).Select(_ => random.Next()).ToArray();
            void Enroll(GridWorld copy, int index)
            {
                var id = "seeded-resident-" + index;
                var origin = new CharacterOriginProfile(seeds[index], Array.Empty<InitialProficiency>(), id, "beastfolk");
                Assert.That(copy.Construction.Workforce.TryAdd(id, spawn, 12, origin: origin), Is.True, id);
                Assert.That(copy.Residents.TryEnroll(id, origin.Seed), Is.True, id);
            }

            // Reverse enrollment in the second world to distinguish character seeds from a shared RNG.
            for (int i = samples - 1; i >= 0; i--) Enroll(repeat, i);
            for (int i = 0; i < samples; i++)
            {
                Enroll(first, i);
                string id = "seeded-resident-" + i;
                var rolled = Check(id);
                Assert.That(repeat.Residents.GetTraits(id).Select(t => t.Id), Is.EqualTo(rolled), id);
                if (i != 0) continue;
                Assert.That(first.Residents.TryUnenroll(id), Is.True);
                Assert.That(first.Residents.TryEnroll(id, seeds[i] + 1), Is.True);
                Assert.That(first.Residents.GetTraits(id).Select(t => t.Id), Is.EqualTo(rolled));
            }
            foreach (var axis in new[] { "axis:bold", "axis:formal", "axis:optimistic", "axis:talkative", "axis:warm" })
            {
                Assert.That(signs.Contains((axis, -1)), Is.True, axis + " negative");
                Assert.That(signs.Contains((axis, 1)), Is.True, axis + " positive");
            }
            Assert.That(personalities.Skip(1).All(n => n > 0), Is.True);
            Assert.That(visible.Skip(1).All(n => n > 0), Is.True);
            Assert.That(visible[3], Is.LessThan(visible[2]), "Three traits should be the rarest starting roll.");
            Assert.That(visible[3], Is.LessThan(visible[1]));

            // A pre-aptitude resident without any traits must stay that way across load and re-enrollment.
            original.residents.hasAptitudes = false;
            foreach (var row in original.residents.actors)
            {
                row.aptitudes = null;
                row.traits = Array.Empty<string>();
            }
            var legacy = Restore(original);
            var resident = original.residents.actors.First(row => !row.disabled).id;
            Assert.That(legacy.Residents.GetTraits(resident), Is.Empty);
            Assert.That(legacy.Residents.TryUnenroll(resident), Is.True);
            Assert.That(legacy.Residents.TryEnroll(resident, 17), Is.True);
            Assert.That(legacy.Residents.GetTraits(resident), Is.Empty);
            UnityEngine.Debug.Log($"DEMO_TRAITS seeds={samples} starters={original.residents.actors.Length} " +
                $"personality1/2={personalities[1]}/{personalities[2]} traits1/2/3={visible[1]}/{visible[2]}/{visible[3]} signs={signs.Count}");
        }

        // The demo entry point supplies a new game. Run the work trial only on independent scene copies.
        public static void CheckDemoAptitudes(GridWorld world)
        {
            const string gather = "performance:work:gather:speed", field = "proficiency:fieldwork";
            const string harvest = "performance:work:harvest:speed", food = "proficiency:food-production";
            GridWorld Restore(GridWorldSaveData checkpoint)
            {
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, world, out var copy, out var reason),
                    Is.True, reason);
                return copy;
            }
            var original = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(original.residents.hasAptitudes, Is.True);
            foreach (var row in original.residents.actors)
            {
                var choices = world.Residents.ReadAptitudes(row.id);
                Assert.That(choices.Count, Is.InRange(1, 3), row.id);
                Assert.That(choices.All(choice => !string.IsNullOrWhiteSpace(choice.Label)), Is.True, row.id);
                Assert.That(row.aptitudes, Is.EqualTo(choices.Select(choice => choice.SkillId)));
                Assert.That(row.aptitudes.Distinct().Count(), Is.EqualTo(choices.Count));
            }
            var farmer = original.residents.actors.First(row => !row.disabled && world.TryReadActorCell(row.id, out _));
            var actor = farmer.id;
            double Experience(GridWorld sample)
            {
                Assert.That(sample.TryReadProficiency(actor, field, out var xp), Is.True);
                return xp;
            }
            double Speed(GridWorld sample, string formula)
            {
                Assert.That(sample.TryReadPerformance(actor, formula, out var value), Is.True, formula);
                return value;
            }
            double Rest(GridWorld sample)
            {
                Assert.That(sample.Residents.TryReadNeed(actor, "need:sleep", out var rest), Is.True);
                return rest;
            }
            var comparison = GridWorldPersistence.CaptureForSceneReload(world);
            // Keep both workers on the same learning rate even when they finish on different ticks.
            comparison.construction.workers.Single(worker => worker.id == actor).body.ageYears = 65;
            var other = comparison.residents.actors.Single(row => row.id == actor);
            GridWorld WithSkills(params string[] skills)
            {
                other.aptitudes = skills;
                var copy = Restore(comparison);
                Assert.That(copy.Residents.ReadAptitudes(actor).Select(entry => entry.SkillId), Is.EqualTo(skills));
                return copy;
            }
            var control = WithSkills(Skill);
            var specialist = WithSkills(field);
            var aptitude = specialist.Residents.ReadAptitudes(actor).Single();
            double baseSpeed = Speed(control, gather), skilledSpeed = Speed(specialist, gather);
            Assert.That(baseSpeed, Is.Positive);
            Assert.That(skilledSpeed, Is.EqualTo(baseSpeed * aptitude.SpeedMultiplier).Within(1e-8));

            // Harvest uses food production (80%) and fieldwork (20%). Gathering uses fieldwork alone.
            var foodOnly = WithSkills(food);
            Assert.That(Speed(foodOnly, gather), Is.EqualTo(baseSpeed).Within(1e-8));
            double unskilled = Speed(control, harvest);
            double secondary = Speed(specialist, harvest);
            double primary = Speed(foodOnly, harvest);
            double both = Speed(WithSkills(food, field), harvest);
            Assert.That(unskilled, Is.Positive);
            double fullBonus = unskilled * (aptitude.SpeedMultiplier - 1);
            Assert.That(fullBonus, Is.Positive);
            Assert.That(secondary, Is.EqualTo(unskilled + .2 * fullBonus).Within(1e-8));
            Assert.That(primary, Is.EqualTo(unskilled + .8 * fullBonus).Within(1e-8));
            Assert.That(both, Is.EqualTo(unskilled + fullBonus).Within(1e-8));
            double initial = Experience(world);
            var climate = new EnvironmentStepInputs(20, 70);
            foreach (var sample in new[] { specialist, control })
            {
                Assert.That(Experience(sample), Is.EqualTo(initial));
                Assert.That(sample.Residents.TrySetSchedule(actor, 0, 24, ResidentScheduleSlot.Work), Is.True);
                foreach (var job in sample.Residents.WorkDefinitions)
                    Assert.That(sample.Residents.TrySetWorkPriority(actor, job.Id, job.Id == ResidentWorkKinds.Harvesting ? 1 : 0), Is.True);
                foreach (var resident in original.residents.actors.Where(row => row.id != actor))
                    Assert.That(sample.Residents.TrySetWorkPriority(resident.id, ResidentWorkKinds.Harvesting, 0), Is.True);
                sample.Tick(.2, climate);
            }

            var ground = specialist.Construction.Ground;
            var sources = ground.HarvestDefinitions.Where(d => d.WorkSpeedFormula == gather).ToDictionary(d => d.Id);
            Assert.That(specialist.TryReadActorCell(actor, out var start), Is.True);
            var walker = new TraversalPolicy(canSwim: false, standingHeightCells: 2).ForResident(actor);
            var nearby = ground.NodeSnapshots.Where(n => !n.Roams && sources.TryGetValue(n.DefinitionId, out var definition) &&
                specialist.Exploration.IsWorkAllowed(n.Cell) && ground.OrderableHarvestUnits(n.Cell) >= definition.YieldUnits)
                .OrderBy(n => Math.Abs(n.Cell.X - start.X) + Math.Abs(n.Cell.Y - start.Y));
            var target = nearby.First(n =>
            {
                var area = ((WorkArea)n.Cell).WithBodyHeightSideApproaches();
                return specialist.Navigation.TryFindNearestPosition(start, walker,
                    cell => area.CanInteract(specialist.Navigation, walker, cell), out _);
            });
            var source = sources[target.DefinitionId];
            int units = source.YieldUnits;
            foreach (var sample in new[] { specialist, control })
                Assert.That(sample.Construction.Ground.TryOrderHarvest(target.Cell, units), Is.True);
            bool Working(GridWorld sample) => sample.Construction.Ground.TryReadNode(target.Cell, out var node) &&
                node.DefinitionId == target.DefinitionId && node.OrderedUnits > 0;
            double restSaved = 0;
            for (int step = 0; step < 900 && (Working(specialist) || Working(control)); step++)
            {
                specialist.Tick(.1, climate);
                control.Tick(.1, climate);
                if (Working(specialist) && Working(control) && Experience(control) > initial)
                    restSaved = Math.Max(restSaved, Rest(specialist) - Rest(control));
            }
            Assert.That(Working(specialist) || Working(control), Is.False, "Both gather orders must finish at " + target.Cell);
            Assert.That(restSaved, Is.Positive, "While both workers gather, the specialist should lose less rest.");
            double expected = source.WorkSeconds * .08 * .70;
            Assert.That(Experience(control) - initial, Is.EqualTo(expected).Within(1e-7));
            Assert.That(Experience(specialist) - initial, Is.EqualTo(expected * aptitude.ExperienceMultiplier).Within(1e-7));
            var done = GridWorldPersistence.CaptureForSceneReload(specialist);
            var result = done.residents.actors.Single(row => row.id == actor);
            Assert.That(result.aptitudeMood, Is.GreaterThan(0).And.LessThanOrEqualTo(aptitude.MaxMood));
            Assert.That(GridWorldPersistence.CaptureForSceneReload(control).residents.actors.Single(row => row.id == actor).aptitudeMood,
                Is.Zero);
            var restored = Restore(done);
            Assert.That(restored.Residents.ReadAptitudes(actor).Single().SkillId, Is.EqualTo(field));
            foreach (var row in original.residents.actors.Where(row => row.id != actor))
                Assert.That(restored.Residents.ReadAptitudes(row.id).Select(entry => entry.SkillId), Is.EqualTo(row.aptitudes));
            Assert.That(Experience(restored), Is.EqualTo(Experience(specialist)).Within(1e-8));
            Assert.That(GridWorldPersistence.CaptureForSceneReload(restored).residents.actors.Single(row => row.id == actor).aptitudeMood,
                Is.EqualTo(result.aptitudeMood).Within(1e-8));

            foreach (var invalid in new[] { new[] { "proficiency:missing" }, new[] { field, field } })
            {
                other.aptitudes = invalid;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(comparison, world, out var rejected, out var reason), Is.False);
                Assert.That(rejected, Is.Null);
                Assert.That(reason, Is.Not.Empty);
            }
            comparison.residents.hasAptitudes = false;
            foreach (var row in comparison.residents.actors) row.aptitudes = null;
            var migrated = Restore(comparison);
            var reloadedLegacy = Restore(comparison);
            Assert.That(Experience(migrated), Is.EqualTo(initial));
            foreach (var row in comparison.residents.actors)
            {
                var assigned = migrated.Residents.ReadAptitudes(row.id);
                Assert.That(assigned.Count, Is.InRange(1, 3), row.id);
                Assert.That(reloadedLegacy.Residents.ReadAptitudes(row.id).Select(a => a.SkillId),
                    Is.EqualTo(assigned.Select(a => a.SkillId)), row.id);
            }
            Assert.That(Experience(world), Is.EqualTo(initial));
            Assert.That(world.Residents.ReadAptitudes(actor).Select(entry => entry.SkillId), Is.EqualTo(farmer.aptitudes));
            UnityEngine.Debug.Log($"DEMO_APTITUDE actor={actor} source={source.Id} units={units} speed={baseSpeed:F4}/{skilledSpeed:F4} " +
                $"harvest0/20/80/100={unskilled:F4}/{secondary:F4}/{primary:F4}/{both:F4} " +
                $"xp={Experience(control) - initial:F4}/{Experience(specialist) - initial:F4} restSaved={restSaved:F8} mood={result.aptitudeMood:F4}");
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
