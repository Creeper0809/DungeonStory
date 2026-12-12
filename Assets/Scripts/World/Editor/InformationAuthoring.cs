using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Intelligence;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class InformationAuthoring
    {
        private const string Root = "Assets/Settings/World/SandboxContent/";
        private const string Folder = Root + "Information/";
        internal static void Configure(WorldContentCatalogSO catalog)
        {
            if (!AssetDatabase.IsValidFolder(Folder.TrimEnd('/'))) AssetDatabase.CreateFolder(Root.TrimEnd('/'), "Information");
            var methods = new[] {
                Method("Guest interview", "information:guest", "손님 탐문", InformationChannel.Guest, 6, 0, 1, 25, 180),
                Method("Prisoner interview", "information:prisoner", "죄수 임무 탐문", InformationChannel.Prisoner, 8, 0, 0, 0, 300),
                Method("Buy information", "information:purchase", "정보 구매", InformationChannel.Purchase, 0, 40, 2, 10, 300),
                Method("Reconnaissance", "information:reconnaissance", "현지 답사", InformationChannel.Reconnaissance, 0, 0, 1, 0, 600)
            };
            var east = AssetDatabase.LoadAssetAtPath<FortressSiteSO>(Root + "East watch fortress.asset");
            var capital = AssetDatabase.LoadAssetAtPath<FortressSiteSO>(Root + "WorldMap/Human capital.asset");
            var profiles = new List<InformationProfileSO>();
            using (var cat = new SerializedObject(catalog))
            {
                AddProfiles("dungeonOrigins", "guestOrigin", east);
                AddProfiles("caravans", "merchant", capital);
                AddProfiles("raidObjectives", "prisonerMission", capital);
                void AddProfiles(string listName, string field, FortressSiteSO known)
                {
                    var list = cat.FindProperty(listName);
                    for (int i = 0; i < list.arraySize; i++)
                    {
                        var source = list.GetArrayElementAtIndex(i).objectReferenceValue;
                        if (!source) throw new InvalidOperationException("Missing intelligence contact source.");
                        var profile = Load<InformationProfileSO>(field + "-" + i);
                        using var data = new SerializedObject(profile);
                        data.FindProperty(field).objectReferenceValue = source;
                        data.FindProperty("sharesRaidPlans").boolValue = field != "prisonerMission";
                        var sites = data.FindProperty("knownSites"); sites.arraySize = 1;
                        sites.GetArrayElementAtIndex(0).objectReferenceValue = known;
                        data.ApplyModifiedPropertiesWithoutUndo(); profiles.Add(profile);
                    }
                }
            }
            var settings = Load<InformationSettingsSO>("Information settings");
            using (var data = new SerializedObject(settings))
            {
                data.FindProperty("initialRadius").intValue = 1;
                SetArray(data.FindProperty("methods"), methods);
                SetArray(data.FindProperty("profiles"), profiles.ToArray());
                SetArray(data.FindProperty("startingSites"), new[] { east });
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            using (var data = new SerializedObject(catalog))
            { data.FindProperty("information").objectReferenceValue = settings; data.ApplyModifiedPropertiesWithoutUndo(); }
        }
        private static InformationMethodSO Method(string file, string id, string label, InformationChannel channel,
            double work, int price, int radius, double error, double life)
        {
            var asset = Load<InformationMethodSO>(file);
            using var data = new SerializedObject(asset);
            data.FindProperty("id").stringValue = id; data.FindProperty("label").stringValue = label;
            data.FindProperty("channel").enumValueIndex = (int)channel;
            data.FindProperty("requiredWork").doubleValue = work; data.FindProperty("price").intValue = price;
            data.FindProperty("revealRadius").intValue = radius; data.FindProperty("forecastError").doubleValue = error;
            data.FindProperty("lifetime").doubleValue = life; data.FindProperty("minimumFavor").doubleValue = 0;
            data.ApplyModifiedPropertiesWithoutUndo(); return asset;
        }
        private static T Load<T>(string name) where T : ScriptableObject
        {
            string path = Folder + name + ".asset";
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset) return asset;
            asset = ScriptableObject.CreateInstance<T>(); AssetDatabase.CreateAsset(asset, path); return asset;
        }
        private static void SetArray<T>(SerializedProperty list, T[] values) where T : UnityEngine.Object
        { list.arraySize = values.Length; for (int i = 0; i < values.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; }
    }
}
