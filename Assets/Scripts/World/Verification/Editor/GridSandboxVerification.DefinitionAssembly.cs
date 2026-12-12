using System;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using NUnit.Framework;
using UnityEditor;
using System.Collections;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureDefinitionAssemblyControls(string report)
        {
            var original = host.World; var mapping = host.Coordinates; float speed = host.SimulationSpeed;
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            var toolbar = root.Q("toolbar"); bool open = toolbar.ClassListContains("industry-active"), mapOpen = toolbar.ClassListContains("map-tools-open");
            var constructionOptions = root.Q<Foldout>("construction-options"); bool constructionOpen = constructionOptions.value;
            var camera = host.WorldCamera; var position = camera.transform.position; float size = camera.orthographicSize;
            try
            {
                var world = MultiShelfContractTests.CreateInspectionPreview();
                host.ReplaceWorld(world, mapping); host.SetSimulationSpeed(0);
                camera.orthographicSize = 4;
                camera.transform.position = mapping.CellToWorld.MultiplyPoint3x4(new Vector3(6.5f, 1.5f, -10));
                void Submit(string name)
                {
                    var button = root.Q<Button>(name); Assert.That(button, Is.Not.Null, name);
                    using var action = NavigationSubmitEvent.GetPooled(); action.target = button; button.SendEvent(action);
                }
                if (!open) Submit("facility-panel");
                Assert.That(host.Selection.TrySelect(mapping.GetCellCenterWorld(new DungeonStory.World.Spatial.CellCoord(5, 0))), Is.True);
                Submit("facility-inspect");
                constructionOptions.value = false;
                double until = Time.realtimeSinceStartupAsDouble + 1;
                while (Time.realtimeSinceStartupAsDouble < until) { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
                var faces = root.Q<DropdownField>("shelf-station");
                Assert.That(faces.choices.Count, Is.EqualTo(2));
                Assert.That(faces.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                var first = faces.value;
                string other = faces.choices.Single(value => value != first);
                faces.value = other;
                Assert.That(world.Facilities.TryReadShelfOffer(other, out var item, out _), Is.True);
                Assert.That(root.Q<DropdownField>("shelf-item").value, Is.EqualTo(item));
                root.Q<IntegerField>("shelf-target").value = 2;
                Submit("shelf-apply");
                Assert.That(world.Facilities.TryReadShelfOffer(other, out _, out int target), Is.True);
                Assert.That(target, Is.EqualTo(2));
                until = Time.realtimeSinceStartupAsDouble + .6;
                while (Time.realtimeSinceStartupAsDouble < until) { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
                SaveDemoGame("multi-shelf-controls.png");
                Submit("map-tools-toggle");
                until = Time.realtimeSinceStartupAsDouble + .2;
                while (Time.realtimeSinceStartupAsDouble < until) { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
                var stairs = root.Q<DropdownField>("stairway-blueprint");
                Assert.That(stairs, Is.Not.Null); Assert.That(stairs.choices.Count, Is.GreaterThanOrEqualTo(2));
                foreach (var id in stairs.choices) Assert.That(stairs.formatListItemCallback(id), Does.Not.Contain(id));
                Assert.That(stairs.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                stairs.value = stairs.choices.Last();
                SaveDemoGame("stairway-controls.png");
                File.AppendAllText(EvidencePath(report), "PASS actual multi-face inspector selection and apply command, independent physical target; registered stairway options show names with IDs held only as selection values.\n");
            }
            finally
            {
                host.ReplaceWorld(original, mapping); host.SetSimulationSpeed(speed);
                constructionOptions.value = constructionOpen;
                camera.transform.position = position; camera.orthographicSize = size;
                if (toolbar.ClassListContains("map-tools-open") != mapOpen)
                {
                    var button = root.Q<Button>("map-tools-toggle"); using var action = NavigationSubmitEvent.GetPooled();
                    action.target = button; button.SendEvent(action);
                }
                if (toolbar.ClassListContains("industry-active") != open)
                {
                    var button = root.Q<Button>("facility-panel"); using var action = NavigationSubmitEvent.GetPooled();
                    action.target = button; button.SendEvent(action);
                }
            }
        }

        private static void VerifyDefinitionAssemblyContracts(string path)
        {
            var catalogs = new[] {
                AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset"),
                AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset")
            };
            Assert.That(catalogs.All(c => c), Is.True, "Actual Demo and Sandbox catalogs are required.");
            var weather = AssetDatabase.FindAssets("t:WeatherProfileSO", new[]{"Assets/Settings/World"})
                .Select(guid => AssetDatabase.LoadAssetAtPath<WeatherProfileSO>(AssetDatabase.GUIDToAssetPath(guid))).ToArray();
            Assert.That(weather, Is.Not.Empty);
            var weatherChanges = Legacy.LegacyWeatherEventAuthoring.Apply(weather);
            Assert.That(Legacy.LegacyWeatherEventAuthoring.Apply(weather), Is.Empty);
            var serviceChanges = Legacy.LegacyFacilityServiceAuthoring.Apply(catalogs);
            Assert.That(Legacy.LegacyFacilityServiceAuthoring.Apply(catalogs), Is.Empty);
            var grids = AssetDatabase.FindAssets("t:GridDefinitionSO", new[]{"Assets/Settings/World"})
                .Select(guid => AssetDatabase.LoadAssetAtPath<GridDefinitionSO>(AssetDatabase.GUIDToAssetPath(guid))).ToArray();
            Assert.That(grids, Is.Not.Empty);
            var stairChanges = Legacy.LegacyStairwayAuthoring.Apply(grids);
            Assert.That(Legacy.LegacyStairwayAuthoring.Apply(grids), Is.Empty);
            string folder = Path.GetDirectoryName(path);
            File.WriteAllLines(Path.Combine(folder,"service-assembly-migrated-assets.txt"), serviceChanges);
            File.WriteAllLines(Path.Combine(folder,"weather-assembly-migrated-assets.txt"), weatherChanges);
            File.WriteAllLines(Path.Combine(folder,"stairway-assembly-migrated-assets.txt"), stairChanges);
            VerifyOverfittingContracts(path,new[]{typeof(MultiShelfContractTests),typeof(FacilityCompositionTests),
                typeof(WeatherEventContractTests),typeof(WeatherWorldContractTests),typeof(WeatherPatternContractTests),
                typeof(SurfacePrecipitationContractTests),typeof(StairwayWidthContractTests)});
            File.AppendAllText(path,"PASS explicit service/weather/stairway migrations and unchanged repeated application.\n");
        }
    }
}
