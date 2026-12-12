using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Relationships;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class SpeciesSexContractTests
    {
        private const string Species = "contract:sex-species", Body = "contract:sex-body", Actor = "contract:sex-actor";
        private sealed class Fixture : IDisposable
        {
            private readonly List<Object> temporary = new();
            internal readonly WorldContentCatalogSO Catalog;
            internal readonly BodyPlanSO Definition;
            internal Fixture(int generation, float femaleShare, CharacterSex formSex, bool growing = false)
            {
                T Clone<T>(T value) where T : Object { var copy = Object.Instantiate(value); temporary.Add(copy); return copy; }
                Catalog = Clone(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
                var body = Clone(AssetDatabase.LoadAssetAtPath<BodyPlanSO>("Assets/Settings/World/SandboxContent/Human body.asset"));
                Definition = body;
                var species = ScriptableObject.CreateInstance<CharacterSpeciesSO>(); temporary.Add(species);
                Edit(body, s =>
                {
                    s.FindProperty("id").stringValue = Body;
                    s.FindProperty("sexGeneration").enumValueIndex = generation;
                    s.FindProperty("femaleShare").floatValue = femaleShare;
                    if (growing)
                    {
                        var aging = Clone((BodyAgingSO)s.FindProperty("aging").objectReferenceValue);
                        Edit(aging, a => { a.FindProperty("startingYears").doubleValue = 0; a.FindProperty("secondsPerYear").doubleValue = 10; });
                        s.FindProperty("aging").objectReferenceValue = aging;
                    }
                });
                Edit(species, s =>
                {
                    s.FindProperty("id").stringValue = Species; s.FindProperty("displayName").stringValue = "Contract species";
                    s.FindProperty("body").objectReferenceValue = body;
                    var forms = s.FindProperty("forms"); forms.arraySize = growing ? 2 : 1;
                    for (int i = 0; i < forms.arraySize; i++)
                    {
                        forms.GetArrayElementAtIndex(i).FindPropertyRelative("id").stringValue = i == 0 ? "young" : "adult";
                        forms.GetArrayElementAtIndex(i).FindPropertyRelative("sex").intValue = (int)formSex;
                    }
                    if (!growing) return;
                    var stages = s.FindProperty("ageForms"); stages.arraySize = 2;
                    for (int i = 0; i < 2; i++)
                    {
                        var stage = stages.GetArrayElementAtIndex(i); stage.FindPropertyRelative("minimumYears").doubleValue = i;
                        stage.FindPropertyRelative("asexualForm").stringValue = i == 0 ? "young" : "adult";
                    }
                });
                Edit(Catalog, s =>
                {
                    var bodies = s.FindProperty("bodyPlans"); bodies.GetArrayElementAtIndex(bodies.arraySize++).objectReferenceValue = body;
                    var kinds = s.FindProperty("species"); kinds.GetArrayElementAtIndex(kinds.arraySize++).objectReferenceValue = species;
                });
            }
            internal GridWorld Create() => Catalog.CreateWorld(8, 3, new CellData(TerrainKind.Ground, CellArea.Interior));
            public void Dispose() { foreach (var item in temporary) Object.DestroyImmediate(item); }
        }
        private static void Edit(Object target, Action<SerializedObject> configure)
        { using var edit = new SerializedObject(target); configure(edit); edit.ApplyModifiedPropertiesWithoutUndo(); }
        private static void Add(GridWorld world)
        {
            var origin = new CharacterOriginProfile(73, Array.Empty<InitialProficiency>(), species: Species);
            Assert.That(world.Construction.Workforce.TryAdd(Actor, new CellCoord(1, 0), 4, origin: origin), Is.True);
        }
        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var loaded, out var reason), Is.True, reason);
            return loaded;
        }
        private static void Check(GridWorld world, CharacterSex expected, string form)
        {
            Assert.That(world.Bodies.TryReadSex(Actor, out var sex), Is.True); Assert.That(sex, Is.EqualTo(expected));
            Assert.That(world.Appearance.TryRead(Actor, out var look), Is.True); Assert.That(look.Species, Is.EqualTo(Species)); Assert.That(look.Form, Is.EqualTo(form));
            var body = ResidentNeedTests.Save(world).construction.workers.Single(b => b.id == Actor).body;
            Assert.That(body.planId, Is.EqualTo(Body));
        }
        [TestCase(0, 0f, CharacterSex.Male)]
        [TestCase(0, 1f, CharacterSex.Female)]
        [TestCase(1, .5f, (CharacterSex)3)]
        public void OneFormSupportsExactlyTheGeneratedSexAndJson(int generation, float share, CharacterSex sex)
        {
            using var fixture = new Fixture(generation, share, sex);
            var world = fixture.Create(); Add(world); Check(world, sex, "young");
            Check(Reload(world), sex, "young");
        }
        [Test]
        public void AsexualAgeFormsFollowTheSameBodyAcrossJson()
        {
            using var fixture = new Fixture(1, .5f, (CharacterSex)3, growing: true);
            var world = fixture.Create(); Add(world); Check(world, (CharacterSex)3, "young");
            world = Reload(world); Check(world, (CharacterSex)3, "young");
            world.Tick(10.1, new EnvironmentStepInputs(20, 70));
            Check(world, (CharacterSex)3, "adult"); Check(Reload(world), (CharacterSex)3, "adult");
        }
        [Test]
        public void MissingGeneratedFormRejectsWithoutChangingExistingWorld()
        {
            using var valid = new Fixture(0, 1, CharacterSex.Female);
            var world = valid.Create(); Add(world);
            string before = JsonUtility.ToJson(ResidentNeedTests.Save(world));
            using var missing = new Fixture(0, .5f, CharacterSex.Female);
            Assert.Throws<ArgumentException>(() => missing.Create());
            Assert.That(JsonUtility.ToJson(ResidentNeedTests.Save(world)), Is.EqualTo(before));
        }

        [Test]
        public void SharedAnatomyDefinitionsKeepBodyPoliciesAndInjuriesIndependent()
        {
            using var fixture = new Fixture(1, .5f, CharacterSex.Asexual);
            var world = fixture.Create(); Add(world);
            Assert.That(world.Construction.Workforce.TryAdd("original-body", new CellCoord(3, 0), 4), Is.True);
            double ReadHealth(string id)
            {
                for (int i = 0; i < world.Bodies.GetPartCount(id); i++)
                    if (world.Bodies.TryReadPart(id, i, out var part) && part.Id == "leg:left") return part.Health;
                Assert.Fail("The shared authored anatomy must contain its actual left leg."); return 0;
            }
            double original = ReadHealth("original-body"), before = ReadHealth(Actor);
            Assert.That(world.Bodies.TryInjure(Actor, "leg:left", 1), Is.True);
            Assert.That(ReadHealth(Actor), Is.LessThan(before));
            Assert.That(ReadHealth("original-body"), Is.EqualTo(original));
            Check(world, CharacterSex.Asexual, "young");
            Assert.That(world.Bodies.TryReadSex("original-body", out var sex), Is.True);
            Assert.That(sex is CharacterSex.Female or CharacterSex.Male, Is.True);
        }

        [TestCase(false)] [TestCase(true)]
        public void DuplicateSlotAndForeignParentStillRejectWithinEachBodyPlan(bool foreignParent)
        {
            using var fixture = new Fixture(1, .5f, CharacterSex.Asexual);
            BodySlotSO replacement = null, foreign = null;
            try
            {
                Edit(fixture.Definition, data =>
                {
                    var slots = data.FindProperty("slots");
                    if (!foreignParent)
                    {
                        slots.GetArrayElementAtIndex(1).objectReferenceValue = slots.GetArrayElementAtIndex(0).objectReferenceValue;
                        return;
                    }
                    replacement = Object.Instantiate((BodySlotSO)slots.GetArrayElementAtIndex(0).objectReferenceValue);
                    foreign = ScriptableObject.CreateInstance<BodySlotSO>();
                    Edit(replacement, slot => slot.FindProperty("parent").objectReferenceValue = foreign);
                    slots.GetArrayElementAtIndex(0).objectReferenceValue = replacement;
                });
                Assert.Throws<ArgumentException>(() => fixture.Create());
            }
            finally { if (replacement) Object.DestroyImmediate(replacement); if (foreign) Object.DestroyImmediate(foreign); }
        }
        [TestCase(0)] [TestCase(99)] [TestCase(2)]
        public void UnsupportedSavedSexRejectsWithoutChangingTheSource(int invalid)
        {
            using var fixture = new Fixture(1, .5f, (CharacterSex)3);
            var world = fixture.Create(); Add(world);
            string before = JsonUtility.ToJson(ResidentNeedTests.Save(world));
            var save = ResidentNeedTests.Save(world); save.construction.workers.Single(b => b.id == Actor).body.sex = (CharacterSex)invalid;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out _, out _), Is.False);
            Assert.That(JsonUtility.ToJson(ResidentNeedTests.Save(world)), Is.EqualTo(before));
        }

        [Test]
        public void AsexualBodiesCannotDonateToPregnancyOrReceiveContraception()
        {
            BodyPlan Plan(string id, double share, BodySexGeneration generation) => new(id,
                new[] { "leg" }, new[] { "다리" }, new[] { -1 }, new[] { 10d },
                new[] { "walk" }, new[] { 1d }, new[] { new[] { 1d } },
                aging: new BodyAgingRule(25, 100000, new[] { 0d }, new[] { "성인" }, new[] { new[] { 1d } }),
                pregnancy: new BodyPregnancyRule("same-biology", 18, 50, 100, 1, 1, 1, 1),
                femaleShare: share, sexGeneration: generation);
            var people = new ActorPopulation();
            people.ConfigureBodies(new[] { Plan("female", 1, BodySexGeneration.FemaleMale),
                Plan("male", 0, BodySexGeneration.FemaleMale), Plan("asexual", .5, BodySexGeneration.Asexual) }, "female", "walk");
            foreach (string id in new[] { "female", "male", "asexual" })
                Assert.That(people.TrySpawn(id, default, id, out _), Is.True);
            Assert.That(people.Bodies.CanConceiveTogether("female", "male"), Is.True, "The same reproductive profile must work for the control pair.");
            Assert.That(people.Bodies.CanConceiveTogether("female", "asexual"), Is.False);
            Assert.That(people.Bodies.CanConceiveTogether("asexual", "male"), Is.False);
            Assert.That(people.CanContracept("asexual"), Is.False);
            Assert.That(people.TryContracept("asexual"), Is.False);
            Assert.That(people.TryFind("asexual", out var asexual), Is.True);
            Assert.That(asexual.CaptureBody().contracepted, Is.False);
            Assert.That(people.CanContracept("female"), Is.True);
            Assert.That(people.TryContracept("female"), Is.True);
            Assert.That(people.Bodies.CanConceiveTogether("female", "male"), Is.False);
        }

        [Test]
        public void AsexualAdultsKeepTheirAuthoredRomanticPreferences()
        {
            using var fixture = new Fixture(1, .5f, CharacterSex.Asexual);
            ResidentRoutineSO routine;
            using (var catalog = new SerializedObject(fixture.Catalog))
            {
                routine = Object.Instantiate((ResidentRoutineSO)catalog.FindProperty("residentRoutine").objectReferenceValue);
                catalog.FindProperty("residentRoutine").objectReferenceValue = routine;
                catalog.ApplyModifiedPropertiesWithoutUndo();
            }
            try
            {
                Edit(routine, data => data.FindProperty("startingTraitGroups").ClearArray());
                var world = fixture.Create(); Add(world);
                foreach (string id in new[] { "contract:partner", "contract:interest" })
                    Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(id.EndsWith("partner") ? 2 : 3, 0), 4,
                        origin: new CharacterOriginProfile(74, Array.Empty<InitialProficiency>(), species: Species)), Is.True);
                foreach (string id in new[] { Actor, "contract:partner", "contract:interest" })
                    Assert.That(world.Residents.TryEnroll(id), Is.True);
                Assert.That(world.Residents.TryGainTrait(Actor, "trait:bisexual-romance"), Is.True);
                Assert.That(world.Residents.TryGainTrait("contract:interest", "trait:bisexual-romance"), Is.True);
                var saved = ResidentNeedTests.Save(world);
                // An existing adult marriage is the input; the query must calculate interest itself.
                var pair = new[] { Actor, "contract:partner" }; Array.Sort(pair, StringComparer.Ordinal);
                saved.residents.relationships = new[] { new SavedResidentAffinity
                    { first = pair[0], second = pair[1], affinity = 80, stage = PartnershipStage.Married } };
                saved.residents.households = new[] { new SavedHousehold
                    { id = "household:sex-test", members = new[] { Actor, "contract:partner" } } };
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
                Assert.That(restored.Residents.ReadIntimacy(Actor, "contract:interest").NextAffairChance, Is.GreaterThan(0));
                Assert.That(restored.Bodies.CanConceiveTogether(Actor, "contract:interest"), Is.False);
            }
            finally { Object.DestroyImmediate(routine); }
        }
    }
}
