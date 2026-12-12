using System;
using System.IO;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class TraitModuleStarterAssetSetup
    {
        public const string RootFolder = "Assets/Settings/World/TraitModules";
        private const string AxesFolder = RootFolder + "/Axes";
        private const string ConditionsFolder = RootFolder + "/Conditions";
        private const string EffectsFolder = RootFolder + "/Effects";
        private const string SandboxFolder = "Assets/Settings/World/SandboxContent/";
        private const string PerfFolder = SandboxFolder + "Performance/";

        [MenuItem("DungeonStory/World/Create Modular Trait Starter Assets")]
        public static void CreateStarterAssetsMenu()
        {
            int created = EnsureStarterAssets();
            Debug.Log($"[TraitModuleStarterAssetSetup] Created/updated {created} modular trait starter assets under {RootFolder}.");
        }

        public static void CreateStarterAssetsBatch()
        {
            int created = EnsureStarterAssets();
            Debug.Log($"TRAIT_STARTER_ASSETS=PASS created={created} folder={RootFolder}");
        }

        public static void ConnectStarterTraitsToWorlds()
        {
            EnsureStarterAssets();
            string traitsFolder = RootFolder + "/Traits";
            if (!AssetDatabase.IsValidFolder(traitsFolder)) return;
            var guids = AssetDatabase.FindAssets("t:ResidentTraitSO", new[] { traitsFolder });
            var starterTraits = new System.Collections.Generic.List<ResidentTraitSO>(guids.Length);
            foreach (string guid in guids)
            {
                var trait = AssetDatabase.LoadAssetAtPath<ResidentTraitSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (trait) starterTraits.Add(trait);
            }
            if (starterTraits.Count == 0) return;

            bool changed = false;
            foreach (string catalogPath in new[]
            {
                "Assets/Settings/World/SandboxContent/WorldCatalog.asset",
                "Assets/Settings/World/Demo/DemoCatalog.asset"
            })
            {
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(catalogPath);
                if (!catalog) continue;
                ResidentRoutineSO routine;
                using (var catSo = new SerializedObject(catalog))
                    routine = catSo.FindProperty("residentRoutine").objectReferenceValue as ResidentRoutineSO;
                if (!routine) continue;
                using var routineSo = new SerializedObject(routine);
                var list = routineSo.FindProperty("traits");
                var existing = new System.Collections.Generic.HashSet<UnityEngine.Object>();
                for (int i = 0; i < list.arraySize; i++) existing.Add(list.GetArrayElementAtIndex(i).objectReferenceValue);
                bool routineChanged = false;
                foreach (var trait in starterTraits)
                {
                    if (!existing.Add(trait)) continue;
                    int idx = list.arraySize++;
                    list.GetArrayElementAtIndex(idx).objectReferenceValue = trait;
                    routineChanged = true;
                }
                if (routineChanged)
                {
                    routineSo.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(routine);
                    changed = true;
                }
            }
            if (changed) AssetDatabase.SaveAssets();
        }

        public static int EnsureStarterAssets()
        {
            EnsureFolder(RootFolder);
            EnsureFolder(AxesFolder);
            EnsureFolder(ConditionsFolder);
            EnsureFolder(EffectsFolder);

            int touched = 0;

            var axisBold = EnsureAsset<ResidentPersonalityAxisSO>(AxesFolder + "/Axis Bold.asset", ref touched, so =>
            {
                so.FindProperty("id").stringValue = "axis:bold";
                so.FindProperty("displayName").stringValue = "대담함";
                so.FindProperty("positiveLabel").stringValue = "대담함";
                so.FindProperty("negativeLabel").stringValue = "신중함";
            });
            var axisWarm = EnsureAsset<ResidentPersonalityAxisSO>(AxesFolder + "/Axis Warm.asset", ref touched, so =>
            {
                so.FindProperty("id").stringValue = "axis:warm";
                so.FindProperty("displayName").stringValue = "온화함";
                so.FindProperty("positiveLabel").stringValue = "다정함";
                so.FindProperty("negativeLabel").stringValue = "냉정함";
            });
            var axisFormal = EnsureAsset<ResidentPersonalityAxisSO>(AxesFolder + "/Axis Formal.asset", ref touched, so =>
            {
                so.FindProperty("id").stringValue = "axis:formal";
                so.FindProperty("displayName").stringValue = "격식";
                so.FindProperty("positiveLabel").stringValue = "정중함";
                so.FindProperty("negativeLabel").stringValue = "털털함";
            });
            var axisOptimistic = EnsureAsset<ResidentPersonalityAxisSO>(AxesFolder + "/Axis Optimistic.asset", ref touched, so =>
            {
                so.FindProperty("id").stringValue = "axis:optimistic";
                so.FindProperty("displayName").stringValue = "낙관";
                so.FindProperty("positiveLabel").stringValue = "낙관적";
                so.FindProperty("negativeLabel").stringValue = "비관적";
            });
            var axisTalkative = EnsureAsset<ResidentPersonalityAxisSO>(AxesFolder + "/Axis Talkative.asset", ref touched, so =>
            {
                so.FindProperty("id").stringValue = "axis:talkative";
                so.FindProperty("displayName").stringValue = "사교성";
                so.FindProperty("positiveLabel").stringValue = "수다스러움";
                so.FindProperty("negativeLabel").stringValue = "과묵함";
            });

            var heatChannel = AssetDatabase.LoadAssetAtPath<EnvironmentChannelSO>(SandboxFolder + "RoomHeat.asset");
            var lightChannel = AssetDatabase.LoadAssetAtPath<EnvironmentChannelSO>(SandboxFolder + "RoomLight.asset");
            var constructFormula = AssetDatabase.LoadAssetAtPath<PerformanceReferenceSO>(SandboxFolder + "Construction speed.asset");
            var haulFormula = AssetDatabase.LoadAssetAtPath<PerformanceReferenceSO>(SandboxFolder + "Hauling speed.asset");
            var meleeFormula = AssetDatabase.LoadAssetAtPath<PerformanceReferenceSO>(PerfFolder + "performance_combat_melee-power.asset");
            var moveFormula = AssetDatabase.LoadAssetAtPath<PerformanceReferenceSO>(PerfFolder + "performance_survival_movement-speed.asset");
            var cookFormula = AssetDatabase.LoadAssetAtPath<PerformanceReferenceSO>(PerfFolder + "performance_work_cook_speed.asset");
            var receptionFormula = AssetDatabase.LoadAssetAtPath<PerformanceReferenceSO>(PerfFolder + "performance_work_reception_speed.asset");

            // Conditions with powerScale discounts (always-on = 1.0, conditional = 0.55..0.70)
            EnsureCondition<TraitHourRangeConditionSO>(ConditionsFolder + "/Condition Night Hours 20-05.asset", 0.60f, ref touched, so =>
            {
                so.FindProperty("startHour").intValue = 20;
                so.FindProperty("endHour").intValue = 5;
            });
            EnsureCondition<TraitHourRangeConditionSO>(ConditionsFolder + "/Condition Day Hours 06-19.asset", 0.70f, ref touched, so =>
            {
                so.FindProperty("startHour").intValue = 6;
                so.FindProperty("endHour").intValue = 19;
            });
            if (heatChannel)
            {
                EnsureCondition<TraitEnvironmentRangeConditionSO>(ConditionsFolder + "/Condition Cold Below 10C.asset", 0.55f, ref touched, so =>
                {
                    so.FindProperty("channel").objectReferenceValue = heatChannel;
                    so.FindProperty("minimum").floatValue = -50f;
                    so.FindProperty("maximum").floatValue = 10f;
                });
            }
            if (lightChannel)
            {
                EnsureCondition<TraitEnvironmentRangeConditionSO>(ConditionsFolder + "/Condition Low Light.asset", 0.55f, ref touched, so =>
                {
                    so.FindProperty("channel").objectReferenceValue = lightChannel;
                    so.FindProperty("minimum").floatValue = 0f;
                    so.FindProperty("maximum").floatValue = 25f;
                });
            }
            EnsureCondition<TraitRoomConditionSO>(ConditionsFolder + "/Condition Indoor Room.asset", 0.70f, ref touched, so =>
            {
                so.FindProperty("requireIndoor").boolValue = true;
            });
            EnsureCondition<TraitRoomConditionSO>(ConditionsFolder + "/Condition Outdoor.asset", 0.60f, ref touched, so =>
            {
                so.FindProperty("requireIndoor").boolValue = false;
            });

            // Ordinary Effects
            if (constructFormula)
            {
                EnsureEffect<ResidentPerformanceScaleSO>(EffectsFolder + "/Effect Construction Fast x1.2.asset", 0.65f, ref touched, so =>
                {
                    so.FindProperty("formula").objectReferenceValue = constructFormula;
                    so.FindProperty("factor").doubleValue = 1.2;
                });
            }
            if (haulFormula)
            {
                EnsureEffect<ResidentPerformanceScaleSO>(EffectsFolder + "/Effect Hauling Fast x1.2.asset", 0.65f, ref touched, so =>
                {
                    so.FindProperty("formula").objectReferenceValue = haulFormula;
                    so.FindProperty("factor").doubleValue = 1.2;
                });
            }
            EnsureEffect<ResidentMoodScaleSO>(EffectsFolder + "/Effect Mood Optimist +0.08.asset", 0.60f, ref touched, so =>
            {
                so.FindProperty("baseMoodOffset").doubleValue = .08;
                so.FindProperty("distressLossScale").doubleValue = 1.0;
                so.FindProperty("breakdownChanceScale").doubleValue = 1.0;
            });
            EnsureEffect<ResidentMoodScaleSO>(EffectsFolder + "/Effect Mood Gloomy -0.08.asset", -0.30f, ref touched, so =>
            {
                so.FindProperty("baseMoodOffset").doubleValue = -.08;
                so.FindProperty("distressLossScale").doubleValue = 1.0;
                so.FindProperty("breakdownChanceScale").doubleValue = 1.0;
            });
            EnsureEffect<ResidentMoodScaleSO>(EffectsFolder + "/Effect Mood Steel Nerves.asset", 0.70f, ref touched, so =>
            {
                so.FindProperty("baseMoodOffset").doubleValue = 0.0;
                so.FindProperty("distressLossScale").doubleValue = .75;
                so.FindProperty("breakdownChanceScale").doubleValue = .5;
            });
            EnsureEffect<ResidentMoodScaleSO>(EffectsFolder + "/Effect Mood Fragile Nerves.asset", -0.35f, ref touched, so =>
            {
                so.FindProperty("baseMoodOffset").doubleValue = 0.0;
                so.FindProperty("distressLossScale").doubleValue = 1.25;
                so.FindProperty("breakdownChanceScale").doubleValue = 1.5;
            });
            EnsureEffect<ResidentPersonalityBiasTraitSO>(EffectsFolder + "/Effect Bias Bold +0.5.asset", 0.05f, ref touched, so =>
            {
                so.FindProperty("axis").objectReferenceValue = axisBold;
                so.FindProperty("delta").doubleValue = .5;
            });
            EnsureEffect<ResidentPersonalityBiasTraitSO>(EffectsFolder + "/Effect Bias Warm +0.5.asset", 0.05f, ref touched, so =>
            {
                so.FindProperty("axis").objectReferenceValue = axisWarm;
                so.FindProperty("delta").doubleValue = .5;
            });
            EnsureEffect<ResidentPersonalityBiasTraitSO>(EffectsFolder + "/Effect Bias Formal +0.5.asset", 0.05f, ref touched, so =>
            {
                so.FindProperty("axis").objectReferenceValue = axisFormal;
                so.FindProperty("delta").doubleValue = .5;
            });
            EnsureEffect<ResidentPersonalityBiasTraitSO>(EffectsFolder + "/Effect Bias Optimistic +0.5.asset", 0.05f, ref touched, so =>
            {
                so.FindProperty("axis").objectReferenceValue = axisOptimistic;
                so.FindProperty("delta").doubleValue = .5;
            });
            EnsureEffect<ResidentPersonalityBiasTraitSO>(EffectsFolder + "/Effect Bias Talkative +0.5.asset", 0.05f, ref touched, so =>
            {
                so.FindProperty("axis").objectReferenceValue = axisTalkative;
                so.FindProperty("delta").doubleValue = .5;
            });

            // High-power Rare Effects (gated naturally by higher powerValue -> expanded budget from intense life experience)
            if (meleeFormula)
            {
                EnsureEffect<ResidentPerformanceScaleSO>(EffectsFolder + "/Effect Rare Combat Veteran x1.35.asset", 1.25f, ref touched, so =>
                {
                    so.FindProperty("formula").objectReferenceValue = meleeFormula;
                    so.FindProperty("factor").doubleValue = 1.35;
                });
            }
            EnsureEffect<ResidentMoodScaleSO>(EffectsFolder + "/Effect Rare Unbreakable Will.asset", 1.15f, ref touched, so =>
            {
                so.FindProperty("baseMoodOffset").doubleValue = .05;
                so.FindProperty("distressLossScale").doubleValue = .50;
                so.FindProperty("breakdownChanceScale").doubleValue = .20;
            });
            if (constructFormula)
            {
                EnsureEffect<ResidentPerformanceScaleSO>(EffectsFolder + "/Effect Rare Master Builder x1.35.asset", 1.15f, ref touched, so =>
                {
                    so.FindProperty("formula").objectReferenceValue = constructFormula;
                    so.FindProperty("factor").doubleValue = 1.35;
                });
            }
            if (moveFormula)
            {
                EnsureEffect<ResidentPerformanceScaleSO>(EffectsFolder + "/Effect Rare Wind Stride x1.28.asset", 1.10f, ref touched, so =>
                {
                    so.FindProperty("formula").objectReferenceValue = moveFormula;
                    so.FindProperty("factor").doubleValue = 1.28;
                });
            }
            if (cookFormula)
            {
                EnsureEffect<ResidentPerformanceScaleSO>(EffectsFolder + "/Effect Rare Master Chef x1.35.asset", 1.15f, ref touched, so =>
                {
                    so.FindProperty("formula").objectReferenceValue = cookFormula;
                    so.FindProperty("factor").doubleValue = 1.35;
                });
            }
            if (receptionFormula)
            {
                EnsureEffect<ResidentPerformanceScaleSO>(EffectsFolder + "/Effect Rare Star Host x1.35.asset", 1.10f, ref touched, so =>
                {
                    so.FindProperty("formula").objectReferenceValue = receptionFormula;
                    so.FindProperty("factor").doubleValue = 1.35;
                });
            }

            // Rare effects are actual obtainable trait definitions, not loose modules.
            // ConnectStarterTraitsToWorlds registers these through the same routine
            // trait catalog as the ordinary traits. Initial random groups stay authored.
            string traitsFolder = RootFolder + "/Traits";
            EnsureFolder(traitsFolder);
            EnsureRareTrait("combat-veteran", "전투 숙련자", "Effect Rare Combat Veteran x1.35.asset", ref touched);
            EnsureRareTrait("unbreakable-will", "불굴의 의지", "Effect Rare Unbreakable Will.asset", ref touched);
            EnsureRareTrait("master-builder", "건축 명인", "Effect Rare Master Builder x1.35.asset", ref touched);
            EnsureRareTrait("wind-stride", "바람걸음", "Effect Rare Wind Stride x1.28.asset", ref touched);
            EnsureRareTrait("master-chef", "요리 명인", "Effect Rare Master Chef x1.35.asset", ref touched);
            EnsureRareTrait("star-host", "접객 명인", "Effect Rare Star Host x1.35.asset", ref touched);

            if (touched > 0)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
            return touched;
        }

        private static void EnsureRareTrait(string key, string label, string effectFile, ref int touched)
        {
            var effect = AssetDatabase.LoadAssetAtPath<ResidentTraitEffectSO>(EffectsFolder + "/" + effectFile);
            if (!effect) throw new InvalidOperationException("Rare trait requires its authored effect: " + effectFile);
            EnsureAsset<ResidentTraitSO>(RootFolder + "/Traits/rare-" + key + ".asset", ref touched, so =>
            {
                so.FindProperty("id").stringValue = "trait:rare:" + key;
                so.FindProperty("label").stringValue = label;
                so.FindProperty("effects").arraySize = 1;
                so.FindProperty("effects").GetArrayElementAtIndex(0).objectReferenceValue = effect;
                so.FindProperty("conditionalEffects").arraySize = 0;
            });
        }

        private static T EnsureAsset<T>(string path, ref int touched, Action<SerializedObject> configure) where T : ScriptableObject
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing) return existing;
            var asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, path);
            using (var serialized = new SerializedObject(asset))
            {
                configure(serialized);
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            EditorUtility.SetDirty(asset);
            touched++;
            return asset;
        }

        private static T EnsureCondition<T>(string path, float defaultPowerScale, ref int touched, Action<SerializedObject> configure)
            where T : ResidentTraitConditionSO
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!existing)
            {
                return EnsureAsset<T>(path, ref touched, so =>
                {
                    configure(so);
                    so.FindProperty("powerScale").floatValue = defaultPowerScale;
                });
            }
            using (var serialized = new SerializedObject(existing))
            {
                var prop = serialized.FindProperty("powerScale");
                if (Mathf.Approximately(prop.floatValue, 1f) && !Mathf.Approximately(defaultPowerScale, 1f))
                {
                    prop.floatValue = defaultPowerScale;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(existing);
                    touched++;
                }
            }
            return existing;
        }

        private static T EnsureEffect<T>(string path, float defaultPowerValue, ref int touched, Action<SerializedObject> configure)
            where T : ResidentTraitEffectSO
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!existing)
            {
                return EnsureAsset<T>(path, ref touched, so =>
                {
                    configure(so);
                    so.FindProperty("powerValue").floatValue = defaultPowerValue;
                });
            }
            using (var serialized = new SerializedObject(existing))
            {
                var pVal = serialized.FindProperty("powerValue");
                if (Mathf.Approximately(pVal.floatValue, 0f) && !Mathf.Approximately(defaultPowerValue, 0f))
                {
                    pVal.floatValue = defaultPowerValue;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(existing);
                    touched++;
                }
            }
            return existing;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            string leaf = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
