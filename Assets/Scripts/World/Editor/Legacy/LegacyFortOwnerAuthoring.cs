using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyFortOwnerAuthoring
    {
        private const string CatalogPath = "Assets/Settings/World/SandboxContent/WorldCatalog.asset";
        private static readonly (string path, string guid, string id)[] originals =
        {
            ("Assets/Settings/World/SandboxContent/East watch fortress.asset", "f475ed3b359c44d6996f3fce76aca81d", "fort:east-watch"),
            ("Assets/Settings/World/SandboxContent/Campaign/Supply fortress.asset", "07ebe6126d458f84ca6ad9669bfd02a0", "fort:campaign-supply"),
            ("Assets/Settings/World/SandboxContent/WorldMap/Human capital.asset", "09accf1ba597bcf43a200403cdc0ec37", "fort:human-capital")
        };

        [MenuItem("DungeonStory/World/Legacy/Migrate Original Fortress Owners")]
        public static void Migrate() => Debug.Log("Original fortress owners updated: " + string.Join(", ", Apply()));

        public static string[] Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play mode before fortress owner migration.");
            var faction = ReadRaidFaction();
            var pending = new List<FortressSiteSO>();
            foreach (var original in originals)
            {
                var fort = AssetDatabase.LoadAssetAtPath<FortressSiteSO>(original.path);
                if (!fort || AssetDatabase.AssetPathToGUID(original.path) != original.guid)
                    throw new InvalidOperationException("Original fortress asset identity changed: " + original.path);
                using var data = new SerializedObject(fort);
                if (Field(data, "id").stringValue != original.id)
                    throw new InvalidOperationException("Original fortress ID changed: " + original.path);
                var owner = Field(data, "ownerFaction").objectReferenceValue;
                if (owner && owner is not CampaignFactionSO)
                    throw new InvalidOperationException("Invalid authored fortress owner: " + original.path);
                if (!owner) pending.Add(fort);
            }
            var changed = new List<string>();
            foreach (var fort in pending)
            {
                using var data = new SerializedObject(fort);
                Field(data, "ownerFaction").objectReferenceValue = faction;
                if (!data.ApplyModifiedPropertiesWithoutUndo()) continue;
                EditorUtility.SetDirty(fort);
                AssetDatabase.SaveAssetIfDirty(fort);
                changed.Add(AssetDatabase.GetAssetPath(fort));
            }
            return changed.ToArray();
        }

        private static CampaignFactionSO ReadRaidFaction()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(CatalogPath);
            if (!catalog) throw new InvalidOperationException("Missing owner migration catalog: " + CatalogPath);
            RaidRouteSO route;
            using (var data = new SerializedObject(catalog))
                route = Field(data, "raidRoute").objectReferenceValue as RaidRouteSO;
            if (!route) throw new InvalidOperationException("Missing registered raid route for fortress owner migration.");
            TravelPartySO party;
            using (var data = new SerializedObject(route))
                party = Field(data, "party").objectReferenceValue as TravelPartySO;
            if (!party) throw new InvalidOperationException("Missing raid party for fortress owner migration: " + route.name);
            CampaignFactionSO faction;
            using (var data = new SerializedObject(party))
                faction = Field(data, "faction").objectReferenceValue as CampaignFactionSO;
            if (!faction || string.IsNullOrEmpty(AssetDatabase.GetAssetPath(faction)))
                throw new InvalidOperationException("Missing persistent raid faction for fortress owner migration: " + party.name);
            return faction;
        }
        private static SerializedProperty Field(SerializedObject data, string field) => data.FindProperty(field)
            ?? throw new InvalidOperationException("Missing fortress owner migration field: " + data.targetObject.name + "." + field);
    }
}
