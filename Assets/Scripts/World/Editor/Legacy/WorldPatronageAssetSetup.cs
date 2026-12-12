using DungeonStory.World.Content;
using UnityEditor;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    public static class WorldPatronageAssetSetup
    {
        [MenuItem("DungeonStory/World/Install Monster Patronage")]
        public static void InstallSandboxPatronage()
        {
            var catalog = Require<WorldContentCatalogSO>(WorldContentAssetSetup.Folder + "/WorldCatalog.asset");
            using var definition = new SerializedObject(catalog);
            var field = definition.FindProperty("patronage");
            var cavern = Create<DungeonOriginSO>("Moon cavern", so => so.FindProperty("id").stringValue = "dungeon:moon-cavern");
            var burrow = Create<DungeonOriginSO>("Ember burrow", so => so.FindProperty("id").stringValue = "dungeon:ember-burrow");
            var sandbox = Create<PatronageSettingsSO>("Monster patronage", so =>
            {
                Append(so.FindProperty("origins"), cavern);
                Append(so.FindProperty("origins"), burrow);
            });
            using var policy = new SerializedObject(sandbox);
            var favorites = policy.FindProperty("favoriteItems");
            if (favorites.arraySize == 0)
            {
                Append(favorites, Require<WorldItemSO>(WorldContentAssetSetup.Folder + "/Stew.asset"));
                Append(favorites, Require<WorldItemSO>(WorldContentAssetSetup.Folder + "/Ration plate.asset"));
                if (policy.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(sandbox);
            }
            if (!field.objectReferenceValue) field.objectReferenceValue = sandbox;
            var registered = definition.FindProperty("dungeonOrigins");
            Append(registered, cavern);
            Append(registered, burrow);
            using var active = new SerializedObject(field.objectReferenceValue);
            var arrivals = active.FindProperty("origins");
            for (int i = 0; i < arrivals.arraySize; i++)
            {
                var origin = arrivals.GetArrayElementAtIndex(i).objectReferenceValue;
                if (origin) Append(registered, origin);
            }
            if (definition.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(catalog);
        }
    }
}
