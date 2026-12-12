using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static void ConfigureHealthStatusParts()
        {
            RequireBatch();
            WorldHealthSilhouetteAuthoring.EnsureAssets();
            foreach (string kind in new[] { "Human", "Insect" })
            {
                string folder = "Assets/Settings/World/SandboxContent/";
                var body = AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.BodyPlanSO>(folder + kind + " body.asset");
                var torso = AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.BodySlotSO>(folder + kind + " body slots/torso.asset");
                Assert.That(body && torso, Is.True);
                foreach (string guid in AssetDatabase.FindAssets("t:CharacterRenderRigSO", new[] { folder + "Equipment/Appearance" }))
                {
                    var rig = AssetDatabase.LoadAssetAtPath<DungeonStory.World.Presentation.CharacterRenderRigSO>(AssetDatabase.GUIDToAssetPath(guid));
                    var serialized = new SerializedObject(rig);
                    if (serialized.FindProperty("bodyPlan").objectReferenceValue != body) continue;
                    serialized.FindProperty("medicalStatusSlot").objectReferenceValue = torso;
                    if (serialized.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(rig);
                }
            }
        }

        private static IEnumerator CaptureHealthMap(VisualElement root)
        {
            void Click(string name)
            {
                var button = root.Q<Button>(name); Assert.That(button, Is.Not.Null, name);
                using var evt = NavigationSubmitEvent.GetPooled(); evt.target = button; button.SendEvent(evt);
            }
            var world = host.World; var bodies = world.Bodies;
            string human = world.Residents.EnrolledResidents[0];
            Assert.That(bodies.ReadBodyPlan(human), Is.EqualTo("body:human"));
            root.Q<Toggle>("medical-expanded").value = false;
            for (double until = Time.realtimeSinceStartupAsDouble + .3; Time.realtimeSinceStartupAsDouble < until;) yield return null;
            VisualElement Region(string slot) => root.Q("health-region-" + slot);
            Color Tint(string slot) => Region(slot).resolvedStyle.unityBackgroundImageTintColor;
            bool Shown(string slot) => Region(slot).resolvedStyle.display != DisplayStyle.None;
            void ClickFigure(Vector2 point)
            {
                var figure = root.Q("health-figure");
                using var evt = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, button = 0, mousePosition = point });
                evt.target = figure; figure.SendEvent(evt);
            }
            var healthy = Tint("arm:left");
            Assert.That(healthy.maxColorComponent, Is.LessThan(.12f), "Healthy regions must be a dark silhouette.");
            Assert.That(root.Q("health-figure").Query<Image>().ToList(), Is.Empty, "The medical silhouette must not reuse coloured character artwork.");
            bool Listed(string slot) => root.Q<Button>("health-part-" + slot).resolvedStyle.display != DisplayStyle.None;
            Assert.That(root.Query<Button>(className: "health-part-row").ToList().Count(b => b.resolvedStyle.display != DisplayStyle.None), Is.Zero,
                "Normal body parts must not fill the condition list.");
            Assert.That(root.Q("health-legend"), Is.Null);
            Assert.That(root.Q("resident-fertility"), Is.Null);
            var contraception = root.Q<Label>("health-procedure-torso");
            Assert.That(contraception.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            Assert.That(Shown("stomach"), Is.False); Assert.That(Shown("brain"), Is.False);
            // Isolate one internal injury before other conditions are introduced.
            Assert.That(bodies.TryReadPart(human, "stomach", out var stomach), Is.True);
            Assert.That(bodies.TryInjure(human, "stomach", stomach.MaxHealth * .6), Is.True);
            for (double until = Time.realtimeSinceStartupAsDouble + .3; Time.realtimeSinceStartupAsDouble < until;) yield return null;
            Assert.That(Tint("torso"), Is.EqualTo(healthy));
            Assert.That(Shown("stomach"), Is.True); Assert.That(Tint("stomach"), Is.Not.EqualTo(healthy));
            Assert.That(Tint("head"), Is.EqualTo(healthy));
            Assert.That(Tint("arm:left"), Is.EqualTo(healthy));
            Assert.That(root.Query<Button>(className: "health-part-row").ToList().Count(b => b.resolvedStyle.display != DisplayStyle.None), Is.EqualTo(1));
            Assert.That(Listed("stomach"), Is.True); Assert.That(Listed("torso"), Is.False);
            Click("health-part-stomach");
            for (int i = 0; i < 10; i++) yield return null;
            SaveDemoGame("health-internal-stomach.png");
            var stomachPoint = Region("stomach").worldBound.center;
            ClickFigure(stomachPoint); Assert.That(root.Q<DropdownField>("body-part").value, Is.EqualTo("stomach"));
            Assert.That(bodies.TryTreat(human, "stomach", stomach.MaxHealth), Is.True);
            for (double until = Time.realtimeSinceStartupAsDouble + .3; Time.realtimeSinceStartupAsDouble < until;) yield return null;
            Assert.That(Tint("torso"), Is.EqualTo(healthy)); Assert.That(Listed("stomach"), Is.False);
            Assert.That(Shown("stomach"), Is.False);
            ClickFigure(stomachPoint); Assert.That(root.Q<DropdownField>("body-part").value, Is.EqualTo("torso"), "A hidden organ must not intercept the body's click.");
            var organs = new[] { ("brain", .2), ("heart", .65), ("lung:left", .35), ("lung:right", .3), ("liver", .4),
                ("stomach", .6), ("kidney:left", .3), ("kidney:right", .45) };
            foreach (var organ in organs)
            {
                Assert.That(bodies.TryReadPart(human, organ.Item1, out var part), Is.True);
                Assert.That(bodies.TryInjure(human, organ.Item1, part.MaxHealth * organ.Item2), Is.True);
            }
            for (double until = Time.realtimeSinceStartupAsDouble + .3; Time.realtimeSinceStartupAsDouble < until;) yield return null;
            foreach (var organ in organs) Assert.That(Shown(organ.Item1), Is.True, organ.Item1);
            Assert.That(Tint("head"), Is.EqualTo(healthy)); Assert.That(Tint("torso"), Is.EqualTo(healthy));
            Click("health-part-lung:left");
            for (int i = 0; i < 5; i++) yield return null;
            var heartBounds = Region("heart").worldBound;
            var overlap = heartBounds.position + Vector2.Scale(heartBounds.size, new Vector2(.2f, .45f));
            ClickFigure(overlap); Assert.That(root.Q<DropdownField>("body-part").value, Is.EqualTo("lung:left"));
            Click("health-part-heart");
            for (int i = 0; i < 5; i++) yield return null;
            ClickFigure(overlap); Assert.That(root.Q<DropdownField>("body-part").value, Is.EqualTo("heart"));
            Assert.That(Region("heart").parent.hierarchy[Region("heart").parent.hierarchy.childCount - 2], Is.SameAs(Region("heart")), "Selected organ must be above other organs and below the selection stroke.");
            SaveDemoGame("health-internal-organs.png");
            Assert.That(bodies.TryReadPart(human, "torso", out var torsoState), Is.True);
            Assert.That(bodies.TryInjure(human, "torso", torsoState.MaxHealth * .15), Is.True);
            for (double until = Time.realtimeSinceStartupAsDouble + .3; Time.realtimeSinceStartupAsDouble < until;) yield return null;
            Assert.That(Tint("torso"), Is.Not.EqualTo(healthy)); Assert.That(Shown("heart"), Is.True);
            SaveDemoGame("health-internal-and-torso.png");
            Assert.That(bodies.TryTreat(human, "torso", torsoState.MaxHealth), Is.True);
            foreach (var organ in organs) Assert.That(bodies.TryTreat(human, organ.Item1, 100), Is.True);
            for (double until = Time.realtimeSinceStartupAsDouble + .3; Time.realtimeSinceStartupAsDouble < until;) yield return null;
            foreach (var organ in organs) Assert.That(Shown(organ.Item1), Is.False, "Recovered organ: " + organ.Item1);
            SaveDemoGame("health-internal-recovered.png");
            const string doctor = "health-proof-doctor";
            Assert.That(world.Construction.Workforce.TryReadWorker(human, out var patient), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(doctor, patient.Cell, 8, bodyPlanId: "body:human"), Is.True);
            Assert.That(world.Residents.TryEnroll(doctor), Is.True);
            Assert.That(world.Medicine.TryStart("surgery:contraception", doctor, human, "torso", null, out string reason), Is.True, reason);
            for (int step = 0; step < 400 && world.Medicine.TryRead(human, out _); step++)
                world.Tick(.25, new DungeonStory.World.Environment.EnvironmentStepInputs(20, 70));
            Assert.That(bodies.IsContracepted(human), Is.True, "The procedure must actually complete before the UI shows it.");
            Click("health-part-torso");
            for (double until = Time.realtimeSinceStartupAsDouble + .3; Time.realtimeSinceStartupAsDouble < until;) yield return null;
            Assert.That(contraception.text, Is.EqualTo("피임 수술"));
            Assert.That(contraception.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(Tint("torso"), Is.EqualTo(healthy), "A medical procedure is not an injury.");
            Assert.That(Listed("torso"), Is.True);
            Assert.That(Listed("head"), Is.False);
            Assert.That(root.Query<Button>(className: "health-part-row").ToList().Count(b => b.resolvedStyle.display != DisplayStyle.None), Is.EqualTo(1));
            SaveDemoGame("health-contraception.png");
            foreach (var injury in new[] { ("arm:left", .1), ("leg:right", .5), ("hand:right", .85), ("stomach", .6) })
            {
                Assert.That(bodies.TryReadPart(human, injury.Item1, out var state), Is.True);
                Assert.That(bodies.TryInjure(human, injury.Item1, state.MaxHealth * injury.Item2), Is.True);
            }
            for (double until = Time.realtimeSinceStartupAsDouble + .3; Time.realtimeSinceStartupAsDouble < until;) yield return null;
            var yellow = Tint("arm:left"); var orange = Tint("leg:right"); var red = Tint("hand:right");
            Assert.That(yellow.r, Is.GreaterThan(.9f)); Assert.That(yellow.g, Is.GreaterThan(orange.g)); Assert.That(orange.g, Is.GreaterThan(red.g));
            Assert.That(Tint("torso"), Is.EqualTo(healthy));
            Assert.That(Shown("stomach"), Is.True, "An injured organ must use its authored overlay.");
            foreach (string slot in new[] { "arm:left", "leg:right", "hand:right", "stomach" }) Assert.That(Listed(slot), Is.True, slot);
            Assert.That(Listed("head"), Is.False);
            Click("health-part-stomach");
            Assert.That(root.Q<DropdownField>("body-part").value, Is.EqualTo("stomach"));
            var figure = root.Q("health-figure");
            // Empty space beside the silhouette must not select a nearby limb.
            using (var click = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, button = 0, mousePosition = figure.LocalToWorld(new Vector2(3, 3)) }))
            { click.target = figure; figure.SendEvent(click); }
            Assert.That(root.Q<DropdownField>("body-part").value, Is.EqualTo("stomach"));
            Assert.That(root.Q<Label>("body-status").text, Does.Contain("위"));
            for (int i = 0; i < 10; i++) yield return null;
            var partList = root.Q<ScrollView>("health-parts");
            var aboveList = partList.panel.Pick(new Vector2(partList.worldBound.center.x, partList.worldBound.yMin - 4));
            var belowList = partList.panel.Pick(new Vector2(partList.worldBound.center.x, partList.worldBound.yMax + 4));
            Assert.That(aboveList == null || !partList.Contains(aboveList), Is.True, "Part rows must not cover the header.");
            Assert.That(belowList == null || !partList.Contains(belowList), Is.True, "Part rows must not cover controls below the list.");
            Assert.That(partList.contentViewport.worldBound.height, Is.LessThanOrEqualTo(partList.worldBound.height + 1));
            Assert.That(partList.contentViewport.worldBound.Overlaps(root.Q<Button>("health-part-stomach").worldBound), Is.True);
            var selection = root.Q("health-selection");
            Assert.That(selection.parent.hierarchy[selection.parent.hierarchy.childCount - 1], Is.SameAs(selection), "Selection must draw above the body images.");
            SaveDemoGame("health-human.png");
            // Model clicks select the actual most injured part represented by that region.
            var torsoImage = Region("stomach");
            using (var click = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, button = 0, mousePosition = Region("head").worldBound.center }))
            { click.target = figure; figure.SendEvent(click); }
            Assert.That(root.Q<DropdownField>("body-part").value, Is.EqualTo("head"), "Healthy model regions must remain selectable for medical procedures.");
            Assert.That(Listed("head"), Is.False);
            using (var click = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, button = 0, mousePosition = torsoImage.worldBound.center }))
            { click.target = figure; figure.SendEvent(click); }
            Assert.That(root.Q<DropdownField>("body-part").value, Is.EqualTo("stomach"));
            var oldImage = Region("arm:left");
            Assert.That(bodies.TryTreat(human, "arm:left", 100), Is.True);
            for (double until = Time.realtimeSinceStartupAsDouble + .3; Time.realtimeSinceStartupAsDouble < until;) yield return null;
            Assert.That(Region("arm:left"), Is.SameAs(oldImage), "Health updates must reuse the existing view.");
            Assert.That(Tint("arm:left"), Is.EqualTo(healthy));
            Assert.That(Listed("arm:left"), Is.False, "Recovered parts must leave the list.");
            Assert.That(bodies.TrySever(human, "arm:right"), Is.True);
            for (double until = Time.realtimeSinceStartupAsDouble + .3; Time.realtimeSinceStartupAsDouble < until;) yield return null;
            Assert.That(Region("arm:right").resolvedStyle.opacity, Is.LessThan(.5f));
            Click("health-part-arm:right");
            Assert.That(root.Q<Label>("body-status").text, Does.Contain("소실"));
            SaveDemoGame("health-missing.png");

            const string insect = "health-proof-insect";
            Assert.That(world.Construction.Workforce.TryAdd(insect, new CellCoord(2, 0), 8, bodyPlanId: "body:insect"), Is.True);
            Assert.That(world.Residents.TryEnroll(insect), Is.True);
            Assert.That(bodies.TryReadPart(insect, "leg:middle:left", out var leg), Is.True);
            Assert.That(bodies.TryInjure(insect, leg.Id, leg.MaxHealth * .8), Is.True);
            Assert.That(bodies.TryReadPart(insect, "brain", out var ganglion), Is.True);
            Assert.That(bodies.TryInjure(insect, "brain", ganglion.MaxHealth * .35), Is.True);
            for (double until = Time.realtimeSinceStartupAsDouble + .6; Time.realtimeSinceStartupAsDouble < until;) yield return null;
            var portrait = root.Q("colonist-cards").Query<Button>().ToList().Last();
            using (var evt = NavigationSubmitEvent.GetPooled()) { evt.target = portrait; portrait.SendEvent(evt); }
            Click("inspect-tab-health");
            for (double until = Time.realtimeSinceStartupAsDouble + .3; Time.realtimeSinceStartupAsDouble < until;) yield return null;
            Assert.That(Region("arm:left"), Is.Null, "Species switch must remove human limbs.");
            Assert.That(Region("stomach"), Is.Null); Assert.That(Shown("brain"), Is.True);
            Assert.That(Tint("head"), Is.EqualTo(healthy));
            Assert.That(root.Q<Label>("health-procedure-torso").resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "Unoperated characters must have no procedure label.");
            Assert.That(Region("leg:middle:left"), Is.Not.Null);
            Assert.That(Tint("leg:middle:left").g, Is.LessThan(.4f));
            Click("health-part-leg:middle:left");
            for (int i = 0; i < 10; i++) yield return null;
            SaveDemoGame("health-insect.png");
            Click("inspect-tab-needs");
            Assert.That(bodies.TryTreat(insect, "leg:middle:left", 100), Is.True);
            Click("inspect-tab-health");
            for (int i = 0; i < 8; i++) yield return null;
            Assert.That(Tint("leg:middle:left"), Is.EqualTo(healthy), "Reopening health must read current state.");
            Assert.That(Listed("leg:middle:left"), Is.False);
            File.WriteAllText(EvidencePath("health-map.txt"), "PASS actual Demo health UI: dark species-specific vector silhouettes, no character sprites; damage colours and organ mapping; real contour hit selection and background rejection; healthy rows hidden, contraception on torso, recovery removal, missing limb, human/insect switching, clipping. QHD PNGs.\n");
        }
    }
}
