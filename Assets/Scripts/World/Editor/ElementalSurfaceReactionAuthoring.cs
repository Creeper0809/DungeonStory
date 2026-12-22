using System;
using DungeonStory.World.Combat;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class ElementalSurfaceReactionAuthoring
    {
        private const string Root = "Assets/Settings/World/Demo/CombatComposition/";
        private const string DemoCatalogPath = "Assets/Settings/World/Demo/DemoCatalog.asset";
        private const string ReactionCatalogPath = Root + "Combat reactions.asset";

        [MenuItem("DungeonStory/Authoring/Install Elemental Surface Combat Reactions")]
        public static void Install()
        {
            var demoCatalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(DemoCatalogPath);
            var reactionCatalog = AssetDatabase.LoadAssetAtPath<CombatReactionCatalogSO>(ReactionCatalogPath);
            var demoSiteArt = AssetDatabase.LoadAssetAtPath<WorldSiteArtSO>("Assets/Settings/World/Demo/DemoSiteArt.asset");
            var localTerrain = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Settings/World/Demo/NaturalTerrain/Local terrain.asset");
            if (!demoCatalog || !reactionCatalog)
                throw new InvalidOperationException("Missing DemoCatalog or Combat reactions catalog.");

            // 1. Surface & protection tags
            var wetTag = EnsureTag(Root + "Tags/wet.asset", "#wet");
            var oilTag = EnsureTag(Root + "Tags/oil.asset", "#oil");
            var protectedTag = EnsureTag(Root + "Tags/protected.asset", "#combat-protected");

            var flameTag = Require<WorldTagSO>(Root + "Tags/flame.asset");
            var shockTag = Require<WorldTagSO>(Root + "Tags/shock.asset");
            var freezeTag = Require<WorldTagSO>(Root + "Tags/freeze.asset");
            var knockbackTag = Require<WorldTagSO>(Root + "Tags/knockback.asset");
            var fearTag = Require<WorldTagSO>(Root + "Tags/fear.asset");
            var darknessTag = Require<WorldTagSO>(Root + "Tags/darkness.asset");
            var flameStatus = Require<CombatStatusSO>(Root + "States/flame.asset");
            var freezeStatus = Require<CombatStatusSO>(Root + "States/freeze.asset");
            var shockStatus = Require<CombatStatusSO>(Root + "States/shock.asset");
            var stunStatus = Require<CombatStatusSO>(Root + "States/stun.asset");
            var bleedingStatus = Require<CombatStatusSO>(Root + "States/bleeding.asset");
            var darknessStatus = Require<CombatStatusSO>(Root + "States/darkness.asset");
            var fearStatus = Require<CombatStatusSO>(Root + "States/fear.asset");
            var arsonIgnitionEffect = Require<CombatIgnitionEffectSO>(Root + "Effects/Purification ignition.asset");
            var freezePresent = Require<CombatConditionSO>(Root + "Conditions/Freeze present.asset");
            var bleedingPresent = Require<CombatConditionSO>(Root + "Conditions/Bleeding present.asset");

            // 2. Steam gas channel for wet-flame quench evaporation, steam-room wetness, & cold condensation -> water!
            var waterItem = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Water.asset");
            var smokeChannel = AssetDatabase.LoadAssetAtPath<EnvironmentChannelSO>("Assets/Settings/World/SandboxContent/Smoke.asset");
            var fuelVaporChannel = AssetDatabase.LoadAssetAtPath<EnvironmentChannelSO>(Root + "Environment/Fuel vapor.asset");
            var steamChannel = EnsureGasChannel(
                Root + "Environment/Steam.asset",
                id: "gas.steam",
                displayName: "수증기",
                diffusion: 0.35f,
                airQualityPenalty: 0f,
                halfLifeSeconds: 10f,
                overlay: new Color(0.84f, 0.93f, 1.0f, 0.7f),
                contactStatusTag: wetTag,
                contactThreshold: 5f,
                contactRatePerSecond: 0.65f,
                contactMaxAmount: 3f,
                condensationLiquid: waterItem,
                condensationBelowTemperature: 10f,
                condensationThreshold: 4f,
                condensationGasPerSecond: 8f,
                condensationLiquidUnitsPerGas: 4f);

            // Configure existing Toxic gas channel with corrosive contact status if present.
            var corrosionTag = AssetDatabase.LoadAssetAtPath<WorldTagSO>(Root + "Tags/corrosion.asset");
            var toxicGas = AssetDatabase.LoadAssetAtPath<EnvironmentChannelSO>("Assets/Settings/World/SandboxContent/Toxic gas.asset");
            if (toxicGas != null && corrosionTag != null)
            {
                using var so = new SerializedObject(toxicGas);
                so.FindProperty("contactStatusTag").objectReferenceValue = corrosionTag;
                so.FindProperty("contactThreshold").floatValue = 8f;
                so.FindProperty("contactRatePerSecond").floatValue = 0.35f;
                so.FindProperty("contactMaxAmount").floatValue = 3f;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(toxicGas);
            }

            // Create real Oil & Acid WorldItemSO + WorldLiquidSO materials and distinct liquid surface colors!
            var oilItem = EnsureFluidItem("Assets/Settings/World/NaturalLiquids/Oil item.asset", "oil", "기름", 850, oilTag);
            var acidItem = EnsureFluidItem("Assets/Settings/World/NaturalLiquids/Acid item.asset", "acid", "산성액", 1150, corrosionTag);

            var oilLiquid = EnsureLiquidMaterial("Assets/Settings/World/NaturalLiquids/Oil.asset", oilItem, density: 0.85,
                contactStatusTag: oilTag, contactMinDepthPercent: 40f, contactRatePerSecond: 0.9f, contactMaxAmount: 3f, landingSplashAmount: 2.0f,
                isFlammable: true, autoIgnitionTemp: 220f, burnUnitsPerSecond: 35f, burnHeatPerUnit: 0.9f,
                burnGasChannel: smokeChannel, burnGasPerUnit: 0.35f, burnContactDamagePerSecond: 0.45f,
                extinguishesFire: false, extinguishPowerPerSecond: 0f,
                boilingPoint: 72f, boilUnitsPerSecond: 12f, vaporChannel: fuelVaporChannel, vaporPerLiquidUnit: 0.55f,
                electricalConductivity: 0f, maxConductionRange: 0, conductionDamageMultiplier: 1f,
                corrosionDamagePerSecond: 0f, armorCorrosionPerSecond: 0f);

            var acidLiquid = EnsureLiquidMaterial("Assets/Settings/World/NaturalLiquids/Acid.asset", acidItem, density: 1.15,
                contactStatusTag: corrosionTag, contactMinDepthPercent: 1f, contactRatePerSecond: 0.8f, contactMaxAmount: 3f, landingSplashAmount: 1.5f,
                isFlammable: false, autoIgnitionTemp: 220f, burnUnitsPerSecond: 0f, burnHeatPerUnit: 0f,
                burnGasChannel: null, burnGasPerUnit: 0f, burnContactDamagePerSecond: 0f,
                extinguishesFire: false, extinguishPowerPerSecond: 0f,
                boilingPoint: -300f, boilUnitsPerSecond: 0f, vaporChannel: null, vaporPerLiquidUnit: 0f,
                electricalConductivity: 0.5f, maxConductionRange: 4, conductionDamageMultiplier: 1.0f,
                corrosionDamagePerSecond: 3.5f, armorCorrosionPerSecond: 0.08f);

            if (demoSiteArt != null)
            {
                using var artSo = new SerializedObject(demoSiteArt);
                var surfaces = artSo.FindProperty("liquidSurfaces");
                EnsureLiquidSurfaceColor(surfaces, oilItem, new Color(0.48f, 0.31f, 0.12f, 0.88f), new Color(0.18f, 0.11f, 0.05f, 0.96f));
                EnsureLiquidSurfaceColor(surfaces, acidItem, new Color(0.42f, 0.86f, 0.24f, 0.86f), new Color(0.16f, 0.52f, 0.14f, 0.94f));
                artSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(demoSiteArt);
            }

            if (localTerrain != null)
            {
                using var ltSo = new SerializedObject(localTerrain);
                var types = ltSo.FindProperty("liquidTypes");
                if (types != null)
                {
                    EnsureArrayContains(types, oilLiquid);
                    EnsureArrayContains(types, acidLiquid);
                    ltSo.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(localTerrain);
                }
            }

            // Configure Water.asset WorldLiquidSO with depth-gated wetness, landing splash, fire extinguishing, boiling -> steam, and electrical conduction!
            var waterLiquid = AssetDatabase.LoadAssetAtPath<WorldLiquidSO>("Assets/Settings/World/NaturalLiquids/Water.asset");
            if (waterLiquid != null)
            {
                using var so = new SerializedObject(waterLiquid);
                so.FindProperty("contactStatusTag").objectReferenceValue = wetTag;
                so.FindProperty("contactMinDepthPercent").floatValue = 45f;
                so.FindProperty("contactRatePerSecond").floatValue = 1.0f;
                so.FindProperty("contactMaxAmount").floatValue = 3f;
                so.FindProperty("landingSplashAmount").floatValue = 2.0f;
                so.FindProperty("isFlammable").boolValue = false;
                so.FindProperty("extinguishesFire").boolValue = true;
                so.FindProperty("extinguishPowerPerSecond").floatValue = 4.0f;
                so.FindProperty("boilingPoint").floatValue = 65f;
                so.FindProperty("boilUnitsPerSecond").floatValue = 25f;
                so.FindProperty("vaporChannel").objectReferenceValue = steamChannel;
                so.FindProperty("vaporPerLiquidUnit").floatValue = 0.6f;
                so.FindProperty("electricalConductivity").floatValue = 1.0f;
                so.FindProperty("maxConductionRange").intValue = 10;
                so.FindProperty("conductionDamageMultiplier").floatValue = 1.25f;
                so.FindProperty("corrosionDamagePerSecond").floatValue = 0f;
                so.FindProperty("armorCorrosionPerSecond").floatValue = 0f;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(waterLiquid);
            }

            // 3. Surface & protection statuses
            var wetStatus = EnsureStatus(Root + "States/wet.asset", wetTag, "젖음",
                maximum: 3, seconds: 10, stacking: StatusStacking.Add, duration: StatusDuration.Refresh);
            var oilStatus = EnsureStatus(Root + "States/oil.asset", oilTag, "기름",
                maximum: 3, seconds: 12, stacking: StatusStacking.Add, duration: StatusDuration.Refresh);
            var protectedStatus = EnsureStatus(Root + "States/protected.asset", protectedTag, "보호",
                maximum: 3, seconds: 6, stacking: StatusStacking.Maximum, duration: StatusDuration.Refresh);

            // 4. Conditions
            var oilPresent = EnsureStatusCondition(Root + "Conditions/Oil present.asset", oilStatus, minimum: 1, maximum: 100);
            var wetPresent = EnsureStatusCondition(Root + "Conditions/Wet present.asset", wetStatus, minimum: 1, maximum: 100);
            var flamePresent = EnsureStatusCondition(Root + "Conditions/Flame present.asset", flameStatus, minimum: 1, maximum: 100);
            var darknessPresent = EnsureStatusCondition(Root + "Conditions/Darkness present.asset", darknessStatus, minimum: 1, maximum: 100);

            // 5. Effects
            var oilBlastDamage = EnsureDamageEffect(Root + "Effects/Oil blast damage.asset",
                constant: 1.5, eventScale: 0.25, consumedScale: 2.0, penetration: 0.15, kind: WeaponDamageKind.Blunt, nonlethal: false);
            var oilAmplifiedFlame = EnsureStatusEffect(Root + "Effects/Oil amplified flame.asset",
                flameStatus, constant: 0, eventScale: 0, consumedScale: 1.0);
            var oilAmplifiedBurn = EnsureBurnEffect(Root + "Effects/Oil amplified burn.asset",
                constant: 0.35, perEvent: 0.2, perConsumed: 0.35, seconds: 6);
            var oilRadialKnockback = EnsureDisplacementEffect(Root + "Effects/Oil radial knockback.asset",
                constant: 80, eventScale: 0, consumedScale: 65, x: 0, y: 1, eventDirection: true, radialFromOrigin: true);

            var steamQuenchEmission = EnsureEmissionEffect(Root + "Effects/Steam quench emission.asset",
                steamChannel, constant: 4, eventScale: 0, consumedScale: 6);
            var extinguishBurn = EnsureExtinguishEffect(Root + "Effects/Extinguish burn.asset",
                constant: 1.0, perEvent: 0, perConsumed: 0);

            var wetShockDamage = EnsureDamageEffect(Root + "Effects/Wet shock damage.asset",
                constant: 1.5, eventScale: 0.25, consumedScale: 1.8, penetration: 0.1, kind: WeaponDamageKind.Blunt, nonlethal: false);
            var wetShockStatus = EnsureStatusEffect(Root + "Effects/Wet shock status.asset",
                shockStatus, constant: 0, eventScale: 0, consumedScale: 1.0);
            var wetShockStun = EnsureStatusEffect(Root + "Effects/Wet shock stun.asset",
                stunStatus, constant: 1, eventScale: 0, consumedScale: 0.5);

            var flashFreezeStatus = EnsureStatusEffect(Root + "Effects/Flash freeze status.asset",
                freezeStatus, constant: 1.0, eventScale: 0, consumedScale: 1.5);
            var ruptureDamage = EnsureDamageEffect(Root + "Effects/Hemorrhage rupture damage.asset",
                constant: 2.0, eventScale: 0.25, consumedScale: 2.0, penetration: 0.2, kind: WeaponDamageKind.Blunt, nonlethal: false);
            var ruptureBloodLoss = EnsureBloodLossEffect(Root + "Effects/Hemorrhage rupture blood loss.asset",
                constant: 0.08, perEvent: 0, perConsumed: 0.06);
            var nightTerrorFear = EnsureStatusEffect(Root + "Effects/Night terror fear.asset",
                fearStatus, constant: 2.0, eventScale: 0, consumedScale: 0);
            var shatterKnockbackDamage = EnsureDamageEffect(Root + "Effects/Shatter knockback damage.asset",
                constant: 2.5, eventScale: 0.25, consumedScale: 2.2, penetration: 0.25, kind: WeaponDamageKind.Blunt, nonlethal: false);

            // 6. Reactions
            // Priority 108: Wet quenches flame, consumes 1 wet stack, emits steam, and stops lower flame reactions.
            var wetSteamQuench = EnsureReaction(
                Root + "Reactions/Wet steam quench.asset",
                id: "combat-reaction:wet-steam-quench",
                eventKind: CombatEventKind.Impact,
                eventTag: flameTag,
                priority: 108,
                conditions: new CombatConditionSO[] { wetPresent },
                costs: new[] { (wetStatus, 1.0, false) },
                effects: new CombatEffectSO[] { steamQuenchEmission },
                radius: 0,
                maximumTargets: 1,
                hostileOnly: true,
                stopsEvent: true,
                skipUnavailableAreaTargets: false,
                visualCue: CombatReactionVisualCue.SteamQuench);

            // Priority 106: Optional flammable-cell ignition when an oiled target is struck by flame (skips cleanly on stone floors).
            var oilArsonIgnition = EnsureReaction(
                Root + "Reactions/Oil arson ignition.asset",
                id: "combat-reaction:oil-arson-ignition",
                eventKind: CombatEventKind.Impact,
                eventTag: flameTag,
                priority: 106,
                conditions: new CombatConditionSO[] { oilPresent },
                costs: Array.Empty<(CombatStatusSO, double, bool)>(),
                effects: new CombatEffectSO[] { arsonIgnitionEffect },
                radius: 0,
                maximumTargets: 1,
                hostileOnly: true,
                stopsEvent: false,
                skipUnavailableAreaTargets: false,
                visualCue: CombatReactionVisualCue.None);

            // Priority 105: Oil detonation consumes ALL oil stacks, scales AOE damage + flame + burn + radial knockback, and stops weak default flame reactions.
            var oilIgnition = EnsureReaction(
                Root + "Reactions/Oil ignition.asset",
                id: "combat-reaction:oil-ignition",
                eventKind: CombatEventKind.Impact,
                eventTag: flameTag,
                priority: 105,
                conditions: new CombatConditionSO[] { oilPresent },
                costs: new[] { (oilStatus, 1.0, true) },
                effects: new CombatEffectSO[] { oilBlastDamage, oilAmplifiedFlame, oilAmplifiedBurn, oilRadialKnockback },
                radius: 2,
                maximumTargets: 6,
                hostileOnly: false,
                stopsEvent: true,
                skipUnavailableAreaTargets: true,
                visualCue: CombatReactionVisualCue.Explosion);

            // Priority 105: Wet shock conduction consumes ALL wet stacks and arcs shock + stun to nearby hostiles.
            var wetConductor = EnsureReaction(
                Root + "Reactions/Wet conductor.asset",
                id: "combat-reaction:wet-conductor",
                eventKind: CombatEventKind.Impact,
                eventTag: shockTag,
                priority: 105,
                conditions: new CombatConditionSO[] { wetPresent },
                costs: new[] { (wetStatus, 1.0, true) },
                effects: new CombatEffectSO[] { wetShockDamage, wetShockStatus, wetShockStun },
                radius: 3,
                maximumTargets: 4,
                hostileOnly: true,
                stopsEvent: false,
                skipUnavailableAreaTargets: true,
                visualCue: CombatReactionVisualCue.ShockChain);

            // --- Symmetric (Bidirectional) Elemental Reactions ---
            // 1. Flame -> Oil (pouring oil onto a burning target detonates just like Oil -> Flame!)
            var oilSplashIgnition = EnsureReaction(
                Root + "Reactions/Oil splash ignition.asset",
                id: "combat-reaction:oil-splash-ignition",
                eventKind: CombatEventKind.StatusApplied,
                eventTag: oilTag,
                priority: 105,
                conditions: new CombatConditionSO[] { flamePresent },
                costs: new[] { (oilStatus, 1.0, true) },
                effects: new CombatEffectSO[] { oilBlastDamage, oilAmplifiedFlame, oilAmplifiedBurn, oilRadialKnockback },
                radius: 2,
                maximumTargets: 6,
                hostileOnly: false,
                stopsEvent: true,
                skipUnavailableAreaTargets: true,
                visualCue: CombatReactionVisualCue.Explosion);

            // 2. Flame -> Wet (pouring water onto a burning target extinguishes flame + burn and emits steam!)
            var waterExtinguishFlame = EnsureReaction(
                Root + "Reactions/Water extinguish flame.asset",
                id: "combat-reaction:water-extinguish-flame",
                eventKind: CombatEventKind.StatusApplied,
                eventTag: wetTag,
                priority: 108,
                conditions: new CombatConditionSO[] { flamePresent },
                costs: new[] { (flameStatus, 1.0, true), (wetStatus, 1.0, false) },
                effects: new CombatEffectSO[] { steamQuenchEmission, extinguishBurn },
                radius: 0,
                maximumTargets: 1,
                hostileOnly: false,
                stopsEvent: true,
                skipUnavailableAreaTargets: false,
                visualCue: CombatReactionVisualCue.SteamQuench);

            // 3a. Wet -> Freeze (soaked target struck by cold flash-freezes!)
            var wetFlashFreeze = EnsureReaction(
                Root + "Reactions/Wet flash freeze.asset",
                id: "combat-reaction:wet-flash-freeze",
                eventKind: CombatEventKind.Impact,
                eventTag: freezeTag,
                priority: 105,
                conditions: new CombatConditionSO[] { wetPresent },
                costs: new[] { (wetStatus, 1.0, true) },
                effects: new CombatEffectSO[] { flashFreezeStatus },
                radius: 0,
                maximumTargets: 1,
                hostileOnly: true,
                stopsEvent: true,
                skipUnavailableAreaTargets: false,
                visualCue: CombatReactionVisualCue.FrostShatter);

            // 3b. Freeze -> Wet (chilled target splashed with water flash-freezes too!)
            var freezeWetFlashFreeze = EnsureReaction(
                Root + "Reactions/Freeze wet flash freeze.asset",
                id: "combat-reaction:freeze-wet-flash-freeze",
                eventKind: CombatEventKind.StatusApplied,
                eventTag: wetTag,
                priority: 105,
                conditions: new CombatConditionSO[] { freezePresent },
                costs: new[] { (wetStatus, 1.0, true) },
                effects: new CombatEffectSO[] { flashFreezeStatus },
                radius: 0,
                maximumTargets: 1,
                hostileOnly: false,
                stopsEvent: false,
                skipUnavailableAreaTargets: false,
                visualCue: CombatReactionVisualCue.FrostShatter);

            // 4a. Darkness -> Flame (flame light dispels darkness while still hitting with fire!)
            var flameDispelsDarkness = EnsureReaction(
                Root + "Reactions/Flame dispels darkness.asset",
                id: "combat-reaction:flame-dispels-darkness",
                eventKind: CombatEventKind.Impact,
                eventTag: flameTag,
                priority: 95,
                conditions: new CombatConditionSO[] { darknessPresent },
                costs: new[] { (darknessStatus, 1.0, true) },
                effects: Array.Empty<CombatEffectSO>(),
                radius: 0,
                maximumTargets: 1,
                hostileOnly: true,
                stopsEvent: false,
                skipUnavailableAreaTargets: false,
                visualCue: CombatReactionVisualCue.None);

            // 4b. Flame -> Darkness (a glowing burning target negates incoming darkness at a small flame cost!)
            var flameBlocksDarkness = EnsureReaction(
                Root + "Reactions/Flame blocks darkness.asset",
                id: "combat-reaction:flame-blocks-darkness",
                eventKind: CombatEventKind.Impact,
                eventTag: darknessTag,
                priority: 105,
                conditions: new CombatConditionSO[] { flamePresent },
                costs: new[] { (flameStatus, 0.5, false) },
                effects: Array.Empty<CombatEffectSO>(),
                radius: 0,
                maximumTargets: 1,
                hostileOnly: true,
                stopsEvent: true,
                skipUnavailableAreaTargets: false,
                visualCue: CombatReactionVisualCue.None);

            // --- Asymmetric (Order-Dependent) Combat Reactions ---
            // 5. Flame -> Freeze (frost quenches an active fire with steam, unlike Freeze -> Flame thermal shatter!)
            var frostQuenchFlame = EnsureReaction(
                Root + "Reactions/Frost quench flame.asset",
                id: "combat-reaction:frost-quench-flame",
                eventKind: CombatEventKind.Impact,
                eventTag: freezeTag,
                priority: 108,
                conditions: new CombatConditionSO[] { flamePresent },
                costs: new[] { (flameStatus, 1.0, true) },
                effects: new CombatEffectSO[] { steamQuenchEmission, extinguishBurn },
                radius: 0,
                maximumTargets: 1,
                hostileOnly: true,
                stopsEvent: true,
                skipUnavailableAreaTargets: false,
                visualCue: CombatReactionVisualCue.SteamQuench);

            // 6. Bleeding -> Knockback (slamming a bleeding target ruptures wounds for burst damage + extra blood loss!)
            var hemorrhageRupture = EnsureReaction(
                Root + "Reactions/Hemorrhage rupture.asset",
                id: "combat-reaction:hemorrhage-rupture",
                eventKind: CombatEventKind.Impact,
                eventTag: knockbackTag,
                priority: 95,
                conditions: new CombatConditionSO[] { bleedingPresent },
                costs: new[] { (bleedingStatus, 1.0, true) },
                effects: new CombatEffectSO[] { ruptureDamage, ruptureBloodLoss },
                radius: 0,
                maximumTargets: 1,
                hostileOnly: true,
                stopsEvent: false,
                skipUnavailableAreaTargets: false,
                visualCue: CombatReactionVisualCue.Shockwave);

            // 7. Darkness -> Fear (blinding darkness doubles incoming fear straight past Flee threshold!)
            var nightTerror = EnsureReaction(
                Root + "Reactions/Night terror.asset",
                id: "combat-reaction:night-terror",
                eventKind: CombatEventKind.Impact,
                eventTag: fearTag,
                priority: 95,
                conditions: new CombatConditionSO[] { darknessPresent },
                costs: new[] { (darknessStatus, 1.0, false) },
                effects: new CombatEffectSO[] { nightTerrorFear },
                radius: 0,
                maximumTargets: 1,
                hostileOnly: true,
                stopsEvent: false,
                skipUnavailableAreaTargets: false,
                visualCue: CombatReactionVisualCue.None);

            // 8. Freeze -> Knockback (blunt knockback shatters a frozen target for heavy brittle damage!)
            var shatterKnockback = EnsureReaction(
                Root + "Reactions/Shatter knockback.asset",
                id: "combat-reaction:shatter-knockback",
                eventKind: CombatEventKind.Impact,
                eventTag: knockbackTag,
                priority: 95,
                conditions: new CombatConditionSO[] { freezePresent },
                costs: new[] { (freezeStatus, 1.0, true) },
                effects: new CombatEffectSO[] { shatterKnockbackDamage },
                radius: 0,
                maximumTargets: 1,
                hostileOnly: true,
                stopsEvent: false,
                skipUnavailableAreaTargets: false,
                visualCue: CombatReactionVisualCue.FrostShatter);

            // 7. Also attach visual cues & safe AOE skipping to existing major elemental reactions.
            PatchReactionMeta(Root + "Reactions/Fuel vapor ignition.asset",
                skipUnavailableAreaTargets: true, visualCue: CombatReactionVisualCue.Explosion);
            PatchReactionMeta(Root + "Reactions/Thermal fracture.asset",
                skipUnavailableAreaTargets: false, visualCue: CombatReactionVisualCue.FrostShatter);
            PatchReactionMeta(Root + "Reactions/Frozen conductor.asset",
                skipUnavailableAreaTargets: true, visualCue: CombatReactionVisualCue.ShockChain);

            // 8. Register in DemoCatalog.asset and Combat reactions.asset
            using (var so = new SerializedObject(demoCatalog))
            {
                EnsureArrayContains(so.FindProperty("tags"), wetTag);
                EnsureArrayContains(so.FindProperty("tags"), oilTag);
                EnsureArrayContains(so.FindProperty("tags"), protectedTag);
                EnsureArrayContains(so.FindProperty("items"), oilItem);
                EnsureArrayContains(so.FindProperty("items"), acidItem);
                EnsureArrayContains(so.FindProperty("channels"), steamChannel);
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            EditorUtility.SetDirty(demoCatalog);

            using (var so = new SerializedObject(reactionCatalog))
            {
                EnsureArrayContains(so.FindProperty("statuses"), wetStatus);
                EnsureArrayContains(so.FindProperty("statuses"), oilStatus);
                EnsureArrayContains(so.FindProperty("statuses"), protectedStatus);
                EnsureArrayContains(so.FindProperty("reactions"), wetSteamQuench);
                EnsureArrayContains(so.FindProperty("reactions"), oilArsonIgnition);
                EnsureArrayContains(so.FindProperty("reactions"), oilIgnition);
                EnsureArrayContains(so.FindProperty("reactions"), wetConductor);
                EnsureArrayContains(so.FindProperty("reactions"), oilSplashIgnition);
                EnsureArrayContains(so.FindProperty("reactions"), waterExtinguishFlame);
                EnsureArrayContains(so.FindProperty("reactions"), wetFlashFreeze);
                EnsureArrayContains(so.FindProperty("reactions"), freezeWetFlashFreeze);
                EnsureArrayContains(so.FindProperty("reactions"), flameDispelsDarkness);
                EnsureArrayContains(so.FindProperty("reactions"), flameBlocksDarkness);
                EnsureArrayContains(so.FindProperty("reactions"), frostQuenchFlame);
                EnsureArrayContains(so.FindProperty("reactions"), hemorrhageRupture);
                EnsureArrayContains(so.FindProperty("reactions"), nightTerror);
                EnsureArrayContains(so.FindProperty("reactions"), shatterKnockback);
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            EditorUtility.SetDirty(reactionCatalog);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("ELEMENTAL_SURFACE_REACTIONS_AUTHORED=PASS");
        }

        private static T Require<T>(string path) where T : UnityEngine.Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!asset) throw new InvalidOperationException("Required asset missing: " + path);
            return asset;
        }

        private static T LoadOrCreate<T>(string path) where T : ScriptableObject
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset) return asset;
            asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        private static WorldTagSO EnsureTag(string path, string id)
        {
            var asset = LoadOrCreate<WorldTagSO>(path);
            using var so = new SerializedObject(asset);
            so.FindProperty("id").stringValue = id;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static EnvironmentChannelSO EnsureGasChannel(string path, string id, string displayName,
            float diffusion, float airQualityPenalty, float halfLifeSeconds, Color overlay,
            WorldTagSO contactStatusTag = null, float contactThreshold = 0f, float contactRatePerSecond = 0f, float contactMaxAmount = 3f,
            WorldItemSO condensationLiquid = null, float condensationBelowTemperature = 10f,
            float condensationThreshold = 0f, float condensationGasPerSecond = 0f, float condensationLiquidUnitsPerGas = 0f)
        {
            var asset = LoadOrCreate<EnvironmentChannelSO>(path);
            using var so = new SerializedObject(asset);
            so.FindProperty("id").stringValue = id;
            so.FindProperty("registerGas").boolValue = true;
            so.FindProperty("displayName").stringValue = displayName;
            so.FindProperty("diffusion").floatValue = diffusion;
            so.FindProperty("airQualityPenalty").floatValue = airQualityPenalty;
            so.FindProperty("halfLifeSeconds").floatValue = halfLifeSeconds;
            so.FindProperty("overlay").colorValue = overlay;
            so.FindProperty("contactStatusTag").objectReferenceValue = contactStatusTag;
            so.FindProperty("contactThreshold").floatValue = contactThreshold;
            so.FindProperty("contactRatePerSecond").floatValue = contactRatePerSecond;
            so.FindProperty("contactMaxAmount").floatValue = contactMaxAmount;
            so.FindProperty("condensationLiquid").objectReferenceValue = condensationLiquid;
            so.FindProperty("condensationBelowTemperature").floatValue = condensationBelowTemperature;
            so.FindProperty("condensationThreshold").floatValue = condensationThreshold;
            so.FindProperty("condensationGasPerSecond").floatValue = condensationGasPerSecond;
            so.FindProperty("condensationLiquidUnitsPerGas").floatValue = condensationLiquidUnitsPerGas;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static WorldItemSO EnsureFluidItem(string path, string id, string displayName, int massGrams, WorldTagSO tag)
        {
            var asset = LoadOrCreate<WorldItemSO>(path);
            using var so = new SerializedObject(asset);
            so.FindProperty("id").stringValue = id;
            so.FindProperty("displayName").stringValue = displayName;
            so.FindProperty("handling").enumValueIndex = 0; // Counted
            so.FindProperty("unitMassGrams").intValue = massGrams;
            var tags = so.FindProperty("tags");
            if (tag != null)
            {
                tags.arraySize = 1;
                tags.GetArrayElementAtIndex(0).objectReferenceValue = tag;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static WorldLiquidSO EnsureLiquidMaterial(string path, WorldItemSO fluid, double density,
            WorldTagSO contactStatusTag, float contactMinDepthPercent, float contactRatePerSecond, float contactMaxAmount, float landingSplashAmount,
            bool isFlammable, float autoIgnitionTemp, float burnUnitsPerSecond, float burnHeatPerUnit,
            EnvironmentChannelSO burnGasChannel, float burnGasPerUnit, float burnContactDamagePerSecond,
            bool extinguishesFire, float extinguishPowerPerSecond,
            float boilingPoint, float boilUnitsPerSecond, EnvironmentChannelSO vaporChannel, float vaporPerLiquidUnit,
            float electricalConductivity, int maxConductionRange, float conductionDamageMultiplier,
            float corrosionDamagePerSecond, float armorCorrosionPerSecond)
        {
            var asset = LoadOrCreate<WorldLiquidSO>(path);
            using var so = new SerializedObject(asset);
            so.FindProperty("fluid").objectReferenceValue = fluid;
            so.FindProperty("density").doubleValue = density;
            so.FindProperty("contactStatusTag").objectReferenceValue = contactStatusTag;
            so.FindProperty("contactMinDepthPercent").floatValue = contactMinDepthPercent;
            so.FindProperty("contactRatePerSecond").floatValue = contactRatePerSecond;
            so.FindProperty("contactMaxAmount").floatValue = contactMaxAmount;
            so.FindProperty("landingSplashAmount").floatValue = landingSplashAmount;
            so.FindProperty("isFlammable").boolValue = isFlammable;
            so.FindProperty("autoIgnitionTemperature").floatValue = autoIgnitionTemp;
            so.FindProperty("burnUnitsPerSecond").floatValue = burnUnitsPerSecond;
            so.FindProperty("burnHeatPerUnit").floatValue = burnHeatPerUnit;
            so.FindProperty("burnGasChannel").objectReferenceValue = burnGasChannel;
            so.FindProperty("burnGasPerUnit").floatValue = burnGasPerUnit;
            so.FindProperty("burnContactDamagePerSecond").floatValue = burnContactDamagePerSecond;
            so.FindProperty("extinguishesFire").boolValue = extinguishesFire;
            so.FindProperty("extinguishPowerPerSecond").floatValue = extinguishPowerPerSecond;
            so.FindProperty("boilingPoint").floatValue = boilingPoint;
            so.FindProperty("boilUnitsPerSecond").floatValue = boilUnitsPerSecond;
            so.FindProperty("vaporChannel").objectReferenceValue = vaporChannel;
            so.FindProperty("vaporPerLiquidUnit").floatValue = vaporPerLiquidUnit;
            so.FindProperty("electricalConductivity").floatValue = electricalConductivity;
            so.FindProperty("maxConductionRange").intValue = maxConductionRange;
            so.FindProperty("conductionDamageMultiplier").floatValue = conductionDamageMultiplier;
            so.FindProperty("corrosionDamagePerSecond").floatValue = corrosionDamagePerSecond;
            so.FindProperty("armorCorrosionPerSecond").floatValue = armorCorrosionPerSecond;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static void EnsureLiquidSurfaceColor(SerializedProperty surfacesProp, WorldItemSO fluid, Color shallow, Color deep)
        {
            for (int i = 0; i < surfacesProp.arraySize; i++)
            {
                var elem = surfacesProp.GetArrayElementAtIndex(i);
                if (elem.FindPropertyRelative("fluid").objectReferenceValue == fluid)
                {
                    elem.FindPropertyRelative("shallow").colorValue = shallow;
                    elem.FindPropertyRelative("deep").colorValue = deep;
                    return;
                }
            }
            int idx = surfacesProp.arraySize;
            surfacesProp.InsertArrayElementAtIndex(idx);
            var added = surfacesProp.GetArrayElementAtIndex(idx);
            added.FindPropertyRelative("fluid").objectReferenceValue = fluid;
            added.FindPropertyRelative("shallow").colorValue = shallow;
            added.FindPropertyRelative("deep").colorValue = deep;
        }

        private static CombatStatusSO EnsureStatus(string path, WorldTagSO tag, string displayName,
            double maximum, double seconds, StatusStacking stacking, StatusDuration duration)
        {
            var asset = LoadOrCreate<CombatStatusSO>(path);
            using var so = new SerializedObject(asset);
            so.FindProperty("tag").objectReferenceValue = tag;
            so.FindProperty("displayName").stringValue = displayName;
            so.FindProperty("maximum").doubleValue = maximum;
            so.FindProperty("seconds").doubleValue = seconds;
            so.FindProperty("decayPerSecond").doubleValue = 0;
            so.FindProperty("interval").doubleValue = 0;
            so.FindProperty("stacking").enumValueIndex = (int)stacking;
            so.FindProperty("duration").enumValueIndex = (int)duration;
            so.FindProperty("blocksActions").boolValue = false;
            so.FindProperty("modifiers").arraySize = 0;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static CombatStatusConditionSO EnsureStatusCondition(string path, CombatStatusSO status, double minimum, double maximum)
        {
            var asset = LoadOrCreate<CombatStatusConditionSO>(path);
            using var so = new SerializedObject(asset);
            so.FindProperty("status").objectReferenceValue = status;
            so.FindProperty("minimum").doubleValue = minimum;
            so.FindProperty("maximum").doubleValue = maximum;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static void SetAmount(SerializedProperty amountProp, double constant, double eventScale, double consumedScale)
        {
            amountProp.FindPropertyRelative("constant").doubleValue = constant;
            amountProp.FindPropertyRelative("eventScale").doubleValue = eventScale;
            amountProp.FindPropertyRelative("consumedScale").doubleValue = consumedScale;
        }

        private static CombatDamageEffectSO EnsureDamageEffect(string path, double constant, double eventScale,
            double consumedScale, double penetration, WeaponDamageKind kind, bool nonlethal)
        {
            var asset = LoadOrCreate<CombatDamageEffectSO>(path);
            using var so = new SerializedObject(asset);
            SetAmount(so.FindProperty("amount"), constant, eventScale, consumedScale);
            so.FindProperty("penetration").doubleValue = penetration;
            so.FindProperty("kind").enumValueIndex = (int)kind;
            so.FindProperty("nonlethal").boolValue = nonlethal;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static CombatStatusEffectSO EnsureStatusEffect(string path, CombatStatusSO status,
            double constant, double eventScale, double consumedScale)
        {
            var asset = LoadOrCreate<CombatStatusEffectSO>(path);
            using var so = new SerializedObject(asset);
            SetAmount(so.FindProperty("amount"), constant, eventScale, consumedScale);
            so.FindProperty("status").objectReferenceValue = status;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static CombatBurnEffectSO EnsureBurnEffect(string path, double constant, double perEvent,
            double perConsumed, double seconds)
        {
            var asset = LoadOrCreate<CombatBurnEffectSO>(path);
            using var so = new SerializedObject(asset);
            so.FindProperty("constant").doubleValue = constant;
            so.FindProperty("perEvent").doubleValue = perEvent;
            so.FindProperty("perConsumed").doubleValue = perConsumed;
            so.FindProperty("seconds").doubleValue = seconds;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static CombatDisplacementEffectSO EnsureDisplacementEffect(string path, double constant, double eventScale,
            double consumedScale, double x, double y, bool eventDirection, bool radialFromOrigin)
        {
            var asset = LoadOrCreate<CombatDisplacementEffectSO>(path);
            using var so = new SerializedObject(asset);
            SetAmount(so.FindProperty("amount"), constant, eventScale, consumedScale);
            so.FindProperty("x").doubleValue = x;
            so.FindProperty("y").doubleValue = y;
            so.FindProperty("eventDirection").boolValue = eventDirection;
            so.FindProperty("radialFromOrigin").boolValue = radialFromOrigin;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static CombatEmissionEffectSO EnsureEmissionEffect(string path, EnvironmentChannelSO channel,
            double constant, double eventScale, double consumedScale)
        {
            var asset = LoadOrCreate<CombatEmissionEffectSO>(path);
            using var so = new SerializedObject(asset);
            SetAmount(so.FindProperty("amount"), constant, eventScale, consumedScale);
            so.FindProperty("channel").objectReferenceValue = channel;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static CombatExtinguishEffectSO EnsureExtinguishEffect(string path, double constant, double perEvent, double perConsumed)
        {
            var asset = LoadOrCreate<CombatExtinguishEffectSO>(path);
            using var so = new SerializedObject(asset);
            so.FindProperty("constant").doubleValue = constant;
            so.FindProperty("perEvent").doubleValue = perEvent;
            so.FindProperty("perConsumed").doubleValue = perConsumed;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static CombatBloodLossEffectSO EnsureBloodLossEffect(string path, double constant, double perEvent, double perConsumed)
        {
            var asset = LoadOrCreate<CombatBloodLossEffectSO>(path);
            using var so = new SerializedObject(asset);
            so.FindProperty("constant").doubleValue = constant;
            so.FindProperty("perEvent").doubleValue = perEvent;
            so.FindProperty("perConsumed").doubleValue = perConsumed;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static CombatReactionSO EnsureReaction(string path, string id, CombatEventKind eventKind, WorldTagSO eventTag,
            int priority, CombatConditionSO[] conditions, (CombatStatusSO status, double amount, bool consumeAll)[] costs,
            CombatEffectSO[] effects, double radius, int maximumTargets, bool hostileOnly,
            bool stopsEvent, bool skipUnavailableAreaTargets, CombatReactionVisualCue visualCue)
        {
            var asset = LoadOrCreate<CombatReactionSO>(path);
            using var so = new SerializedObject(asset);
            so.FindProperty("id").stringValue = id;
            so.FindProperty("eventKind").enumValueIndex = (int)eventKind;
            so.FindProperty("eventTag").objectReferenceValue = eventTag;
            so.FindProperty("priority").intValue = priority;

            var condProp = so.FindProperty("conditions");
            condProp.arraySize = conditions.Length;
            for (int i = 0; i < conditions.Length; i++)
                condProp.GetArrayElementAtIndex(i).objectReferenceValue = conditions[i];

            var costProp = so.FindProperty("costs");
            costProp.arraySize = costs.Length;
            for (int i = 0; i < costs.Length; i++)
            {
                var elem = costProp.GetArrayElementAtIndex(i);
                elem.FindPropertyRelative("status").objectReferenceValue = costs[i].status;
                elem.FindPropertyRelative("amount").doubleValue = costs[i].amount;
                elem.FindPropertyRelative("consumeAll").boolValue = costs[i].consumeAll;
            }

            so.FindProperty("environmentCosts").arraySize = 0;

            var effProp = so.FindProperty("effects");
            effProp.arraySize = effects.Length;
            for (int i = 0; i < effects.Length; i++)
                effProp.GetArrayElementAtIndex(i).objectReferenceValue = effects[i];

            so.FindProperty("radius").doubleValue = radius;
            so.FindProperty("maximumTargets").intValue = maximumTargets;
            so.FindProperty("hostileOnly").boolValue = hostileOnly;
            so.FindProperty("stopsEvent").boolValue = stopsEvent;
            so.FindProperty("skipUnavailableAreaTargets").boolValue = skipUnavailableAreaTargets;
            so.FindProperty("visualCue").enumValueIndex = (int)visualCue;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static void PatchReactionMeta(string path, bool skipUnavailableAreaTargets, CombatReactionVisualCue visualCue)
        {
            var asset = Require<CombatReactionSO>(path);
            using var so = new SerializedObject(asset);
            so.FindProperty("skipUnavailableAreaTargets").boolValue = skipUnavailableAreaTargets;
            so.FindProperty("visualCue").enumValueIndex = (int)visualCue;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
        }

        private static void EnsureArrayContains(SerializedProperty arrayProp, UnityEngine.Object item)
        {
            for (int i = 0; i < arrayProp.arraySize; i++)
                if (arrayProp.GetArrayElementAtIndex(i).objectReferenceValue == item)
                    return;
            int idx = arrayProp.arraySize;
            arrayProp.InsertArrayElementAtIndex(idx);
            arrayProp.GetArrayElementAtIndex(idx).objectReferenceValue = item;
        }
    }
}
