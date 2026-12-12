using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Medicine;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class OrganMedicalContractTests
    {
        private const string Donor = ResidentNeedTests.Person, Receiver = "organ-recipient", Doctor = "organ-doctor", Store = "organ-stock";
        private const string Slot = "lung:left", Dressing = "item:wound-dressing", Organ = "contract:living-lung-item";
        private const string Extract = "contract:lung-extraction", Implant = "contract:lung-implantation";
        private const int InitialDressings = 10;
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        public static void Verify()
        {
            DamagedTissueCrossesStagedWorldSurgeryAndFiveJsonBoundariesWithoutDuplication();
            CancellingBeforeOrganRemovalPreservesTheBodyAndSpendsOnlyCompletedPreparation(false);
            CancellingBeforeOrganRemovalPreservesTheBodyAndSpendsOnlyCompletedPreparation(true);
            CancellingACollectedInputReturnsTheSameOrganAndExcludesACompetingRequest();
            RestoringAnOrganPickupOutsideItsStorageApproachesIsRejectedWithoutChangingTheLiveWorld();
            RestoringAnOrganReturnOutsideItsStorageApproachesIsRejectedWithoutChangingTheLiveWorld();
            RestoringAnOrdinaryIndividualItemAsMedicalTissueReturnIsRejected();
            ChosenOrganSurvivesCallerMutationAndRestoreAmongTwoAvailableDonors();
            CoolingOutageExpiresOnlyTheChosenWaitingOrganAndSurvivesRestore();
        }

        [Test]
        public static void CoolingOutageExpiresOnlyTheChosenWaitingOrganAndSurvivesRestore()
        {
            var world = World(coldStore: true); Request(world, Extract, Donor);
            Until(world, () => Missing(world, Donor), "Extract the first donor organ.");
            var first = Tissue(world);
            Until(world, () => Stored(world, first.instance), "Store the first organ in the cooled room.");
            const string secondDonor = "second-organ-donor";
            Assert.That(world.Construction.Workforce.TryAdd(secondDonor, new CellCoord(5, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(secondDonor), Is.True);
            Request(world, Extract, secondDonor);
            Until(world, () => Missing(world, secondDonor), "Extract a second donor organ.");
            var second = world.CaptureCheckpoint(true).medical.tissues.Single(t => t.donor == secondDonor);
            Until(world, () => Stored(world, second.instance), "Store the second organ.");
            Until(world, () => world.Facilities.TryGetSnapshot("organ-cooler", out var node) && node.Cooling.Value.IntakeTemperature <= 5,
                "The powered cooler must actually cool the storage room.");
            Assert.That(world.TryRemove("organ-bed", out _, out _), Is.True);

            // Start from an aged, still-usable organ. Subsequent spoilage must be caused
            // by normal stock ageing at the actual room temperature after the outage.
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(world.CaptureCheckpoint(true)));
            saved.itemInstances.Single(item => item.id == first.instance).preservationRemaining = 3;
            Assert.That(GridWorld.TryRecreate(saved, world, null, out var loaded, out var reason), Is.True, reason);
            world = loaded;
            Assert.That(world.Medicine.TryRequest(Implant, Receiver, Slot, out reason,
                new[] { new DungeonStory.World.Runtime.MedicalTissueSelection(1, first.instance) }), Is.True, reason);
            Assert.That(world.Medicine.TryRequest(Implant, Donor, Slot, out reason,
                new[] { new DungeonStory.World.Runtime.MedicalTissueSelection(1, second.instance) }), Is.True, reason);
            for (int i = 0; i < 10; i++) world.Tick(.1, Air);
            Assert.That(world.Medicine.HasRequest(Receiver), Is.True);
            Assert.That(world.Medicine.HasRequest(Donor), Is.True);
            Assert.That(world.IndividualItems.TryRead(first.instance, out var cold), Is.True);
            Assert.That(cold.Spoiled, Is.False);
            Assert.That(world.Facilities.TryGetSnapshot("organ-cooler", out var before), Is.True);
            double coldTemperature = before.Cooling.Value.IntakeTemperature;
            int dressings = Dressings(world);
            Assert.That(world.TryRemove("organ-generator", out _, out _), Is.True);
            Until(world, () => world.IndividualItems.TryRead(first.instance, out var item) && item.Spoiled,
                "An actual power outage must let the aged organ spoil in warming storage.");
            Assert.That(world.Facilities.TryGetSnapshot("organ-cooler", out var after), Is.True);
            Assert.That(after.Cooling.Value.PowerFraction, Is.Zero);
            Assert.That(after.Cooling.Value.IntakeTemperature, Is.GreaterThan(coldTemperature));
            AssertState();
            world = Reload(world);
            AssertState();

            void AssertState()
            {
                Assert.That(world.IndividualItems.TryRead(first.instance, out var expired), Is.True);
                Assert.That(expired.Spoiled, Is.True); Assert.That(expired.Reserved, Is.False);
                Assert.That(world.Medicine.HasRequest(Receiver), Is.False);
                Assert.That(Missing(world, Receiver), Is.True, "No silent substitution of the other donor's organ.");
                Assert.That(world.Medicine.HasRequest(Donor), Is.True, "Only the expired selection is cancelled.");
                Assert.That(world.IndividualItems.TryRead(second.instance, out var fresh), Is.True);
                Assert.That(fresh.Spoiled, Is.False); Assert.That(fresh.Container, Is.EqualTo(IndividualContainerKey.Facility(Store)));
                Assert.That(Dressings(world), Is.EqualTo(dressings), "Waiting without a bed spends no preparation supplies.");
                Assert.That(world.CaptureCheckpoint(true).medical.tissues.Length, Is.EqualTo(2), "Spoiled tissue retains its physical identity until disposal.");
            }
        }

        [Test]
        public static void CompetingSelectionWaitsForTheOnlyCompatibleOrganAndResumesAfterRelease()
        {
            var world = World();
            Request(world, Extract, Donor);
            Until(world, () => Missing(world, Donor), "Extract the selected organ.");
            string instance = Tissue(world).instance;
            Until(world, () => Stored(world, instance), "Start both requests with one unreserved organ.");
            var choice = new[] { new DungeonStory.World.Runtime.MedicalTissueSelection(1, instance) };
            foreach (string id in new[] { Receiver, Donor })
                Assert.That(world.Medicine.TryRequest(Implant, id, Slot, out var error, choice), Is.True, error);

            // Restore both requests immediately after their preparation stage, before either owns the organ.
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(world.CaptureCheckpoint(true)));
            foreach (var row in saved.medical.rescues.Where(r => r.requestedProcedure == Implant)) row.stage = 1;
            Assert.That(GridWorld.TryRecreate(saved, world, null, out var loaded, out var reason), Is.True, reason);
            world = loaded;
            Until(world, () => world.IndividualItems.TryRead(instance, out var view) && view.Reserved, "One pickup must hold the organ.");
            for (int i = 0; i < 15; i++) world.Tick(.1, Air);
            var rescues = world.CaptureCheckpoint(true).medical.rescues;
            var owner = rescues.Single(r => r.aid?.tissue == instance).patient;
            string waiting = owner == Donor ? Receiver : Donor;
            Assert.That(world.Medicine.HasRequest(waiting), Is.True);
            Assert.That(rescues.Single(r => r.patient == waiting).tissueSelections.Single().instance, Is.EqualTo(instance));
            Assert.That(world.Medicine.TryCancel(owner), Is.True);
            Until(world, () => !Missing(world, waiting), "The preserved request must receive the released organ.");
            Assert.That(Graft(world, waiting).Donor, Is.EqualTo(Donor));
            Assert.That(world.IndividualItems.TryRead(instance, out _), Is.False);
        }

        [Test]
        public static void ChosenOrganSurvivesCallerMutationAndRestoreAmongTwoAvailableDonors()
        {
            var world = World(); Request(world, Extract, Donor);
            Until(world, () => Missing(world, Donor), "Extract the first donor organ.");
            var first = Tissue(world);
            Until(world, () => Stored(world, first.instance), "Store the first organ.");
            const string secondDonor = "second-organ-donor";
            Assert.That(world.Construction.Workforce.TryAdd(secondDonor, new CellCoord(5, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(secondDonor), Is.True);
            Request(world, Extract, secondDonor);
            Until(world, () => Missing(world, secondDonor), "Extract a different donor organ.");
            var second = world.CaptureCheckpoint(true).medical.tissues.Single(t => t.donor == secondDonor);
            Until(world, () => Stored(world, second.instance), "Store the second organ.");
            var choices = new List<MedicalTissueChoiceView>();
            world.Medicine.ReadTissueChoices(Implant, 1, Receiver, Slot, choices);
            Assert.That(choices.Select(c => c.Instance), Is.EquivalentTo(new[] { first.instance, second.instance }));
            Assert.That(choices.All(c => c.Function > 0 && c.PreservationSeconds > 0), Is.True);
            var chosen = new[] { new DungeonStory.World.Runtime.MedicalTissueSelection(1, second.instance) };
            Assert.That(world.Medicine.CanRequest(Implant, Receiver, Slot, out _,
                new[] { new DungeonStory.World.Runtime.MedicalTissueSelection(0, second.instance) }), Is.False);
            Assert.That(world.Medicine.TryRequest(Implant, Receiver, Slot, out var reason, chosen), Is.True, reason);
            chosen[0] = new DungeonStory.World.Runtime.MedicalTissueSelection(1, first.instance);
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(world.CaptureCheckpoint(true)));
            Assert.That(saved.medical.rescues.Single(r => r.patient == Receiver).tissueSelections.Single().instance, Is.EqualTo(second.instance));
            saved.medical.rescues.Single(r => r.patient == Receiver).tissueSelections[0].stage = 0;
            Assert.That(GridWorld.TryRecreate(saved, world, null, out _, out _), Is.False);
            world = Reload(world);
            Until(world, () => ActiveStage(world, Receiver, 1), "Use the selected organ after preparation and travel.");
            Assert.That(world.CaptureCheckpoint(true).medical.orders.Single(o => o.patient == Receiver).tissue, Is.EqualTo(second.instance));
            world = Reload(world);
            Until(world, () => !world.Medicine.HasRequest(Receiver), "Complete the selected transplantation.");
            Assert.That(Graft(world, Receiver).Donor, Is.EqualTo(secondDonor));
            Assert.That(Stored(world, first.instance), Is.True, "The other available organ must remain untouched.");
        }

        [Test]
        public static void DamagedTissueCrossesStagedWorldSurgeryAndFiveJsonBoundariesWithoutDuplication()
        {
            var world = World(); Request(world, Extract, Donor);
            Assert.That(world.Medicine.TryRequest(Extract, Donor, Slot, out _), Is.False);
            Until(world, () => ActiveStage(world, Donor, 0), "The doctor fetched dressing and started preparation.");
            world = Reload(world); Assert.That(Dressings(world), Is.EqualTo(InitialDressings));
            Until(world, () => ActiveStage(world, Donor, 1), "Completed preparation advances to organ removal.");
            world = Reload(world); Assert.That(Dressings(world), Is.EqualTo(InitialDressings - 1));
            Until(world, () => Missing(world, Donor), "Removal commits the donor's missing attachment.");
            var detached = Tissue(world);
            Assert.That(detached.donor, Is.EqualTo(Donor));
            Assert.That(detached.health, Is.GreaterThan(0).And.LessThan(1), "A damaged donor organ must retain damage.");
            string identity = detached.tissue, instance = detached.instance;
            Assert.That(world.IndividualItems.TryRead(instance, out var carrying), Is.True);
            Assert.That(carrying.Container, Is.EqualTo(IndividualContainerKey.Character(Doctor)));
            Assert.That(world.CaptureCheckpoint(true).medical.tissueReturns.Length, Is.EqualTo(1));
            world = Reload(world);
            Until(world, () => Stored(world, instance), "The doctor returns the extracted physical organ to the warehouse.");
            Assert.That(Tissue(world).tissue, Is.EqualTo(identity));
            Request(world, Implant, Receiver);
            Until(world, () => world.IndividualItems.TryRead(instance, out var input) && input.Reserved && input.Container == IndividualContainerKey.Facility(Store),
                "The doctor reserves the individual input before walking to collect it.");
            Assert.That(world.Medicine.CanRequest(Implant, Donor, Slot, out _), Is.False, "A reserved organ cannot back another patient's request.");
            world = Reload(world);
            Until(world, () => ActiveStage(world, Receiver, 1), "The collected input reaches the recipient and starts implantation.");
            world = Reload(world);
            Until(world, () => !world.Medicine.HasRequest(Receiver), "Implantation finishes once.");
            Assert.That(Missing(world, Receiver), Is.False);
            Assert.That(world.IndividualItems.TryRead(instance, out _), Is.False, "An implanted organ leaves no free physical instance.");
            Assert.That(world.CaptureCheckpoint(true).medical.tissues, Is.Empty);
            Assert.That(Graft(world, Receiver).TissueId, Is.EqualTo(identity));
            Assert.That(Graft(world, Receiver).Donor, Is.EqualTo(Donor));
            Assert.That(world.Bodies.TryReadPart(Receiver, Slot, out var implantedPart), Is.True);
            Assert.That(implantedPart.Health / implantedPart.MaxHealth, Is.LessThanOrEqualTo(detached.health),
                "The implantation handoff cannot repair the donor organ's preserved damage.");
            Assert.That(Dressings(world), Is.EqualTo(InitialDressings - 2));
            Until(world, () => !world.Medicine.TryReadRescue(Receiver, out _), "Completed recipient is discharged.");
            Assert.That(world.Bodies.TryReadPart(Receiver, Slot, out var currentPart), Is.True);
            double currentRecoveryCeiling = (currentPart.Closed ? currentPart.RecoveryTarget : currentPart.Health) / currentPart.MaxHealth;
            Request(world, Extract, Receiver);
            Until(world, () => Missing(world, Receiver), "A graft can be extracted through the same procedure.");
            var reextracted = Tissue(world);
            Assert.That(reextracted.tissue, Is.EqualTo(identity));
            Assert.That(reextracted.donor, Is.EqualTo(Donor));
            Assert.That(reextracted.health, Is.LessThanOrEqualTo(currentRecoveryCeiling),
                "Re-extraction preserves current tissue function, including legitimate wound recovery since implantation.");
            Assert.That(reextracted.instance, Is.Not.EqualTo(instance));
            Until(world, () => Stored(world, reextracted.instance), "Re-extracted tissue returns to storage.");
            Assert.That(world.CaptureCheckpoint(true).medical.tissues.Length, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void CancellingBeforeOrganRemovalPreservesTheBodyAndSpendsOnlyCompletedPreparation(bool afterPreparation)
        {
            var world = World(); Request(world, Extract, Donor);
            if (afterPreparation) Until(world, () => ActiveStage(world, Donor, 1), "Preparation finishes before cancellation during removal.");
            Assert.That(world.Medicine.TryCancel(Donor), Is.True);
            Assert.That(world.Medicine.HasRequest(Donor), Is.False);
            Assert.That(Missing(world, Donor), Is.False);
            Assert.That(world.CaptureCheckpoint(true).medical.tissues, Is.Empty);
            Assert.That(Dressings(world), Is.EqualTo(InitialDressings - (afterPreparation ? 1 : 0)));
            world = Reload(world);
            Assert.That(world.Medicine.HasRequest(Donor), Is.False);
            Assert.That(Missing(world, Donor), Is.False);
            Assert.That(world.Medicine.TryCancel(Donor), Is.False);
        }

        [Test]
        public static void CancellingACollectedInputReturnsTheSameOrganAndExcludesACompetingRequest()
        {
            var world = World(); Request(world, Extract, Donor);
            Until(world, () => Missing(world, Donor), "Extract one real organ.");
            var tissue = Tissue(world); string instance = tissue.instance;
            Until(world, () => Stored(world, instance), "Return the extracted organ before requesting implantation.");
            Request(world, Implant, Receiver);
            Until(world, () => world.IndividualItems.TryRead(instance, out var input) && input.Reserved && world.Construction.Workforce.WorkerSnapshots.Any(w => input.Container == IndividualContainerKey.Character(w.Id)),
                "The doctor has physically collected the reserved organ.");
            Assert.That(world.Medicine.TryRequest(Implant, Receiver, Slot, out _), Is.False);
            Assert.That(world.Medicine.TryRequest(Implant, Donor, Slot, out _), Is.False);
            Assert.That(world.Medicine.TryCancel(Receiver), Is.True);
            Assert.That(Missing(world, Receiver), Is.True);
            world = Reload(world);
            Until(world, () => Stored(world, instance), "Cancellation returns the exact unused individual item and releases its claim.");
            Assert.That(Tissue(world).tissue, Is.EqualTo(tissue.tissue));
            Assert.That(world.CaptureCheckpoint(true).medical.tissues.Length, Is.EqualTo(1));
            Assert.That(Dressings(world), Is.EqualTo(InitialDressings - 2), "Completed preparations are not refunded.");
        }

        [Test]
        public static void RestoringAnOrganPickupOutsideItsStorageApproachesIsRejectedWithoutChangingTheLiveWorld()
        {
            var world = World(); Request(world, Extract, Donor);
            Until(world, () => Missing(world, Donor), "Extract an actual donor organ before testing pickup restoration.");
            var tissue = Tissue(world);
            Until(world, () => Stored(world, tissue.instance), "Return the extracted organ through the ordinary medical return route.");
            Request(world, Implant, Receiver);
            Until(world, () => world.IndividualItems.TryRead(tissue.instance, out var input) && input.Reserved &&
                input.Container == IndividualContainerKey.Facility(Store), "Reserve the individual input before the doctor collects it.");
            Assert.That(world.IndividualItems.TryRead(tissue.instance, out var original), Is.True);
            Assert.That(world.Bodies.TryReadPart(Donor, Slot, out var donorPart), Is.True);
            Assert.That(world.Bodies.TryReadPart(Receiver, Slot, out var recipientPart), Is.True);
            int dressings = Dressings(world);
            var corrupted = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(world.CaptureCheckpoint(true)));
            var pickup = corrupted.medical.rescues.Single(row => row.patient == Receiver).aid;
            Assert.That(pickup, Is.Not.Null);
            Assert.That(pickup.tissue, Is.EqualTo(tissue.instance));
            Assert.That(pickup.collected, Is.False);
            Assert.That(pickup.stock, Is.EqualTo(Store));
            // This 20x1 fixture puts storage at (18,0). (0,0) is a valid walkable
            // world cell, but is not an interaction stand of that one-cell storage.
            Assert.That(world.Grid.Contains(new CellCoord(0, 0)), Is.True);
            pickup.pickupX = 0; pickup.pickupY = 0;
            Assert.That(GridWorld.TryRecreate(corrupted, world, null, out _, out string failure), Is.False);
            Assert.That(failure, Is.Not.Empty);
            Assert.That(world.IndividualItems.TryRead(tissue.instance, out var after), Is.True);
            Assert.That(after.Container, Is.EqualTo(original.Container));
            Assert.That(after.Reserved, Is.EqualTo(original.Reserved));
            Assert.That(after.Condition, Is.EqualTo(original.Condition));
            Assert.That(after.Preservation, Is.EqualTo(original.Preservation));
            Assert.That(Tissue(world).tissue, Is.EqualTo(tissue.tissue));
            Assert.That(world.Bodies.TryReadPart(Donor, Slot, out var donorAfter), Is.True);
            Assert.That(world.Bodies.TryReadPart(Receiver, Slot, out var recipientAfter), Is.True);
            Assert.That(donorAfter.Missing, Is.EqualTo(donorPart.Missing));
            Assert.That(donorAfter.Health, Is.EqualTo(donorPart.Health));
            Assert.That(recipientAfter.Missing, Is.EqualTo(recipientPart.Missing));
            Assert.That(recipientAfter.Health, Is.EqualTo(recipientPart.Health));
            Assert.That(Dressings(world), Is.EqualTo(dressings));
            world = Reload(world);
            Until(world, () => !world.Medicine.HasRequest(Receiver), "The unmodified original pickup still restores and completes.");
            Assert.That(Graft(world, Receiver).TissueId, Is.EqualTo(tissue.tissue));
        }

        [Test]
        public static void RestoringAnOrganReturnOutsideItsStorageApproachesIsRejectedWithoutChangingTheLiveWorld()
        {
            var world = World(); Request(world, Extract, Donor);
            Until(world, () => Missing(world, Donor), "Extract the actual organ before reserving its return.");
            var tissue = Tissue(world);
            Until(world, () => world.CaptureCheckpoint(true).medical.tissueReturns.Any(row =>
                row.instance == tissue.instance && !string.IsNullOrEmpty(row.destination)), "The doctor reserves the organ's storage destination and return journey.");
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(world.CaptureCheckpoint(true)));
            var returning = saved.medical.tissueReturns.Single(row => row.instance == tissue.instance);
            Assert.That(returning.destination, Is.EqualTo(Store));
            Assert.That(world.Grid.Contains(new CellCoord(0, 0)), Is.True);
            Assert.That(world.IndividualItems.TryRead(tissue.instance, out var original), Is.True);
            Assert.That(original.Reserved, Is.True);
            Assert.That(world.Bodies.TryReadPart(Donor, Slot, out var donorBefore), Is.True);
            int dressings = Dressings(world);
            returning.x = 0; returning.y = 0;
            Assert.That(GridWorld.TryRecreate(saved, world, null, out _, out string failure), Is.False);
            Assert.That(failure, Is.Not.Empty);
            Assert.That(world.IndividualItems.TryRead(tissue.instance, out var after), Is.True);
            Assert.That(after.Container, Is.EqualTo(original.Container));
            Assert.That(after.Reserved, Is.True);
            Assert.That(after.Condition, Is.EqualTo(original.Condition));
            Assert.That(after.Preservation, Is.EqualTo(original.Preservation));
            Assert.That(Tissue(world).tissue, Is.EqualTo(tissue.tissue));
            Assert.That(world.Bodies.TryReadPart(Donor, Slot, out var donorAfter), Is.True);
            Assert.That(donorAfter.Health, Is.EqualTo(donorBefore.Health));
            Assert.That(donorAfter.Missing, Is.EqualTo(donorBefore.Missing));
            Assert.That(Dressings(world), Is.EqualTo(dressings));
            world = Reload(world);
            Until(world, () => Stored(world, tissue.instance), "The untouched original return still restores and delivers the same organ.");
        }

        [Test]
        public static void RestoringAnOrdinaryIndividualItemAsMedicalTissueReturnIsRejected()
        {
            var world = World(includeOrdinaryIndividual: true);
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(world.CaptureCheckpoint(true)));
            const string instance = "forged-medical-return";
            saved.itemInstances = saved.itemInstances.Concat(new[] { new SavedItemInstance
                { id = instance, item = "contract:ordinary-individual", container = IndividualContainerKey.Character(Doctor), condition = 1 } }).ToArray();
            saved.medical.tissueReturns = new[] { new SavedMedicalTissueReturn { actor = Doctor, instance = instance } };
            Assert.That(GridWorld.TryRecreate(saved, world, null, out _, out string failure), Is.False);
            Assert.That(failure, Is.Not.Empty);
            Assert.That(world.IndividualItems.TryRead(instance, out _), Is.False);
            Assert.That(Missing(world, Donor), Is.False);
            Assert.That(Missing(world, Receiver), Is.True);
            Assert.That(TissueCount(), Is.Zero);

            int TissueCount() => world.CaptureCheckpoint(true).medical.tissues.Length;
        }

        private static GridWorld World(bool includeOrdinaryIndividual = false, bool coldStore = false)
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            var assets = new List<Object>();
            T New<T>() where T : ScriptableObject { var value = ScriptableObject.CreateInstance<T>(); assets.Add(value); return value; }
            try
            {
                var biology = New<BodyBiologySO>(); Edit(biology, s => { Text(s, "id", "contract:human-biology"); Text(s, "label", "Contract biology"); });
                var graft = New<BodyGraftPolicySO>(); Edit(graft, s => { Bind(s, "compatibleBiologies", biology); Number(s, "rejectionPerSecond", 0); Number(s, "damagePerSecond", 0); });
                var lung = AssetDatabase.LoadAssetAtPath<BodySlotSO>(folder + "Human body slots/lung-left.asset");
                var breathing = AssetDatabase.LoadAssetAtPath<BodyCapacitySO>(folder + "Respiratory exchange.asset");
                Assert.That(lung, Is.Not.Null); Assert.That(breathing, Is.Not.Null);
                var tissue = New<BodyImplantSO>(); Edit(tissue, s => { Text(s, "id", "contract:living-lung"); Text(s, "label", "Contract lung");
                    s.FindProperty("replacesMissing").boolValue = true; Ref(s, "capacity", breathing); Ref(s, "graftPolicy", graft); });
                var preservation = New<PerishabilityProfileSO>(); Edit(preservation, s => { Text(s, "id", "contract:organ-life"); Number(s, "lifetimeSeconds", 10000); });
                var organ = New<WorldItemSO>(); Edit(organ, s => { Text(s, "id", Organ); Text(s, "displayName", "Contract organ");
                    s.FindProperty("handling").enumValueIndex = (int)WorldItemHandling.Individual; s.FindProperty("unitMassGrams").intValue = 100; Ref(s, "preservation", preservation); });
                WorldItemSO ordinary = null;
                if (includeOrdinaryIndividual)
                {
                    ordinary = New<WorldItemSO>();
                    Edit(ordinary, s => { Text(s, "id", "contract:ordinary-individual"); Text(s, "displayName", "Ordinary individual item");
                        s.FindProperty("handling").enumValueIndex = (int)WorldItemHandling.Individual; s.FindProperty("unitMassGrams").intValue = 100; });
                }
                var preparation = New<SurgicalPreparationEffectSO>();
                var removal = New<TissueSurgeryEffectSO>(); Edit(removal, s => { Ref(s, "tissue", tissue); Ref(s, "preservedOrgan", organ); s.FindProperty("extraction").boolValue = true; });
                var insertion = New<TissueSurgeryEffectSO>(); Edit(insertion, s => { Ref(s, "tissue", tissue); Ref(s, "preservedOrgan", organ); });
                var extraction = New<SurgerySO>(); ConfigureOperation(extraction, Extract, preparation, removal);
                var implantation = New<SurgerySO>(); ConfigureOperation(implantation, Implant, preparation, insertion);
                FacilityBlueprintSO cooler = null, generator = null;
                if (coldStore)
                {
                    var cooling = New<ThermalControlSO>(); Edit(cooling, s => {
                        s.FindProperty("intake").vector2IntValue = Vector2Int.zero;
                        s.FindProperty("exhaust").vector2IntValue = Vector2Int.left; });
                    var coolingPower = New<FacilityPowerSO>();
                    var generation = New<FacilityPowerSO>(); Edit(generation, s => s.FindProperty("generation").intValue = 40);
                    cooler = Blueprint("contract:organ-cooler", cooling, coolingPower);
                    generator = Blueprint("contract:organ-generator", generation);
                }
                var world = ResidentNeedTests.World(s => ResidentNeedTests.HoldNeedsAtFraction(s), catalog =>
                {
                    var items = catalog.FindProperty("items"); WorldItemSO dressing = null;
                    for (int i = 0; i < items.arraySize; i++) { var value = (WorldItemSO)items.GetArrayElementAtIndex(i).objectReferenceValue; if (value.Id == Dressing) dressing = value; }
                    Assert.That(dressing, Is.Not.Null); Edit(preparation, s => Ref(s, "dressing", dressing)); Append(items, organ);
                    if (ordinary != null) Append(items, ordinary);
                    var plans = catalog.FindProperty("bodyPlans"); var original = (BodyPlanSO)catalog.FindProperty("defaultBody").objectReferenceValue;
                    var body = Object.Instantiate(original); assets.Add(body);
                    Edit(body, s =>
                    {
                        Ref(s, "biology", biology);
                        var bindings = s.FindProperty("implants"); var row = bindings.GetArrayElementAtIndex(bindings.arraySize++);
                        RefRelative(row, "implant", tissue); var slots = row.FindPropertyRelative("slots"); slots.arraySize = 1; slots.GetArrayElementAtIndex(0).objectReferenceValue = lung;
                        var native = s.FindProperty("nativeTissues"); SerializedProperty attachment = null;
                        for (int i = 0; i < native.arraySize; i++) if (native.GetArrayElementAtIndex(i).FindPropertyRelative("slot").objectReferenceValue == lung) attachment = native.GetArrayElementAtIndex(i);
                        if (attachment == null) attachment = native.GetArrayElementAtIndex(native.arraySize++);
                        RefRelative(attachment, "slot", lung); RefRelative(attachment, "implant", tissue);
                    });
                    bool replaced = false;
                    for (int i = 0; i < plans.arraySize; i++) if (plans.GetArrayElementAtIndex(i).objectReferenceValue == original) { plans.GetArrayElementAtIndex(i).objectReferenceValue = body; replaced = true; }
                    Assert.That(replaced, Is.True); Ref(catalog, "defaultBody", body);
                    Append(catalog.FindProperty("surgeries"), extraction); Append(catalog.FindProperty("surgeries"), implantation);
                    if (coldStore) { Append(catalog.FindProperty("facilities"), cooler); Append(catalog.FindProperty("facilities"), generator); }
                }, height: 3);
                Assert.That(world.Construction.Workforce.TryAdd(Receiver, new CellCoord(4, 0), 4), Is.True);
                Assert.That(world.Construction.Workforce.TryAdd(Doctor, new CellCoord(9, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(Receiver), Is.True); Assert.That(world.Residents.TryEnroll(Doctor), Is.True);
                Assert.That(world.Facilities.TryPlaceForSetup("organ-bed", "medical-bed", new CellCoord(12, 0), 0, out var reason), Is.True, reason);
                Assert.That(world.Facilities.TryPlaceForSetup(Store, "warehouse", new CellCoord(18, 0), 0, out reason), Is.True, reason);
                Assert.That(world.Facilities.TryDepositItem(Store, Dressing, InitialDressings), Is.True);
                if (coldStore)
                {
                    var boundaries = new List<BoundaryEdit> {
                        new(new BoundaryCoord(17, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.ClosedDoor)),
                        new(new BoundaryCoord(20, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)),
                        new(new BoundaryCoord(17, 1, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)),
                        new(new BoundaryCoord(20, 1, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)) };
                    for (int x = 17; x < 20; x++)
                    {
                        boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                        boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, 2, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
                    }
                    Assert.That(world.TryChangeBoundaries(boundaries, out _, out var boundaryFailure), Is.True, boundaryFailure.ToString());
                    Assert.That(world.Facilities.TryPlaceForSetup("organ-cooler", cooler.Id, new CellCoord(17, 0), 0, out reason), Is.True, reason);
                    Assert.That(world.Facilities.TryPlaceForSetup("organ-generator", generator.Id, new CellCoord(16, 0), 0, out reason), Is.True, reason);
                }
                Assert.That(world.Bodies.TryReadPart(Donor, Slot, out var part), Is.True);
                Assert.That(world.Bodies.TryInjure(Donor, Slot, part.MaxHealth * .4), Is.True);
                Assert.That(world.Bodies.TrySever(Receiver, Slot), Is.True);
                return world;

                FacilityBlueprintSO Blueprint(string id, params FacilityFeatureSO[] features)
                {
                    var value = New<FacilityBlueprintSO>(); Edit(value, s => {
                        Text(s, "id", id);
                        var materials = s.FindProperty("materials"); materials.arraySize = 1;
                        RefRelative(materials.GetArrayElementAtIndex(0), "item", AssetDatabase.LoadAssetAtPath<WorldItemSO>(folder + "Wood.asset"));
                        materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 1;
                        var list = s.FindProperty("features"); list.arraySize = 0;
                        foreach (var feature in features) Append(list, feature);
                    }); return value;
                }
            }
            finally { foreach (var asset in assets) Object.DestroyImmediate(asset); }
        }

        private static void ConfigureOperation(SurgerySO operation, string id, SurgeryEffectSO preparation, SurgeryEffectSO action) => Edit(operation, s =>
        {
            Text(s, "id", id); Text(s, "displayName", id == Extract ? "Contract extraction" : "Contract implantation");
            var stages = s.FindProperty("stages"); stages.arraySize = 2;
            for (int i = 0; i < 2; i++) { var stage = stages.GetArrayElementAtIndex(i); stage.FindPropertyRelative("label").stringValue = i == 0 ? "Preparation" : "Organ exchange";
                stage.FindPropertyRelative("workSeconds").doubleValue = i == 0 ? 3 : 8; stage.FindPropertyRelative("effect").objectReferenceValue = i == 0 ? preparation : action;
                stage.FindPropertyRelative("requiredItemCount").intValue = 1; stage.FindPropertyRelative("baseSuccess").doubleValue = 1; }
        });
        private static bool ActiveStage(GridWorld world, string actor, int stage) => world.Medicine.TryRead(actor, out var order) && order.Progress > 0 && world.CaptureCheckpoint(true).medical.orders.Any(o => o.patient == actor && o.stage == stage);
        private static bool Missing(GridWorld world, string actor) => world.Bodies.TryReadPart(actor, Slot, out var part) && part.Missing;
        private static SavedMedicalTissue Tissue(GridWorld world) => world.CaptureCheckpoint(true).medical.tissues.Single();
        private static BodyGraftSnapshot Graft(GridWorld world, string actor) { var grafts = new List<BodyGraftSnapshot>(); world.Bodies.CollectGrafts(actor, grafts); return grafts.Single(g => g.Slot == Slot); }
        private static bool Stored(GridWorld world, string instance) => world.IndividualItems.TryRead(instance, out var physical) && !physical.Reserved && physical.Container == IndividualContainerKey.Facility(Store);
        private static int Dressings(GridWorld world) => world.Construction.SupplySnapshots.Sum(s => s.Inventory.Count(Dressing)) + world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(Dressing)) + world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(Dressing));
        private static void Request(GridWorld world, string procedure, string patient) => Assert.That(world.Medicine.TryRequest(procedure, patient, Slot, out var reason), Is.True, reason);
        private static GridWorld Reload(GridWorld world) { var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(world.CaptureCheckpoint(true))); Assert.That(GridWorld.TryRecreate(saved, world, null, out var loaded, out var reason), Is.True, reason); return loaded; }
        private static void Until(GridWorld world, Func<bool> reached, string detail) { for (int i = 0; i < 4000 && !reached(); i++) world.Tick(.1, Air); Assert.That(reached(), Is.True, detail); }
        private static void Edit(Object target, Action<SerializedObject> edit) { using var data = new SerializedObject(target); edit(data); data.ApplyModifiedPropertiesWithoutUndo(); }
        private static void Text(SerializedObject data, string field, string value) => data.FindProperty(field).stringValue = value;
        private static void Number(SerializedObject data, string field, double value) => data.FindProperty(field).doubleValue = value;
        private static void Ref(SerializedObject data, string field, Object value) => data.FindProperty(field).objectReferenceValue = value;
        private static void RefRelative(SerializedProperty data, string field, Object value) => data.FindPropertyRelative(field).objectReferenceValue = value;
        private static void Bind(SerializedObject data, string field, Object value) { var list = data.FindProperty(field); list.arraySize = 1; list.GetArrayElementAtIndex(0).objectReferenceValue = value; }
        private static void Append(SerializedProperty list, Object value) { int count = list.arraySize; list.arraySize = count + 1; list.GetArrayElementAtIndex(count).objectReferenceValue = value; }
    }
}
