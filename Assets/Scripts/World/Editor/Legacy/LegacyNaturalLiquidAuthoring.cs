using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyNaturalLiquidAuthoring
    {
        private const string Root = "Assets/Settings/World/";
        private const string MaterialPath = Root + "NaturalLiquids/Water.asset";
        private static readonly (string path, string guid)[] Catalogs =
        {
            (Root + "Demo/DemoCatalog.asset", "290e54813741ac142a86ce74a16259fa"),
            (Root + "SandboxContent/WorldCatalog.asset", "f9de6b6d6e9ab8842b5e2c2261a9869a")
        };
        [MenuItem("DungeonStory/World/Legacy/Migrate Natural Liquid Materials")]
        public static void Migrate() => Debug.Log("Natural liquid materials updated: " + string.Join(", ", Apply()));

        public static string[] Apply()
        {
            RequireEditMode();
            var profile = Require<LocalTerrainProfileSO>(Root + "Demo/NaturalTerrain/Local terrain.asset", "68eadb91086f7d347bae75264444b44b");
            var water = Require<WorldItemSO>(Root + "SandboxContent/Water.asset", "dd414c7aca8756644aea6394ab4ecdc6");
            if (water.Id != "water") throw new InvalidOperationException("Original liquid item identity changed.");
            var precipitation = Require<SurfacePrecipitationSO>(Root + "WaterCycle/Surface precipitation.asset", "af13a3a323c21f5479ab7e266fbcc97e");
            var waterPlay = Require<ResidentWaterPlaySO>(Root + "Demo/Swimming/Water play action.asset", "e72dea0cb609a0344b50bbcc7dc92d68");
            bool addPlayLiquid;
            string playSource = File.ReadAllText(Path.Combine(Application.dataPath, "..", AssetDatabase.GetAssetPath(waterPlay)));
            using (var data = new SerializedObject(waterPlay))
                addPlayLiquid = !playSource.Contains("\n  allowedLiquids:") && Field(data, "allowedLiquids").arraySize == 0;
            var surfacePlans = new List<(WorldSiteArtSO art, Color shallow, Color deep)>();
            foreach (var source in new[]
            {
                (path: "Assets/Scripts/World/Presentation/Resources/DungeonSiteArt.asset", guid: "194ca5025e9f4a30ae551ab62139b7a6"),
                (path: Root + "Demo/DemoSiteArt.asset", guid: "ed60f01dea7e6c64a9cdf3dfadcea049")
            })
            {
                var art = Require<WorldSiteArtSO>(source.path, source.guid);
                using var data = new SerializedObject(art);
                var surfaces = Field(data, "liquidSurfaces");
                if (surfaces.arraySize == 0)
                {
                    var legacy = Field(data, "water");
                    Color shallow = legacy.FindPropertyRelative("shallow").colorValue;
                    Color deep = legacy.FindPropertyRelative("deep").colorValue;
                    RequireColor(shallow); RequireColor(deep);
                    surfacePlans.Add((art, shallow, deep));
                }
                else
                {
                    var ids = new HashSet<string>(StringComparer.Ordinal); bool foundWater = false;
                    for (int i = 0; i < surfaces.arraySize; i++)
                    {
                        var surface = surfaces.GetArrayElementAtIndex(i);
                        var fluid = surface.FindPropertyRelative("fluid").objectReferenceValue as WorldItemSO;
                        if (!fluid || !ids.Add(fluid.Id)) throw new InvalidOperationException("Missing or duplicate liquid surface item on " + art.name);
                        if (fluid.Id == water.Id && fluid != water) throw new InvalidOperationException("Liquid surface water must use the original registered item SO on " + art.name);
                        foundWater |= fluid == water;
                        RequireColor(surface.FindPropertyRelative("shallow").colorValue); RequireColor(surface.FindPropertyRelative("deep").colorValue);
                    }
                    if (!foundWater) throw new InvalidOperationException("Authored liquid surface list has no original lake-water item on " + art.name + "; preserve it and author the missing surface explicitly.");
                }
            }
            var material = ExistingMaterial(water);
            var materialFluids = new Dictionary<string, WorldItemSO>(StringComparer.Ordinal);
            bool addMaterial;
            using (var data = new SerializedObject(profile))
            {
                if (Field(data, "lakeLiquid").objectReferenceValue != water)
                    throw new InvalidOperationException("Original lake liquid changed; migrate its material list explicitly.");
                var types = Field(data, "liquidTypes"); addMaterial = types.arraySize == 0;
                if (addMaterial) materialFluids.Add(water.Id, water);
                for (int i = 0; i < types.arraySize; i++)
                {
                    var entry = types.GetArrayElementAtIndex(i).objectReferenceValue as WorldLiquidSO;
                    if (!entry) throw new InvalidOperationException("Missing natural liquid material: " + profile.name);
                    ValidateMaterial(entry);
                    if (!materialFluids.TryAdd(entry.Fluid.Id, entry.Fluid)) throw new InvalidOperationException("Duplicate natural fluid identity: " + entry.Fluid.Id);
                }
                if (!materialFluids.TryGetValue(water.Id, out var lake) || lake != water)
                    throw new InvalidOperationException("Authored material list must register the actual lake liquid SO.");
            }
            var links = new List<(Object target, string field, WorldItemSO fluid)>();
            bool precipitationLinked = false;
            foreach (var source in Catalogs)
            {
                var catalog = Require<WorldContentCatalogSO>(source.path, source.guid);
                using var data = new SerializedObject(catalog);
                var items = Field(data, "items"); var registered = new Dictionary<string, WorldItemSO>(StringComparer.Ordinal);
                for (int i = 0; i < items.arraySize; i++)
                {
                    var item = items.GetArrayElementAtIndex(i).objectReferenceValue as WorldItemSO;
                    if (!item || !registered.TryAdd(item.Id, item)) throw new InvalidOperationException("Missing or duplicate catalog item in " + catalog.name);
                }
                if (source.path == Catalogs[0].path)
                {
                    using var activity = new SerializedObject(waterPlay);
                    var allowed = Field(activity, "allowedLiquids"); var ids = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < allowed.arraySize; i++)
                    {
                        var fluid = allowed.GetArrayElementAtIndex(i).objectReferenceValue as WorldItemSO;
                        if (!fluid || !ids.Add(fluid.Id) || !registered.TryGetValue(fluid.Id, out var known) || known != fluid)
                            throw new InvalidOperationException("Water-play liquid must use a registered item SO without duplicate IDs.");
                    }
                }
                foreach (var fluid in materialFluids)
                    if (!registered.TryGetValue(fluid.Key, out var actual) || actual != fluid.Value)
                        throw new InvalidOperationException("Natural fluid must reference the registered item SO: " + catalog.name + "/" + fluid.Key);
                var intake = Field(data, "naturalDrinkingFluid").objectReferenceValue;
                ValidateOrLink(catalog, "naturalDrinkingFluid", intake, water, registered, materialFluids, links);
                var rain = Field(data, "surfacePrecipitation").objectReferenceValue;
                if (rain)
                {
                    if (rain != precipitation) throw new InvalidOperationException("Original catalog has a different precipitation profile: " + catalog.name);
                    using var settings = new SerializedObject(precipitation);
                    ValidateOrLink(precipitation, "liquid", Field(settings, "liquid").objectReferenceValue, water, registered, materialFluids, links);
                    precipitationLinked = true;
                }
            }
            if (!precipitationLinked) throw new InvalidOperationException("Original precipitation asset is no longer used by the scoped catalogs.");
            var changed = new List<string>();
            if (!material && addMaterial) { material = EnsureWaterDefinition(water); changed.Add(MaterialPath); }
            if (addMaterial)
            {
                using var data = new SerializedObject(profile); var list = Field(data, "liquidTypes"); list.arraySize = 1;
                list.GetArrayElementAtIndex(0).objectReferenceValue = material;
                if (data.ApplyModifiedPropertiesWithoutUndo()) Save(profile, changed);
            }
            foreach (var plan in surfacePlans)
            {
                using var data = new SerializedObject(plan.art); var surfaces = Field(data, "liquidSurfaces"); surfaces.arraySize = 1;
                var row = surfaces.GetArrayElementAtIndex(0); row.FindPropertyRelative("fluid").objectReferenceValue = water;
                row.FindPropertyRelative("shallow").colorValue = plan.shallow; row.FindPropertyRelative("deep").colorValue = plan.deep;
                if (data.ApplyModifiedPropertiesWithoutUndo()) Save(plan.art, changed);
            }
            if (addPlayLiquid)
            {
                using var data = new SerializedObject(waterPlay); var allowed = Field(data, "allowedLiquids"); allowed.arraySize = 1;
                allowed.GetArrayElementAtIndex(0).objectReferenceValue = water;
                if (data.ApplyModifiedPropertiesWithoutUndo()) Save(waterPlay, changed);
            }
            var written = new HashSet<(Object, string)>();
            foreach (var link in links)
            {
                if (!written.Add((link.target, link.field))) continue;
                using var data = new SerializedObject(link.target); Field(data, link.field).objectReferenceValue = link.fluid;
                if (data.ApplyModifiedPropertiesWithoutUndo()) Save(link.target, changed);
            }
            var unique = new SortedSet<string>(changed, StringComparer.Ordinal); var result = new string[unique.Count]; unique.CopyTo(result); return result;
        }


        internal static WorldLiquidSO EnsureWaterDefinition(WorldItemSO water)
        {
            RequireEditMode();
            if (!water) throw new ArgumentNullException(nameof(water));
            var prior = ExistingMaterial(water); if (prior) return prior;
            const string folder = Root + "NaturalLiquids";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/Settings/World", "NaturalLiquids");
            var value = ScriptableObject.CreateInstance<WorldLiquidSO>(); value.name = "Water";
            using (var data = new SerializedObject(value))
            { Field(data, "fluid").objectReferenceValue = water; Field(data, "density").doubleValue = 1; data.ApplyModifiedPropertiesWithoutUndo(); }
            AssetDatabase.CreateAsset(value, MaterialPath); AssetDatabase.SaveAssetIfDirty(value); return value;
        }
        private static WorldLiquidSO ExistingMaterial(WorldItemSO water)
        {
            var value = AssetDatabase.LoadMainAssetAtPath(MaterialPath);
            if (!value) return null;
            if (value is not WorldLiquidSO material || material.Fluid != water)
                throw new InvalidOperationException("Existing natural liquid asset references a different type or fluid SO: " + MaterialPath);
            ValidateMaterial(material); return material;
        }
        private static void RequireColor(Color value)
        {
            if (!float.IsFinite(value.r) || !float.IsFinite(value.g) || !float.IsFinite(value.b) || !float.IsFinite(value.a) ||
                value.r < 0 || value.r > 1 || value.g < 0 || value.g > 1 || value.b < 0 || value.b > 1 || value.a < 0 || value.a > 1)
                throw new InvalidOperationException("Liquid surface colors require finite RGBA channels in 0..1.");
        }
        private static void ValidateMaterial(WorldLiquidSO material)
        {
            using var data = new SerializedObject(material); double density = Field(data, "density").doubleValue;
            if (!material.Fluid || !double.IsFinite(density) || density <= 0) throw new InvalidOperationException("Invalid liquid material: " + material.name);
        }
        private static void ValidateOrLink(Object target, string field, Object current, WorldItemSO water,
            Dictionary<string, WorldItemSO> registered, Dictionary<string, WorldItemSO> materials, List<(Object target, string field, WorldItemSO fluid)> links)
        {
            if (!current) { links.Add((target, field, water)); return; }
            if (current is not WorldItemSO fluid || !registered.TryGetValue(fluid.Id, out var item) || item != fluid ||
                !materials.TryGetValue(fluid.Id, out var material) || material != fluid)
                throw new InvalidOperationException("Authored fluid must reference a registered liquid item SO: " + target.name + "." + field);
        }
        private static T Require<T>(string path, string guid) where T : Object
        {
            var value = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!value || AssetDatabase.AssetPathToGUID(path) != guid) throw new InvalidOperationException("Original liquid content identity changed: " + path);
            return value;
        }
        private static void Save(Object target, List<string> changed)
        { EditorUtility.SetDirty(target); AssetDatabase.SaveAssetIfDirty(target); changed.Add(AssetDatabase.GetAssetPath(target)); }
        private static SerializedProperty Field(SerializedObject data, string field) => data.FindProperty(field)
            ?? throw new InvalidOperationException("Missing natural liquid migration field: " + data.targetObject.name + "." + field);
        private static void RequireEditMode()
        { if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play mode before natural liquid authoring."); }
    }
}
