using System;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using static DungeonStory.World.Editor.WorldContentAssetSetup;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    public static class WorldDefenseAssetSetup
    {
        public static void RepairScoutSwimmingContent()
        {
            var movement = Require<InvaderMovementSO>(Folder + "/Running pace.asset");
            using var edit = new SerializedObject(movement);
            if (!edit.FindProperty("canSwim").boolValue) return;
            var kinds = edit.FindProperty("allowedKinds");
            kinds.intValue |= (int)DungeonStory.World.Navigation.TraversalKind.Swim;
            edit.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssetIfDirty(movement);
        }

        [MenuItem("DungeonStory/World/Install Sandbox Defenses")]
        public static void Generate()
        {
            var catalog = Require<WorldContentCatalogSO>(Folder + "/WorldCatalog.asset");
            var grid = Require<GridDefinitionSO>(GridAsset);
            using (var definition = new SerializedObject(grid))
                if (definition.FindProperty("content").objectReferenceValue != catalog)
                    throw new InvalidOperationException("GridSandbox must reference the sandbox content catalog.");
            var wood = Require<WorldItemSO>(Folder + "/Wood.asset");
            var stone = Require<WorldItemSO>(Folder + "/Stone.asset");

            var presence = Policy<DefensePresenceSO>("Presence trigger");
            var entry = Policy<DefenseEntrySO>("Entry trigger");
            var nearest = Policy<DefenseNearestTargetSO>("Nearest target");
            var frontmost = Policy<DefenseFrontmostTargetSO>("Frontmost target");
            var activating = Policy<DefenseActivatingTargetSO>("Entering invader target");
            var all = Policy<DefenseAllTargetsSO>("All targets in area");
            var room = Policy<DefenseRoomSO>("Same indoor room");
            var rectangle = Asset<DefenseRectangleSO>("Five by three area", edit =>
            {
                edit.FindProperty("width").intValue = 5;
                edit.FindProperty("height").intValue = 3;
            });
            MigrateLegacySensors(presence, nearest, frontmost);
            var bolt = Attack("Direct bolt", 1, .5, 0);
            var discharge = Attack("Electric discharge", 2, 1.0 / 3, 0);
            var watch = Turret("Watch turret", "watch-turret", wood, stone, Circle("Short range seeker", 4),
                presence, nearest, bolt, OccupancyLayer.Structure, true);
            var burst = Turret("Burst turret", "burst-turret", wood, stone, Circle("Front line seeker", 5),
                presence, frontmost, Attack("Burst shot", 2, 1.0 / 3, 1.25f), OccupancyLayer.Structure, true);
            var guard = Turret("Room guard", "room-guard", wood, stone, room,
                presence, nearest, bolt, OccupancyLayer.Structure, false);
            var trap = Turret("Entry trap", "entry-trap", wood, stone, room,
                entry, activating, discharge, OccupancyLayer.FloorOverlay, false);
            var roomDischarge = Turret("Room discharge trap", "room-discharge-trap", wood, stone, room,
                entry, all, discharge, OccupancyLayer.FloorOverlay, false);
            var plate = Turret("Shock plate", "shock-plate", wood, stone, rectangle,
                presence, all, discharge, OccupancyLayer.FloorOverlay, false);
            var scout = Invader("Scout invader", "invader:scout", "Running pace", 2, true, "Light armor", 6);
            var brute = Invader("Brute invader", "invader:brute", "Walking pace", 1, false, "Heavy armor", 12);
            var coreFeature = Asset<FacilityCoreSO>("Core durability", edit => edit.FindProperty("hitPoints").intValue = 30);
            var core = Asset<FacilityBlueprintSO>("Dungeon core", edit =>
            {
                edit.FindProperty("id").stringValue = "dungeon-core";
                edit.FindProperty("blocksMovement").boolValue = true;
                edit.FindProperty("buildSeconds").floatValue = 2;
                Amounts(edit, "materials", (wood, 2), (stone, 2));
                Append(edit.FindProperty("features"), coreFeature);
            });
            var siege = Asset<CoreSiegeObjectiveSO>("Core siege", edit =>
            {
                edit.FindProperty("id").stringValue = "core-siege";
                edit.FindProperty("label").stringValue = "Attack the dungeon core at close range";
                edit.FindProperty("windup").doubleValue = 1;
                edit.FindProperty("damage").intValue = 10;
            });
            var plunder = Asset<WarehousePlunderObjectiveSO>("Warehouse raid", edit =>
            {
                edit.FindProperty("id").stringValue = "warehouse-raid";
                edit.FindProperty("label").stringValue = "Loot the warehouse and retreat with its stock";
                edit.FindProperty("windup").doubleValue = 1;
                edit.FindProperty("item").objectReferenceValue = wood;
                edit.FindProperty("units").intValue = 2;
            });
            ConnectPlunderTask(plunder);

            using (var data = new SerializedObject(catalog))
            {
                Append(data.FindProperty("facilities"), watch);
                Append(data.FindProperty("facilities"), burst);
                Append(data.FindProperty("facilities"), guard);
                Append(data.FindProperty("facilities"), trap);
                Append(data.FindProperty("facilities"), roomDischarge);
                Append(data.FindProperty("facilities"), plate);
                Append(data.FindProperty("facilities"), core);
                Append(data.FindProperty("raidObjectives"), siege);
                Append(data.FindProperty("raidObjectives"), plunder);
                Append(data.FindProperty("invaders"), scout);
                Append(data.FindProperty("invaders"), brute);
                if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(catalog);
            }
            Debug.Log("Authored sandbox defenses, invaders, core and raid objectives.");
        }

        public static void InstallSandboxPlunderTask() =>
            ConnectPlunderTask(Require<WarehousePlunderObjectiveSO>(Folder + "/Warehouse raid.asset"));

        private static void ConnectPlunderTask(WarehousePlunderObjectiveSO objective)
        {
            using var edit = new SerializedObject(objective);
            var task = edit.FindProperty("workTask");
            if (task.objectReferenceValue != null) return;
            task.objectReferenceValue = WorldResidentAssetSetup.EnsurePlunderTask();
            edit.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssetIfDirty(objective);
        }

        private static T Policy<T>(string file) where T : ScriptableObject => Asset<T>(file, _ => { });

        private static DefenseSensorSO Circle(string file, int range) =>
            Asset<DefenseSensorSO>(file, edit => edit.FindProperty("rangeCells").intValue = range);

        private static void MigrateLegacySensors(DefenseTriggerSO presence, DefenseTargetSO nearest, DefenseTargetSO frontmost)
        {
            foreach (string guid in AssetDatabase.FindAssets("t:FacilityTurretSO", new[] { "Assets" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (asset is not FacilityTurretSO weapon) continue;
                    using var edit = new SerializedObject(weapon);
                    var sensor = edit.FindProperty("legacySensor").objectReferenceValue as DefenseSensorSO;
                    if (!sensor) continue;
                    var target = sensor.LegacyTargetPriority switch
                    {
                        0 => nearest,
                        1 => frontmost,
                        _ => throw new InvalidOperationException($"Unknown legacy target priority on {sensor.name} in {path}.")
                    };
                    SetMissing("area", sensor);
                    SetMissing("trigger", presence);
                    SetMissing("target", target);
                    edit.FindProperty("legacySensor").objectReferenceValue = null;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                    AssetDatabase.SaveAssetIfDirty(weapon);

                    void SetMissing(string field, UnityEngine.Object value)
                    {
                        var property = edit.FindProperty(field);
                        if (!property.objectReferenceValue) property.objectReferenceValue = value;
                    }
                }
            }
        }

        private static DefenseAttackSO Attack(string file, double interval, double injuryFraction, float radius) =>
            Asset<DefenseAttackSO>(file, edit =>
            {
                edit.FindProperty("shotInterval").doubleValue = interval;
                edit.FindProperty("injuryFraction").doubleValue = injuryFraction;
                edit.FindProperty("splashRadius").floatValue = radius;
            });

        private static FacilityBlueprintSO Turret(string file, string id, WorldItemSO wood, WorldItemSO stone,
            DefenseAreaSO area, DefenseTriggerSO trigger, DefenseTargetSO target, DefenseAttackSO attack,
            OccupancyLayer layer, bool blocksMovement)
        {
            var weapon = Asset<FacilityTurretSO>(file + " weapon", edit =>
            {
                edit.FindProperty("area").objectReferenceValue = area;
                edit.FindProperty("trigger").objectReferenceValue = trigger;
                edit.FindProperty("target").objectReferenceValue = target;
                edit.FindProperty("attack").objectReferenceValue = attack;
            });
            return Asset<FacilityBlueprintSO>(file, edit =>
            {
                edit.FindProperty("id").stringValue = id;
                edit.FindProperty("layer").intValue = (int)layer;
                edit.FindProperty("blocksMovement").boolValue = blocksMovement;
                edit.FindProperty("buildSeconds").floatValue = 2;
                Amounts(edit, "materials", (wood, 2), (stone, 2));
                Append(edit.FindProperty("features"), weapon);
            });
        }

        private static InvaderBlueprintSO Invader(string file, string id, string pace, double speed, bool canSwim,
            string armor, int hitPoints)
        {
            var movement = Asset<InvaderMovementSO>(pace, edit =>
            {
                edit.FindProperty("cellsPerSecond").doubleValue = speed;
                edit.FindProperty("canSwim").boolValue = canSwim;
                edit.FindProperty("allowedKinds").intValue = (int)(DungeonStory.World.Navigation.TraversalKind.Walk |
                    DungeonStory.World.Navigation.TraversalKind.Stairs |
                    (canSwim ? DungeonStory.World.Navigation.TraversalKind.Swim : 0));
            });
            var durability = Asset<InvaderDurabilitySO>(armor, edit =>
                edit.FindProperty("hitPoints").intValue = hitPoints);
            return Asset<InvaderBlueprintSO>(file, edit =>
            {
                edit.FindProperty("id").stringValue = id;
                edit.FindProperty("movement").objectReferenceValue = movement;
                edit.FindProperty("durability").objectReferenceValue = durability;
            });
        }
    }
}
