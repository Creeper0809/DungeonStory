using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        // Narrow visual check; uses existing assets and the real UI, without authoring or performance runs.
        // Retired-species art checks need an explicit subject, independent of the player roster.
        private static void UseSlimeArtFixture(DemoStartFlow flow)
        {
            using var title = new SerializedObject(flow);
            var source = title.FindProperty("scenario");
            var fixture = Object.Instantiate((DemoScenarioSO)source.objectReferenceValue);
            using var edit = new SerializedObject(fixture);
            var choices = edit.FindProperty("startingSpecies");
            choices.arraySize = edit.FindProperty("partyCount").intValue;
            var slime = AssetDatabase.LoadAssetAtPath<CharacterSpeciesSO>("Assets/Settings/World/Slime/Slime species.asset");
            Assert.That(slime, Is.Not.Null);
            choices.GetArrayElementAtIndex(choices.arraySize - 1).objectReferenceValue = slime;
            edit.ApplyModifiedPropertiesWithoutUndo();
            source.objectReferenceValue = fixture;
            title.ApplyModifiedPropertiesWithoutUndo();
        }

        private static IEnumerator CapturePlayerText()
        {
            try
            {
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SILHOUETTE_EDITOR") == "only")
                {
                    var silhouetteProof = VerifySilhouetteEditor();
                    while (silhouetteProof.MoveNext()) yield return silhouetteProof.Current;
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CONTENT_EDITOR") == "only")
                {
                    var editorProof = VerifyContentEditor();
                    while (editorProof.MoveNext()) yield return editorProof.Current;
                    yield break;
                }
                for (int i = 0; i < 25; i++) yield return null;
                var flow = Object.FindFirstObjectByType<DemoStartFlow>();
                if (new[] { "SLIME", "SLIME_LIQUID", "SLIME_DIGESTION", "DINING_LIFE", "VISUAL_METADATA" }
                    .Any(key => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_" + key) == "1"))
                    UseSlimeArtFixture(flow);
                var root = flow.GetComponent<UIDocument>().rootVisualElement;
                void Click(string name)
                {
                    var button = root.Q<Button>(name);
                    Assert.That(button, Is.Not.Null, name);
                    Assert.That(button.enabledInHierarchy, Is.True, name);
                    using var submit = NavigationSubmitEvent.GetPooled(); submit.target = button; button.SendEvent(submit);
                }
                int captureSeed = int.TryParse(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BACKDROP_SEED"), out int requestedSeed) ? requestedSeed : 61429;
                Click("new-game"); root.Q<TextField>("seed-field").value = captureSeed.ToString();
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_GENERATION") == "1")
                {
                    var options = AssetDatabase.LoadAssetAtPath<DungeonStory.World.Authoring.LocalTerrainProfileSO>("Assets/Settings/World/Demo/NaturalTerrain/Local terrain.asset").ResourceOptions;
                    var fields = root.Q<VisualElement>("generation-resource-options").Children().Cast<DropdownField>().ToArray();
                    Assert.That(fields.Length, Is.EqualTo(options.Count));
                    for (int i = 0; i < fields.Length; i++)
                    {
                        Assert.That(fields[i].userData, Is.EqualTo(options[i].Key));
                        Assert.That(fields[i].label, Is.EqualTo(options[i].Label));
                    }
                    File.AppendAllText(EvidencePath("a3-generation-contracts.txt"), "PASS actual title UI resource frequency rows bind authored keys and labels before new-game launch.\n");
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MAP_SIZE") == "1")
                {
                    BindDemoCapture(Object.FindFirstObjectByType<DemoStartFlow>().GetComponent<UIDocument>());
                    var width=root.Q<DropdownField>("generation-map-width");
                    var depth=root.Q<DropdownField>("generation-map-depth");
                    Assert.That(width.value,Is.EqualTo("128칸")); Assert.That(depth.value,Is.EqualTo("24칸"));
                    width.index=2;depth.index=2;
                    Click("back-title");Click("new-game");
                    Assert.That(width.value,Is.EqualTo("256칸")); Assert.That(depth.value,Is.EqualTo("72칸"));
                    for(int i=0;i<15;i++)yield return null;
                    SaveDemoUi("map-size-settings.png");ReleaseDemoCapture();
                }
                if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_GROUNDWATER")))
                {
                    BindDemoCapture(Object.FindFirstObjectByType<DemoStartFlow>().GetComponent<UIDocument>());
                    Assert.That(root.Query<SliderInt>().ToList().Count+root.Query<DropdownField>().ToList().Count,Is.EqualTo(11));
                    var lakeFrequency=root.Q<DropdownField>("generation-surface-lakes");
                    var initialFrequency=lakeFrequency.value;lakeFrequency.index=1;
                    root.Q<SliderInt>("generation-trees").value=150;
                    Click("back-title");Click("new-game");
                    Assert.That(root.Q<SliderInt>("generation-trees").value,Is.EqualTo(150));
                    Assert.That(lakeFrequency.value,Is.EqualTo("드묾"));lakeFrequency.value=initialFrequency;
                    root.Q<SliderInt>("generation-trees").value=100;
                    for(int i=0;i<15;i++)yield return null;
                    SaveDemoUi("generation-settings.png");ReleaseDemoCapture();
                    if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_GROUNDWATER")=="ui")yield break;
                }
                Click("generate-map");
                for (int i = 0; i < 15; i++) yield return null;
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
                var region = catalog.CreateRegion(captureSeed);
                var home = region.Cells.Select(c => c.Cell).First(c => c != region.Home && region.CanSettleAt(c, out _));
                var chart = root.Q("map-chart");
                float w = chart.contentRect.width, h = chart.contentRect.height;
                float size = Mathf.Max(w / (Mathf.Sqrt(3) * 2 * region.Area.HalfColumns), h / (3 * region.Area.HalfRows - 1));
                var local = new Vector2(w * .5f + Mathf.Sqrt(3) * (home.Q + home.R * .5f - .25f) * size, h * .5f + home.R * 1.5f * size);
                using (var down = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, button = 0, mousePosition = chart.LocalToWorld(local) }))
                { down.target = chart; chart.SendEvent(down); }
                Click("choose-residents");
                for (int i = 0; i < 10; i++) yield return null;
                Click("begin-game");
                while (SceneManager.GetActiveScene().name != "Demo") yield return null;
                for (int i = 0; i < 25; i++) yield return null;
                host = Object.FindFirstObjectByType<GridWorldBehaviour>(); host.SetSimulationSpeed(0);
                var document = host.GetComponent<UIDocument>(); root = document.rootVisualElement;
                BindDemoCapture(document);
                for (int i = 0; i < 10; i++) yield return null;
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_A1") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_GAS") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_SPECIES") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_GENERATION") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_OBJECTIVES") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_GATES") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EXPEDITION_DEFEAT") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REGIONAL_WORLD") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORLD_SITES") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SPECIES_SEX") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_VISUAL_METADATA") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CUSTOM_ACTIVITIES") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MULTI_LIQUIDS") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_RESEARCH_MATERIALS") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FIRE_ITEMS") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ASSEMBLY_BOUNDARY") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ATLAS_IMPORTERS") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LEGACY_AUTHORING") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DISPATCH_PORTS") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MULTI_CARAVANS") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WEAPON_PARAMETERS") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SERVICE_DOORS") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BREAKDOWN_FOLLOWUPS") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REGISTERED_WORK") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MULTI_WEAPONS") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BOUNDARY_PROFILES") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BOUNDARY_MAINTENANCE") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DEFINITION_ASSEMBLY") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PAID_INFORMATION") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FLUID_RECIPES") == "1")
                {
                    bool attachments = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_A1") == "1";
                    string report = attachments ? "a1-contracts.txt" : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_GAS") == "1" ? "a3-gas-contracts.txt" : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_SPECIES") == "1" ? "a3-species-contracts.txt" : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_GENERATION") == "1" ? "a3-generation-contracts.txt" : "a3-objective-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OVERFITTING_GATES") == "1") report = "a3-gate-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EXPEDITION_DEFEAT") == "1") report = "expedition-defeat-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REGIONAL_WORLD") == "1") report = "regional-world-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORLD_SITES") == "1") report = "world-site-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SPECIES_SEX") == "1") report = "species-sex-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_VISUAL_METADATA") == "1") report = "visual-metadata-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CUSTOM_ACTIVITIES") == "1") report = "custom-activity-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MULTI_LIQUIDS") == "1") report = "multi-liquid-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_RESEARCH_MATERIALS") == "1") report = "research-material-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FIRE_ITEMS") == "1") report = "fire-item-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ASSEMBLY_BOUNDARY") == "1") report = "assembly-boundaries.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ATLAS_IMPORTERS") == "1") report = "atlas-import-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LEGACY_AUTHORING") == "1") report = "legacy-authoring-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DISPATCH_PORTS") == "1") report = "dispatch-port-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MULTI_CARAVANS") == "1") report = "multi-caravan-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WEAPON_PARAMETERS") == "1") report = "weapon-parameter-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SERVICE_DOORS") == "1") report = "service-door-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BREAKDOWN_FOLLOWUPS") == "1") report = "breakdown-followup-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REGISTERED_WORK") == "1") report = "registered-work-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MULTI_WEAPONS") == "1") report = "multi-weapon-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BOUNDARY_PROFILES") == "1") report = "boundary-profile-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BOUNDARY_MAINTENANCE") == "1") report = "boundary-maintenance-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DEFINITION_ASSEMBLY") == "1") report = "definition-assembly-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PAID_INFORMATION") == "1") report = "paid-information-contracts.txt";
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FLUID_RECIPES") == "1") report = "fluid-recipe-contracts.txt";
                    var film = CaptureOverfittingWorld(attachments, report);
                    try { while (film.MoveNext()) yield return film.Current; }
                    finally { (film as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MAP_SIZE") == "1")
                {
                    var film=CaptureMapSizes();
                    try { while(film.MoveNext())yield return film.Current; }
                    finally { (film as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BOUNDARY_REFACTOR") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ROOF_JOINT") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FACILITY_GRID") == "1")
                {
                    var film = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BOUNDARY_REFACTOR") == "1"
                        ? CaptureBoundaryRefactor() : System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ROOF_JOINT") == "1"
                            ? CaptureRoofJunctions() : CaptureFacilityGrid();
                    try { while (film.MoveNext()) yield return film.Current; }
                    finally { (film as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FIRST_HOSPITALITY") == "1")
                {
                    var film = CaptureFirstHospitality();
                    try { while (film.MoveNext()) yield return film.Current; }
                    finally { (film as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CHARACTER_PATH") == "1")
                {
                    var film=CaptureCharacterPath();
                    try { while(film.MoveNext())yield return film.Current; }
                    finally { (film as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CENTERED_LANDSCAPE") == "1")
                {
                    var film = CaptureCenteredLandscape();
                    try { while (film.MoveNext()) yield return film.Current; }
                    finally { (film as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PLUMBED_HYGIENE") != null)
                {
                    var film = CapturePlumbedHygiene();
                    try { while (film.MoveNext()) yield return film.Current; }
                    finally { (film as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HYGIENE_EQUIPMENT") != null)
                {
                    var film = CaptureHygieneEquipment();
                    try { while (film.MoveNext()) yield return film.Current; }
                    finally { (film as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CORE_RESEARCH") != null)
                {
                    var film = CaptureCoreResearch();
                    try { while (film.MoveNext()) yield return film.Current; }
                    finally { (film as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_STONE_START") == "1")
                {
                    var film = CaptureDungeonStoneStart();
                    try { while (film.MoveNext()) yield return film.Current; }
                    finally { (film as IDisposable)?.Dispose(); }
                    yield break;
                }
                if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TORCH_VFX")=="1")
                {
                    var film=CaptureTorchVfx();
                    try{while(film.MoveNext())yield return film.Current;}
                    finally{(film as IDisposable)?.Dispose();}
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SLOPED_STAIRS") == "1")
                {
                    var film = CaptureSlopedStairs();
                    try { while (film.MoveNext()) yield return film.Current; }
                    finally { (film as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EXPLORATION") == "1")
                {
                    var film = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CAVE_TORCH") == "1" ? CaptureCaveTorch() :
                        System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LIGHT_VISIBILITY") == "1"
                        ? CaptureLightVisibility() : CaptureLocalExploration();
                    try { while (film.MoveNext()) yield return film.Current; }
                    finally { (film as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BACKDROP_COVERAGE") == "1")
                {
                    var film = CaptureBackdropCoverage();
                    try { while (film.MoveNext()) yield return film.Current; }
                    finally { (film as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORLD_PROPS") == "1")
                {
                    var film = CaptureWorldProps();
                    try { while (film.MoveNext()) yield return film.Current; }
                    finally { (film as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORLD_ENTRANCE") == "1")
                {
                    var film = CaptureWorldEntrance();
                    try { while (film.MoveNext()) yield return film.Current; }
                    finally { (film as IDisposable)?.Dispose(); }
                    yield break;
                }
                if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DUNGEON_OPERATING")=="1")
                {
                    var film=CaptureDungeonOperating();
                    try {while(film.MoveNext())yield return film.Current;}
                    finally{(film as IDisposable)?.Dispose();}
                    if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LIVING_PARTICLES")=="1")
                    {
                        var steps=CaptureWaterSurface();
                        try {while(steps.MoveNext())yield return steps.Current;}
                        finally{(steps as IDisposable)?.Dispose();}
                    }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_GAMEPLAY_FILM") == "1")
                {
                    var film = CaptureGameplayFilm();
                    try { while (film.MoveNext()) yield return film.Current; }
                    finally { (film as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SURFACE_LIGHTING") == "1")
                {
                    var proof = CaptureSurfaceLighting();
                    try { while (proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_STAIR_CLEARANCE") == "1")
                {
                    var proof = CaptureStairClearance();
                    try { while (proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CUSTOMER_OUTLINE") == "1")
                {
                    var proof = CaptureCustomerOutline();
                    try { while (proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_ENEMY_OUTLINE") == "1")
                {
                    var proof = CaptureEnemyOutline();
                    try { while (proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SWIMMING") == "1")
                {
                    var proof = CaptureSwimming();
                    try { while (proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_SURFACE") == "1")
                {
                    var proof = CaptureWaterSurface();
                    try { while (proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORLD_LIGHTING") == "1")
                {
                    var proof = CaptureWorldLighting();
                    try { while (proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CHARACTER_ART") == "1")
                {
                    var proof = CaptureCharacterArt(root);
                    try { while (proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BLACK_SINEW") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BEDSIDE_LAYERS") == "1")
                {
                    var proof = CaptureBlackSinew(root);
                    try { while (proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HEALTH_EXPANSION") == "1")
                {
                    var proof = CaptureHealthExpansion(root);
                    try { while (proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_MANUAL_WATER") == "1")
                {
                    var proof = CaptureManualWater();
                    try { while (proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DRAINAGE") == "1")
                {
                    var proof = CaptureDrainage(root);
                    try { while (proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_CYCLE") == "1")
                {
                    var proof = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_CYCLE_PRECIPITATION") == "1"
                        ? CapturePrecipitationCycle() : CaptureWaterTreatment();
                    try { while (proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LIQUID_TERRAIN") == "1")
                {
                    var proof = CaptureNaturalWater();
                    try { while (proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EXCAVATION") == "1")
                {
                    var proof = CaptureExcavation(root);
                    while (proof.MoveNext()) yield return proof.Current;
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_NATURAL_RESOURCES") == "1")
                {
                    var proof = CaptureNaturalResources(root);
                    while (proof.MoveNext()) yield return proof.Current;
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WEATHER_MIST") == "1")
                {
                    var proof = CaptureWeatherMist();
                    while (proof.MoveNext()) yield return proof.Current;
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WEATHER_SCHEDULE") == "1")
                {
                    var proof = CaptureWeatherSchedule(root);
                    while (proof.MoveNext()) yield return proof.Current;
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CALENDAR") == "1")
                {
                    var proof = CaptureCalendar(root);
                    while (proof.MoveNext()) yield return proof.Current;
                    yield break;
                }
                SaveDemoGame("player-text-gameplay.png");
                // Portrait buttons use the same selection path as map clicks.
                var portrait = root.Q("colonist-cards").Query<Button>().ToList().First();
                using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = portrait; portrait.SendEvent(submit); }
                for (int i = 0; i < 10; i++) yield return null;
                Assert.That(root.Q<Label>("selection-name").text, Is.Not.Empty);
                Click("inspect-tab-health"); root.Q<Toggle>("medical-expanded").value = true;
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HEALTH_MAP") == "1")
                {
                    var proof = CaptureHealthMap(root);
                    while (proof.MoveNext()) yield return proof.Current;
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SILHOUETTE_EDITOR") == "1")
                    {
                        var silhouetteProof = VerifySilhouetteEditor();
                        while (silhouetteProof.MoveNext()) yield return silhouetteProof.Current;
                    }
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CONTENT_EDITOR") == "1")
                    {
                        var editorProof = VerifyContentEditor();
                        while (editorProof.MoveNext()) yield return editorProof.Current;
                    }
                    yield break;
                }
                for (double until = Time.realtimeSinceStartupAsDouble + .3; Time.realtimeSinceStartupAsDouble < until;) yield return null;
                var clinician = root.Q<DropdownField>("medical-clinician");
                Assert.That(clinician.choices.Count, Is.GreaterThan(0));
                foreach (string id in clinician.choices)
                    Assert.That(clinician.formatSelectedValueCallback(id), Is.EqualTo(host.World.CharacterDisplayName(id)));
                Assert.That(host.World.Construction.Workforce.TryReadWorker(clinician.value, out _), Is.True,
                    "A display name must not replace the command's actor ID.");
                Assert.That(root.Q<Label>("body-status").tooltip, Is.Empty);
                SaveDemoGame("player-text-health.png");

                Click("inspect-tab-social");
                for (double until = Time.realtimeSinceStartupAsDouble + .3; Time.realtimeSinceStartupAsDouble < until;) yield return null;
                var partner = root.Q<DropdownField>("resident-romance-other");
                foreach (string id in partner.choices)
                    Assert.That(partner.formatSelectedValueCallback(id), Is.EqualTo(host.World.CharacterDisplayName(id)));
                var bed = root.Q<DropdownField>("resident-sleep-place");
                Assert.That(bed.choices.Count, Is.GreaterThan(0));
                foreach (string id in bed.choices)
                {
                    Assert.That(host.World.Facilities.TryGetSnapshot(id, out var facility), Is.True);
                    Assert.That(catalog.TryReadFacilityLabel(facility.Definition.Id, out string label, out _), Is.True);
                    Assert.That(bed.formatSelectedValueCallback(id), Does.StartWith(label));
                    Assert.That(bed.formatSelectedValueCallback(id), Does.Not.Contain(id));
                }
                Click("facility-sleep-assign");
                Assert.That(root.Q<Label>("status").text, Is.Empty, "Successful assignment should update the panel without a log message.");
                for (int i = 0; i < 10; i++) yield return null;
                SaveDemoGame("player-text-social.png");
                Click("facility-sleep-clear");
                Assert.That(root.Q<Label>("status").text, Is.Empty);
                var production = host.World.Facilities.Definitions.First(d => catalog.TryReadFacilityLabel(d.Id, out _, out _) && d.ProductionOptions.Count > 0 &&
                    host.World.Facilities.IsRecipeUnlocked(d.Id, d.ProductionOptions[0].Key));
                var location = new DungeonStory.World.Spatial.CellCoord();
                bool placed = false;
                for (int x = 1; x < host.World.Grid.Width && !placed; x++)
                {
                    location = new DungeonStory.World.Spatial.CellCoord(x, 0);
                    placed = host.World.Facilities.TryPlaceForSetup("qa-ui-production", production.Id, location, 0, out _);
                }
                Assert.That(placed, Is.True, "Need one real production facility for text validation.");
                Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(location)), Is.True);
                Click("facility-inspect");
                for (double until = Time.realtimeSinceStartupAsDouble + .3; Time.realtimeSinceStartupAsDouble < until;) yield return null;
                Click("facility-tab-production");
                for (int frame = 0; frame < 4; frame++) yield return null;
                Assert.That(root.Q("facility-page-production").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                var recipes = root.Q<DropdownField>("production-recipe-choice");
                Assert.That(recipes.choices.Count, Is.GreaterThan(0));
                var option = production.ProductionOptions.First(o => o.Key == recipes.value);
                Assert.That(catalog.ItemDisplayName(option.Product), Is.Not.EqualTo(option.Product), "Use authored playable content rather than an unlabeled sandbox fixture.");
                Assert.That(recipes.formatSelectedValueCallback(recipes.value), Does.StartWith(catalog.ItemDisplayName(option.Product)));
                root.Q<IntegerField>("production-units").value = option.UnitsPerBatch;
                Click("facility-production-add");
                Assert.That(root.Q<Label>("status").text, Is.Empty);
                Assert.That(host.World.Facilities.ReadProductionQueue("qa-ui-production").Count, Is.EqualTo(1));
                for (int i = 0; i < 12; i++) yield return null;
                SaveDemoGame("player-text-production.png");
                Click("facility-production-cancel");
                Assert.That(root.Q<Label>("status").text, Is.Empty);
                Assert.That(host.World.Facilities.ReadProductionQueue("qa-ui-production").Count, Is.Zero);
                File.WriteAllText(EvidencePath("player-text.txt"), "PASS health clinician names, stable command IDs, sleeping facility labels, relationship names, assignment/cancel, production product labels and real order/cancel without success spam; actual QHD UI capture.\n");
            }
            finally { ReleaseDemoCapture(); }
        }
    }
}
