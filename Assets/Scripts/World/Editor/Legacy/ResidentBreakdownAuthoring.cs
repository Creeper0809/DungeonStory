using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    // Installs immutable episode definitions. All behaviour remains in Residents.
    internal static class ResidentBreakdownAuthoring
    {
        private const string Root = "Assets/Settings/World/SandboxContent/";
        private const string Folder = Root + "Breakdowns";
        private static readonly string[] Kinds = {
            "FoodBinge", "FoodSecurityFixation", "MealProtest",
            "ImpulsiveDrink", "WaterSourceAttachment", "WaterSearchPanic",
            "ExhaustionCollapse", "BedFixation", "HypervigilantSleep",
            "ReliefPanic", "AccidentWithdrawal", "ToiletFixation",
            "CompulsiveWash", "ContaminationAvoidance", "CleaningFixation",
            "LeisureFixation", "SocialWithdrawal", "SeekComfort" };
        private static readonly string[] Labels = {
            "폭식", "식량 확보 집착", "배급소 앞 항의", "충동적 음수", "수원 집착", "물 찾기 패닉",
            "탈진 실신", "침상 집착", "과민 각성", "배변 패닉", "사고 후 위축", "화장실 집착",
            "강박 세척", "오염 회피", "청소 집착", "과몰입", "고립·위축", "위로 요청" };
        private static readonly string[] Needs = { "Hunger", "Thirst", "Sleep", "Excretion", "Hygiene", "Fun" };
        private static readonly string[] Actions = { "activity:eat", "activity:drink", "activity:sleep", "activity:toilet", "activity:wash", "activity:paired-play" };
        private static readonly string[] Causes = { "distress:missed-meal", "distress:missed-drink", "distress:sleep-critical", "distress:excretion-critical", "distress:hygiene-critical", "distress:fun-critical" };

        [MenuItem("DungeonStory/Content/Connect Resident Breakdown Episodes")]
        internal static void Install()
        {
            SewageAuthoring.EnsureAssets();
            EnsureFolder(Folder);
            var shared = new ResidentBreakdownSO[18];
            var sandbox = InstallCatalogue(Root + "WorldCatalog.asset", shared, false);
            var demo = InstallCatalogue("Assets/Settings/World/Demo/DemoCatalog.asset", shared, true);
            ConnectFollowups(sandbox, demo);
            AssetDatabase.SaveAssets();
        }

        private static ResidentBreakdownSO[] InstallCatalogue(string path, ResidentBreakdownSO[] shared, bool demo)
        {
            var catalog = Require<WorldContentCatalogSO>(path);
            ResidentRoutineSO routine;
            using (var content = new SerializedObject(catalog))
                routine = content.FindProperty("residentRoutine").objectReferenceValue as ResidentRoutineSO;
            if (!routine) throw new InvalidOperationException("Missing resident routine: " + path);
            using var edit = new SerializedObject(routine);
            var actions = new Dictionary<string, ResidentActivitySO>(StringComparer.Ordinal);
            var activities = edit.FindProperty("activities");
            for (int i = 0; i < activities.arraySize; i++)
            {
                var action = activities.GetArrayElementAtIndex(i).objectReferenceValue as ResidentActivitySO;
                if (action) actions.Add(action.Id, action);
            }
            foreach (var id in Actions)
                if (!actions.ContainsKey(id)) throw new InvalidOperationException("Breakdown recovery activity is not registered: " + id + " in " + routine.name);
            var episodes = new ResidentBreakdownSO[18];
            for (int i = 0; i < episodes.Length; i++)
            {
                var recovery = actions[Actions[i / 3]];
                var aftercare = i == 10 || i == 13 || i == 14 ? actions["activity:wash"] : null;
                bool local = demo && !MatchesBindings(shared[i], recovery, aftercare);
                string directory = local ? Folder + "/Demo" : Folder;
                EnsureFolder(directory);
                string assetPath = directory + "/" + Kinds[i] + ".asset";
                var episode = AssetDatabase.LoadAssetAtPath<ResidentBreakdownSO>(assetPath);
                if (!episode)
                {
                    episode = ScriptableObject.CreateInstance<ResidentBreakdownSO>();
                    AssetDatabase.CreateAsset(episode, assetPath);
                    Configure(episode, i, recovery, aftercare);
                }
                if (!MatchesBindings(episode, recovery, aftercare))
                    throw new InvalidOperationException("Existing breakdown has a different recovery binding: " + assetPath);
                episodes[i] = episode;
                if (!demo) shared[i] = episode;
            }
            var causes = edit.FindProperty("sustainedNeeds");
            for (int group = 0; group < Causes.Length; group++)
            {
                int index = FindCause(causes, Causes[group]);
                if (index < 0) throw new InvalidOperationException("Missing critical breakdown cause: " + Causes[group]);
                var entry = causes.GetArrayElementAtIndex(index);
                var cause = (ResidentDistressSO)entry.objectReferenceValue;
                bool differs = false;
                using (var data = new SerializedObject(cause))
                {
                    var list = data.FindProperty("breakdowns");
                    if (demo && list.arraySize > 0)
                        for (int j = 0; j < 3; j++)
                            differs |= list.arraySize != 3 || list.GetArrayElementAtIndex(Math.Min(j, list.arraySize - 1)).objectReferenceValue != episodes[group * 3 + j];
                }
                if (differs)
                {
                    EnsureFolder(Folder + "/Demo");
                    string clonePath = Folder + "/Demo/" + Causes[group].Replace(':', '_') + ".asset";
                    var clone = AssetDatabase.LoadAssetAtPath<ResidentDistressSO>(clonePath);
                    if (!clone) { clone = Object.Instantiate(cause); AssetDatabase.CreateAsset(clone, clonePath); }
                    cause = clone;
                    entry.objectReferenceValue = clone;
                }
                using var dataEdit = new SerializedObject(cause);
                var breakdowns = dataEdit.FindProperty("breakdowns");
                breakdowns.arraySize = 3;
                for (int j = 0; j < 3; j++) breakdowns.GetArrayElementAtIndex(j).objectReferenceValue = episodes[group * 3 + j];
                // The critical fun band previously had no response; bind its actual registered leisure activity.
                if (group == 5 && !dataEdit.FindProperty("recoveryActivity").objectReferenceValue)
                    dataEdit.FindProperty("recoveryActivity").objectReferenceValue = actions[Actions[group]];
                dataEdit.ApplyModifiedPropertiesWithoutUndo();
            }
            edit.ApplyModifiedPropertiesWithoutUndo();
            return episodes;
        }

        private static void ConnectFollowups(params ResidentBreakdownSO[][] catalogues)
        {
            var prepared = new Dictionary<ResidentBreakdownSO, ResidentBreakdownSO>();
            foreach (var episodes in catalogues)
            {
                var source = episodes[9];
                using var data = new SerializedObject(source);
                var reference = data.FindProperty("followupDefinition");
                var existing = reference.objectReferenceValue as ResidentBreakdownSO;
                if (!existing && reference.objectReferenceInstanceIDValue != 0)
                    throw new InvalidOperationException("Existing breakdown followup reference is missing: " + AssetDatabase.GetAssetPath(source));
                var target = existing ? existing : episodes[10];
                if (target != episodes[9] && target != episodes[10] && target != episodes[11])
                    throw new InvalidOperationException("Existing breakdown followup is not registered in its sustained need: " + AssetDatabase.GetAssetPath(source));
                if (prepared.TryGetValue(source, out var previous) && previous != target)
                    throw new InvalidOperationException("Original catalogues require different followups for " + AssetDatabase.GetAssetPath(source));
                prepared[source] = target;
            }
            foreach (var row in prepared)
            {
                using var data = new SerializedObject(row.Key);
                data.FindProperty("followupDefinition").objectReferenceValue = row.Value;
                Enum(data.FindProperty("followup"), "None");
                data.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void Configure(ResidentBreakdownSO episode, int index, ResidentActivitySO recovery, ResidentActivitySO aftercare)
        {
            using var data = new SerializedObject(episode);
            data.FindProperty("id").stringValue = "breakdown:" + Kinds[index];
            data.FindProperty("displayName").stringValue = Labels[index];
            Enum(data.FindProperty("kind"), Kinds[index]);
            data.FindProperty("recoveryActivity").objectReferenceValue = recovery;
            data.FindProperty("aftercareActivity").objectReferenceValue = aftercare;
            data.FindProperty("need").objectReferenceValue = Require<ResidentNeedSO>(Root + Needs[index / 3] + ".asset");
            data.FindProperty("hygiene").objectReferenceValue = Require<ResidentNeedSO>(Root + "Hygiene.asset");
            data.FindProperty("foodTag").objectReferenceValue = Require<WorldTagSO>(Root + "Food.asset");
            data.FindProperty("naturalWater").objectReferenceValue = Require<WorldItemSO>("Assets/Settings/World/WaterCycle/Raw water.asset");
            data.FindProperty("cleanupItem").objectReferenceValue = Require<WorldItemSO>("Assets/Settings/World/Sewage/Captured sludge.asset");
            data.FindProperty("cleanMassPerItem").intValue = 8;
            data.FindProperty("settleSeconds").floatValue = index == 1 ? 8 : index == 2 ? 10 : index == 8 || index == 13 ? 12 : index == 10 || index == 16 ? 60 : index == 11 ? 20 : index == 9 ? 3 : 30;
            data.FindProperty("checkSeconds").floatValue = index == 11 ? 8 : index == 8 ? 1 : 2;
            data.FindProperty("actionSeconds").floatValue = index == 6 || index == 17 ? 30 : 6;
            data.FindProperty("useMultiplier").floatValue = index == 7 ? 1.5f : index == 11 ? 1.25f : index == 15 ? 2 : 1;
            data.FindProperty("recoveryTarget").floatValue = .9f;
            data.FindProperty("moodGain").floatValue = index == 1 ? .06f : index == 6 ? -.05f : index == 9 ? -.1f : .2f;
            data.FindProperty("moodSeconds").floatValue = index == 9 ? 360 : 180;
            data.FindProperty("weight").floatValue = 1;
            data.FindProperty("crowdRadius").intValue = 3;
            data.FindProperty("crowdCount").intValue = 2;
            data.FindProperty("wasteUnits").intValue = 8;
            data.FindProperty("cleanUnits").intValue = 8;
            data.FindProperty("affinityGain").intValue = 5;
            Enum(data.FindProperty("followup"), "None");
            data.ApplyModifiedPropertiesWithoutUndo();
        }
        private static bool MatchesBindings(ResidentBreakdownSO episode, ResidentActivitySO recovery, ResidentActivitySO aftercare)
        {
            if (!episode) return false;
            using var data = new SerializedObject(episode);
            return data.FindProperty("recoveryActivity").objectReferenceValue == recovery && data.FindProperty("aftercareActivity").objectReferenceValue == aftercare;
        }
        private static int FindCause(SerializedProperty list, string id)
        {
            for (int i = 0; i < list.arraySize; i++)
            {
                var value = list.GetArrayElementAtIndex(i).objectReferenceValue;
                if (!value) continue;
                using var data = new SerializedObject(value);
                if (data.FindProperty("id").stringValue == id) return i;
            }
            return -1;
        }
        private static void Enum(SerializedProperty property, string name)
        {
            int value = Array.IndexOf(property.enumNames, name);
            if (value < 0) throw new InvalidOperationException("Missing breakdown kind: " + name);
            property.enumValueIndex = value;
        }
        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int slash = path.LastIndexOf('/');
            EnsureFolder(path.Substring(0, slash));
            AssetDatabase.CreateFolder(path.Substring(0, slash), path.Substring(slash + 1));
        }
        private static T Require<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path)
            ?? throw new InvalidOperationException("Missing breakdown content: " + path);
    }
}
