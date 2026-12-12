using System.Linq;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class SleepSelectionContractTests
    {
        private const string High = "activity:contract-high-sleep", Low = "activity:contract-low-sleep";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [Test]
        public static void HigherScoringSleepWinsForResidentAndGuardAfterDefinitionReorder()
        {
            var source = AssetDatabase.LoadAssetAtPath<ResidentActivitySO>("Assets/Settings/World/SandboxContent/Sleep in a bed.asset");
            var low = Object.Instantiate(source);
            var high = Object.Instantiate(source);
            var tree = ScriptableObject.CreateInstance<CharacterRoleTreeSO>();
            var actions = new[] {
                ScriptableObject.CreateInstance<CharacterRoleActionSO>(),
                ScriptableObject.CreateInstance<CharacterRoleActionSO>(),
                ScriptableObject.CreateInstance<CharacterRoleActionSO>() };
            try
            {
                Configure(low, Low, .1f);
                Configure(high, High, .9f);
                using (var roles = new SerializedObject(tree))
                {
                    var keys = new[] { CharacterActionKeys.Rest, CharacterActionKeys.Duty, CharacterActionKeys.Patrol };
                    var behaviors = roles.FindProperty("behaviors");
                    behaviors.arraySize = actions.Length;
                    for (int i = 0; i < actions.Length; i++)
                    {
                        using var action = new SerializedObject(actions[i]);
                        action.FindProperty("actionKey").stringValue = keys[i];
                        action.ApplyModifiedPropertiesWithoutUndo();
                        behaviors.GetArrayElementAtIndex(i).objectReferenceValue = actions[i];
                    }
                    roles.ApplyModifiedPropertiesWithoutUndo();
                }
                foreach (bool reversed in new[] { false, true })
                {
                    var world = Create(false, reversed);
                    ProductionOrderTests.Place(world, "bed", "bed", 1);
                    for (int i = 0; i < 20 && !ResidentStarted(world); i++) world.Tick(.1, Ambient);
                    Assert.That(world.Residents.TryRead(ResidentNeedTests.Person, out var resident), Is.True);
                    Assert.That(resident.ActivityId, Is.EqualTo(High), "Resident definition order reversed: " + reversed);
                    Assert.That(resident.UsingFacility, Is.True);

                    world = Create(true, reversed);
                    Assert.That(world.Campaign.TryDepart(ExpeditionContractTests.Fort, new[] { ResidentNeedTests.Person },
                        ExpeditionMode.Direct, out var reason), Is.True, reason);
                    for (int i = 0; i < 1800 && world.Campaign.Phase == ExpeditionPhase.Outbound; i++) world.Tick(.1, Ambient);
                    Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Siege));
                    string guard = world.Campaign.Guards.First(g => g.EntryId == ExpeditionContractTests.Lower).Id;
                    for (int i = 0; i < 20 && string.IsNullOrEmpty(SelectedRest(world, guard)); i++) world.Tick(.1, Ambient);
                    Assert.That(SelectedRest(world, guard), Is.EqualTo(High), "Guard definition order reversed: " + reversed);
                }

                GridWorld Create(bool guard, bool reversed)
                {
                    FortressSiteSO fort = null;
                    WorldMapGenerationSO map = null;
                    try
                    {
                        return ResidentNeedTests.World(routine =>
                        {
                            ResidentNeedTests.HoldNeedsAtFraction(routine);
                            ResidentNeedTests.ConfigureNeed(routine, "need:sleep", .1f, 0);
                            routine.FindProperty("maxBreakdownChance").floatValue = 0;
                            routine.FindProperty("guardTree").objectReferenceValue = tree;
                            routine.FindProperty("residentTree").objectReferenceValue = tree;
                            routine.FindProperty("sustainedNeeds").ClearArray();
                            var activities = routine.FindProperty("activities");
                            // Replace only the bed activity. Journey supply definitions still
                            // require the catalog's registered food and drink activities.
                            var retained = new List<Object>();
                            for (int i = 0; i < activities.arraySize; i++)
                            {
                                var activity = activities.GetArrayElementAtIndex(i).objectReferenceValue;
                                if (activity != source) retained.Add(activity);
                            }
                            activities.arraySize = retained.Count + 2;
                            activities.GetArrayElementAtIndex(0).objectReferenceValue = reversed ? high : low;
                            activities.GetArrayElementAtIndex(1).objectReferenceValue = reversed ? low : high;
                            for (int i = 0; i < retained.Count; i++)
                                activities.GetArrayElementAtIndex(i + 2).objectReferenceValue = retained[i];
                        }, catalog =>
                        {
                            if (!guard) return;
                            fort = ResidentNeedTests.CloneRegionalFort(catalog, ExpeditionContractTests.Fort, out map);
                            using var settings = new SerializedObject(fort);
                            var posts = settings.FindProperty("guardPosts");
                            posts.arraySize = 1;
                            var post = posts.GetArrayElementAtIndex(0);
                            post.FindPropertyRelative("entrance").stringValue = ExpeditionContractTests.Lower;
                            post.FindPropertyRelative("sight").intValue = 3;
                            post.FindPropertyRelative("stepSeconds").floatValue = .2f;
                            post.FindPropertyRelative("dwellSeconds").floatValue = .4f;
                            post.FindPropertyRelative("hasBed").boolValue = true;
                            post.FindPropertyRelative("bed").vector2IntValue = settings.FindProperty("diningCell").vector2IntValue;
                            var path = post.FindPropertyRelative("patrol");
                            path.arraySize = 2;
                            path.GetArrayElementAtIndex(0).vector2IntValue = settings.FindProperty("patrolStart").vector2IntValue;
                            path.GetArrayElementAtIndex(1).vector2IntValue = settings.FindProperty("patrolEnd").vector2IntValue;
                            settings.ApplyModifiedPropertiesWithoutUndo();
                        }, height: 3, regional: guard);
                    }
                    finally { if (fort != null) Object.DestroyImmediate(fort); if (map != null) Object.DestroyImmediate(map); }
                }
            }
            finally
            {
                Object.DestroyImmediate(tree);
                foreach (var action in actions) Object.DestroyImmediate(action);
                Object.DestroyImmediate(high);
                Object.DestroyImmediate(low);
            }
        }

        private static bool ResidentStarted(GridWorld world) => world.Residents.TryRead(ResidentNeedTests.Person, out var resident) && resident.UsingFacility;
        private static string SelectedRest(GridWorld world, string guard) => ResidentNeedTests.Save(world).campaign.guards.Single(g => g.actor == guard).restActivity;
        private static void Configure(ResidentActivitySO activity, string id, float score)
        {
            using var data = new SerializedObject(activity);
            data.FindProperty("id").stringValue = id;
            data.FindProperty("baseScore").floatValue = score;
            // Both trigger at the fixture's sleep deficit; the higher score deliberately
            // has a smaller urgency margin so margin ordering cannot stand in for utility.
            data.FindProperty("urgentAt").floatValue = id == High ? .8f : .7f;
            data.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
