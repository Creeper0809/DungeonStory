using System;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    // One continuous anatomy supports both juvenile blob and adult humanoid appearances.
    internal static class SlimeBodyAuthoring
    {
        private const string Root = "Assets/Settings/World/Slime";
        private const string Shared = WorldContentAssetSetup.Folder + "/";
        private static readonly string[] CapacityNames =
        {
            "Walking", "Mental maintenance", "Visual discernment", "Respiratory exchange",
            "Power circulation", "Vitality response", "Physical power", "Precision manipulation",
            "Intake processing", "Purification processing", "Auditory sensing", "Communication",
            "Arcane conduction", "Immune defense"
        };

        internal static BodyPlanSO EnsureBody()
        {
            var existing = AssetDatabase.LoadAssetAtPath<BodyPlanSO>(Root + "/Slime body.asset");
            if (existing) return existing;
            EnsureFolder();
            var capacities = Array.ConvertAll(CapacityNames, key => Require<BodyCapacitySO>(Shared + key + ".asset"));
            var envelope = Slot("envelope", "겔 외피", Part("envelope", 50, capacities,
                (3, 1), (4, 1), (5, 1), (8, 1), (9, 1), (13, 1)));
            var core = Slot("core", "핵", Part("core", 20, capacities,
                (1, 1), (2, 1), (10, 1), (11, 1), (12, 1)), envelope);
            var manipulator = Slot("pseudopods", "조작 위족", Part("pseudopods", 30, capacities,
                (6, .5), (7, 1)), envelope);
            var locomotor = Slot("locomotor", "이동 겔", Part("locomotor", 40, capacities,
                (0, 1), (6, .5)), envelope);
            var physiology = Create<BodyPhysiologySO>("Slime physiology", data =>
            {
                References(data.FindProperty("vitalCapacities"), capacities[1], capacities[4]);
                // The common fluid-loss contract represents loss of circulating gel.
                data.FindProperty("bloodPerWound").doubleValue = .16;
                data.FindProperty("bloodRecoveryPerSecond").doubleValue = .005;
                data.FindProperty("manaCapacity").objectReferenceValue = capacities[12];
            });
            return Create<BodyPlanSO>("Slime body", data =>
            {
                data.FindProperty("id").stringValue = "body:slime";
                References(data.FindProperty("slots"), envelope, core, manipulator, locomotor);
                var rows = data.FindProperty("capacities"); rows.arraySize = capacities.Length;
                for (int i = 0; i < capacities.Length; i++)
                {
                    var row = rows.GetArrayElementAtIndex(i);
                    row.FindPropertyRelative("capacity").objectReferenceValue = capacities[i];
                    row.FindPropertyRelative("baseline").doubleValue = 1;
                }
                data.FindProperty("physiology").objectReferenceValue = physiology;
                data.FindProperty("aging").objectReferenceValue = Require<BodyAgingSO>(Shared + "Human aging.asset");
                data.FindProperty("woundMending").objectReferenceValue = Require<BodyWoundMendingSO>(Shared + "Human wound recovery.asset");
                // No authored slime reproduction rule exists yet; human pregnancy is incompatible.
                data.FindProperty("pregnancy").objectReferenceValue = null;
                var burdens = data.FindProperty("burdens"); burdens.arraySize = 2;
                BindBurden(burdens.GetArrayElementAtIndex(0), envelope, "Hunger burden");
                BindBurden(burdens.GetArrayElementAtIndex(1), envelope, "Thirst burden");
            });
        }

        internal static CharacterRenderRigSO EnsureRig()
        {
            var body = EnsureBody();
            return Create<CharacterRenderRigSO>("Slime render rig", data =>
            {
                var envelope = Require<BodySlotSO>(Root + "/Slot envelope.asset");
                data.FindProperty("bodyPlan").objectReferenceValue = body;
                data.FindProperty("medicalStatusSlot").objectReferenceValue = envelope;
                var pieces = data.FindProperty("bodyPieces"); pieces.arraySize = 1;
                var piece = pieces.GetArrayElementAtIndex(0);
                piece.FindPropertyRelative("slot").objectReferenceValue = envelope;
                piece.FindPropertyRelative("sprite").objectReferenceValue = Require<Sprite>(
                    "Assets/Art/Characters/AuthoredRevisions/slime-blob89/Export/preview.png");
                piece.FindPropertyRelative("scale").vector2Value = Vector2.one * 2;
                data.FindProperty("healthCanvas").vector2Value = new Vector2(128, 128);
                var outline = new[] { new Vector2(15, 104), new Vector2(10, 85), new Vector2(20, 58),
                    new Vector2(43, 42), new Vector2(65, 37), new Vector2(88, 45), new Vector2(108, 65),
                    new Vector2(118, 91), new Vector2(109, 109), new Vector2(67, 117), new Vector2(31, 114) };
                Points(data.FindProperty("healthOutline"), outline);
                var regions = data.FindProperty("healthRegions"); regions.arraySize = 4;
                Region(regions.GetArrayElementAtIndex(0), envelope, false, outline);
                Region(regions.GetArrayElementAtIndex(1), Require<BodySlotSO>(Root + "/Slot core.asset"), true,
                    new Vector2(54, 70), new Vector2(70, 65), new Vector2(80, 77), new Vector2(73, 91), new Vector2(57, 89), new Vector2(49, 80));
                Region(regions.GetArrayElementAtIndex(2), Require<BodySlotSO>(Root + "/Slot pseudopods.asset"), false,
                    new Vector2(13, 84), new Vector2(33, 76), new Vector2(40, 94), new Vector2(27, 110), new Vector2(15, 104));
                Region(regions.GetArrayElementAtIndex(3), Require<BodySlotSO>(Root + "/Slot locomotor.asset"), false,
                    new Vector2(30, 102), new Vector2(108, 100), new Vector2(109, 109), new Vector2(67, 117), new Vector2(31, 114));
                // Equipment anchors and attachments await authored fitting.
            });
        }

        private static void BindBurden(SerializedProperty row, BodySlotSO slot, string rule)
        {
            row.FindPropertyRelative("slot").objectReferenceValue = slot;
            row.FindPropertyRelative("rule").objectReferenceValue = Require<NeedBurdenSO>(Shared + rule + ".asset");
        }

        private static BodyPartSO Part(string key, double health, BodyCapacitySO[] capacities,
            params (int index, double amount)[] values) => Create<BodyPartSO>("Part " + key, data =>
        {
            data.FindProperty("id").stringValue = "part:slime:" + key;
            data.FindProperty("maxHealth").doubleValue = health;
            var rows = data.FindProperty("contributions"); rows.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                var row = rows.GetArrayElementAtIndex(i);
                row.FindPropertyRelative("capacity").objectReferenceValue = capacities[values[i].index];
                row.FindPropertyRelative("amount").doubleValue = values[i].amount;
            }
        });

        private static BodySlotSO Slot(string key, string label, BodyPartSO part, BodySlotSO parent = null) =>
            Create<BodySlotSO>("Slot " + key, data =>
            {
                data.FindProperty("id").stringValue = "slime:" + key;
                data.FindProperty("displayName").stringValue = label;
                data.FindProperty("part").objectReferenceValue = part;
                data.FindProperty("parent").objectReferenceValue = parent;
            });

        private static void Region(SerializedProperty row, BodySlotSO slot, bool internalOverlay, params Vector2[] points)
        {
            row.FindPropertyRelative("slot").objectReferenceValue = slot;
            row.FindPropertyRelative("internalOverlay").boolValue = internalOverlay;
            Points(row.FindPropertyRelative("outline"), points);
        }

        private static void Points(SerializedProperty rows, Vector2[] points)
        {
            rows.arraySize = points.Length;
            for (int i = 0; i < points.Length; i++) rows.GetArrayElementAtIndex(i).vector2Value = points[i];
        }

        private static void References(SerializedProperty rows, params UnityEngine.Object[] values)
        {
            rows.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) rows.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        private static T Require<T>(string path) where T : UnityEngine.Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ? AssetDatabase.LoadAssetAtPath<T>(path) :
                throw new InvalidOperationException("Missing slime content dependency: " + path);

        private static T Create<T>(string name, Action<SerializedObject> configure) where T : ScriptableObject
        {
            string path = Root + "/" + name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing) return existing;
            var asset = ScriptableObject.CreateInstance<T>();
            try
            {
                using var data = new SerializedObject(asset);
                configure(data); data.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(asset, path); AssetDatabase.SaveAssetIfDirty(asset);
                return asset;
            }
            catch { UnityEngine.Object.DestroyImmediate(asset); throw; }
        }

        private static void EnsureFolder()
        {
            if (!AssetDatabase.IsValidFolder(Root) && string.IsNullOrEmpty(AssetDatabase.CreateFolder("Assets/Settings/World", "Slime")))
                throw new InvalidOperationException("Cannot create slime content directory.");
        }
    }
}

