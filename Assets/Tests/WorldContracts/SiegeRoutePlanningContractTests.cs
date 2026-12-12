using System;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
namespace DungeonStory.Tests.WorldContracts
{
    public static class SiegeRoutePlanningContractTests
    {
        [Test]
        public static void CrossingAndRemainingDeliveredWorkContributeToTheSamePlanCost()
        {
            var (_,works,_,action)=SiegeWorksContractTests.Setup(4);var policy=new SiegePlanPolicyDefinition(new SiegeActionDefinition[]{action});
            Assert.That(works.TryPlan("first","raid",new CellCoord(1,2),new CellCoord(6,2),new TraversalPolicy(),policy,out var first,out _),Is.True);
            Assert.That(first.Cost,Is.EqualTo(11).Within(1e-7),"One approach, three crossing and one tail walking seconds + two work seconds + four material units.");
            Assert.That(works.TryClaim("first",first,out _),Is.True);Assert.That(works.Advance("first",first.From,DungeonStory.World.Construction.BuilderQualifications.None,1,out _,out _),Is.True);
            works.Release("first");
            Assert.That(works.TryPlan("second","raid",new CellCoord(1,2),new CellCoord(6,2),new TraversalPolicy(),policy,out var handover,out _),Is.True);
            Assert.That(handover.Cost,Is.EqualTo(6).Within(1e-7),"Delivered material has no new supply cost; only one work second remains.");
        }
        [TestCase(false)] [TestCase(true)]
        public static void ActualEngineerComparesAnOpenDetourWithItsDirectDoorAttack(bool preferOpen)
        {
            var assets=Policy(preferOpen,out var policy);
            try
            {
                var scene=new BoundaryBreachRaidContractTests.Scene(BoundaryBreachRaidContractTests.Layout.OpenDetour,policy);
                scene.Enter();scene.Until(()=>scene.CoreHealth<scene.InitialCore);
                Assert.That(scene.UsedUpperWalkway,Is.EqualTo(preferOpen));
                Assert.That(scene.Health(scene.Door.Value).Broken,Is.EqualTo(!preferOpen));
                scene.AssertResourceTotals();scene.AssertAuthoredUnchanged();
            }
            finally{foreach(var asset in assets)Object.DestroyImmediate(asset);}
        }
        [Test]
        public static void ActualEngineerChoosesCheaperGroundWallsOverTheLongerDoorDetour()
        {
            var assets=Policy(false,out var policy);
            try
            {
                var scene=new BoundaryBreachRaidContractTests.Scene(BoundaryBreachRaidContractTests.Layout.DoorDetour,policy);
                scene.Enter();scene.Until(()=>scene.CoreHealth<scene.InitialCore);
                Assert.That(scene.UsedUpperWalkway,Is.False);Assert.That(scene.Health(new BoundaryCoord(6,0,BoundaryAxis.Vertical)).Broken,Is.True);
                Assert.That(scene.Health(new BoundaryCoord(6,1,BoundaryAxis.Vertical)).Broken,Is.True);
                Assert.That(scene.Health(scene.Door.Value).Broken,Is.False);scene.AssertResourceTotals();scene.AssertAuthoredUnchanged();
            }
            finally{foreach(var asset in assets)Object.DestroyImmediate(asset);}
        }
        private static Object[] Policy(bool preferOpen,out SiegePlanPolicySO policy)
        {
            var climb=ScriptableObject.CreateInstance<SiegeClimbSO>();policy=ScriptableObject.CreateInstance<SiegePlanPolicySO>();
            using(var edit=new SerializedObject(climb))
            {
                edit.FindProperty("id").stringValue="siege:contract-cost-ladder";var rows=edit.FindProperty("materials");rows.arraySize=1;
                rows.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue=AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Wood.asset");
                rows.GetArrayElementAtIndex(0).FindPropertyRelative("unitsPerCell").intValue=1;edit.ApplyModifiedPropertiesWithoutUndo();
            }
            using(var edit=new SerializedObject(policy))
            {edit.FindProperty("preferOpenRoutes").boolValue=preferOpen;var rows=edit.FindProperty("actions");rows.arraySize=1;rows.GetArrayElementAtIndex(0).objectReferenceValue=climb;edit.ApplyModifiedPropertiesWithoutUndo();}
            return new Object[]{climb,policy};
        }
    }
}
