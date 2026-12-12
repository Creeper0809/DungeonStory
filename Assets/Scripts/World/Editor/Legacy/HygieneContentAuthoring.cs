using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Residents;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static class HygieneContentAuthoring
    {
        private const string Folder = "Assets/Settings/World/Hygiene";
        private const string Shared = "Assets/Settings/World/SandboxContent/";
        private static readonly string[] Catalogs = { "Assets/Settings/World/Demo/DemoCatalog.asset", Shared + "WorldCatalog.asset" };

        [MenuItem("DungeonStory/Content/Connect Character Hygiene")]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Hygiene authoring requires an idle Editor outside Play mode.");
            var catalogs = new WorldContentCatalogSO[Catalogs.Length];
            var routines = new HashSet<ResidentRoutineSO>();
            for (int i = 0; i < Catalogs.Length; i++)
            {
                catalogs[i] = Require<WorldContentCatalogSO>(Catalogs[i]);
                using var data = new SerializedObject(catalogs[i]);
                var routine = data.FindProperty("residentRoutine").objectReferenceValue as ResidentRoutineSO;
                if (!routine) throw new InvalidOperationException("Missing actual resident routine: " + Catalogs[i]);
                routines.Add(routine);
            }
            var wash = Require<ResidentFacilityUseSO>(Shared + "Washbasin use.asset");
            var basin = Require<FacilityBlueprintSO>(Shared + "Washbasin.asset");
            var foodSource = Require<WoundIllnessSO>("Assets/Settings/World/WaterCycle/Raw food illness.asset");
            var woundSource = Require<WoundIllnessSO>(Shared + "Dungeon wound fever.asset");
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Settings/World", "Hygiene");
            var foodIllness = ContactIllness("Food contact illness", "illness:hygiene-food-contact", "위생 식중독", foodSource);
            var woundIllness = ContactIllness("Wound contact illness", "illness:hygiene-wound-contact", "위생 상처 감염", woundSource);
            var food = Pathogen("Food pathogen", foodIllness);
            var wound = Pathogen("Wound pathogen", woundIllness);
            var profile = Ensure<ResidentHygieneProfileSO>("Character hygiene");
            Edit(profile, s => { Set(s, "foodPathogen", food); Set(s, "woundPathogen", wound); });
            var signal = Ensure<ResidentHygieneConsiderationSO>("Body cleanliness consideration");
            var handSignal = Ensure<ResidentHygieneConsiderationSO>("Dirty hands consideration", s => s.FindProperty("hands").boolValue = true);
            var tag = Ensure<WorldTagSO>("Shower service", s => s.FindProperty("id").stringValue = "#service:shower");
            if (tag.Key != "#service:shower") throw new InvalidOperationException("Conflicting shower service identity.");
            var handUse = Clone(wash, "Handwash use", s => ConfigureUse(s, HygieneUse.Hands, 2, null));
            Edit(handUse, s => ConfigureUse(s, HygieneUse.Hands, 2, null));
            var handwash = Ensure<ResidentActivitySO>("Handwash", s => s.FindProperty("id").stringValue = "activity:handwash");
            if (handwash.Id != "activity:handwash") throw new InvalidOperationException("Conflicting handwash identity.");
            Edit(handwash, s =>
            {
                s.FindProperty("displayName").stringValue = "손 씻기"; Set(s, "action", handUse);
                s.FindProperty("baseScore").floatValue = 0; s.FindProperty("factors").arraySize = 0;
                Set(s, "urgentSignal", handSignal); s.FindProperty("urgentAt").floatValue = 1;
                s.FindProperty("survivalPriorityAt").floatValue = 1; s.FindProperty("survivalCare").boolValue = true;
            });
            var shower = MakeShower(basin, tag);
            foreach (var routine in routines) ConfigureRoutine(routine, profile, signal, handwash, tag);
            foreach (var catalog in catalogs)
            {
                Edit(catalog, s => { Append(s.FindProperty("tags"), tag); Append(s.FindProperty("facilities"), shower); });
                ConfigureBodies(catalog, food, wound);
            }
            ReconcileSharedHealthProfiles(catalogs, food, wound);
            ConfigureContacts(profile);
            var shelter = Require<ResearchProjectSO>("Assets/Settings/World/Demo/CoreResearch/shelter.asset");
            if (shelter.Id != "research:core-shelter") throw new InvalidOperationException("Unexpected shelter research identity.");
            Edit(shelter, s => Append(s.FindProperty("unlockedFacilities"), shower));
            int artLinks = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:FacilityArtCatalogSO"))
                if (CopyArtwork(AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(guid)), basin, shower)) artLinks++;
            if (artLinks == 0) throw new InvalidOperationException("No existing washbasin artwork was available for the shower.");
            AssetDatabase.SaveAssets();
            CompactHygieneAuthoring.Apply();
            Debug.Log("Hygiene content connected to Demo and Sandbox with compact single-cell artwork.");
        }

        [MenuItem("DungeonStory/Content/Reconnect Current Hygiene Routines")]
        public static void ReconnectCurrentRoutines()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Hygiene authoring requires an idle Editor outside Play mode.");
            var profile = Require<ResidentHygieneProfileSO>(Folder + "/Character hygiene.asset");
            var signal = Require<ResidentHygieneConsiderationSO>(Folder + "/Body cleanliness consideration.asset");
            var handwash = Require<ResidentActivitySO>(Folder + "/Handwash.asset");
            var tag = Require<WorldTagSO>(Folder + "/Shower service.asset");
            var routines = new HashSet<ResidentRoutineSO>();
            var dependencies = new HashSet<string>(StringComparer.Ordinal);
            foreach (string path in Catalogs)
            {
                using var catalog = new SerializedObject(Require<WorldContentCatalogSO>(path));
                var routine = catalog.FindProperty("residentRoutine").objectReferenceValue as ResidentRoutineSO;
                if (!routine) throw new InvalidOperationException("Missing actual resident routine: " + path);
                using var data = new SerializedObject(routine);
                var existing = data.FindProperty("hygiene").objectReferenceValue;
                if (existing) continue; // Preserve already authored/custom profiles.
                routines.Add(routine);
                foreach (string dependency in AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(routine), true))
                    dependencies.Add(dependency);
            }
            dependencies.Add(Shared + "Filthy.asset");
            foreach (string path in dependencies)
            {
                var asset = AssetDatabase.LoadMainAssetAtPath(path);
                if (asset && EditorUtility.IsDirty(asset)) throw new InvalidOperationException("Unsaved hygiene input: " + path);
            }
            foreach (var routine in routines) ConfigureRoutine(routine, profile, signal, handwash, tag);
            foreach (string path in dependencies)
            {
                var asset = AssetDatabase.LoadMainAssetAtPath(path);
                if (asset && EditorUtility.IsDirty(asset)) AssetDatabase.SaveAssetIfDirty(asset);
            }
            Debug.Log("HYGIENE_ROUTINE_RECONNECT=" + routines.Count + "; current catalog references; existing profiles preserved.");
        }

        private static void ConfigureUse(SerializedObject s, HygieneUse use, float seconds, WorldTagSO tag)
        {
            s.FindProperty("hygieneUse").enumValueIndex = (int)use;
            s.FindProperty("seconds").floatValue = seconds;
            Set(s, "need", null); Set(s, "hygiene", null);
            s.FindProperty("hygieneCost").floatValue = 0;
            s.FindProperty("emergencyAlternative").boolValue = use == HygieneUse.Body;
            s.FindProperty("hasHygieneContact").boolValue = false;
            if (tag) Set(s, "facilityTag", tag);
        }
        private static void ConfigureRoutine(ResidentRoutineSO routine, ResidentHygieneProfileSO profile,
            ResidentHygieneConsiderationSO signal, ResidentActivitySO handwash, WorldTagSO showerTag)
        {
            using var s = new SerializedObject(routine);
            Set(s, "hygiene", profile);
            var needs = s.FindProperty("needs"); ResidentNeedSO hygiene = null;
            for (int i = 0; i < needs.arraySize; i++)
            {
                var row = needs.GetArrayElementAtIndex(i);
                if (row.FindPropertyRelative("definition").objectReferenceValue is not ResidentNeedSO need || need.Id != "need:hygiene") continue;
                if (hygiene) throw new InvalidOperationException("Duplicate hygiene need: " + routine.name);
                hygiene = need; row.FindPropertyRelative("perSecond").floatValue = 0; row.FindPropertyRelative("workPerSecond").floatValue = 0;
                row.FindPropertyRelative("initialSatisfaction").floatValue = row.FindPropertyRelative("maximum").floatValue;
                row.FindPropertyRelative("comfortMood").floatValue = 0;
                Edit(need, edit => edit.FindProperty("hideInNeeds").boolValue = true);
            }
            if (!hygiene) throw new InvalidOperationException("Missing existing hygiene need: " + routine.name);
            var activities = s.FindProperty("activities"); ResidentActivitySO body = null; int toilets = 0;
            for (int i = 0; i < activities.arraySize; i++)
            {
                if (activities.GetArrayElementAtIndex(i).objectReferenceValue is not ResidentActivitySO activity)
                    throw new InvalidOperationException("Missing activity: " + routine.name);
                using var action = new SerializedObject(activity);
                if (activity.Id == "activity:wash")
                {
                    if (body) throw new InvalidOperationException("Duplicate body washing activity: " + routine.name);
                    body = activity;
                    var executor = action.FindProperty("action").objectReferenceValue as ResidentFacilityUseSO;
                    if (!executor) throw new InvalidOperationException("Body washing requires a facility action.");
                    Edit(executor, e => ConfigureUse(e, HygieneUse.Body, 20, showerTag));
                    action.FindProperty("displayName").stringValue = "몸 씻기";
                    action.FindProperty("baseScore").floatValue = 0;
                    var factors = action.FindProperty("factors"); factors.arraySize = 1; factors.GetArrayElementAtIndex(0).objectReferenceValue = signal;
                    Set(action, "urgentSignal", signal); action.FindProperty("urgentAt").floatValue = 1;
                    action.FindProperty("survivalPriorityAt").floatValue = 1; action.FindProperty("survivalCare").boolValue = true;
                    action.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(activity);
                }
                if (activity.Id == "activity:toilet")
                {
                    var executor = action.FindProperty("action").objectReferenceValue as ResidentFacilityUseSO;
                    if (!executor) throw new InvalidOperationException("Toilet activity requires a facility action.");
                    Edit(executor, e => { e.FindProperty("hasHygieneContact").boolValue = true; e.FindProperty("hygieneContact").enumValueIndex = (int)HygieneContact.Toilet; });
                    toilets++;
                }
            }
            if (!body || toilets != 1) throw new InvalidOperationException("Expected one body wash and one toilet activity: " + routine.name);
            Append(activities, handwash);
            var distress = s.FindProperty("sustainedNeeds");
            for (int i = distress.arraySize - 1; i >= 0; i--)
            {
                var entry = distress.GetArrayElementAtIndex(i).objectReferenceValue;
                if (!entry) throw new InvalidOperationException("Missing sustained need: " + routine.name);
                using var rule = new SerializedObject(entry);
                if (rule.FindProperty("id").stringValue == "distress:hygiene-critical") continue;
                bool remove = false;
                if (rule.FindProperty("signal").objectReferenceValue is ResidentScoreFactorSO factor)
                { using var f = new SerializedObject(factor); remove |= f.FindProperty("need").objectReferenceValue == hygiene; }
                if (!remove) continue;
                int count = distress.arraySize; distress.DeleteArrayElementAtIndex(i); if (distress.arraySize == count) distress.DeleteArrayElementAtIndex(i);
            }
            s.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(routine);
            ConnectBodyDistress(routine, signal);
        }

        private static FacilityBlueprintSO MakeShower(FacilityBlueprintSO basin, WorldTagSO tag)
        {
            var shower = Clone(basin, "Shower", s => { s.FindProperty("id").stringValue = "shower"; s.FindProperty("displayName").stringValue = "샤워장"; });
            if (shower.Id != "shower") throw new InvalidOperationException("Conflicting shower facility identity.");
            Edit(shower, s =>
            {
                var features = s.FindProperty("features"); int seats = 0;
                for (int i = 0; i < features.arraySize; i++)
                    if (features.GetArrayElementAtIndex(i).objectReferenceValue is FacilitySeatsSO source)
                    {
                        var copy = Clone(source, "Shower capacity");
                        Edit(copy, e => Set(e, "serviceTag", tag));
                        features.GetArrayElementAtIndex(i).objectReferenceValue = copy; seats++;
                    }
                if (seats != 1) throw new InvalidOperationException("Shower source must have exactly one existing service capacity.");
            });
            return shower;
        }
        private static WoundIllnessSO ContactIllness(string name, string id, string label, WoundIllnessSO source)
        {
            var trigger = Ensure<ContactIllnessTriggerSO>(name + " exposure", data =>
            {
                data.FindProperty("incubationSeconds").doubleValue = 60;
                data.FindProperty("recoveryWork").doubleValue = 600;
            });
            var illness = Ensure<WoundIllnessSO>(name, data => data.FindProperty("id").stringValue = id);
            using var original = new SerializedObject(source);
            Edit(illness, data =>
            {
                if (data.FindProperty("id").stringValue != id)
                    throw new InvalidOperationException("Conflicting hygiene contact illness identity: " + name);
                data.FindProperty("label").stringValue = label;
                Set(data, "affectedCapacity", original.FindProperty("affectedCapacity").objectReferenceValue);
                Set(data, "recoveryPerformance", original.FindProperty("recoveryPerformance").objectReferenceValue);
                data.FindProperty("capacityFactor").floatValue = original.FindProperty("capacityFactor").floatValue;
                Set(data, "trigger", trigger);
            });
            return illness;
        }
        private static BodyPathogenSO Pathogen(string name, WoundIllnessSO illness)
        {
            // Update the existing hygiene asset in place so profile and health-profile references retain their GUIDs.
            var pathogen = Ensure<BodyPathogenSO>(name, data =>
            {
                data.FindProperty("infectiousDose").doubleValue = .4;
                data.FindProperty("emissionPerSecond").doubleValue = 0;
            });
            Edit(pathogen, data => Set(data, "illness", illness));
            return pathogen;
        }
        private static void ConfigureBodies(WorldContentCatalogSO catalog, BodyPathogenSO food, BodyPathogenSO wound)
        {
            using var data = new SerializedObject(catalog);
            var bodies = data.FindProperty("bodyPlans");
            if (bodies.arraySize == 0) throw new InvalidOperationException("Missing actual body plans: " + catalog.name);
            for (int i = 0; i < bodies.arraySize; i++)
            {
                if (bodies.GetArrayElementAtIndex(i).objectReferenceValue is not BodyPlanSO body) throw new InvalidOperationException("Missing body plan: " + catalog.name);
                Edit(body, s =>
                {
                    var health = s.FindProperty("healthProfile").objectReferenceValue as BodyHealthProfileSO;
                    if (!health)
                    {
                        health = Ensure<BodyHealthProfileSO>("Health " + body.Id.Replace(':', '_').Replace('/', '_'));
                        Set(s, "healthProfile", health);
                    }
                    Edit(health, h => { Append(h.FindProperty("pathogens"), food); Append(h.FindProperty("pathogens"), wound); });
                });
            }
        }
        private static void ReconcileSharedHealthProfiles(WorldContentCatalogSO[] catalogs, BodyPathogenSO food, BodyPathogenSO wound)
        {
            var touched = new HashSet<BodyHealthProfileSO>();
            var bodies = new HashSet<BodyPlanSO>();
            foreach (var catalog in catalogs)
            {
                using var data = new SerializedObject(catalog); var plans = data.FindProperty("bodyPlans");
                for (int i = 0; i < plans.arraySize; i++)
                {
                    var body = plans.GetArrayElementAtIndex(i).objectReferenceValue as BodyPlanSO;
                    if (!body) throw new InvalidOperationException("Missing actual body plan: " + catalog.name);
                    bodies.Add(body); using var edit = new SerializedObject(body);
                    if (edit.FindProperty("healthProfile").objectReferenceValue is BodyHealthProfileSO health) touched.Add(health);
                }
            }
            foreach (string guid in AssetDatabase.FindAssets("t:BodyPlanSO"))
                bodies.Add(Require<BodyPlanSO>(AssetDatabase.GUIDToAssetPath(guid)));
            foreach (var body in Resources.FindObjectsOfTypeAll<BodyPlanSO>()) bodies.Add(body);
            var additions = new List<(BodyPlanSO body, WoundIllnessSO illness)>();
            foreach (var body in bodies)
            {
                using var data = new SerializedObject(body);
                if (data.FindProperty("healthProfile").objectReferenceValue is not BodyHealthProfileSO health || !touched.Contains(health)) continue;
                using var profile = new SerializedObject(health); var pathogens = profile.FindProperty("pathogens");
                for (int i = 0; i < pathogens.arraySize; i++)
                {
                    if (pathogens.GetArrayElementAtIndex(i).objectReferenceValue is not BodyPathogenSO pathogen)
                        throw new InvalidOperationException("Missing pathogen in shared health profile: " + health.name);
                    if (pathogen != food && pathogen != wound) continue;
                    using var definition = new SerializedObject(pathogen);
                    var illness = definition.FindProperty("illness").objectReferenceValue as WoundIllnessSO;
                    if (!illness) throw new InvalidOperationException("Missing pathogen illness: " + pathogen.name);
                    using var illnessData = new SerializedObject(illness);
                    if (illnessData.FindProperty("trigger").objectReferenceValue is not ContactIllnessTriggerSO)
                        throw new InvalidOperationException("Hygiene pathogen requires a contact illness: " + pathogen.name);
                    RequireIllnessCapacity(data, illness);
                    additions.Add((body, illness));
                }
            }
            foreach (var row in additions) Edit(row.body, data => Append(data.FindProperty("woundIllnesses"), row.illness));
        }
        private static void ConfigureContacts(ResidentHygieneProfileSO profile)
        {
            var rows = new List<(WorldItemSO item,HygieneItemUse use,HygieneContact contact)>();
            void Add(string path,HygieneItemUse use,HygieneContact contact)
            { rows.Add((Require<WorldItemSO>(path),use,contact)); }
            Add(Shared + "Ore.asset",HygieneItemUse.Harvest,HygieneContact.Excavation);
            Add(Shared + "Stone.asset",HygieneItemUse.Harvest,HygieneContact.Excavation);
            Add(Shared + "Ingot.asset",HygieneItemUse.ProcessingOutput,HygieneContact.HotWork);
            Add("Assets/Settings/World/Sewage/Captured sludge.asset",HygieneItemUse.Handling,HygieneContact.Refuse);
            Add("Assets/Settings/World/PlumbedHygiene/Raw feces.asset",HygieneItemUse.Handling,HygieneContact.Refuse);
            Add("Assets/Settings/World/PlumbedHygiene/Raw feces.asset",HygieneItemUse.ProcessingInput,HygieneContact.Refuse);
            Edit(profile, data =>
            {
                var contacts = data.FindProperty("itemContacts");
                foreach (var row in rows)
                {
                    int found = -1;
                    for (int i = 0; i < contacts.arraySize; i++)
                    {
                        var entry = contacts.GetArrayElementAtIndex(i);
                        if (entry.FindPropertyRelative("item").objectReferenceValue != row.item || entry.FindPropertyRelative("use").enumValueIndex != (int)row.use) continue;
                        if (found >= 0) throw new InvalidOperationException("Duplicate hygiene item contact: " + row.item.name);
                        found = i;
                    }
                    if (found < 0) found = contacts.arraySize++;
                    var target = contacts.GetArrayElementAtIndex(found);
                    target.FindPropertyRelative("item").objectReferenceValue = row.item;
                    target.FindPropertyRelative("use").enumValueIndex = (int)row.use;
                    target.FindPropertyRelative("contact").enumValueIndex = (int)row.contact;
                }
            });
        }
        [MenuItem("DungeonStory/Content/Repair Hygiene Contacts")]
        public static void RepairContacts()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Hygiene authoring requires an idle Editor outside Play mode.");
            ConfigureContacts(Require<ResidentHygieneProfileSO>(Folder + "/Character hygiene.asset"));
            var signal = Require<ResidentHygieneConsiderationSO>(Folder + "/Body cleanliness consideration.asset");
            var routines = new HashSet<ResidentRoutineSO>();
            foreach (var path in Catalogs)
            {
                using var catalog = new SerializedObject(Require<WorldContentCatalogSO>(path));
                var routine = catalog.FindProperty("residentRoutine").objectReferenceValue as ResidentRoutineSO;
                if (!routine) throw new InvalidOperationException("Missing actual resident routine: " + path);
                if (routines.Add(routine)) ConnectBodyDistress(routine, signal);
            }
            AssetDatabase.SaveAssets();
        }
        private static void ConnectBodyDistress(ResidentRoutineSO routine, ResidentHygieneConsiderationSO signal)
        {
            var distress = Require<ResidentDistressSO>(Shared + "Filthy.asset");
            Edit(distress, data =>
            {
                Set(data, "signal", signal);
                // Body cleanliness already contributes its current mood. This rule only selects breakdowns.
                data.FindProperty("moodLoss").floatValue = 0;
            });
            Edit(routine, data => Append(data.FindProperty("sustainedNeeds"), distress));
        }
        private static void RequireIllnessCapacity(SerializedObject body, WoundIllnessSO illness)
        {
            using var definition = new SerializedObject(illness);
            var capacity = definition.FindProperty("affectedCapacity").objectReferenceValue;
            var capacities = body.FindProperty("capacities");
            for (int i = 0; i < capacities.arraySize; i++)
                if (capacities.GetArrayElementAtIndex(i).FindPropertyRelative("capacity").objectReferenceValue == capacity && capacity) return;
            throw new InvalidOperationException("Body cannot host hygiene illness: " + body.targetObject.name + " / " + illness.name);
        }
        private static bool CopyArtwork(Object art, FacilityBlueprintSO source, FacilityBlueprintSO target)
        {
            using var s = new SerializedObject(art); var rows = s.FindProperty("entries"); int from = -1, to = -1;
            for (int i = 0; i < rows.arraySize; i++)
            {
                var value = rows.GetArrayElementAtIndex(i).FindPropertyRelative("definition").objectReferenceValue;
                if (value == source) from = i;
                if (value == target) { if (to >= 0) throw new InvalidOperationException("Duplicate shower artwork: " + art.name); to = i; }
            }
            if (to >= 0) return true;
            if (from < 0) return false;
            to = rows.arraySize++; Copy(rows.GetArrayElementAtIndex(from), rows.GetArrayElementAtIndex(to));
            rows.GetArrayElementAtIndex(to).FindPropertyRelative("definition").objectReferenceValue = target;
            s.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(art); return true;
        }
        private static void Copy(SerializedProperty source, SerializedProperty target)
        {
            if (source.isArray && source.propertyType != SerializedPropertyType.String)
            { target.arraySize = source.arraySize; for (int i = 0; i < source.arraySize; i++) Copy(source.GetArrayElementAtIndex(i), target.GetArrayElementAtIndex(i)); return; }
            switch (source.propertyType)
            {
                case SerializedPropertyType.Generic:
                    var child = source.Copy(); var end = source.GetEndProperty();
                    if (child.NextVisible(true)) do { if (SerializedProperty.EqualContents(child, end)) break; Copy(child, target.FindPropertyRelative(child.name)); } while (child.NextVisible(false)); break;
                case SerializedPropertyType.ObjectReference: target.objectReferenceValue = source.objectReferenceValue; break;
                case SerializedPropertyType.Float: target.doubleValue = source.doubleValue; break;
                case SerializedPropertyType.Integer: target.longValue = source.longValue; break;
                case SerializedPropertyType.Boolean: target.boolValue = source.boolValue; break;
                case SerializedPropertyType.String: target.stringValue = source.stringValue; break;
                case SerializedPropertyType.Enum: target.enumValueIndex = source.enumValueIndex; break;
                case SerializedPropertyType.Vector2: target.vector2Value = source.vector2Value; break;
                case SerializedPropertyType.Vector3: target.vector3Value = source.vector3Value; break;
                case SerializedPropertyType.Color: target.colorValue = source.colorValue; break;
                default: throw new InvalidOperationException("Unsupported existing artwork property: " + source.propertyPath);
            }
        }
        private static T Require<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing " + typeof(T).Name + ": " + path);
        private static T Ensure<T>(string name, Action<SerializedObject> setup = null) where T : ScriptableObject
        {
            string path = Folder + "/" + name + ".asset";
            var found = AssetDatabase.LoadAssetAtPath<T>(path); if (found) return found;
            if (AssetDatabase.LoadMainAssetAtPath(path)) throw new InvalidOperationException("Conflicting asset type: " + path);
            var value = ScriptableObject.CreateInstance<T>(); value.name = name;
            if (setup != null) Edit(value, setup);
            AssetDatabase.CreateAsset(value, path); return value;
        }
        private static T Clone<T>(T source, string name, Action<SerializedObject> setup = null) where T : ScriptableObject
        {
            string path = Folder + "/" + name + ".asset";
            var found = AssetDatabase.LoadAssetAtPath<T>(path); if (found) return found;
            if (AssetDatabase.LoadMainAssetAtPath(path)) throw new InvalidOperationException("Conflicting asset type: " + path);
            var value = Object.Instantiate(source); value.name = name;
            if (setup != null) Edit(value, setup);
            AssetDatabase.CreateAsset(value, path); return value;
        }
        private static void Edit(Object value, Action<SerializedObject> edit)
        { using var s = new SerializedObject(value); edit(s); if (s.ApplyModifiedPropertiesWithoutUndo()) EditorUtility.SetDirty(value); }
        private static void Set(SerializedObject s, string field, Object value) => s.FindProperty(field).objectReferenceValue = value;
        private static void Append(SerializedProperty rows, Object value)
        {
            int count = 0;
            for (int i = 0; i < rows.arraySize; i++) if (rows.GetArrayElementAtIndex(i).objectReferenceValue == value) count++;
            if (count > 1) throw new InvalidOperationException("Duplicate reference: " + rows.propertyPath + " -> " + value.name);
            if (count == 0) rows.GetArrayElementAtIndex(rows.arraySize++).objectReferenceValue = value;
        }
    }
}
