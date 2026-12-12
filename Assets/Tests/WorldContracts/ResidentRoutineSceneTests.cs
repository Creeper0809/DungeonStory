using System;
using System.Collections;
using DungeonStory.World.Authoring;
using DungeonStory.World.Environment;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace DungeonStory.Tests.WorldContracts
{
    [TestFixture]
    public sealed class ResidentRoutineSceneTests
    {
        [UnitySetUp] public IEnumerator EnterSandbox() => new GridHostPublicContractTests().EnterSandbox();
        [UnityTearDown] public IEnumerator ExitSandbox() => new GridHostPublicContractTests().ExitSandbox();

        [Test]
        public void EnrollmentButtonShowsRealMealsAndPairedPlay() =>
            Verify(UnityEngine.Object.FindFirstObjectByType<GridWorldBehaviour>());

        public static void Verify(GridWorldBehaviour host)
        {
            const string first = "ada", second = "min";
            var original = host.World;
            var inputs = host.EnvironmentInputs;
            var mapping = host.Coordinates;
            var selected = host.Selection.SelectedCell;
            bool enabled = host.enabled;
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            var toolbar = root.Q("toolbar");
            bool wasOpen = toolbar.ClassListContains("industry-active");
            var world = AssetDatabase.LoadAssetAtPath<GridDefinitionSO>("Assets/Settings/World/GridSandbox.asset").CreateWorld();
            var ambient = new EnvironmentStepInputs(20, 70);
            try
            {
                host.SetEnvironmentInputs(ambient);
                host.ReplaceWorld(world, mapping);
                Assert.That(world.Facilities.TryPlaceForSetup("dining", "table", new CellCoord(4, 0), 0, out var reason), Is.True, reason);
                Assert.That(world.Facilities.TryDepositItem("dining", "meal", 8), Is.True);
                var firstCell = new CellCoord(2, 0);
                var secondCell = new CellCoord(7, 0);
                Assert.That(world.Construction.Workforce.TryAdd(first, firstCell, 4), Is.True);
                Assert.That(world.Construction.Workforce.TryAdd(second, secondCell, 4), Is.True);
                if (!wasOpen) Submit(root, "facility-panel");
                foreach (var cell in new[] { firstCell, secondCell })
                {
                    Assert.That(host.Selection.TrySelect(mapping.GetCellCenterWorld(cell)), Is.True);
                    Submit(root, "facility-inspect");
                    Submit(root, "facility-routine");
                }
                Assert.That(world.Residents.TryRead(first, out _), Is.True);
                Assert.That(world.Residents.TryRead(second, out _), Is.True);
                Assert.That(root.Q<Button>("facility-routine").text, Is.EqualTo("Stop routine"));
                var choices = root.Q<DropdownField>("facility-definition").choices;
                foreach (var blueprint in new[] { "bed", "toilet", "washbasin" })
                    Assert.That(choices, Does.Contain(blueprint));
                string needDetails = root.Q<Label>("facility-details").text;
                foreach (var need in new[] { "need:hunger", "need:thirst", "need:sleep", "need:excretion", "need:hygiene", "need:fun" })
                {
                    Assert.That(world.Residents.TryReadSatisfaction(second, need, out double satisfaction), Is.True, need);
                    Assert.That(needDetails, Does.Contain(need + " fulfilled " + satisfaction.ToString("P0")));
                }
                bool sawPair = false;
                bool sawMeal = false;
                bool finishedGame = false;
                CellCoord? firstAtChase = null, secondAtChase = null;
                bool firstMoved = false, secondMoved = false;
                for (int i = 0; i < 500 && !(sawMeal && sawPair && finishedGame); i++)
                {
                    world.Tick(.2, ambient);
                    Assert.That(world.Residents.TryRead(second, out var resident), Is.True);
                    if (!sawPair && resident.PartnerId == first)
                    {
                        Submit(root, "facility-return-cargo");
                        var details = root.Q<Label>("facility-details").text;
                        Assert.That(details, Does.Contain("with " + first));
                        Assert.That(details, Does.Contain("action " + resident.Action));
                        sawPair = true;
                    }
                    if (!sawMeal && resident.Meals > 0)
                    {
                        Submit(root, "facility-return-cargo");
                        Assert.That(root.Q<Label>("facility-details").text, Does.Contain("meals " + resident.Meals));
                        sawMeal = true;
                    }
                    if (firstAtChase.HasValue || resident.Action == "Running" || resident.Action == "Chasing")
                    {
                        Assert.That(world.Construction.Workforce.TryReadWorker(first, out var one), Is.True);
                        Assert.That(world.Construction.Workforce.TryReadWorker(second, out var two), Is.True);
                        firstAtChase ??= one.Cell;
                        secondAtChase ??= two.Cell;
                        firstMoved |= one.Cell != firstAtChase.Value;
                        secondMoved |= two.Cell != secondAtChase.Value;
                    }
                    finishedGame = resident.PlaySessions > 0;
                }
                Assert.That(sawPair && finishedGame, Is.True, "The enrolled neighbours must meet and finish a game.");
                Assert.That(firstMoved && secondMoved, Is.True, "Both participants must walk after meeting.");
                Assert.That(sawMeal, Is.True, "The enrolled resident must consume food at the stocked table.");
                Assert.That(world.Facilities.TryGetSnapshot("dining", out var table), Is.True);
                Assert.That(table.Inventory.Count("meal"), Is.LessThan(8));
                Submit(root, "facility-routine");
                Assert.That(world.Residents.TryRead(second, out _), Is.False);
                Assert.That(root.Q<Button>("facility-routine").text, Is.EqualTo("Start routine"));
                root.Q<DropdownField>("body-part").value = "leg:left";
                root.Q<FloatField>("body-amount").value = 40;
                Submit(root, "facility-body-injure");
                Assert.That(world.Bodies.TryReadPart(second, "leg:left", out var hurt), Is.True);
                Assert.That(hurt.Health, Is.EqualTo(60));
                Assert.That(root.Q<Label>("body-status").text, Does.Contain("60/100"));
                Submit(root, "facility-body-treat");
                Assert.That(world.Bodies.TryReadCapacity(second, "capacity:walking", out double walking), Is.True);
                Assert.That(walking, Is.EqualTo(1));

            }
            finally
            {
                if (toolbar.ClassListContains("industry-active") != wasOpen) Submit(root, "facility-panel");
                host.ReplaceWorld(original, mapping);
                host.SetEnvironmentInputs(inputs);
                if (selected.HasValue) host.Selection.TrySelect(mapping.GetCellCenterWorld(selected.Value));
                host.enabled = enabled;
            }
        }

        private static void Submit(VisualElement root, string name)
        {
            var button = root.Q<Button>(name);
            Assert.That(button, Is.Not.Null);
            Assert.That(button.enabledInHierarchy, Is.True, name);
            using var submit = NavigationSubmitEvent.GetPooled();
            submit.target = button;
            button.SendEvent(submit);
        }
    }
}
