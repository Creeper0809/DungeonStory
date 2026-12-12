using System;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Navigation;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static class SwimmingContentAuthoring
    {
        private const string Root = "Assets/Settings/World/Demo";
        private const string Folder = Root + "/Swimming";

        public static void Configure()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Swimming authoring requires an idle Editor outside Play mode.");
            var catalog = Require<WorldContentCatalogSO>(Root + "/DemoCatalog.asset");
            var scenario = new SerializedObject(Require<DemoScenarioSO>(Root + "/DemoScenario.asset"));
            var grid = scenario.FindProperty("grid").objectReferenceValue as GridDefinitionSO;
            if (!grid || new SerializedObject(grid).FindProperty("content").objectReferenceValue != catalog)
                throw new InvalidOperationException("DemoScenario must use a grid connected to DemoCatalog.");
            var content = new SerializedObject(catalog);
            var sourceTraversal = content.FindProperty("defaultTraversal").objectReferenceValue as TraversalProfileSO;
            var sourceRoutine = content.FindProperty("residentRoutine").objectReferenceValue as ResidentRoutineSO;
            if (!sourceTraversal || !sourceRoutine) throw new InvalidOperationException("Demo swimming requires existing traversal and routine definitions.");
            var routineContent = new SerializedObject(sourceRoutine);
            ResidentNeedSO fun = null;
            var needs = routineContent.FindProperty("needs");
            for (int i = 0; i < needs.arraySize; i++)
            {
                var need = needs.GetArrayElementAtIndex(i).FindPropertyRelative("definition").objectReferenceValue as ResidentNeedSO;
                if (need && need.Id == "need:fun") fun = need;
            }
            if (!fun) throw new InvalidOperationException("Demo routine has no leisure need.");
            ResidentScoreFactorSO deficit = null;
            var activities = routineContent.FindProperty("activities");
            for (int i = 0; i < activities.arraySize && !deficit; i++)
            {
                var existing = activities.GetArrayElementAtIndex(i).objectReferenceValue as ResidentActivitySO;
                if (!existing) continue;
                var factors = new SerializedObject(existing).FindProperty("factors");
                for (int f = 0; f < factors.arraySize; f++)
                {
                    var factor = factors.GetArrayElementAtIndex(f).objectReferenceValue as ResidentScoreFactorSO;
                    if (!factor) continue;
                    var value = new SerializedObject(factor);
                    if (value.FindProperty("need").objectReferenceValue == fun && value.FindProperty("needWeight").floatValue > 0)
                    { deficit = factor; break; }
                }
            }
            if (!deficit) throw new InvalidOperationException("Demo routine has no existing leisure deficit factor.");
            EnvironmentChannelSO temperature = null;
            var channels = content.FindProperty("channels");
            for (int i = 0; i < channels.arraySize; i++)
            {
                var channel = channels.GetArrayElementAtIndex(i).objectReferenceValue as EnvironmentChannelSO;
                if (channel && channel.Id == "temperature") temperature = channel;
            }
            if (!temperature) throw new InvalidOperationException("Demo catalog has no temperature channel.");
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder(Root, "Swimming");
            var traversal = Clone(sourceTraversal, "Swimming traversal", out bool traversalCreated);
            if (traversalCreated) Edit(traversal, so =>
            {
                so.FindProperty("canSwim").boolValue = true;
                so.FindProperty("allowedKinds").intValue = (int)TraversalKind.All;
                so.FindProperty("swimmingBodyDepth").floatValue = .55f;
            });
            var routine = Clone(sourceRoutine, "Swimming routine", out _);
            var executor = Create<ResidentWaterPlaySO>("Water play action", out bool executorCreated);
            if (executorCreated) Edit(executor, so =>
            {
                so.FindProperty("temperature").objectReferenceValue = temperature;
                so.FindProperty("need").objectReferenceValue = fun;
                var liquids = so.FindProperty("allowedLiquids"); liquids.arraySize = 1;
                liquids.GetArrayElementAtIndex(0).objectReferenceValue = Require<WorldItemSO>("Assets/Settings/World/SandboxContent/Water.asset");
            });
            var activity = Create<ResidentActivitySO>("Water play", out bool activityCreated);
            if (activityCreated) Edit(activity, so =>
            {
                so.FindProperty("id").stringValue = "activity:water-play";
                so.FindProperty("baseScore").floatValue = .05f;
                so.FindProperty("action").objectReferenceValue = executor;
                var factors = so.FindProperty("factors"); factors.arraySize = 1;
                factors.GetArrayElementAtIndex(0).objectReferenceValue = deficit;
            });
            Edit(routine, so => Append(so.FindProperty("activities"), activity));
            content.FindProperty("defaultTraversal").objectReferenceValue = traversal;
            content.FindProperty("residentRoutine").objectReferenceValue = routine;
            content.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssetIfDirty(catalog);
        }

        private static T Require<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path)
            ?? throw new InvalidOperationException("Missing swimming authoring input: " + path);
        private static T Clone<T>(T source, string name, out bool created) where T : ScriptableObject
        {
            string path = Folder + "/" + name + ".asset";
            var asset = AssetDatabase.LoadAssetAtPath<T>(path); created = !asset;
            if (created) { asset = Object.Instantiate(source); asset.name = name; AssetDatabase.CreateAsset(asset, path); }
            return asset;
        }
        private static T Create<T>(string name, out bool created) where T : ScriptableObject
        {
            string path = Folder + "/" + name + ".asset";
            var asset = AssetDatabase.LoadAssetAtPath<T>(path); created = !asset;
            if (created) { asset = ScriptableObject.CreateInstance<T>(); asset.name = name; AssetDatabase.CreateAsset(asset, path); }
            return asset;
        }
        private static void Edit(Object asset, Action<SerializedObject> change)
        {
            var so = new SerializedObject(asset); change(so); so.ApplyModifiedPropertiesWithoutUndo(); AssetDatabase.SaveAssetIfDirty(asset);
        }
        private static void Append(SerializedProperty array, Object asset)
        {
            for (int i = 0; i < array.arraySize; i++) if (array.GetArrayElementAtIndex(i).objectReferenceValue == asset) return;
            int index = array.arraySize++; array.GetArrayElementAtIndex(index).objectReferenceValue = asset;
        }
    }
}
