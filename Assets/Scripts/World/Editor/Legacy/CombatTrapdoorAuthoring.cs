using System;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
namespace DungeonStory.World.Editor
{
    public static class CombatTrapdoorAuthoring
    {
        public static void InstallDemoRearm()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)
                throw new InvalidOperationException("Trapdoor authoring requires an idle Editor.");
            const string path="Assets/Settings/World/Demo/CombatComposition/Traps/Trapdoor actuator.asset";
            var effect=AssetDatabase.LoadAssetAtPath<TrapBoundaryEffectSO>(path)??throw new InvalidOperationException("Install the Demo boundary actuator first: "+path);
            if(EditorUtility.IsDirty(effect))throw new InvalidOperationException("Preserving unsaved boundary actuator changes: "+path);
            using var data=new SerializedObject(effect);
            if(data.FindProperty("axis").intValue!=(int)BoundaryAxis.Horizontal||!data.FindProperty("open").boolValue)
                throw new InvalidOperationException("The Demo trapdoor actuator has a custom operation; preserve it before enabling its return stroke.");
            InstallDemoBoundary();
            // The floor-supported actuator sits on the stable rim to the right of the hatch.
            // A centered width-two sensor then waits until a body actually enters the hatch cell.
            int offset=data.FindProperty("offsetX").intValue;
            if(offset!=0&&offset!=-1||data.FindProperty("offsetY").intValue!=0)
                throw new InvalidOperationException("Preserving a custom trapdoor actuator offset: "+path);
            data.FindProperty("offsetX").intValue=-1;
            data.FindProperty("restoreOnRearm").boolValue=true;
            if(data.ApplyModifiedPropertiesWithoutUndo()){EditorUtility.SetDirty(effect);AssetDatabase.SaveAssetIfDirty(effect);}
        }
        public const string BoundaryPath="Assets/Settings/World/Demo/CombatComposition/Traps/Trapdoor boundary.asset";
        private static void InstallDemoBoundary()
        {
            var catalog=Require<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var floor=Require<BoundaryConstructionSO>("Assets/Settings/World/Demo/BoundaryConstruction/stone-floor.asset");
            var physics=Asset<BoundaryPhysicsSO>("Assets/Settings/World/Demo/CombatComposition/Traps/Trapdoor boundary physics.asset",null,data=>
            {
                data.FindProperty("doorOpeningHeight").intValue=2;
                Transmission(data.FindProperty("closed"),true,false,false,.01,0);
                Transmission(data.FindProperty("open"),false,true,true,.2,.12f);
            });
            var boundary=Asset(BoundaryPath,floor,data=>
            {
                data.FindProperty("id").stringValue="boundary:combat-trapdoor";
                data.FindProperty("displayName").stringValue="활판문";
                data.FindProperty("kind").intValue=(int)BoundaryKind.ClosedDoor;
                data.FindProperty("doorAxis").intValue=(int)BoundaryAxis.Horizontal;
                data.FindProperty("connectsServices").boolValue=false;
                data.FindProperty("physics").objectReferenceValue=physics;
            });
            using(var check=new SerializedObject(boundary))
                if(check.FindProperty("id").stringValue!="boundary:combat-trapdoor"||check.FindProperty("kind").intValue!=(int)BoundaryKind.ClosedDoor||check.FindProperty("doorAxis").intValue!=(int)BoundaryAxis.Horizontal)
                    throw new InvalidOperationException("Preserving a custom trapdoor boundary at "+BoundaryPath);
            using var edit=new SerializedObject(catalog);var list=edit.FindProperty("boundaryConstruction");
            for(int i=0;i<list.arraySize;i++)if(list.GetArrayElementAtIndex(i).objectReferenceValue==boundary)return;
            int index=list.arraySize++;list.GetArrayElementAtIndex(index).objectReferenceValue=boundary;
            if(edit.ApplyModifiedPropertiesWithoutUndo()){EditorUtility.SetDirty(catalog);AssetDatabase.SaveAssetIfDirty(catalog);}
        }
        private static void Transmission(SerializedProperty data,bool rooms,bool air,bool liquid,double heat,float light)
        {
            data.FindPropertyRelative("separatesRooms").boolValue=rooms;data.FindPropertyRelative("transmitsAir").boolValue=air;
            data.FindPropertyRelative("transmitsLiquid").boolValue=liquid;data.FindPropertyRelative("heatConductance").doubleValue=heat;
            data.FindPropertyRelative("lightTransmission").floatValue=light;
        }
        private static T Require<T>(string path) where T:Object
        {
            var value=AssetDatabase.LoadAssetAtPath<T>(path)??throw new InvalidOperationException("Missing boundary input: "+path);
            if(EditorUtility.IsDirty(value))throw new InvalidOperationException("Preserving unsaved boundary input: "+path);
            return value;
        }
        private static T Asset<T>(string path,T template,Action<SerializedObject> initialize) where T:ScriptableObject
        {
            var existing=AssetDatabase.LoadAssetAtPath<T>(path);
            if(existing){if(EditorUtility.IsDirty(existing))throw new InvalidOperationException("Preserving unsaved boundary asset: "+path);return existing;}
            if(AssetDatabase.LoadMainAssetAtPath(path))throw new InvalidOperationException("Conflicting boundary asset: "+path);
            var value=template?Object.Instantiate(template):ScriptableObject.CreateInstance<T>();
            using(var data=new SerializedObject(value)){initialize(data);data.ApplyModifiedPropertiesWithoutUndo();}
            AssetDatabase.CreateAsset(value,path);return value;
        }
    }
}
