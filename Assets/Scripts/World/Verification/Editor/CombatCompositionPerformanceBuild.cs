using System;
using System.IO;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
namespace DungeonStory.World.Editor
{
    internal static class CombatCompositionPerformanceBuild
    {
        internal static string PrepareScene()
        {
            const string path="Assets/Scenes/QA/CombatComposition/GridSandbox.unity";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var scene=EditorSceneManager.OpenScene("Assets/Scenes/GridSandbox.unity",OpenSceneMode.Single);
            var input=new GameObject("Demo combat performance input").AddComponent<CombatCompositionPerformanceInput>();
            var catalog=AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            string rosterPath=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_COMBAT_ROSTER");
            if(string.IsNullOrWhiteSpace(rosterPath))throw new InvalidOperationException("Select the actual SO roster with DUNGEONSTORY_QA_COMBAT_ROSTER (project asset path).");
            var roster=AssetDatabase.LoadAssetAtPath<RaidRosterSO>(rosterPath);
            if(!catalog||!roster)throw new InvalidOperationException("Demo catalog or selected raid roster is missing.");
            using var source=new SerializedObject(roster);using var target=new SerializedObject(input);
            target.FindProperty("catalog").objectReferenceValue=catalog;target.FindProperty("roster").objectReferenceValue=roster;
            target.FindProperty("rosterAssetPath").stringValue=rosterPath;
            var rows=source.FindProperty("entries");var kinds=target.FindProperty("kinds");var counts=target.FindProperty("counts");
            if(rows==null||rows.arraySize==0)throw new InvalidOperationException("Selected SO roster is empty.");
            kinds.arraySize=counts.arraySize=rows.arraySize;
            int admissionCapacity=0;
            for(int i=0;i<rows.arraySize;i++)
            {
                var row=rows.GetArrayElementAtIndex(i);var invader=row.FindPropertyRelative("invader").objectReferenceValue as InvaderBlueprintSO;
                int count=row.FindPropertyRelative("count").intValue;
                if(!invader||count<=0)throw new InvalidOperationException("Invalid actual SO roster row "+i);
                var recruitment=row.FindPropertyRelative("recruitment").objectReferenceValue as FortRecruitmentProfileSO;
                if(!recruitment)throw new InvalidOperationException("Performance admission needs the roster's actual recruitment profile: "+invader.Id);
                using(var profile=new SerializedObject(recruitment))
                    admissionCapacity=Math.Max(admissionCapacity,profile.FindProperty("equipmentCapacity").intValue);
                kinds.GetArrayElementAtIndex(i).stringValue=invader.Id;counts.GetArrayElementAtIndex(i).intValue=count;
            }
            var raidSource=AssetDatabase.LoadAssetAtPath<RaidSourceSO>("Assets/Settings/World/Demo/CombatComposition/Raids/Capital source.asset");
            if(!raidSource)throw new InvalidOperationException("Missing actual Demo raid source for finite benchmark supplies.");
            using(var raid=new SerializedObject(raidSource))
            {
                var policy=raid.FindProperty("supplies").objectReferenceValue as RaiderSupplySO;
                if(!policy)throw new InvalidOperationException("Missing actual Demo raid supply policy.");
                using var stock=new SerializedObject(policy);
                var provisions=stock.FindProperty("provisions");var copied=target.FindProperty("supplies");copied.arraySize=0;
                for(int i=0;i<provisions.arraySize;i++)
                {
                    var row=provisions.GetArrayElementAtIndex(i);
                    var kind=row.FindPropertyRelative("invader").objectReferenceValue as InvaderBlueprintSO;
                    var item=row.FindPropertyRelative("item").objectReferenceValue as WorldItemSO;
                    int units=row.FindPropertyRelative("unitsPerMember").intValue;
                    if(!kind||!item||units<=0)throw new InvalidOperationException("Invalid authored raid supply row "+i);
                    bool selected=false;for(int n=0;n<kinds.arraySize;n++)selected|=kinds.GetArrayElementAtIndex(n).stringValue==kind.Id;
                    if(!selected)continue;
                    var destination=copied.GetArrayElementAtIndex(copied.arraySize++);
                    destination.FindPropertyRelative("kind").stringValue=kind.Id;
                    destination.FindPropertyRelative("item").stringValue=item.Id;
                    destination.FindPropertyRelative("units").intValue=units;
                }
            }
            // Direct admission has no garrison binding. Preserve the real roster's
            // authored bag capacity in this controlled workload instead of using
            // the unrelated 8kg default for newly created local visitors.
            // Keep this workload-only snapshot embedded in its QA scene. It is
            // not a new independently published game-content definition.
            var snapshot=UnityEngine.Object.Instantiate(catalog);
            snapshot.name="Combat performance catalog snapshot";
            using(var settings=new SerializedObject(snapshot))
            {settings.FindProperty("personalPossessionsCapacity").intValue=admissionCapacity;settings.ApplyModifiedPropertiesWithoutUndo();}
            target.FindProperty("catalog").objectReferenceValue=snapshot;
            target.FindProperty("admissionCapacity").intValue=admissionCapacity;
            target.ApplyModifiedPropertiesWithoutUndo();
            VerifyIngress(snapshot,kinds,target.FindProperty("supplies"));
            if(!EditorSceneManager.SaveScene(scene,path,true))throw new InvalidOperationException("Cannot save combat performance QA scene.");
            return path;
        }
        private static void VerifyIngress(WorldContentCatalogSO catalog,SerializedProperty kinds,SerializedProperty supplies)
        {
            var world=catalog.CreateWorld(24,12,new CellData(TerrainKind.Ground,CellArea.Interior),
                naturalEnvironment:new NaturalEnvironmentSetup(new DungeonStory.World.Liquids.LiquidDefinition("water"),null,null,null));
            var floors=new List<BoundaryEdit>();
            for(int x=0;x<24;x++)floors.Add(new BoundaryEdit(new BoundaryCoord(x,0,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor)));
            if(!world.TryChangeBoundaries(floors,out _,out var failure))throw new InvalidOperationException("Combat ingress preparation failed: "+failure);
            for(int i=0;i<kinds.arraySize;i++)
            {
                string kind=kinds.GetArrayElementAtIndex(i).stringValue;
                if(!world.Defense.TryEnter(kind,new CellCoord(0,0),new CellCoord(20,0)))
                    throw new InvalidOperationException("Actual roster ingress failed before Player build: "+kind);
                var actor=world.Defense.ReadInvader(world.Defense.ActiveCount-1);
                for(int n=0;n<supplies.arraySize;n++)
                {
                    var row=supplies.GetArrayElementAtIndex(n);
                    if(row.FindPropertyRelative("kind").stringValue!=kind)continue;
                    string item=row.FindPropertyRelative("item").stringValue;
                    if(!world.TryReceiveCountedPossessionForSetup(actor.CharacterId,item,row.FindPropertyRelative("units").intValue))
                        throw new InvalidOperationException("Actual roster supply exceeds its valid bag before Player build: "+kind+" / "+item);
                }
                bool armed=false;
                foreach(var worn in world.EquipmentQuery.ReadLoadout(actor.CharacterId))
                    foreach(var feature in worn.Definition.Features)armed|=feature.Weapon!=null;
                if(!armed)throw new InvalidOperationException("Authored armed roster has no equipped weapon: "+kind);
            }
            Debug.Log("COMBAT_ROSTER_INGRESS=PASS; actual roster equipment, finite supply and authored recruitment bag capacity; rows="+kinds.arraySize);
        }
    }
}
