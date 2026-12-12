using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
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
    public static class MedicalRequestContractTests
    {
        private const string Patient = ResidentNeedTests.Person, Doctor = "request-doctor", Store = "request-stock";
        private const string Item = "item:wound-dressing", Procedure = "test:requested-medication", Substance = "test:request-substance";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        public static void Verify()
        {
            HealthyWalkingPatientFetchesAndReceivesOneRequestedDose();
            CarriedMedicationSurvivesNearbyHandwashingAndCompletesTheSameRequest(false);
            CarriedMedicationSurvivesNearbyHandwashingAndCompletesTheSameRequest(true);
            CancellationPreservesPhysicalStockAndReleasesClaims(false);
            CancellationPreservesPhysicalStockAndReleasesClaims(true);
            foreach (string phase in new[] { "walking", "pickup", "treatment" }) RequestRestoresAcrossJsonAtEachPhase(phase);
        }

        [Test]
        public static void HealthyWalkingPatientFetchesAndReceivesOneRequestedDose()
        {
            var world = World();
            Request(world);
            Assert.That(world.Medicine.TryRequest(Procedure, Patient, Root(world), out _), Is.False, "A patient cannot duplicate a pending request.");
            Until(world, () => world.Medicine.TryRead(Patient, out _), "The medical worker collects stock and begins the requested treatment.");
            Assert.That(Bag(world), Is.EqualTo(1));
            Assert.That(world.Medicine.TryReadRescue(Patient, out var admitted) && admitted.Phase == RescuePhase.InBed, Is.True);
            Until(world, () => !world.Medicine.HasRequest(Patient), "The requested treatment completes.");
            AssertDose(world);
            var clinicianSubstances = new List<BodySubstanceSnapshot>();
            world.Bodies.CollectSubstances(Doctor, clinicianSubstances);
            Assert.That(clinicianSubstances, Is.Empty, "The carried dose belongs to the patient.");
            for (int i = 0; i < 300; i++) world.Tick(.1, Air);
            Assert.That(Physical(world), Is.EqualTo(1), "A completed request must not automatically repeat.");
            Assert.That(world.Medicine.TryRead(Patient, out _), Is.False);
        }

        [Test]
        public static void BedsideMealCannotDisplaceTheCarriedDoseDuringHandwashing()
        {
            var world = World(handwashing: true);
            Assert.That(world.Facilities.TryPlaceForSetup("wash", "wash-tub", new CellCoord(6, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem("wash", "drinking-water", 2), Is.True);
            Request(world);
            Until(world, () => world.Residents.TryRead(Doctor, out var doctor) && doctor.ActivityId == "activity:handwash" &&
                doctor.UsingFacility && Bag(world) == 1, "The clinician must wash while carrying the patient's dose.");
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            saved.residents.actors.Single(a => a.id == Patient).needs.Single(n => n.id == ResidentNeedTests.Hunger).value = .01f;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out reason), Is.True, reason);
            world = loaded;
            const string nurse = "other-caregiver";
            Assert.That(world.Construction.Workforce.TryAdd(nurse, new CellCoord(16, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(nurse), Is.True);
            Assert.That(world.Facilities.TryDepositItem(Store, "ration-plate", 1), Is.True);
            world.Tick(.1, Air);
            var patient = world.CaptureCheckpoint(true).medical.rescues.Single(r => r.patient == Patient);
            Assert.That(patient.helper, Is.EqualTo(Doctor));
            Assert.That(patient.aid, Is.Not.Null);
            Assert.That(patient.aid.preparingHands && patient.aid.collected, Is.True);
            Assert.That(patient.aid.procedure, Is.EqualTo(Procedure));
            Assert.That(Bag(world), Is.EqualTo(1));
            Assert.That(world.Construction.SupplySnapshots.Single(s => s.Id == Store).Inventory.Available("ration-plate"), Is.EqualTo(1));
            Until(world, () => !world.Medicine.HasRequest(Patient), "The original clinician must complete the dose exactly once.");
            AssertDose(world);
            Assert.That(Physical(world), Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void CarriedMedicationSurvivesNearbyHandwashingAndCompletesTheSameRequest(bool cancel)
        {
            const string basin = "request-handwash";
            var world = World(handwashing: true);
            Assert.That(world.Facilities.TryPlaceForSetup(basin, "wash-tub", new CellCoord(6, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem(basin, "drinking-water", 2), Is.True);
            HygieneReading Hands()
            {
                Assert.That(world.Residents.TryReadHygiene(Doctor, out var reading), Is.True);
                return reading;
            }
            int Water()
            {
                Assert.That(world.Facilities.TryGetSnapshot(basin, out var station), Is.True);
                return station.Inventory.Count("drinking-water");
            }
            int Washes() => world.Residents.GetRecentActivity(Doctor)
                .Where(row => row.KindId == "journal:facility-use" && row.Description.Contains(basin)).Sum(row => row.Count);
            string State()
            {
                world.Residents.TryRead(Doctor, out var doctor);
                var worker = world.Construction.Workforce.WorkerSnapshots.Single(row => row.Id == Doctor);
                return $"request={world.Medicine.HasRequest(Patient)}; bag={Bag(world)}; hands={Hands().DirtyHands}; soil={Hands().Soil}; " +
                    $"activity={doctor.ActivityId}; action={doctor.Action}; using={doctor.UsingFacility}; elapsed={doctor.FacilityUseSeconds}/{doctor.FacilityUseDuration}; " +
                    $"worker={worker.Stage}@{worker.Cell}; escort={worker.Escorting}; water={Water()}; washes={Washes()}";
            }
            var trace = new List<string>();
            string last = null;
            double clock = 0;
            void Trace()
            {
                var worker = world.Construction.Workforce.WorkerSnapshots.Single(row => row.Id == Doctor);
                world.Residents.TryRead(Doctor, out var resident);
                world.Medicine.TryReadRescue(Patient, out var rescue);
                var key = $"{Bag(world)}/{Hands().DirtyHands}/{Hands().Soil}/{Water()}/{Washes()}/{worker.Stage}/{worker.Cell}/{worker.Escorting}/{resident.ActivityId}/{resident.UsingFacility}/{rescue.RescuerId}/{world.Medicine.HasRequest(Patient)}/{world.Medicine.TryRead(Patient, out _)}";
                if (key == last) return;
                last = key;
                trace.Add($"t={clock:F1} helper={rescue.RescuerId} treatment={world.Medicine.TryRead(Patient, out _)}; " + State());
            }
            string Diagnosis() => State() + "\nTRANSITIONS\n" + string.Join("\n", trace);
            void Stepped() { clock += .1; Trace(); }
            Trace();
            Assert.That(Hands().DirtyHands, Is.False);
            Request(world);
            Until(world, () => Bag(world) == 1 && Hands().DirtyHands, "The actual medication pickup must dirty the clinician's hands.", Diagnosis, Stepped);
            Assert.That(Hands().Body, Is.EqualTo(BodyCleanliness.Normal));
            Assert.That(Hands().Soil, Is.EqualTo(.1).Within(1e-8));
            Until(world, () => world.Residents.TryRead(Doctor, out var doctor) && doctor.ActivityId == "activity:handwash" && doctor.UsingFacility,
                "The clinician must actually wash while retaining the collected medication.", Diagnosis, Stepped);
            Assert.That(Bag(world), Is.EqualTo(1));
            Assert.That(world.Medicine.HasRequest(Patient), Is.True);
            Assert.That(world.Residents.TryRead(Doctor, out var washing), Is.True);
            Assert.That(washing.FacilityUseDuration, Is.EqualTo(2).Within(1e-8));
            Assert.That(Water(), Is.EqualTo(1));
            var substances = new List<BodySubstanceSnapshot>();
            world.Bodies.CollectSubstances(Patient, substances);
            Assert.That(substances, Is.Empty, "Washing cannot administer the carried dose.");
            world.Tick(.5, Air); clock += .5; Trace();
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out reason), Is.True, reason);
            world = loaded; trace.Add("JSON RESTORED"); Trace();
            Assert.That(Bag(world), Is.EqualTo(1), Diagnosis());
            Assert.That(world.Medicine.HasRequest(Patient), Is.True, Diagnosis());
            Assert.That(Water(), Is.EqualTo(1), Diagnosis());
            if (cancel)
            {
                Assert.That(world.Medicine.TryCancel(Patient), Is.True);
                Assert.That(world.Medicine.HasRequest(Patient), Is.False);
                Assert.That(Physical(world), Is.EqualTo(2));
                Until(world, () => Available(world) == 2, "Cancelling the washing request must release and return the unused medication.", Diagnosis, Stepped);
                var unused = new List<BodySubstanceSnapshot>();
                world.Bodies.CollectSubstances(Patient, unused);
                Assert.That(unused, Is.Empty);
                Assert.That(Water(), Is.EqualTo(1));
                return;
            }
            world.Tick(.5, Air); clock += .5; Trace();
            Assert.That(Hands().DirtyHands, Is.True, Diagnosis());
            Assert.That(Bag(world), Is.EqualTo(1), Diagnosis());
            Until(world, () => !Hands().DirtyHands, "The real two-second wash must finish.", Diagnosis, Stepped);
            Assert.That(Bag(world), Is.EqualTo(1), Diagnosis());
            Assert.That(world.Medicine.HasRequest(Patient), Is.True, Diagnosis());
            Until(world, () => world.Medicine.TryRead(Patient, out var treatment) && treatment.ClinicianId == Doctor,
                "The same clinician must resume the pending treatment after washing.", Diagnosis, Stepped);
            Until(world, () => !world.Medicine.HasRequest(Patient), "The original request must complete once.", Diagnosis, Stepped);
            AssertDose(world);
            Assert.That(Bag(world), Is.Zero);
            Assert.That(Water(), Is.EqualTo(1), Diagnosis());
            Assert.That(Washes(), Is.EqualTo(1), Diagnosis());
            Assert.That(Hands().DirtyHands, Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void CancellationPreservesPhysicalStockAndReleasesClaims(bool collected)
        {
            var world = World();
            Request(world);
            Until(world, () => collected ? Bag(world) == 1 : StockReserved(world), "The worker reaches the requested cancellation boundary.");
            Assert.That(world.Medicine.TryCancel(Patient), Is.True);
            Assert.That(world.Medicine.HasRequest(Patient), Is.False);
            Assert.That(world.Medicine.TryRead(Patient, out _), Is.False);
            Assert.That(Physical(world), Is.EqualTo(2), "Cancellation cannot consume or duplicate medication.");
            var values = new List<BodySubstanceSnapshot>();
            world.Bodies.CollectSubstances(Patient, values);
            Assert.That(values, Is.Empty, "Cancelled care must not administer a dose.");
            Until(world, () => Available(world) == 2, "All unused medication reservations are released.");
            Assert.That(world.Medicine.TryCancel(Patient), Is.False);
        }

        [TestCase("walking")]
        [TestCase("pickup")]
        [TestCase("treatment")]
        public static void RequestRestoresAcrossJsonAtEachPhase(string phase)
        {
            var world = World(); Request(world);
            Until(world, () => phase == "walking" ? world.Medicine.TryReadRescue(Patient, out var rescue) && rescue.Phase == RescuePhase.WalkingToBed :
                phase == "pickup" ? StockReserved(world) : world.Medicine.TryRead(Patient, out var treatment) && treatment.Progress > 0,
                "Reach " + phase + " before serializing.");
            double progress = world.Medicine.TryRead(Patient, out var before) ? before.Progress : 0;
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            world = restored;
            Assert.That(world.Medicine.HasRequest(Patient), Is.True);
            Assert.That(Physical(world), Is.EqualTo(2));
            if (phase == "treatment")
            {
                Assert.That(world.Medicine.TryRead(Patient, out var after), Is.True);
                Assert.That(after.Progress, Is.EqualTo(progress).Within(1e-9));
            }
            Until(world, () => !world.Medicine.HasRequest(Patient), "Restored request completes once.");
            AssertDose(world);
        }

        private static GridWorld World(bool handwashing = false)
        {
            var assets = new List<Object>();
            T New<T>() where T : ScriptableObject { var value = ScriptableObject.CreateInstance<T>(); assets.Add(value); return value; }
            try
            {
                var substance = New<BodySubstanceSO>();
                Edit(substance, s => { s.FindProperty("id").stringValue = Substance; s.FindProperty("label").stringValue = "Request medication"; s.FindProperty("clearancePerSecond").doubleValue = .00001; });
                var medication = New<BodyMedicationSO>();
                var effect = New<MedicationEffectSO>(); Edit(effect, s => s.FindProperty("medication").objectReferenceValue = medication);
                var operation = New<SurgerySO>();
                Edit(operation, s => { s.FindProperty("id").stringValue = Procedure; s.FindProperty("displayName").stringValue = "Requested medication";
                    s.FindProperty("workSeconds").doubleValue = 8; s.FindProperty("baseSuccess").doubleValue = 1; s.FindProperty("effect").objectReferenceValue = effect; });
                ResidentHygieneProfileSO hygiene = null;
                if (handwashing)
                {
                    hygiene = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentHygieneProfileSO>("Assets/Settings/World/Hygiene/Character hygiene.asset"));
                    assets.Add(hygiene);
                    Edit(hygiene, data =>
                    {
                        data.FindProperty("dailySoil").doubleValue = 0;
                        data.FindProperty("contactSoil").GetArrayElementAtIndex((int)HygieneContact.RawMeat).doubleValue = .1;
                    });
                }
                var world = ResidentNeedTests.World(s =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(s);
                    if (handwashing) s.FindProperty("hygiene").objectReferenceValue = hygiene;
                }, catalog =>
                {
                    var items = catalog.FindProperty("items"); WorldItemSO material = null;
                    for (int i = 0; i < items.arraySize; i++) { var item = (WorldItemSO)items.GetArrayElementAtIndex(i).objectReferenceValue; if (item.Id == Item) material = item; }
                    Assert.That(material, Is.Not.Null);
                    if (handwashing) Edit(hygiene, data =>
                    {
                        var contacts = data.FindProperty("itemContacts"); contacts.arraySize = 1;
                        var row = contacts.GetArrayElementAtIndex(0);
                        row.FindPropertyRelative("item").objectReferenceValue = material;
                        row.FindPropertyRelative("use").enumValueIndex = (int)HygieneItemUse.Handling;
                        row.FindPropertyRelative("contact").enumValueIndex = (int)HygieneContact.RawMeat;
                    });
                    Edit(medication, s => { s.FindProperty("id").stringValue = "test:request-medication"; s.FindProperty("label").stringValue = "Request medication";
                        s.FindProperty("item").objectReferenceValue = material; var ingredients = s.FindProperty("ingredients"); ingredients.arraySize = 1;
                        ingredients.GetArrayElementAtIndex(0).FindPropertyRelative("substance").objectReferenceValue = substance;
                        ingredients.GetArrayElementAtIndex(0).FindPropertyRelative("amount").doubleValue = 1; });
                    var plans = catalog.FindProperty("bodyPlans"); var originalDefault = catalog.FindProperty("defaultBody").objectReferenceValue;
                    for (int i = 0; i < plans.arraySize; i++)
                    {
                        var original = (BodyPlanSO)plans.GetArrayElementAtIndex(i).objectReferenceValue;
                        var clone = Object.Instantiate(original); assets.Add(clone);
                        Edit(clone, body =>
                        {
                            var originalProfile = body.FindProperty("healthProfile").objectReferenceValue as BodyHealthProfileSO;
                            var profile = originalProfile ? Object.Instantiate(originalProfile) : New<BodyHealthProfileSO>();
                            if (originalProfile) assets.Add(profile);
                            Edit(profile, health => { Append(health, "substances", substance); Append(health, "medications", medication); });
                            body.FindProperty("healthProfile").objectReferenceValue = profile;
                        });
                        plans.GetArrayElementAtIndex(i).objectReferenceValue = clone;
                        if (original == originalDefault) catalog.FindProperty("defaultBody").objectReferenceValue = clone;
                    }
                    var surgeries = catalog.FindProperty("surgeries");
                    int added = surgeries.arraySize;
                    surgeries.arraySize = added + 1;
                    surgeries.GetArrayElementAtIndex(added).objectReferenceValue = operation;
                }, height: 3);
                Assert.That(world.Construction.Workforce.TryAdd(Doctor, new CellCoord(9, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(Doctor), Is.True);
                Assert.That(world.Facilities.TryPlaceForSetup("request-bed", "medical-bed", new CellCoord(12, 0), 0, out var reason), Is.True, reason);
                Assert.That(world.Facilities.TryPlaceForSetup(Store, "warehouse", new CellCoord(18, 0), 0, out reason), Is.True, reason);
                Assert.That(world.Facilities.TryDepositItem(Store, Item, 2), Is.True);
                return world;
            }
            finally { foreach (var asset in assets) Object.DestroyImmediate(asset); }
        }

        private static void Edit(Object target, Action<SerializedObject> edit) { using var data = new SerializedObject(target); edit(data); data.ApplyModifiedPropertiesWithoutUndo(); }
        private static void Append(SerializedObject data, string field, Object asset) { var list = data.FindProperty(field); int count = list.arraySize; list.arraySize = count + 1; list.GetArrayElementAtIndex(count).objectReferenceValue = asset; }
        private static string Root(GridWorld world) { for (int i = 0; i < world.Bodies.GetPartCount(Patient); i++) if (world.Bodies.TryReadPart(Patient, i, out var part) && part.ParentId == null) return part.Id; throw new InvalidOperationException("Missing root."); }
        private static void Request(GridWorld world) => Assert.That(world.Medicine.TryRequest(Procedure, Patient, Root(world), out var reason), Is.True, reason);
        private static int Bag(GridWorld world) => world.Construction.Workforce.WorkerSnapshots.Single(w => w.Id == Doctor).Bag.Count(Item);
        private static bool StockReserved(GridWorld world) => world.Construction.SupplySnapshots.Any(s => s.Id == Store && s.Inventory.Count(Item) == 2 && s.Inventory.Available(Item) == 1);
        private static int Physical(GridWorld world) => world.Construction.SupplySnapshots.Sum(s => s.Inventory.Count(Item)) + world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(Item)) + world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(Item));
        private static int Available(GridWorld world) => world.Construction.SupplySnapshots.Sum(s => s.Inventory.Available(Item)) + world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Available(Item)) + world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Available(Item));
        private static void AssertDose(GridWorld world) { var values = new List<BodySubstanceSnapshot>(); world.Bodies.CollectSubstances(Patient, values); Assert.That(values.Single().Id, Is.EqualTo(Substance)); Assert.That(values.Single().Amount, Is.InRange(.99, 1)); Assert.That(Physical(world), Is.EqualTo(1)); }
        private static void Until(GridWorld world, Func<bool> reached, string detail, Func<string> diagnostics = null, Action afterTick = null) { for (int i = 0; i < 3000 && !reached(); i++) { world.Tick(.1, Air); afterTick?.Invoke(); } Assert.That(reached(), Is.True, detail + (diagnostics == null ? "" : " / " + diagnostics())); }
    }
}
