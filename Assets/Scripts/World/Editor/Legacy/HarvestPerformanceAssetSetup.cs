using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEditor;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    internal static class HarvestPerformanceAssetSetup
    {
        private const string Folder = WorldContentAssetSetup.Folder + "/";

        internal static void Install(IReadOnlyDictionary<string, CharacterPerformanceSO> formulas)
        {
            var catalog = Require<WorldContentCatalogSO>(Folder + "WorldCatalog.asset");
            using var content = new SerializedObject(catalog);
            var sources = content.FindProperty("harvestSources");
            AddSource("Wood logging", "wood", "Wood", "performance:work:logging:speed");
            AddSource("Stone quarrying", "stone", "Stone", "performance:work:quarry:speed");
            var grass = Require<WorldHarvestSourceSO>(Folder + "GrassGathering.asset");
            BindSpeed(grass, formulas["performance:work:gather:speed"]);
            if (content.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(catalog);

            var journal = Require<ResidentJournalCatalogSO>(Folder + "Resident journal.asset");
            using var journalSettings = new SerializedObject(journal);
            var slot = journalSettings.FindProperty("harvestCompleted");
            if (!slot.objectReferenceValue)
            {
                slot.objectReferenceValue = WorldResidentAssetSetup.JournalEvent("Harvest completed",
                    "journal:harvest-completed", "{0} · 채집한 물품 {2}개 ({1})");
                journalSettings.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssetIfDirty(journal);
            }

            void AddSource(string name, string id, string item, string formulaId)
            {
                var source = Create<WorldHarvestSourceSO>(name, data =>
                {
                    data.FindProperty("id").stringValue = id;
                    data.FindProperty("item").objectReferenceValue = Require<WorldItemSO>(Folder + item + ".asset");
                });
                BindSpeed(source, formulas[formulaId]);
                Append(sources, source);
            }
        }

        private static void BindSpeed(WorldHarvestSourceSO source, CharacterPerformanceSO formula)
        {
            using var fields = new SerializedObject(source);
            var slot = fields.FindProperty("workSpeed");
            if (slot.objectReferenceValue) return;
            slot.objectReferenceValue = formula;
            if (fields.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(source);
        }
    }
}
