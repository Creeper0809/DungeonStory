using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEditor;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    internal static class CaptivePerformanceAssetSetup
    {
        internal static void Install(IReadOnlyDictionary<string, CharacterPerformanceSO> formulas)
        {
            const string folder = WorldContentAssetSetup.Folder + "/";
            var workshop = Require<FacilityPrisonSO>(folder + "Stonecutting and custody.asset");
            using var data = new SerializedObject(workshop);
            var work = data.FindProperty("workPerformance");
            if (!work.objectReferenceValue)
            {
                var craft = formulas["performance:work:craft:speed"];
                work.objectReferenceValue = craft;
                // Ordinary craft uses crafting for both shares. Rune work can select scholarship.
                using var formula = new SerializedObject(craft);
                data.FindProperty("secondaryWorkSkill").objectReferenceValue = formula.FindProperty("primaryProficiency").objectReferenceValue;
            }
            var carry = data.FindProperty("carryPerformance");
            if (!carry.objectReferenceValue) carry.objectReferenceValue = formulas["performance:work:rescue:speed"];
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(workshop);
        }
    }
}
