using System.Collections;
using DungeonStory.World.Authoring;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class RaidSceneTests
    {
        [UnitySetUp] public IEnumerator EnterSandbox() => new GridHostPublicContractTests().EnterSandbox();
        [UnityTearDown] public IEnumerator ExitSandbox() => new GridHostPublicContractTests().ExitSandbox();

        [Test]
        public void ToolbarAnnouncesTargetsAndShowsDamageAndCarriedLoot() =>
            Verify(Object.FindFirstObjectByType<GridWorldBehaviour>());

        public static void Verify(GridWorldBehaviour host)
        {
            var original = host.World;
            var inputs = host.EnvironmentInputs;
            var mapping = host.Coordinates;
            var selected = host.Selection.SelectedCell;
            bool enabled = host.enabled;
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            bool wasOpen = root.Q("toolbar").ClassListContains("industry-active");
            var world = AssetDatabase.LoadAssetAtPath<GridDefinitionSO>("Assets/Settings/World/GridSandbox.asset").CreateWorld();
            var ambient = new EnvironmentStepInputs(20, 70);
            try
            {
                host.SetEnvironmentInputs(ambient);
                host.ReplaceWorld(world, mapping);
                Assert.That(world.Facilities.TryPlaceForSetup("core", "dungeon-core", new CellCoord(9, 0), 0, out var why), Is.True, why);
                Assert.That(world.Facilities.TryPlaceForSetup("depot", "warehouse", new CellCoord(3, 0), 0, out why), Is.True, why);
                Assert.That(world.Facilities.TryDepositItem("depot", "wood", 2), Is.True);
                Assert.That(world.Facilities.TryPlaceForSetup("shelf", "shop-shelf", new CellCoord(6, 0), 0, out why), Is.True, why);
                Assert.That(world.Facilities.TryDepositItem("shelf", "drinking-water", 1), Is.True);
                Assert.That(world.Shops.TryAdmit(new CellCoord(7, 0), 10, 1), Is.True);
                if (!wasOpen) Submit("facility-panel");
                var objective = root.Q<DropdownField>("raid-objective");
                var notice = root.Q<Label>("raid-notice");
                var count = root.Q<IntegerField>("raid-count");
                var interval = root.Q<DoubleField>("raid-interval");
                var details = root.Q<Label>("facility-details");
                root.Q<DropdownField>("invader-kind").value = "invader:brute";

                Select(9);
                Submit("facility-inspect");
                Assert.That(details.text, Does.Contain("core HP 30/30"));
                objective.value = "warehouse-raid";
                Submit("facility-raid-target");
                count.value = 2;
                interval.value = .5;
                Select(11);
                Submit("facility-raid-announce");
                Assert.That(world.Defense.RaidInProgress, Is.False);
                Assert.That(world.Shops.IsEvacuating, Is.False, "Rejecting an invalid target must leave the shop open.");
                objective.value = "core-siege";
                Submit("facility-raid-announce");
                Assert.That(notice.text, Does.Contain("close range"));
                Assert.That(notice.text, Does.Contain("Waiting for customers"));
                Assert.That(notice.text, Does.Contain("Remaining 2"));
                Assert.That(world.Defense.Entered, Is.Zero, "Announcement must precede entry.");
                Submit("facility-shop-open");
                Assert.That(world.Shops.IsEvacuating, Is.True);
                for (int step = 0; step < 80 && world.Defense.Entered == 0; step++) world.Tick(.1, ambient);
                Assert.That(world.Shops.TotalExited, Is.EqualTo(1));
                Assert.That(world.Defense.Entered, Is.EqualTo(1));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var loaded, out why), Is.True, why);
                world = loaded;
                host.ReplaceWorld(world, mapping);
                Submit("facility-inspect");
                Assert.That(notice.text, Does.Contain("Remaining 1"));
                Assert.That(notice.text, Does.Contain("Active 1"));
                for (int step = 0; step < 80 && world.Defense.CoreStrikes == 0; step++) world.Tick(.1, ambient);
                Select(9);
                Submit("facility-inspect");
                Assert.That(details.text, Does.Contain("core HP 20/30"));
                for (int step = 0; step < 300 && world.Defense.RaidInProgress; step++) world.Tick(.1, ambient);
                Assert.That(world.Defense.Entered, Is.EqualTo(2));
                Assert.That(world.Defense.ActiveCount, Is.Zero);
                Submit("facility-shop-open");
                Assert.That(world.Shops.IsEvacuating, Is.False);

                Select(3);
                Submit("facility-inspect");
                objective.value = "warehouse-raid";
                count.value = 1;
                Submit("facility-raid-target");
                Select(0);
                Submit("facility-raid-announce");
                Assert.That(notice.text, Does.Contain("retreat with its stock"));
                for (int step = 0; step < 100 && world.Defense.LootTaken == 0; step++) world.Tick(.1, ambient);
                Assert.That(world.Defense.LootTaken, Is.EqualTo(2));
                InvaderView carrier = default;
                for (int i = 0; i < world.Defense.ActiveCount; i++)
                    if (world.Defense.ReadInvader(i).CargoUnits > 0) carrier = world.Defense.ReadInvader(i);
                Assert.That(carrier.Activity, Is.EqualTo(RaidActivity.Retreating));
                Select(Mathf.FloorToInt(carrier.X + .5f));
                Submit("facility-inspect");
                Assert.That(details.text, Does.Contain("Retreating"));
                Assert.That(details.text, Does.Contain("carrying 2 wood"));
                for (int step = 0; step < 100 && world.Defense.LootEscaped == 0; step++) world.Tick(.1, ambient);
                Submit("facility-inspect");
                Assert.That(root.Q<Label>("raid-results").text, Does.Contain("escaped 2"));
            }
            finally
            {
                if (root.Q("toolbar").ClassListContains("industry-active") != wasOpen) Submit("facility-panel");
                host.ReplaceWorld(original, mapping);
                host.SetEnvironmentInputs(inputs);
                if (selected.HasValue) host.Selection.TrySelect(mapping.GetCellCenterWorld(selected.Value));
                host.enabled = enabled;
            }

            void Select(int x) => Assert.That(host.Selection.TrySelect(mapping.GetCellCenterWorld(new CellCoord(x, 0))), Is.True);
            void Submit(string name)
            {
                var button = root.Q<Button>(name);
                Assert.That(button.enabledInHierarchy, Is.True, name);
                using var submit = NavigationSubmitEvent.GetPooled();
                submit.target = button;
                button.SendEvent(submit);
            }
        }
    }
}
