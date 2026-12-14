using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.World.Tests.Contracts
{
    public sealed class AcquiredTraitDualEncoderContractTests
    {
        private static float[] MakeProfile(params (string axis, float value)[] entries)
        {
            var vec = new float[48];
            vec[5] = 0.6f;  // mood
            vec[7] = 0.6f;  // hunger
            vec[8] = 0.6f;  // thirst
            vec[9] = 0.6f;  // sleep
            vec[10] = 0.6f; // fun
            vec[11] = 0.75f; // hygiene
            foreach (var (axis, value) in entries)
            {
                int idx = AcquiredHistoryAxes.IndexOf(axis);
                if (idx >= 0) vec[24 + idx] = value;
                else
                {
                    switch (axis)
                    {
                        case "bold": vec[0] = value; break;
                        case "warm": vec[1] = value; break;
                        case "formal": vec[2] = value; break;
                        case "optimistic": vec[3] = value; break;
                        case "talkative": vec[4] = value; break;
                        case "temp_cold": vec[20] = value; break;
                        case "is_night": vec[22] = value; break;
                    }
                }
            }
            return vec;
        }

        [Test]
        public void DefaultV44DualEncoderLoadsAndDifferentiatesSplitAxes()
        {
            Assert.That(AcquiredTraitDualEncoder.TryLoadDefault(out var model), Is.True,
                "Expected default v4.4 dual-encoder bundle in StreamingAssets/AcquiredTraits.");
            Assert.That(model.Architecture, Is.EqualTo("dual_encoder_25axis_open_tag_v4_4"));
            Assert.That(model.InputDim, Is.EqualTo(48));
            Assert.That(model.EffectParts.Count, Is.EqualTo(52));
            Assert.That(model.AwakeningLineCount, Is.GreaterThan(1000));

            var chef = model.Evaluate(MakeProfile(("warm", 0.6f), (AcquiredHistoryAxes.Cooking, 0.98f), (AcquiredHistoryAxes.HeatFurnace, 0.85f)));
            var scholar = model.Evaluate(MakeProfile(("formal", 0.8f), (AcquiredHistoryAxes.ArcaneMagic, 0.95f), (AcquiredHistoryAxes.Research, 0.95f)));
            var plumber = model.Evaluate(MakeProfile(("talkative", -0.3f), (AcquiredHistoryAxes.PlumbingEng, 0.95f), (AcquiredHistoryAxes.FilthCompost, 0.70f)));
            var medic = model.Evaluate(MakeProfile(("bold", 0.6f), ("warm", 0.8f), (AcquiredHistoryAxes.MedicalCare, 0.95f), (AcquiredHistoryAxes.RaidMelee, 0.75f)));

            Assert.That(chef.SelectedPartIds, Is.Not.Empty);
            Assert.That(scholar.SelectedPartIds, Is.Not.Empty);
            Assert.That(plumber.SelectedPartIds, Is.Not.Empty);
            Assert.That(medic.SelectedPartIds, Is.Not.Empty);

            Assert.That(string.IsNullOrWhiteSpace(chef.Title), Is.False);
            Assert.That(string.IsNullOrWhiteSpace(scholar.AwakeningLine), Is.False);

            // Split axes (Research vs Plumbing) must produce distinct part selections!
            Assert.That(scholar.SelectedPartIds[0], Is.Not.EqualTo(plumber.SelectedPartIds[0]));
            Assert.That(chef.SelectedPartIds[0], Is.Not.EqualTo(scholar.SelectedPartIds[0]));
        }

        [Test]
        public void ZeroShotCustomPartResonatesWithOpenTagsWithoutRetraining()
        {
            Assert.That(AcquiredTraitDualEncoder.TryLoadDefault(out var model), Is.True);
            var customPart = new AcquiredTraitEffectPart(
                id: "mod:dragon_slayer:1.30",
                soType: "ResidentPerformanceScaleSO",
                target: "performance:combat:melee-power",
                factor: 1.30,
                baseMoodOffset: 0,
                distressLossScale: 1,
                breakdownChanceScale: 1,
                label: "용살자 일격 ×1.30",
                group: "mod_dragon",
                power: 0.95f,
                rarity: "common",
                semanticWeights: new Dictionary<string, float> { ["combat_melee"] = 0.95f, ["mental_grit"] = 0.5f },
                openTags: new Dictionary<string, float> { ["dragon_slayer"] = 1.0f });

            var warrior = MakeProfile(("bold", 0.8f), (AcquiredHistoryAxes.RaidMelee, 0.95f));
            var res = model.Evaluate(
                warrior,
                extraParts: new[] { customPart },
                openTags: new Dictionary<string, float> { ["dragon_slayer"] = 1.0f });

            Assert.That(res.SelectedPartIds, Does.Contain("mod:dragon_slayer:1.30"));
        }

        [Test]
        public void WorldResidentAwakensPersistsAndErasesAcquiredTraitCleanly()
        {
            Assert.That(AcquiredTraitDualEncoder.TryLoadDefault(out var model), Is.True);
            var catalog = UnityEditor.AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.WorldContentCatalogSO>(
                "Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            Assert.That(catalog, Is.Not.Null);

            var cells = new CellData[12 * 5];
            for (int y = 0; y < 5; y++)
                for (int x = 0; x < 12; x++)
                    cells[y * 12 + x] = new CellData(TerrainKind.Ground, y == 0 ? CellArea.Blocked : CellArea.Exterior,
                        isNaturalTerrain: y == 0);
            var world = catalog.CreateWorld(12, 5, new CellData(TerrainKind.Ground, CellArea.Exterior),
                null, Array.Empty<DungeonStory.World.Content.BuilderProfileSO>(), cells);
            world.Residents.BindAcquiredTraitModel(model);

            Assert.That(world.Construction.Workforce.TryAdd("chef-1", new CellCoord(4, 1), 8), Is.True);
            Assert.That(world.Residents.TryEnroll("chef-1"), Is.True);

            // Below milestone 3.0 -> no acquired trait yet
            Assert.That(world.Residents.TryRecordLifeExperience("chef-1", AcquiredHistoryAxes.Cooking, 2.0), Is.True);
            Assert.That(world.Residents.ReadAcquiredTraits("chef-1").Count, Is.EqualTo(0));

            // Crossing milestone 3.0 -> auto-awakens via v4.4 dual-encoder!
            Assert.That(world.Residents.TryRecordLifeExperience("chef-1", AcquiredHistoryAxes.Cooking, 1.5), Is.True);
            var awakened = world.Residents.ReadAcquiredTraits("chef-1");
            Assert.That(awakened.Count, Is.EqualTo(1));
            var first = awakened[0];
            Assert.That(first.Id, Does.StartWith("acquired:"));
            Assert.That(string.IsNullOrWhiteSpace(first.Title), Is.False);
            Assert.That(string.IsNullOrWhiteSpace(first.AwakeningLine), Is.False);
            Assert.That(first.PartIds.Count, Is.GreaterThanOrEqualTo(1));

            // Compiled trait must be visible in ResidentSystem.GetTraits() for Inspector & gameplay consumers
            var ownedTraits = world.Residents.GetTraits("chef-1");
            Assert.That(ownedTraits.Any(t => t.Id == first.Id && t.Label == first.Title), Is.True);

            // Save & restore must preserve both raw 24D history and compiled acquired traits
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var err), Is.True, err);
            var restoredAwakened = restored.Residents.ReadAcquiredTraits("chef-1");
            Assert.That(restoredAwakened.Count, Is.EqualTo(1));
            Assert.That(restoredAwakened[0].Id, Is.EqualTo(first.Id));
            Assert.That(restoredAwakened[0].Title, Is.EqualTo(first.Title));
            Assert.That(restored.Residents.ReadLifeExperience("chef-1", AcquiredHistoryAxes.Cooking), Is.EqualTo(3.5).Within(1e-6));
            Assert.That(restored.Residents.GetTraits("chef-1").Any(t => t.Id == first.Id), Is.True);

            // Erasing an acquired trait removes its effects without wiping history or re-opening milestone 0
            Assert.That(restored.Residents.TryEraseAcquiredTrait("chef-1", first.Id), Is.True);
            Assert.That(restored.Residents.ReadAcquiredTraits("chef-1").Count, Is.EqualTo(0));
            Assert.That(restored.Residents.GetTraits("chef-1").Any(t => t.Id == first.Id), Is.False);
            Assert.That(restored.Residents.ReadLifeExperience("chef-1", AcquiredHistoryAxes.Cooking), Is.EqualTo(3.5).Within(1e-6));
            Assert.That(restored.Residents.HasPendingAcquiredAwakening("chef-1"), Is.False);

            // Fail-closed validation: corrupt saved history length must be rejected
            saved.residents.actors[0].acquiredHistory = new[] { 1.0, 2.0 };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out _), Is.False);
        }
    }
}
