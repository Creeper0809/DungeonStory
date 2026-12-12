using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Spatial;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureUrgentPregnancyNotifications(VisualElement root)
        {
            string sourcePath = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HEALTH_NOTIFICATIONS_SOURCE");
            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
                throw new ArgumentException("Pass the completed health film's JSON through DUNGEONSTORY_AUDIT_HEALTH_NOTIFICATIONS_SOURCE.");
            var data = JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(sourcePath));
            WorldContentCatalogSO catalog;
            using (var sceneHost = new SerializedObject(host))
            using (var definition = new SerializedObject(sceneHost.FindProperty("definition").objectReferenceValue))
                catalog = (WorldContentCatalogSO)definition.FindProperty("content").objectReferenceValue;
            BodyPlanSO selectedPlan = null; BodyPregnancySO pregnancyDefinition = null;
            BodyPregnancyComplicationSO complication = null; string treatment = null;
            using (var content = new SerializedObject(catalog))
            {
                var plans = content.FindProperty("bodyPlans");
                for (int i = 0; i < plans.arraySize && !complication; i++)
                {
                    var plan = plans.GetArrayElementAtIndex(i).objectReferenceValue as BodyPlanSO;
                    if (!plan || !data.construction.workers.Any(w => w.body?.planId == plan.Id)) continue;
                    using var body = new SerializedObject(plan);
                    var pregnancy = body.FindProperty("pregnancy").objectReferenceValue as BodyPregnancySO;
                    var profile = body.FindProperty("healthProfile").objectReferenceValue as BodyHealthProfileSO;
                    if (!pregnancy || !profile) continue;
                    using var health = new SerializedObject(profile); var rules = health.FindProperty("complications");
                    if (rules.arraySize == 0) continue;
                    complication = rules.GetArrayElementAtIndex(0).objectReferenceValue as BodyPregnancyComplicationSO;
                    selectedPlan = plan; pregnancyDefinition = pregnancy;
                }
                var surgeries = content.FindProperty("surgeries");
                for (int i = 0; i < surgeries.arraySize; i++)
                {
                    var surgery = surgeries.GetArrayElementAtIndex(i).objectReferenceValue as SurgerySO;
                    if (!surgery) continue;
                    using var definition = new SerializedObject(surgery);
                    if (definition.FindProperty("effect").objectReferenceValue is PregnancyStabilizationEffectSO) { treatment = surgery.Id; break; }
                }
            }
            Assert.That(selectedPlan && pregnancyDefinition && complication, Is.True, "The current catalog must provide a pregnancy complication for a saved worker.");
            Assert.That(treatment, Is.Not.Null, "A real stabilization procedure must be authored.");
            var mother = data.construction.workers.First(w => w.body?.planId == selectedPlan.Id);
            string actor = mother.id, partner = data.construction.workers.First(w => w.id != actor).id;
            using (var pregnancy = new SerializedObject(pregnancyDefinition)) mother.body.sex = (CharacterSex)pregnancy.FindProperty("carryingSex").intValue;
            double progress, severity;
            using (var risk = new SerializedObject(complication))
            {
                progress = Math.Max(.8, Math.Max(risk.FindProperty("viableProgress").doubleValue, risk.FindProperty("fromProgress").doubleValue));
                severity = (1 + risk.FindProperty("emergencyThreshold").doubleValue) * .5;
            }
            Assert.That(progress, Is.LessThan(1), "This fixture needs a viable preterm emergency.");
            // Controlled imported state, using the public save schema; no final resolved state is injected.
            mother.body.hasPregnancy = true; mother.body.coParent = null; mother.body.gestation = 0;
            mother.body.pregnancy = new SavedGestation { id = Guid.NewGuid().ToString("N"), partner = partner, progress = progress, fetalHealth = .8,
                complications = new[] { new SavedPregnancyComplication { id = complication.Id, severity = severity } } };
            // The film used a catalog-only world, with no scenario travel schedules. Restore against that same configuration.
            var template = catalog.CreateWorld(data.width, data.height, new CellData(TerrainKind.Ground, CellArea.Interior), null,
                Array.Empty<BuilderProfileSO>(), null, new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                    Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
            Assert.That(GridWorld.TryRecreate(data, template, null, out var world, out var failure), Is.True, failure);
            host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
            var camera = host.WorldCamera; var oldPosition = camera.transform.position; float oldSize = camera.orthographicSize;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(world.Grid.Width * .5f, 3, -10));
            camera.orthographicSize = 5;
            string letterName = "urgent-pregnancy-" + actor;
            try
            {
                var wait1 = WaitForHealthUi(() => root.Q<Button>(letterName) != null, "The current urgent pregnancy appears in the real HUD.");
                while (wait1.MoveNext()) yield return wait1.Current;
                Assert.That(root.Query<Button>(name: letterName).ToList().Count, Is.EqualTo(1));
                for (int i = 0; i < 4; i++) { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
                SaveDemoGame("health-pregnancy-alert.png");
                ClickHealthUi(root, letterName);
                Assert.That(root.Q<Button>("event-popup-accept").text, Is.EqualTo("건강 확인"));
                for (int i = 0; i < 4; i++) { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
                SaveDemoGame("health-pregnancy-popup.png");
                ClickHealthUi(root, "event-popup-accept");
                Assert.That(root.Q<Button>("inspect-tab-health").ClassListContains("tab-selected"), Is.True);
                Assert.That(root.Q<Toggle>("medical-expanded").value, Is.True);
                Assert.That(root.Q<DropdownField>("body-part").value, Is.Not.Null.And.Not.Empty);
                for (int i = 0; i < 4; i++) { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
                SaveDemoGame("health-pregnancy-inspector.png");
                // Wait out any preceding live cue before checking that restoration does not play another one.
                var wait2 = WaitForHealthUi(() => HealthChimeSilent(), "Any previous HUD cue finishes.");
                while (wait2.MoveNext()) yield return wait2.Current;
                var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(host.World.CaptureCheckpoint(true)));
                Assert.That(GridWorld.TryRecreate(saved, host.World, null, out var restored, out failure), Is.True, failure);
                var oldLetter = root.Q<Button>(letterName);
                host.ReplaceWorld(restored, host.Coordinates); host.SetSimulationSpeed(0);
                for (int i = 0; i < 3; i++) { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
                var wait3 = WaitForHealthUi(() => root.Q<Button>(letterName) != null && !ReferenceEquals(root.Q<Button>(letterName), oldLetter) && ReferenceEquals(host.World, restored), "Restoration rebuilds one current-state urgent letter.");
                while (wait3.MoveNext()) yield return wait3.Current;
                Assert.That(root.Query<Button>(name: letterName).ToList().Count, Is.EqualTo(1));
                Assert.That(HealthChimeSilent(), Is.True, "Restoration must not replay the urgent notification sound.");
                ClickHealthUi(root, letterName); ClickHealthUi(root, "event-popup-accept");
                root.Q<DropdownField>("medical-procedure").value = treatment;
                var wait4 = WaitForHealthUi(() => root.Q<Button>("facility-medical-start").enabledInHierarchy, "The actual stabilization request becomes available.");
                while (wait4.MoveNext()) yield return wait4.Current;
                ClickHealthUi(root, "facility-medical-start");
                Assert.That(host.World.Medicine.HasRequest(actor), Is.True);
                double until = Time.realtimeSinceStartupAsDouble + 40;
                var air = new EnvironmentStepInputs(20, 70);
                while (host.World.Medicine.HasRequest(actor))
                {
                    if (Time.realtimeSinceStartupAsDouble > until) throw new TimeoutException("Real pregnancy stabilization did not complete.");
                    host.World.Tick(.25, air); EditorApplication.QueuePlayerLoopUpdate(); yield return null;
                }
                Assert.That(host.World.Bodies.TryReadPregnancy(actor, out var state), Is.True);
                Assert.That(state.UrgentDelivery, Is.False, "The real treatment must resolve urgency without resetting pregnancy.");
                Assert.That(state.Id, Is.EqualTo(mother.body.pregnancy.id));
                var wait5 = WaitForHealthUi(() => root.Q<Button>(letterName) == null, "Resolved urgency removes the letter.");
                while (wait5.MoveNext()) yield return wait5.Current;
                SaveDemoGame("health-pregnancy-resolved.png");
                File.WriteAllText(EvidencePath("health-pregnancy-alert.txt"),
                    "PASS actual HUD urgent letter, popup click, current character health tab, one silent letter after full-world JSON recreation, real stabilization request/completion, and urgency removal.\n" +
                    "Controlled fixture: imported valid preterm pregnancy and complication severity into an existing completed organ-film world. Sex is set to the authored carrying sex. Final pregnancy/urgency was changed only by actual gameplay treatment.\n" +
                    "source=" + sourcePath + "\nactor=" + actor + "\npregnancy=" + state.Id + "\n");
            }
            finally { host.SetSimulationSpeed(0); camera.transform.position = oldPosition; camera.orthographicSize = oldSize; }
        }

        private static IEnumerator WaitForHealthUi(Func<bool> ready, string message)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 10;
            while (!ready()) { if (Time.realtimeSinceStartupAsDouble > deadline) Assert.Fail(message); EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
        }
        private static void ClickHealthUi(VisualElement root, string name)
        {
            var button = root.Q<Button>(name); Assert.That(button, Is.Not.Null, name); Assert.That(button.enabledInHierarchy, Is.True, name);
            using var submit = NavigationSubmitEvent.GetPooled(); submit.target = button; button.SendEvent(submit);
        }
        private static bool HealthChimeSilent()
        {
            foreach (var source in host.GetComponentsInChildren<AudioSource>(true))
                if (source.gameObject.name == "HUD event audio" && source.isPlaying) return false;
            return true;
        }
    }
}
