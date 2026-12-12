#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using UnityEditor;
using UnityEngine;

public static class CombatSystemDebugScenarios
{
    public static void RunR30AmmunitionProfilesFocused()
    {
        ResourceItemDefinitionCatalog catalog = EditorItemCatalogFactory.CreateDefinitions();
        var content = new ResourceGameContentCatalog(new UnityGameContentRootLoader());
        var equipmentCatalog = new ResourceCombatEquipmentCatalog(content);
        foreach (CombatWeaponSO weapon in content.GetAll<CombatWeaponSO>())
        foreach (ItemDefinitionId itemId in weapon.CompatibleAmmunitionItemIds)
            _ = CombatResolutionService.ResolveAmmunitionProfile(catalog, itemId.Value);

        CombatStatSnapshot attacker = new(8f, 12f, 5f, 5f, 7f, 6f, 8f);
        CombatStatSnapshot defender = new(7f, 7f, 4f, 5f, 6f, 8f, 5f);
        string[] ids = { "ammo:arrow-bone", "ammo:arrow-iron", "ammo:arrow-steel", "ammo:arrow-rune" };
        var previews = ids.Select(id => PreviewAmmo(id, 4, attacker, defender, default)).ToArray();
        var hits = ids.Select(id => ResolveAmmo(id, 4, attacker, defender,
            NoOpCharacterEnvironmentExposureCommand.Instance)).ToArray();
        if (previews.Any(value => !value.Valid) || hits.Any(value => !value.Executed || !value.Hit)
            || !(previews[0].DamageOnHit < previews[1].DamageOnHit
                && previews[1].DamageOnHit < previews[2].DamageOnHit
                && previews[2].DamageOnHit < previews[3].DamageOnHit)
            || !(hits[0].AppliedDamage < hits[1].AppliedDamage
                && hits[1].AppliedDamage < hits[2].AppliedDamage
                && hits[2].AppliedDamage < hits[3].AppliedDamage)
            || (hits[3].SpecialEffects & CombatSpecialEffectFlags.RuneDamage) == 0)
            throw new InvalidOperationException("R30 authored ammunition preview/actual damage diverged: preview="
                + string.Join(",", previews.Select(value => value.DamageOnHit))
                + "; actual=" + string.Join(",", hits.Select(value => value.AppliedDamage)));

        ResourceItemDefinitionSO renamed = ScriptableObject.CreateInstance<ResourceItemDefinitionSO>();
        try
        {
            renamed.Configure("ammo:r30:renamed", "R30 renamed ammunition", "controlled fixture",
                StockCategory.Ammunition, ResourceItemKind.Ammunition, ResourceIngredientTag.None,
                1, .1f, 100, string.Empty);
            var feature = new CombatAmmunitionProfileItemFeature();
            feature.Configure(CombatResolutionService.ResolveAmmunitionProfile(catalog, "ammo:arrow-steel"));
            renamed.SetFeature(feature);
            var extended = new ResourceItemDefinitionCatalog(catalog.All.Concat(new[] { renamed }));
            var resolution = new CombatResolutionService(new SequenceRandom(0f, .99f, .2f),
                null, null, null, NoEnvironmentalFieldQuery.Instance, null,
                NoOpCharacterEnvironmentExposureCommand.Instance, extended);
            CombatAttackRequest Request(string id) => new("r30:authored-ammo", "r30:a", "r30:d",
                attacker, defender, CreateAmmoWeapon(id), 4, CombatFireMode.Aimed, default,
                defenderMeleeLocked: true);
            CombatAttackPreview renamedPreview = resolution.Preview(Request(renamed.ItemId));
            CombatAttackResult renamedHit = resolution.Resolve(Request(renamed.ItemId));
            if (!renamedPreview.Valid || !renamedHit.Executed || !renamedHit.Hit
                || !Mathf.Approximately(renamedPreview.DamageOnHit, previews[2].DamageOnHit)
                || !Mathf.Approximately(renamedHit.AppliedDamage, hits[2].AppliedDamage))
                throw new InvalidOperationException("Renamed authored ammunition did not use the same profile.");
            bool unknownRejected = false;
            try { resolution.Preview(Request("ammo:r30:missing")); }
            catch (KeyNotFoundException) { unknownRejected = true; }
            renamed.RemoveFeature<CombatAmmunitionProfileItemFeature>();
            bool missingProfileRejected = false;
            try { resolution.Resolve(Request(renamed.ItemId)); }
            catch (InvalidOperationException) { missingProfileRejected = true; }
            if (!unknownRejected || !missingProfileRejected)
                throw new InvalidOperationException("Unknown/missing ammunition profile was silently accepted.");
        }
        finally { UnityEngine.Object.DestroyImmediate(renamed); }

        WorldItemRepository repository = new(new GuidPersistentIdGenerator(), new DungeonRuntimeAggregateRootStore());
        CombatEquipmentRuntime equipment = CombatEquipmentEditorTestFactory.Create(equipmentCatalog, repository,
            new CharacterCarryInventoryRegistry(), researchProvider: EditorAllResearchRuntimeProvider.Instance,
            materialCatalog: EmptyResourceEconomyContentCatalog.Instance,
            evolutionModules: EmptyEvolutionModuleRegistry.Instance, moduleCatalog: EmptyEquipmentModuleCatalog.Instance,
            itemStackRuntime: UnavailableEquipmentPhysicalItemGateway.Instance,
            calendar: new EditorFixedGameCalendar(137, 9));
        CombatEquipmentInstance bow = equipment.CreateInstance("weapon:shortbow", CombatEquipmentQuality.Normal);
        if (!VerifyPhysicalAmmunitionReload(equipment, bow)
            || !VerifyLoadedAmmunitionIdentityAndMixing(equipment)
            || !VerifyV21SpecialAmmunitionEffects())
            throw new InvalidOperationException("R30 physical ammunition identity/restore or existing special effects failed.");
        CombatEquipmentInstance loaded = repository.EquipmentInstances.Values.First(value => value.loadedAmmo > 0);
        ItemInstanceComponentSaveData encoded = EquipmentItemStateCodec.Encode(loaded);
        ItemInstanceComponentSaveData decodedJson = JsonUtility.FromJson<ItemInstanceComponentSaveData>(JsonUtility.ToJson(encoded));
        if (!EquipmentItemStateCodec.TryDecode(decodedJson, out CombatEquipmentInstance restored, out string error)
            || restored.loadedAmmo != loaded.loadedAmmo
            || restored.loadedAmmunition.ammunitionItemId != loaded.loadedAmmunition.ammunitionItemId
            || restored.loadedAmmunition.remaining != loaded.loadedAmmunition.remaining)
            throw new InvalidOperationException("Loaded ammunition component JSON restore failed: " + error);
        _ = CombatResolutionService.ResolveAmmunitionProfile(catalog, restored.loadedAmmunition.ammunitionItemId);
        Debug.Log("R30_AMMO_PROFILES=PASS; active compatible definitions/preview/actual/renamed/reject/physical loaded identity/special effects");
    }

    public static void VerifyHeritableBluntDamage()
    {
        foreach (CombatDamageType kind in new[] { CombatDamageType.Blunt, CombatDamageType.Slash })
        foreach (bool armored in new[] { false, true })
        {
            var weapon = new CombatWeaponSnapshot("weapon:r22", "weapon-instance:r22", CombatEquipmentKind.MeleeWeapon,
                new MeleeStrikeVerb { attackTime = 1f, baseDamage = 10f, penetration = 7f, damageType = kind, tracking = .08f },
                new[] { new CombatRangeProfile { band = CombatRangeBand.Contact, accuracyMultiplier = 1f, damageMultiplier = 1f } },
                1, CombatEquipmentQuality.Normal, string.Empty, 0, 0, 0f, true, false, false);
            CombatAttackResult Resolve(float bodyFactor)
            {
                var service = new CombatResolutionService(new SequenceRandom(0f, .99f, .2f), null, null, null,
                    NoEnvironmentalFieldQuery.Instance, null, NoOpCharacterEnvironmentExposureCommand.Instance,
                    itemCatalog: EditorItemCatalogFactory.CreateDefinitions());
                var request = new CombatAttackRequest("r22:blunt", "attacker", "defender",
                    new CombatStatSnapshot(10f, 5f, 5f, 5f, 8f, 5f, 8f),
                    new CombatStatSnapshot(5f, 5f, 5f, 5f, 5f, 8f, 5f, bluntDamageMultiplier: bodyFactor),
                    weapon, 1, CombatFireMode.Aimed, default, defenderMeleeLocked: true,
                    defenderArmor: armored ? new[] { new CombatArmorSnapshot("armor:r22", CombatBodyPart.Torso,
                        CombatArmorLayer.Plate, CombatEquipmentQuality.Normal, 1f, 24f, 22f, 14f) } : null);
                return service.Resolve(request);
            }
            var baseline = Resolve(1f);
            var denseBone = Resolve(1f / 1.15f);
            float expected = kind == CombatDamageType.Blunt ? 1f / 1.15f : 1f;
            if (!baseline.Executed || !denseBone.Executed || !baseline.Hit || !denseBone.Hit
                || baseline.AppliedDamage <= 0f
                || Mathf.Abs(denseBone.AppliedDamage / baseline.AppliedDamage - expected) > .0001f
                || baseline.ArmorDurabilityDamage != denseBone.ArmorDurabilityDamage)
                throw new InvalidOperationException($"R22 bone-density result diverged: {kind}, armored={armored}.");
        }
        Debug.Log("SO_R22_BLUNT_PASS; actual combat result with/without armor; slash unchanged; armor wear unchanged");
    }

    [MenuItem("DungeonStory/Debug/Combat/Run V14 Combat Scenarios")]
    public static void RunFromMenu()
    {
        if (!RunAll(logSuccess: true))
        {
            Debug.LogError("V14 combat scenarios failed.");
        }
    }

    [MenuItem("DungeonStory/Debug/Combat/Run V18 BodyHealth Strict Save")]
    public static void RunV18BodyHealthFromMenu()
    {
        try
        {
            bool ok = VerifyBodyHealthStrictSave();
            if (!ok)
            {
                Debug.LogError("V18 BodyHealth Strict Save failed.");
            }
            else
            {
                Debug.Log("V18 BodyHealth Strict Save passed.");
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }

    [MenuItem("DungeonStory/Debug/Combat/Run V18 Medical Strict Save")]
    public static void RunV18MedicalFromMenu()
    {
        try
        {
            bool ok = VerifyCharacterMedicalStrictSave();
            if (!ok)
            {
                Debug.LogError("V18 Medical Strict Save failed.");
            }
            else
            {
                Debug.Log("V18 Medical Strict Save passed.");
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }

    public static bool VerifyCharacterMedicalStrictSaveForAutomation() =>
        VerifyCharacterMedicalStrictSave();

    public static string RunSoRoleCompositionForBatch()
    {
        if (!VerifySoRoleComposition())
        {
            throw new InvalidOperationException(
                "ScriptableObject combat-role composition verification failed.");
        }

        return "SO_ROLE_COMPOSITION=PASS";
    }

    public static bool RunAll(bool logSuccess)
    {
        IReadOnlyList<string> failures = ValidateAll();

        foreach (string failure in failures)
        {
            Debug.LogError($"Combat scenario failed: {failure}");
        }

        if (failures.Count == 0 && logSuccess)
        {
            Debug.Log("V14 combat scenarios passed.");
        }

        return failures.Count == 0;
    }

    public static IReadOnlyList<string> ValidateAll()
    {
        List<string> failures = new List<string>();
        Verify("거리 구간", VerifyRangeBands, failures);
        Verify("장비 품질", VerifyQualityMultipliers, failures);
        Verify("사격 판정 순서", VerifyRangedResolutionOrder, failures);
        Verify("공격 예측 계약", VerifyAttackPreview, failures);
        Verify("방패와 방어구", VerifyShieldAndArmor, failures);
        Verify("중간 치명도", VerifyTargetLethality, failures);
        Verify("장비 개체와 탄약 저장", VerifyEquipmentRuntime, failures);
        Verify("탄약 소비 권위", VerifyAmmunitionConsumerAuthority, failures);
        Verify("사망 이벤트 장비 소실", VerifyEquipmentDeathEventBridge, failures);
        Verify("쓰러짐 회복 히스테리시스", VerifyDownedHysteresis, failures);
        Verify("대장작업대 제작 연결", VerifyForgeRecipeBridge, failures);
        Verify("층간 사선", VerifyLineOfSight, failures);
        Verify("건설형 엄폐물", VerifyCoverAssets, failures);
        Verify("12종 초기 스탯", VerifyInitialStats, failures);
        Verify("V14 생활 전투 저장", VerifyV14CombatLifecycleSave, failures);
        Verify("V14 저장 계약", VerifySaveContract, failures);
        Verify("V18 체력 strict 저장", VerifyBodyHealthStrictSave, failures);
        Verify("V18 의료 strict 저장", VerifyCharacterMedicalStrictSave, failures);
        Verify(
            "V18 의료 게시 단계별 오류 롤백",
            CharacterMedicalRestoreFaultScenarios.Run,
            failures);

        Verify("부위 피해가 총체력 즉사를 선행하지 않음", VerifyBodyDamageOwnsDeath, failures);

        Verify("gunpowder smoke misfire and ranged roles",
            VerifyGunpowderSmokeMisfireAndRangedRoles,
            failures);
        Verify("V21 special ammunition typed combat effects",
            VerifyV21SpecialAmmunitionEffects,
            failures);
        Verify("V21 role equipment typed combat effects",
            VerifyV21RoleEquipmentEffects,
            failures);
        Verify("SO combat role composition",
            VerifySoRoleComposition,
            failures);

        return failures;
    }

    private static void Verify(string name, Func<bool> scenario, ICollection<string> failures)
    {
        try
        {
            if (scenario())
            {
                return;
            }
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }

        failures.Add(name);
    }

    private static bool VerifyRangeBands()
    {
        return CombatRangeRules.GetBand(1) == CombatRangeBand.Contact
            && CombatRangeRules.GetBand(2) == CombatRangeBand.Near
            && CombatRangeRules.GetBand(5) == CombatRangeBand.Near
            && CombatRangeRules.GetBand(6) == CombatRangeBand.Medium
            && CombatRangeRules.GetBand(11) == CombatRangeBand.Medium
            && CombatRangeRules.GetBand(12) == CombatRangeBand.Long
            && CombatRangeRules.GetBand(18) == CombatRangeBand.Long
            && CombatRangeRules.GetBand(19) == CombatRangeBand.OutOfRange;
    }

    private static bool VerifyQualityMultipliers()
    {
        return Mathf.Approximately(CombatQualityRules.GetMultiplier(CombatEquipmentQuality.Awful), 0.8f)
            && Mathf.Approximately(CombatQualityRules.GetMultiplier(CombatEquipmentQuality.Poor), 0.9f)
            && Mathf.Approximately(CombatQualityRules.GetMultiplier(CombatEquipmentQuality.Normal), 1f)
            && Mathf.Approximately(CombatQualityRules.GetMultiplier(CombatEquipmentQuality.Good), 1.1f)
            && Mathf.Approximately(CombatQualityRules.GetMultiplier(CombatEquipmentQuality.Excellent), 1.2f)
            && Mathf.Approximately(CombatQualityRules.GetMultiplier(CombatEquipmentQuality.Masterwork), 1.32f)
            && Mathf.Approximately(CombatQualityRules.GetMultiplier(CombatEquipmentQuality.Legendary), 1.48f)
            && Mathf.Approximately(CombatQualityRules.GetMultiplier(CombatEquipmentQuality.Mythic), 1.70f);
    }

    private static bool VerifyRangedResolutionOrder()
    {
        CombatWeaponSnapshot bow = CreateRangedWeapon(loadedAmmo: 1);
        CombatStatSnapshot attacker = new CombatStatSnapshot(5f, 10f, 4f, 5f, 5f, 5f, 8f);
        CombatStatSnapshot defender = new CombatStatSnapshot(5f, 5f, 5f, 5f, 5f, 5f, 5f);

        CombatResolutionService blocked = new CombatResolutionService(new SequenceRandom(0f), evolution: null, overclock: null, environmentStatus: null, environmentalField: NoEnvironmentalFieldQuery.Instance, characters: null, environmentExposure: NoOpCharacterEnvironmentExposureCommand.Instance, itemCatalog: EditorItemCatalogFactory.CreateDefinitions());
        CombatAttackResult friendlyRisk = blocked.Resolve(new CombatAttackRequest(
            "friendly-risk",
            "a",
            "b",
            attacker,
            defender,
            bow,
            7,
            CombatFireMode.Aimed,
            default,
            friendlyFireRisk: true));
        if (friendlyRisk.Executed || friendlyRisk.FailureReason != "아군 사격 위험")
        {
            return false;
        }

        CombatResolutionService coverService = new CombatResolutionService(new SequenceRandom(0f, 0f), evolution: null, overclock: null, environmentStatus: null, environmentalField: NoEnvironmentalFieldQuery.Instance, characters: null, environmentExposure: NoOpCharacterEnvironmentExposureCommand.Instance, itemCatalog: EditorItemCatalogFactory.CreateDefinitions());
        CombatAttackResult cover = coverService.Resolve(new CombatAttackRequest(
            "cover",
            "a",
            "b",
            attacker,
            defender,
            bow,
            7,
            CombatFireMode.Aimed,
            new CombatCoverSnapshot(CombatCoverHeight.Low, 1f, 0f)));
        return cover.Executed && cover.CoverBlocked && !cover.Hit;
    }

    private static bool VerifyAttackPreview()
    {
        CombatWeaponSnapshot bow = CreateRangedWeapon(loadedAmmo: 1);
        CombatResolutionService service = new CombatResolutionService(new SequenceRandom(0.5f), evolution: null, overclock: null, environmentStatus: null, environmentalField: NoEnvironmentalFieldQuery.Instance, characters: null, environmentExposure: NoOpCharacterEnvironmentExposureCommand.Instance, itemCatalog: EditorItemCatalogFactory.CreateDefinitions());
        CombatAttackRequest request = new CombatAttackRequest(
            "preview",
            "a",
            "b",
            new CombatStatSnapshot(5f, 10f, 4f, 5f, 5f, 5f, 8f),
            new CombatStatSnapshot(5f, 5f, 5f, 5f, 5f, 8f, 5f),
            bow,
            7,
            CombatFireMode.Aimed,
            new CombatCoverSnapshot(CombatCoverHeight.Low, 0.35f, 10f));
        CombatAttackPreview preview = service.Preview(request);
        CombatAttackPreview blocked = service.Preview(new CombatAttackRequest(
            "preview-blocked",
            "a",
            "b",
            request.Attacker,
            request.Defender,
            bow,
            7,
            CombatFireMode.Aimed,
            default,
            friendlyFireRisk: true));
        return preview.Valid
            && preview.RangeBand == CombatRangeBand.Medium
            && preview.HitChance > 0f
            && preview.CoverBlockChance > 0f
            && preview.DamageOnHit > 0f
            && preview.ExpectedDamage < preview.DamageOnHit
            && !blocked.Valid
            && blocked.FailureReason == "아군 사격 위험";
    }

    private static bool VerifyShieldAndArmor()
    {
        CombatWeaponSnapshot bow = CreateRangedWeapon(loadedAmmo: 1);
        CombatStatSnapshot attacker = new CombatStatSnapshot(8f, 10f, 3f, 5f, 7f, 5f, 8f);
        CombatStatSnapshot defender = new CombatStatSnapshot(5f, 5f, 0f, 0f, 5f, 8f, 5f);
        CombatShieldSnapshot shield = new CombatShieldSnapshot(
            "shield:1",
            CombatEquipmentQuality.Normal,
            1f,
            1f,
            0f,
            10f,
            8f,
            5f);
        CombatResolutionService shieldService = new CombatResolutionService(new SequenceRandom(0f, 0f), evolution: null, overclock: null, environmentStatus: null, environmentalField: NoEnvironmentalFieldQuery.Instance, characters: null, environmentExposure: NoOpCharacterEnvironmentExposureCommand.Instance, itemCatalog: EditorItemCatalogFactory.CreateDefinitions());
        CombatAttackResult blocked = shieldService.Resolve(new CombatAttackRequest(
            "shield",
            "a",
            "b",
            attacker,
            defender,
            bow,
            7,
            CombatFireMode.Aimed,
            default,
            defenderShield: shield));
        if (!blocked.Executed || !blocked.ShieldBlocked || blocked.ArmorInstanceId != "shield:1")
        {
            return false;
        }

        CombatArmorSnapshot armor = new CombatArmorSnapshot(
            "armor:plate",
            CombatBodyPart.Torso,
            CombatArmorLayer.Plate,
            CombatEquipmentQuality.Normal,
            1f,
            24f,
            22f,
            14f);
        CombatArmorSnapshot underArmor = new CombatArmorSnapshot(
            "armor:mail",
            CombatBodyPart.Torso,
            CombatArmorLayer.Mail,
            CombatEquipmentQuality.Normal,
            1f,
            12f,
            9f,
            8f);
        CombatResolutionService armorService = new CombatResolutionService(new SequenceRandom(0f, 0.99f, 0.2f), evolution: null, overclock: null, environmentStatus: null, environmentalField: NoEnvironmentalFieldQuery.Instance, characters: null, environmentExposure: NoOpCharacterEnvironmentExposureCommand.Instance, itemCatalog: EditorItemCatalogFactory.CreateDefinitions());
        CombatAttackResult armored = armorService.Resolve(new CombatAttackRequest(
            "armor",
            "a",
            "b",
            attacker,
            defender,
            bow,
            7,
            CombatFireMode.Aimed,
            default,
            defenderArmor: new[] { underArmor, armor }));
        return armored.Executed
            && armored.Hit
            && armored.BodyPart == CombatBodyPart.Torso
            && armored.ArmorInstanceId == "armor:plate"
            && armored.ArmorDurabilityHits.Count == 2
            && armored.ArmorDurabilityHits[0].InstanceId == "armor:plate"
            && armored.ArmorDurabilityHits[1].InstanceId == "armor:mail"
            && armored.AppliedDamage < armored.RawDamage
            && armored.ArmorDurabilityDamage > 0f;
    }

    private static bool VerifyTargetLethality()
    {
        CombatWeaponSnapshot sword = new CombatWeaponSnapshot(
            "weapon:test-sword",
            "weapon-instance:test",
            CombatEquipmentKind.MeleeWeapon,
            new MeleeStrikeVerb
            {
                attackTime = 1f,
                baseDamage = 10f,
                penetration = 7f,
                damageType = CombatDamageType.Slash,
                tracking = 0.08f
            },
            new[]
            {
                new CombatRangeProfile
                {
                    band = CombatRangeBand.Contact,
                    accuracyMultiplier = 1f,
                    damageMultiplier = 1f
                }
            },
            1,
            CombatEquipmentQuality.Normal,
            string.Empty,
            0,
            0,
            0f,
            true,
            false,
            false);
        CombatResolutionService service = new CombatResolutionService(new SequenceRandom(0f, 0.99f, 0.2f), evolution: null, overclock: null, environmentStatus: null, environmentalField: NoEnvironmentalFieldQuery.Instance, characters: null, environmentExposure: NoOpCharacterEnvironmentExposureCommand.Instance, itemCatalog: EditorItemCatalogFactory.CreateDefinitions());
        CombatAttackResult result = service.Resolve(new CombatAttackRequest(
            "lethality",
            "a",
            "b",
            new CombatStatSnapshot(10f, 5f, 5f, 5f, 8f, 5f, 8f),
            new CombatStatSnapshot(5f, 5f, 5f, 5f, 5f, 8f, 5f),
            sword,
            1,
            CombatFireMode.Aimed,
            default,
            defenderMeleeLocked: true));
        int hitsToDown = Mathf.CeilToInt(120f / Mathf.Max(1f, result.AppliedDamage));
        return result.Hit && hitsToDown >= 4 && hitsToDown <= 7;
    }

    private static bool VerifyGunpowderSmokeMisfireAndRangedRoles()
    {
        CombatWeaponSnapshot bow = CreateAuthoredWeaponSnapshot(
            "weapon:composite-bow",
            "combat-role:bow",
            1f);
        CombatWeaponSnapshot crossbow = CreateAuthoredWeaponSnapshot(
            "weapon:windlass-crossbow",
            "combat-role:crossbow",
            1f);
        CombatWeaponSnapshot reliableGun = CreateAuthoredWeaponSnapshot(
            "weapon:handgonne",
            "combat-role:gun-reliable",
            0.8f);
        CombatWeaponSnapshot wornGun = CreateAuthoredWeaponSnapshot(
            "weapon:handgonne",
            "combat-role:gun-worn",
            0.1f);
        CombatStatSnapshot attacker = new CombatStatSnapshot(
            8f, 10f, 6f, 10f, 8f, 5f, 8f);
        CombatStatSnapshot defender = new CombatStatSnapshot(
            5f, 5f, 5f, 5f, 5f, 8f, 5f);
        CombatArmorSnapshot plate = new CombatArmorSnapshot(
            "armor:role-test",
            CombatBodyPart.Torso,
            CombatArmorLayer.Plate,
            CombatEquipmentQuality.Normal,
            1f,
            24f,
            22f,
            14f);

        RecordingEnvironmentExposureCommand misfireExposure = new();
        CombatAttackResult misfire = new CombatResolutionService(
            new SequenceRandom(0f),
            evolution: null,
            overclock: null,
            environmentStatus: null,
            environmentalField: NoEnvironmentalFieldQuery.Instance,
            characters: null,
            environmentExposure: misfireExposure,
            itemCatalog: EditorItemCatalogFactory.CreateDefinitions()).Resolve(new CombatAttackRequest(
                "gunpowder:worn",
                "character:combat-role:gunner",
                "combat-role:target",
                attacker,
                defender,
                wornGun,
                7,
                CombatFireMode.Aimed,
                default,
                defenderArmor: new[] { plate }));
        if (!wornGun.GunpowderWeapon
            || wornGun.MisfireChance <= 0f
            || wornGun.SmokeExposure <= 0f
            || !misfire.Executed
            || misfire.Hit
            || string.IsNullOrWhiteSpace(misfire.FailureReason)
            || misfire.Suppression > 0f
            || !Mathf.Approximately(
                misfire.SmokeExposure,
                wornGun.SmokeExposure)
            || misfireExposure.CallCount != 1
            || !misfireExposure.CharacterId.Equals(
                new CharacterId("character:combat-role:gunner"))
            || !Mathf.Approximately(
                misfireExposure.Amount,
                wornGun.SmokeExposure))
        {
            return false;
        }

        RecordingEnvironmentExposureCommand hitExposure = new();
        CombatResolutionService resolution = new CombatResolutionService(
            new SequenceRandom(0f, 0.99f, 0.2f),
            evolution: null,
            overclock: null,
            environmentStatus: null,
            environmentalField: NoEnvironmentalFieldQuery.Instance,
            characters: null,
            environmentExposure: hitExposure,
            itemCatalog: EditorItemCatalogFactory.CreateDefinitions());
        CombatAttackResult gunHit = resolution.Resolve(new CombatAttackRequest(
            "gunpowder:hit",
            "character:combat-role:gunner",
            "combat-role:target",
            attacker,
            defender,
            reliableGun,
            7,
            CombatFireMode.Aimed,
            default,
            defenderArmor: new[] { plate }));
        if (!gunHit.Executed
            || !gunHit.Hit
            || gunHit.AppliedDamage <= 0f
            || !Mathf.Approximately(
                gunHit.SmokeExposure,
                reliableGun.SmokeExposure)
            || hitExposure.CallCount != 1
            || !hitExposure.CharacterId.Equals(
                new CharacterId("character:combat-role:gunner"))
            || !Mathf.Approximately(
                hitExposure.Amount,
                reliableGun.SmokeExposure)
            || !reliableGun.RequiresAmmo
            || string.IsNullOrWhiteSpace(reliableGun.AmmunitionItemId)
            || reliableGun.LoadedAmmo != 1)
        {
            return false;
        }

        RecordingEnvironmentExposureCommand missExposure = new();
        CombatAttackResult gunMiss = new CombatResolutionService(
            new SequenceRandom(1f),
            evolution: null,
            overclock: null,
            environmentStatus: null,
            environmentalField: NoEnvironmentalFieldQuery.Instance,
            characters: null,
            environmentExposure: missExposure,
            itemCatalog: EditorItemCatalogFactory.CreateDefinitions()).Resolve(new CombatAttackRequest(
                "gunpowder:miss",
                "character:combat-role:gunner",
                "combat-role:target",
                attacker,
                defender,
                reliableGun,
                7,
                CombatFireMode.Aimed,
                default));
        if (!gunMiss.Executed
            || gunMiss.Hit
            || !Mathf.Approximately(
                gunMiss.SmokeExposure,
                reliableGun.SmokeExposure)
            || missExposure.CallCount != 1
            || !missExposure.CharacterId.Equals(
                new CharacterId("character:combat-role:gunner"))
            || !Mathf.Approximately(
                missExposure.Amount,
                reliableGun.SmokeExposure))
        {
            return false;
        }

        CombatAttackPreview bowPreview = PreviewAgainstPlate(
            bow,
            attacker,
            defender,
            plate);
        CombatAttackPreview crossbowPreview = PreviewAgainstPlate(
            crossbow,
            attacker,
            defender,
            plate);
        CombatAttackPreview gunPreview = PreviewAgainstPlate(
            reliableGun,
            attacker,
            defender,
            plate);
        float bowReload = resolution.CalculateReloadTime(attacker, bow);
        float crossbowReload = resolution.CalculateReloadTime(attacker, crossbow);
        float gunReload = resolution.CalculateReloadTime(attacker, reliableGun);
        float bowInterval = resolution.CalculateAttackInterval(
            attacker,
            bow,
            CombatFireMode.Aimed);
        float crossbowInterval = resolution.CalculateAttackInterval(
            attacker,
            crossbow,
            CombatFireMode.Aimed);
        float gunInterval = resolution.CalculateAttackInterval(
            attacker,
            reliableGun,
            CombatFireMode.Aimed);

        return bowPreview.Valid
            && crossbowPreview.Valid
            && gunPreview.Valid
            && bowReload < crossbowReload
            && crossbowReload < gunReload
            && bowInterval < crossbowInterval
            && crossbowInterval < gunInterval
            && bowPreview.HitChance > gunPreview.HitChance
            && crossbowPreview.HitChance > gunPreview.HitChance
            && crossbowPreview.DamageOnHit > bowPreview.DamageOnHit
            && gunPreview.DamageOnHit > crossbowPreview.DamageOnHit
            && reliableGun.Verb.penetration > crossbow.Verb.penetration
            && crossbow.Verb.penetration > bow.Verb.penetration
            && !bow.GunpowderWeapon
            && !crossbow.GunpowderWeapon
            && bow.MisfireChance <= 0f
            && crossbow.MisfireChance <= 0f;
    }

    private static CombatAttackPreview PreviewAgainstPlate(
        CombatWeaponSnapshot weapon,
        CombatStatSnapshot attacker,
        CombatStatSnapshot defender,
        CombatArmorSnapshot plate)
    {
        CombatResolutionService resolution = new CombatResolutionService(
            new SequenceRandom(0.5f),
            evolution: null,
            overclock: null,
            environmentStatus: null,
            environmentalField: NoEnvironmentalFieldQuery.Instance,
            characters: null,
            environmentExposure:
                NoOpCharacterEnvironmentExposureCommand.Instance,
            itemCatalog: EditorItemCatalogFactory.CreateDefinitions());
        return resolution.Preview(new CombatAttackRequest(
            $"role-preview:{weapon.DefinitionId}",
            "combat-role:attacker",
            "combat-role:defender",
            attacker,
            defender,
            weapon,
            7,
            CombatFireMode.Aimed,
            default,
            defenderArmor: new[] { plate }));
    }

    private static bool VerifyV21SpecialAmmunitionEffects()
    {
        CombatStatSnapshot attacker = new(8f, 12f, 5f, 5f, 7f, 6f, 8f);
        CombatStatSnapshot defender = new(7f, 7f, 4f, 5f, 6f, 8f, 5f);
        CombatArmorSnapshot plate = new(
            "armor:test-plate",
            CombatBodyPart.Torso,
            CombatArmorLayer.Plate,
            CombatEquipmentQuality.Normal,
            1f,
            30f,
            26f,
            18f);

        CombatAttackPreview normal = PreviewAmmo(
            "ammo:paper-cartridge",
            4,
            attacker,
            defender,
            plate);
        CombatAttackPreview armorPiercing = PreviewAmmo(
            "ammo:armor-piercing-cartridge",
            4,
            attacker,
            defender,
            plate);
        CombatAttackPreview scatterNear = PreviewAmmo(
            "ammo:scatter-cartridge",
            3,
            attacker,
            defender,
            default);
        CombatAttackPreview scatterLong = PreviewAmmo(
            "ammo:scatter-cartridge",
            12,
            attacker,
            defender,
            default);

        RecordingEnvironmentExposureCommand exposure = new();
        CombatAttackResult incendiary = ResolveAmmo(
            "ammo:incendiary-arrow",
            4,
            attacker,
            defender,
            exposure);
        CombatAttackResult tranquilizer = ResolveAmmo(
            "ammo:tranquilizer-dart",
            4,
            attacker,
            defender,
            exposure);
        CombatAttackResult smoke = ResolveAmmo(
            "ammo:smoke-cartridge",
            4,
            attacker,
            defender,
            exposure);
        CombatAttackResult mana = ResolveAmmo(
            "ammo:mana-disruptor-bolt",
            4,
            attacker,
            defender,
            exposure);
        CombatAttackResult construct = new CombatResolutionService(
            new SequenceRandom(0f, 0.99f, 0.2f),
            evolution: null,
            overclock: null,
            environmentStatus: null,
            environmentalField: NoEnvironmentalFieldQuery.Instance,
            characters: null,
            environmentExposure: exposure,
            itemCatalog: EditorItemCatalogFactory.CreateDefinitions()).Resolve(new CombatAttackRequest(
                "ammo:blacksteel",
                "ammo:attacker",
                "ammo:construct",
                attacker,
                defender,
                CreateAmmoWeapon("ammo:blacksteel-bolt"),
                4,
                CombatFireMode.Aimed,
                default,
                defenderMeleeLocked: true,
                defenderConstruct: true));

        return normal.Valid
            && armorPiercing.Valid
            && armorPiercing.DamageOnHit > normal.DamageOnHit
            && scatterNear.DamageOnHit > scatterLong.DamageOnHit
            && (incendiary.SpecialEffects & CombatSpecialEffectFlags.Burning) != 0
            && incendiary.StatusPotency > 0f
            && (tranquilizer.SpecialEffects
                & CombatSpecialEffectFlags.Tranquilized) != 0
            && tranquilizer.Nonlethal
            && (smoke.SpecialEffects & CombatSpecialEffectFlags.SmokeScreen) != 0
            && smoke.TargetAirborneExposure > 0f
            && exposure.CallCount > 0
            && (mana.SpecialEffects & CombatSpecialEffectFlags.ManaBlocked) != 0
            && (construct.SpecialEffects
                & CombatSpecialEffectFlags.ConstructPiercing) != 0
            && construct.Hit;
    }

    private static bool VerifyV21RoleEquipmentEffects()
    {
        CombatStatSnapshot attacker = new(9f, 12f, 5f, 6f, 9f, 7f, 9f);
        CombatStatSnapshot defender = new(7f, 7f, 4f, 5f, 6f, 8f, 5f);
        CombatWeaponSnapshot repeating = CreateRoleWeapon(
            "weapon:repeating-crossbow",
            CombatEquipmentRoleFlags.RepeatingBurst,
            "ammo:bolt-steel",
            loadedAmmo: 5);
        CombatResolutionService previewService = new(
            new SequenceRandom(0.5f),
            evolution: null,
            overclock: null,
            environmentStatus: null,
            environmentalField: NoEnvironmentalFieldQuery.Instance,
            characters: null,
            environmentExposure: NoOpCharacterEnvironmentExposureCommand.Instance,
            itemCatalog: EditorItemCatalogFactory.CreateDefinitions());
        CombatAttackPreview aimed = previewService.Preview(new CombatAttackRequest(
            "role:repeating:aimed",
            "role:attacker",
            "role:defender",
            attacker,
            defender,
            repeating,
            4,
            CombatFireMode.Aimed,
            default));
        CombatAttackPreview rapid = previewService.Preview(new CombatAttackRequest(
            "role:repeating:rapid",
            "role:attacker",
            "role:defender",
            attacker,
            defender,
            repeating,
            4,
            CombatFireMode.Rapid,
            default));

        CombatWeaponSnapshot pollaxe = CreateRoleWeapon(
            "weapon:pollaxe",
            CombatEquipmentRoleFlags.ArmorBreaker
                | CombatEquipmentRoleFlags.PullOnHit,
            string.Empty,
            loadedAmmo: 0,
            ranged: false);
        CombatArmorSnapshot plate = new(
            "armor-instance:plate",
            CombatBodyPart.Torso,
            CombatArmorLayer.Plate,
            CombatEquipmentQuality.Normal,
            1f,
            28f,
            26f,
            20f);
        CombatAttackResult poleHit = new CombatResolutionService(
            new SequenceRandom(0f, 0.99f, 0.2f),
            evolution: null,
            overclock: null,
            environmentStatus: null,
            environmentalField: NoEnvironmentalFieldQuery.Instance,
            characters: null,
            environmentExposure: NoOpCharacterEnvironmentExposureCommand.Instance,
            itemCatalog: EditorItemCatalogFactory.CreateDefinitions())
            .Resolve(new CombatAttackRequest(
                "role:pollaxe",
                "role:attacker",
                "role:defender",
                attacker,
                defender,
                pollaxe,
                1,
                CombatFireMode.Aimed,
                default,
                defenderMeleeLocked: true,
                defenderArmor: new[] { plate }));

        CombatShieldSnapshot manaBuckler = new(
            "shield-instance:mana",
            CombatEquipmentQuality.Normal,
            1f,
            0.34f,
            0f,
            14f,
            24f,
            18f,
            definitionId: "shield:mana-buckler",
            roleFlags: CombatEquipmentRoleFlags.SpellBlock);
        CombatAttackPreview manaBlock = previewService.Preview(new CombatAttackRequest(
            "role:mana-block",
            "role:attacker",
            "role:defender",
            attacker,
            defender,
            CreateRoleWeapon(
                "weapon:test-rune-projectile",
                CombatEquipmentRoleFlags.None,
                "ammo:rune-cartridge",
                loadedAmmo: 1),
            4,
            CombatFireMode.Aimed,
            default,
            defenderShield: manaBuckler));

        return aimed.Valid
            && rapid.Valid
            && rapid.DamageOnHit > aimed.DamageOnHit
            && CombatEquipmentRoleRules.GetAmmunitionPerAttack(
                repeating,
                CombatFireMode.Rapid) == 3
            && poleHit.Hit
            && poleHit.ForcedMovement == -1
            && poleHit.ArmorDurabilityDamage > 0f
            && manaBlock.Valid
            && manaBlock.ShieldBlockChance >= 0.849f
            && CombatEquipmentRoleRules.For("armor:powder-cuirass")
                == CombatEquipmentRoleFlags.BlastAndSmokeProtection
            && CombatEquipmentRoleRules.For("shield:pavise")
                == CombatEquipmentRoleFlags.DeployableCover;
    }

    private static bool VerifySoRoleComposition()
    {
        VerifyLegacyEquipmentRoleMetadata();

        CombatWeaponSO pollaxe = null;
        CombatWeaponSO poweredGauntlet = null;
        CombatWeaponSO runeBlade = null;
        try
        {
            pollaxe = CloneEquipmentWithId<CombatWeaponSO>(
                "Assets/Resources/SO/Combat/Equipment/W30_Pollaxe.asset",
                "weapon:so-role-composition-pollaxe");
            poweredGauntlet = CloneEquipmentWithId<CombatWeaponSO>(
                "Assets/Resources/SO/Combat/Equipment/W27_PoweredStrikingGauntlet.asset",
                "weapon:so-role-composition-powered-gauntlet");
            runeBlade = CloneEquipmentWithId<CombatWeaponSO>(
                "Assets/Resources/SO/Combat/Equipment/W20_RuneBlade.asset",
                "weapon:so-role-composition-rune-blade");

            VerifyClonedPollaxeCombatOutcome(pollaxe);
            VerifyClonedPoweredWeapon(poweredGauntlet);
            VerifyClonedArcaneWeapon(runeBlade);
            return true;
        }
        finally
        {
            if (pollaxe != null)
                UnityEngine.Object.DestroyImmediate(pollaxe);
            if (poweredGauntlet != null)
                UnityEngine.Object.DestroyImmediate(poweredGauntlet);
            if (runeBlade != null)
                UnityEngine.Object.DestroyImmediate(runeBlade);
        }
    }

    private static void VerifyLegacyEquipmentRoleMetadata()
    {
        (string path, string definitionId)[] cases =
        {
            ("Assets/Resources/SO/Combat/Equipment/W22_RepeatingCrossbow.asset", "weapon:repeating-crossbow"),
            ("Assets/Resources/SO/Combat/Equipment/W26_Shotgun.asset", "weapon:shotgun"),
            ("Assets/Resources/SO/Combat/Equipment/W30_Pollaxe.asset", "weapon:pollaxe"),
            ("Assets/Resources/SO/Combat/Equipment/W28_BlacksteelPoleaxe.asset", "weapon:blacksteel-poleaxe"),
            ("Assets/Resources/SO/Combat/Equipment/W27_PoweredStrikingGauntlet.asset", "weapon:powered-striking-gauntlet"),
            ("Assets/Resources/SO/Combat/Equipment/A15_PoweredHarness.asset", "armor:powered-harness"),
            ("Assets/Resources/SO/Combat/Equipment/S06_PoweredShield.asset", "shield:powered"),
            ("Assets/Resources/SO/Combat/Equipment/A19_PowderCuirass.asset", "armor:powder-cuirass"),
            ("Assets/Resources/SO/Combat/Equipment/S08_ManaBuckler.asset", "shield:mana-buckler"),
            ("Assets/Resources/SO/Combat/Equipment/S09_Pavise.asset", "shield:pavise"),
            ("Assets/Resources/SO/Combat/Equipment/W20_RuneBlade.asset", "weapon:rune-blade"),
            ("Assets/Resources/SO/Combat/Equipment/W31_RuneBow.asset", "weapon:rune-bow"),
            ("Assets/Resources/SO/Combat/Equipment/W21_ManaLance.asset", "weapon:mana-lance")
        };

        foreach ((string path, string definitionId) in cases)
        {
            CombatEquipmentDefinitionSO definition =
                AssetDatabase.LoadAssetAtPath<CombatEquipmentDefinitionSO>(path);
            RequireSoRole(
                definition != null
                && string.Equals(
                    definition.EquipmentId,
                    definitionId,
                    StringComparison.Ordinal),
                $"Missing legacy combat equipment definition '{definitionId}'.");
            RequireSoRole(
                definition.RoleFlags == CombatEquipmentRoleRules.For(definitionId),
                $"Authored role metadata drifted for '{definitionId}'.");
            RequireSoRole(
                Mathf.Approximately(
                    definition.ArcaneManaCost,
                    CharacterArcaneWeaponRules.GetManaCost(definitionId)),
                $"Authored arcane mana cost drifted for '{definitionId}'.");
        }
    }

    private static void VerifyClonedPollaxeCombatOutcome(CombatWeaponSO clone)
    {
        CombatWeaponSO original = AssetDatabase.LoadAssetAtPath<CombatWeaponSO>(
            "Assets/Resources/SO/Combat/Equipment/W30_Pollaxe.asset");
        RequireSoRole(original != null, "Authored pollaxe is unavailable.");
        RequireSoRole(
            CombatEquipmentRoleRules.For(clone.EquipmentId)
                == CombatEquipmentRoleFlags.None,
            "New pollaxe fixture ID unexpectedly entered the legacy ID mapping.");

        CombatWeaponSnapshot originalSnapshot = original.CreateSnapshot(null);
        CombatWeaponSnapshot cloneSnapshot = clone.CreateSnapshot(null);
        RequireSoRole(
            cloneSnapshot.RoleFlags
                == (CombatEquipmentRoleFlags.ArmorBreaker
                    | CombatEquipmentRoleFlags.PullOnHit),
            "Cloned pollaxe did not project its authored role flags.");

        CombatStatSnapshot attacker = new(9f, 12f, 5f, 6f, 9f, 7f, 9f);
        CombatStatSnapshot defender = new(7f, 7f, 4f, 5f, 6f, 8f, 5f);
        CombatArmorSnapshot plate = new(
            "armor-instance:so-role-plate",
            CombatBodyPart.Torso,
            CombatArmorLayer.Plate,
            CombatEquipmentQuality.Normal,
            1f,
            28f,
            26f,
            20f);
        CombatAttackRequest originalRequest = new(
            "so-role:pollaxe:original",
            "so-role:attacker",
            "so-role:defender",
            attacker,
            defender,
            originalSnapshot,
            1,
            CombatFireMode.Aimed,
            default,
            defenderMeleeLocked: true,
            defenderArmor: new[] { plate });
        CombatAttackRequest cloneRequest = new(
            "so-role:pollaxe:clone",
            "so-role:attacker",
            "so-role:defender",
            attacker,
            defender,
            cloneSnapshot,
            1,
            CombatFireMode.Aimed,
            default,
            defenderMeleeLocked: true,
            defenderArmor: new[] { plate });

        CombatResolutionService previewService = CreateSoRoleResolution(
            new SequenceRandom(0.5f));
        CombatAttackPreview originalPreview = previewService.Preview(originalRequest);
        CombatAttackPreview clonePreview = previewService.Preview(cloneRequest);
        RequireSoRole(
            originalPreview.Valid
            && clonePreview.Valid
            && Mathf.Approximately(
                originalPreview.HitChance,
                clonePreview.HitChance)
            && Mathf.Approximately(
                originalPreview.DamageOnHit,
                clonePreview.DamageOnHit)
            && Mathf.Approximately(
                originalPreview.ExpectedDamage,
                clonePreview.ExpectedDamage),
            "New-ID pollaxe preview diverged from the authored pollaxe.");

        CombatAttackResult originalResult = CreateSoRoleResolution(
                new SequenceRandom(0f, 0.99f, 0.2f))
            .Resolve(originalRequest);
        CombatAttackResult cloneResult = CreateSoRoleResolution(
                new SequenceRandom(0f, 0.99f, 0.2f))
            .Resolve(cloneRequest);
        RequireSoRole(
            originalResult.Executed
            && cloneResult.Executed
            && originalResult.Hit
            && cloneResult.Hit
            && originalResult.ForcedMovement == -1
            && cloneResult.ForcedMovement == originalResult.ForcedMovement
            && originalResult.ArmorDurabilityDamage > 0f
            && Mathf.Approximately(
                cloneResult.ArmorDurabilityDamage,
                originalResult.ArmorDurabilityDamage)
            && Mathf.Approximately(
                cloneResult.AppliedDamage,
                originalResult.AppliedDamage),
            "New-ID pollaxe execution did not preserve armor-break and pull outcomes.");
    }

    private static void VerifyClonedPoweredWeapon(CombatWeaponSO clone)
    {
        RequireSoRole(
            CombatEquipmentRoleRules.For(clone.EquipmentId)
                == CombatEquipmentRoleFlags.None,
            "New powered-weapon fixture ID unexpectedly entered the legacy ID mapping.");
        CombatEquipmentInstance chargedInstance = new()
        {
            instanceId = "instance:so-role-powered:charged",
            definitionId = clone.EquipmentId,
            powerCharge = 100f
        };
        CombatEquipmentInstance depletedInstance = new()
        {
            instanceId = "instance:so-role-powered:depleted",
            definitionId = clone.EquipmentId,
            powerCharge = 0f
        };
        CombatWeaponSnapshot charged = clone.CreateSnapshot(chargedInstance);
        CombatWeaponSnapshot depleted = clone.CreateSnapshot(depletedInstance);
        float chargedMultiplier = CombatEquipmentRoleRules
            .GetPowerPerformanceMultiplier(clone.RoleFlags, 100f);
        float depletedMultiplier = CombatEquipmentRoleRules
            .GetPowerPerformanceMultiplier(clone.RoleFlags, 0f);
        RequireSoRole(
            charged.RoleFlags
                == (CombatEquipmentRoleFlags.Powered
                    | CombatEquipmentRoleFlags.ArmorBreaker)
            && depleted.RoleFlags == CombatEquipmentRoleFlags.None
            && Mathf.Approximately(chargedMultiplier, 1.15f)
            && Mathf.Approximately(depletedMultiplier, 0.75f)
            && Mathf.Approximately(
                charged.MaterialDamageMultiplier,
                clone.BaseStatMultiplier * chargedMultiplier)
            && Mathf.Approximately(
                depleted.MaterialDamageMultiplier,
                clone.BaseStatMultiplier * depletedMultiplier),
            "Powered weapon snapshot did not preserve charge-state flags or multipliers.");

        CombatStatSnapshot attacker = new(9f, 9f, 5f, 6f, 9f, 7f, 9f);
        CombatStatSnapshot defender = new(7f, 7f, 4f, 5f, 6f, 8f, 5f);
        CombatAttackPreview chargedPreview = CreateSoRoleResolution(
                new SequenceRandom(0.5f))
            .Preview(new CombatAttackRequest(
                "so-role:powered:charged",
                "so-role:attacker",
                "so-role:defender",
                attacker,
                defender,
                charged,
                1,
                CombatFireMode.Aimed,
                default));
        CombatAttackPreview depletedPreview = CreateSoRoleResolution(
                new SequenceRandom(0.5f))
            .Preview(new CombatAttackRequest(
                "so-role:powered:depleted",
                "so-role:attacker",
                "so-role:defender",
                attacker,
                defender,
                depleted,
                1,
                CombatFireMode.Aimed,
                default));
        RequireSoRole(
            chargedPreview.Valid
            && depletedPreview.Valid
            && chargedPreview.DamageOnHit > depletedPreview.DamageOnHit,
            "Combat preview did not consume the powered snapshot multiplier.");
    }

    private static void VerifyClonedArcaneWeapon(CombatWeaponSO clone)
    {
        bool rejectedNan = false;
        bool rejectedNegative = false;
        try
        {
            clone.ConfigureCombatRoles(clone.RoleFlags, float.NaN);
        }
        catch (ArgumentOutOfRangeException)
        {
            rejectedNan = true;
        }
        try
        {
            clone.ConfigureCombatRoles(clone.RoleFlags, -1f);
        }
        catch (ArgumentOutOfRangeException)
        {
            rejectedNegative = true;
        }
        RequireSoRole(
            rejectedNan && rejectedNegative,
            "Malformed authored arcane mana costs were accepted.");

        const float customManaCost = 17.5f;
        clone.ConfigureCombatRoles(clone.RoleFlags, customManaCost);
        CombatWeaponSnapshot arcane = clone.CreateSnapshot(null);
        RequireSoRole(
            !CharacterArcaneWeaponRules.IsArcane(clone.EquipmentId)
            && CharacterArcaneWeaponRules.GetManaCost(clone.EquipmentId) == 0f,
            "New rune-weapon fixture ID unexpectedly entered the legacy ID mapping.");
        RequireSoRole(
            CharacterArcaneWeaponRules.IsArcane(arcane)
            && Mathf.Approximately(
                CharacterArcaneWeaponRules.GetManaCost(arcane),
                customManaCost),
            "New-ID rune snapshot did not preserve its authored custom mana cost.");

        clone.ConfigureCombatRoles(clone.RoleFlags, 0f);
        CombatWeaponSnapshot nonArcane = clone.CreateSnapshot(null);
        CombatStatSnapshot arcaneAttacker = new(
            9f,
            9f,
            5f,
            6f,
            9f,
            7f,
            9f,
            arcanePowerMultiplier: 1.6f,
            hasArcanePowerMultiplier: true);
        CombatStatSnapshot defender = new(7f, 7f, 4f, 5f, 6f, 8f, 5f);
        CombatAttackPreview arcanePreview = CreateSoRoleResolution(
                new SequenceRandom(0.5f))
            .Preview(new CombatAttackRequest(
                "so-role:rune:arcane",
                "so-role:attacker",
                "so-role:defender",
                arcaneAttacker,
                defender,
                arcane,
                1,
                CombatFireMode.Aimed,
                default));
        CombatAttackPreview nonArcanePreview = CreateSoRoleResolution(
                new SequenceRandom(0.5f))
            .Preview(new CombatAttackRequest(
                "so-role:rune:plain",
                "so-role:attacker",
                "so-role:defender",
                arcaneAttacker,
                defender,
                nonArcane,
                1,
                CombatFireMode.Aimed,
                default));
        RequireSoRole(
            arcanePreview.Valid
            && nonArcanePreview.Valid
            && arcanePreview.DamageOnHit > nonArcanePreview.DamageOnHit
            && !CharacterArcaneWeaponRules.IsArcane(nonArcane),
            "Combat preview did not consume snapshot arcane classification.");
    }

    private static CombatResolutionService CreateSoRoleResolution(
        ICombatRandomSource random) => new(
        random,
        evolution: null,
        overclock: null,
        environmentStatus: null,
        environmentalField: NoEnvironmentalFieldQuery.Instance,
        characters: null,
        environmentExposure: NoOpCharacterEnvironmentExposureCommand.Instance,
        itemCatalog: EditorItemCatalogFactory.CreateDefinitions());

    private static T CloneEquipmentWithId<T>(string assetPath, string definitionId)
        where T : CombatEquipmentDefinitionSO
    {
        T source = AssetDatabase.LoadAssetAtPath<T>(assetPath);
        RequireSoRole(source != null, $"Missing combat equipment fixture '{assetPath}'.");
        T clone = UnityEngine.Object.Instantiate(source);
        clone.name = source.name + "_SoRoleCompositionClone";
        SerializedObject serialized = new(clone);
        SerializedProperty id = serialized.FindProperty("equipmentId");
        RequireSoRole(id != null, "Combat equipment ID serialized field is unavailable.");
        id.stringValue = definitionId;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        RequireSoRole(
            string.Equals(clone.EquipmentId, definitionId, StringComparison.Ordinal),
            "Cloned combat equipment did not receive its new authored ID.");
        return clone;
    }

    private static void RequireSoRole(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static CombatWeaponSnapshot CreateRoleWeapon(
        string definitionId,
        CombatEquipmentRoleFlags roles,
        string ammunitionItemId,
        int loadedAmmo,
        bool ranged = true)
    {
        CombatAttackVerb verb = ranged
            ? new ProjectileVerb
            {
                attackTime = 1f,
                baseDamage = 16f,
                penetration = 14f,
                damageType = CombatDamageType.Pierce,
                projectileSpeed = 18f,
                tracking = 0.05f
            }
            : new MeleeStrikeVerb
            {
                attackTime = 1.25f,
                baseDamage = 22f,
                penetration = 20f,
                damageType = CombatDamageType.Blunt,
                tracking = 0.05f
            };
        return new CombatWeaponSnapshot(
            definitionId,
            $"instance:{definitionId}",
            verb.Kind,
            verb,
            new[]
            {
                new CombatRangeProfile
                {
                    band = ranged ? CombatRangeBand.Near : CombatRangeBand.Contact,
                    accuracyMultiplier = 1f,
                    damageMultiplier = 1f
                }
            },
            ranged ? 8 : 1,
            CombatEquipmentQuality.Normal,
            ammunitionItemId,
            ranged ? Mathf.Max(1, loadedAmmo) : 0,
            loadedAmmo,
            1f,
            true,
            true,
            true,
            roleFlags: roles);
    }

    private static CombatAttackPreview PreviewAmmo(
        string ammunitionItemId,
        int distance,
        CombatStatSnapshot attacker,
        CombatStatSnapshot defender,
        CombatArmorSnapshot armor)
    {
        CombatResolutionService service = new(
            new SequenceRandom(0.5f),
            evolution: null,
            overclock: null,
            environmentStatus: null,
            environmentalField: NoEnvironmentalFieldQuery.Instance,
            characters: null,
            environmentExposure: NoOpCharacterEnvironmentExposureCommand.Instance,
            itemCatalog: EditorItemCatalogFactory.CreateDefinitions());
        return service.Preview(new CombatAttackRequest(
            $"preview:{ammunitionItemId}:{distance}",
            "ammo:attacker",
            "ammo:defender",
            attacker,
            defender,
            CreateAmmoWeapon(ammunitionItemId),
            distance,
            CombatFireMode.Aimed,
            default,
            defenderMeleeLocked: true,
            defenderArmor: !string.IsNullOrWhiteSpace(armor.InstanceId)
                ? new[] { armor }
                : null));
    }

    private static CombatAttackResult ResolveAmmo(
        string ammunitionItemId,
        int distance,
        CombatStatSnapshot attacker,
        CombatStatSnapshot defender,
        ICharacterEnvironmentExposureCommand exposure)
    {
        return new CombatResolutionService(
            new SequenceRandom(0f, 0.99f, 0.2f),
            evolution: null,
            overclock: null,
            environmentStatus: null,
            environmentalField: NoEnvironmentalFieldQuery.Instance,
            characters: null,
            environmentExposure: exposure,
            itemCatalog: EditorItemCatalogFactory.CreateDefinitions()).Resolve(new CombatAttackRequest(
                $"resolve:{ammunitionItemId}",
                "ammo:attacker",
                "ammo:defender",
                attacker,
                defender,
                CreateAmmoWeapon(ammunitionItemId),
                distance,
                CombatFireMode.Aimed,
                default,
                defenderMeleeLocked: true));
    }

    private static CombatWeaponSnapshot CreateAmmoWeapon(string ammunitionItemId)
    {
        return new CombatWeaponSnapshot(
            "weapon:test-ammunition",
            "weapon-instance:test-ammunition",
            CombatEquipmentKind.RangedWeapon,
            new ProjectileVerb
            {
                attackTime = 1f,
                baseDamage = 22f,
                penetration = 12f,
                damageType = CombatDamageType.Pierce,
                projectileSpeed = 18f,
                tracking = 0.05f
            },
            new[]
            {
                new CombatRangeProfile
                {
                    band = CombatRangeBand.Near,
                    accuracyMultiplier = 1f,
                    damageMultiplier = 1f
                },
                new CombatRangeProfile
                {
                    band = CombatRangeBand.Medium,
                    accuracyMultiplier = 1f,
                    damageMultiplier = 1f
                },
                new CombatRangeProfile
                {
                    band = CombatRangeBand.Long,
                    accuracyMultiplier = 0.8f,
                    damageMultiplier = 0.8f
                }
            },
            20,
            CombatEquipmentQuality.Normal,
            ammunitionItemId,
            1,
            1,
            2f,
            true,
            true,
            true);
    }

    private static CombatWeaponSnapshot CreateAuthoredWeaponSnapshot(
        string definitionId,
        string characterId,
        float durabilityRatio)
    {
        IGameContentCatalog gameContent = new ResourceGameContentCatalog(
            new UnityGameContentRootLoader());
        WorldItemRepository repository = new WorldItemRepository(
            new GuidPersistentIdGenerator(),
            new DungeonRuntimeAggregateRootStore());
        CombatEquipmentRuntime equipment = CombatEquipmentEditorTestFactory.Create(
            new ResourceCombatEquipmentCatalog(gameContent),
            repository,
            new CharacterCarryInventoryRegistry(),
            researchProvider: EditorAllResearchRuntimeProvider.Instance,
            moduleCatalog: new ResourceEquipmentModuleCatalog(gameContent),
            materialCatalog: new ResourceEconomyContentCatalog(gameContent),
            evolutionModules: EmptyEvolutionModuleRegistry.Instance,
            itemStackRuntime: UnavailableEquipmentPhysicalItemGateway.Instance,
            calendar: new EditorFixedGameCalendar(137, 9));
        CombatEquipmentInstance instance = equipment.CreateInstance(
            definitionId,
            CombatEquipmentQuality.Normal);
        repository.EquipmentInstances[instance.instanceId].loadedAmmunition =
            new LoadedAmmunitionBatch
            {
                ammunitionItemId = "ammo:arrow-steel",
                remaining = 1
            };
        repository.EquipmentInstances[instance.instanceId].durabilityRatio =
            Mathf.Clamp01(durabilityRatio);
        string assignFailure = string.Empty;
        string activeFailure = string.Empty;
        if (!equipment.TryAssignToCharacter(
                characterId,
                instance.instanceId,
                out assignFailure)
            || !equipment.TrySetActiveWeapon(
                characterId,
                instance.instanceId,
                out activeFailure)
            || !equipment.TryGetActiveWeapon(
                characterId,
                out CombatWeaponSnapshot weapon))
        {
            throw new InvalidOperationException(
                $"Could not project authored weapon '{definitionId}': "
                + $"assign={assignFailure}; active={activeFailure}");
        }

        return weapon;
    }

    private static bool VerifyEquipmentRuntime()
    {
        ResourceCombatEquipmentCatalog catalog = new ResourceCombatEquipmentCatalog(new ResourceGameContentCatalog(new UnityGameContentRootLoader()));
        if (!catalog.TryGet("weapon:shortbow", out _)
            || !catalog.TryGet("armor:cloth-hood", out _)
            || !catalog.TryGet("shield:wood", out _))
        {
            return false;
        }

        WorldItemRepository itemRepository =
            new WorldItemRepository(
                new GuidPersistentIdGenerator(),
                new DungeonRuntimeAggregateRootStore());
        CombatEquipmentRuntime runtime = CombatEquipmentEditorTestFactory.Create(
            catalog,
            itemRepository,
            new CharacterCarryInventoryRegistry(),
            researchProvider: EditorAllResearchRuntimeProvider.Instance, materialCatalog: EmptyResourceEconomyContentCatalog.Instance, evolutionModules: EmptyEvolutionModuleRegistry.Instance, moduleCatalog: EmptyEquipmentModuleCatalog.Instance, itemStackRuntime: UnavailableEquipmentPhysicalItemGateway.Instance, calendar: new EditorFixedGameCalendar(137, 9));
        CombatEquipmentInstance bow = runtime.CreateInstance("weapon:shortbow", CombatEquipmentQuality.Good);
        CombatEquipmentInstance hood = runtime.CreateInstance("armor:cloth-hood", CombatEquipmentQuality.Normal);
        CombatEquipmentInstance cap = runtime.CreateInstance("armor:leather-cap", CombatEquipmentQuality.Normal);
        CombatEquipmentInstance shield = runtime.CreateInstance("shield:wood", CombatEquipmentQuality.Normal);
        CombatEquipmentInstance sword = runtime.CreateInstance("weapon:longsword", CombatEquipmentQuality.Normal);
        if (!runtime.TryAssignToCharacter("worker:1", bow.instanceId, out _)
            || !runtime.TryAssignToCharacter("worker:1", hood.instanceId, out _)
            || runtime.TryAssignToCharacter("worker:1", cap.instanceId, out _)
            || runtime.TryAssignToCharacter("worker:1", shield.instanceId, out _)
            || !runtime.TryAssignToCharacter("worker:1", sword.instanceId, out _)
            || !runtime.TrySetActiveWeapon("worker:1", sword.instanceId, out _)
            || !runtime.TryAssignToCharacter("worker:1", shield.instanceId, out _)
            || runtime.TrySetActiveWeapon("worker:1", bow.instanceId, out _)
            || !VerifyPhysicalAmmunitionReload(runtime, bow)
            || !VerifyLoadedAmmunitionIdentityAndMixing(runtime)
            || !runtime.GetShield("worker:1").IsValid)
        {
            return false;
        }

        if (!runtime.TryApplyDurabilityDamage(hood.instanceId, 50f)
            || runtime.TryRestoreDurability(bow.instanceId, 1f)
            || !runtime.TryRestoreDurability(hood.instanceId, 0.9f)
            || !runtime.TryGetInstance(hood.instanceId, out CombatEquipmentInstance restoredHood)
            || restoredHood.durabilityRatio < 0.899f)
        {
            return false;
        }

        CharacterCombatLoadoutState loadout = runtime.GetOrCreateLoadout("worker:2");
        CharacterCombatLoadoutProfile archer = loadout.profiles.FirstOrDefault(profile =>
            profile.profileId == CombatLoadoutPresetIds.Archer);
        if (archer == null
            || !archer.desiredWeaponDefinitionIds.Contains("weapon:shortbow")
            || !archer.desiredWeaponDefinitionIds.Contains("weapon:dagger")
            || !archer.desiredArmorDefinitionIds.Contains("armor:leather")
            || archer.desiredAmmo != 30)
        {
            return false;
        }

        DungeonCombatEquipmentSaveData save = runtime.Capture();
        CombatEquipmentRuntime restored = CombatEquipmentEditorTestFactory.Create(
            catalog,
            itemRepository,
            new CharacterCarryInventoryRegistry(),
            researchProvider: EditorAllResearchRuntimeProvider.Instance, materialCatalog: EmptyResourceEconomyContentCatalog.Instance, evolutionModules: EmptyEvolutionModuleRegistry.Instance, moduleCatalog: EmptyEquipmentModuleCatalog.Instance, itemStackRuntime: UnavailableEquipmentPhysicalItemGateway.Instance, calendar: new EditorFixedGameCalendar(137, 9));
        restored.PublishRestoreCandidate(
            restored.BuildRestoreCandidate(save));
        if (!restored.TryGetInstance(bow.instanceId, out CombatEquipmentInstance restoredBow)
            || restoredBow.quality != CombatEquipmentQuality.Good
            || restoredBow.loadedAmmo != 0
            || !restored.GetArmor("worker:1").Any()
            || !restored.GetShield("worker:1").IsValid)
        {
            return false;
        }

        return restored.TryGetInstance(
                bow.instanceId,
                out CombatEquipmentInstance savedBow)
            && savedBow.quality == CombatEquipmentQuality.Good;
    }

    private static bool VerifyAmmunitionConsumerAuthority()
    {
        ResourceGameContentCatalog content = new ResourceGameContentCatalog(
            new UnityGameContentRootLoader());
        ResourceCombatEquipmentCatalog equipmentCatalog =
            new ResourceCombatEquipmentCatalog(content);
        HashSet<ItemDefinitionId> consumedAmmunitionIds =
            new HashSet<ItemDefinitionId>();

        foreach (CombatWeaponSO weapon in equipmentCatalog.All.OfType<CombatWeaponSO>())
        {
            IReadOnlyList<ItemDefinitionId> compatibleIds =
                weapon.CompatibleAmmunitionItemIds;
            if (weapon.Verbs.Any(verb => verb?.ConsumesAmmo == true)
                && compatibleIds.Count == 0)
            {
                return false;
            }

            if (compatibleIds.Any(itemId => !itemId.IsValid)
                || compatibleIds.Distinct().Count() != compatibleIds.Count)
            {
                return false;
            }

            foreach (ItemDefinitionId itemId in compatibleIds)
            {
                consumedAmmunitionIds.Add(itemId);
            }
        }

        foreach (BuildingSO building in LoadAuthoredAssets<BuildingSO>())
        {
            DefenseFacilityData defense =
                building?.GetAbility<BuildingDefenseAbility>()?.settings;
            if (defense?.supplyKind != DefenseSupplyKind.Ammunition)
            {
                continue;
            }

            ItemDefinitionId supplyItemId =
                (ItemDefinitionId)defense.supplyItemId;
            if (!supplyItemId.IsValid
                || defense.supplyCapacity <= 0
                || defense.supplyPerActivation <= 0)
            {
                return false;
            }

            consumedAmmunitionIds.Add(supplyItemId);
        }

        ResourceItemDefinitionSO[] resourceAmmunition =
            LoadAuthoredAssets<ResourceItemDefinitionSO>()
            .Where(item => item != null
                && item.Kind == ResourceItemKind.Ammunition)
            .ToArray();
        if (resourceAmmunition.Length == 0
            || resourceAmmunition.Any(item =>
                !consumedAmmunitionIds.Contains(
                    (ItemDefinitionId)item.ItemId)))
        {
            return false;
        }

        string[] bows =
        {
            "weapon:shortbow",
            "weapon:longbow",
            "weapon:composite-bow"
        };
        string[] crossbows =
        {
            "weapon:crossbow",
            "weapon:windlass-crossbow",
            "weapon:siege-arbalest"
        };
        string[] guns =
        {
            "weapon:handgonne",
            "weapon:matchlock-pistol",
            "weapon:arquebus"
        };
        string[] expectedArrows =
        {
            "ammo:arrow",
            "ammo:arrow-bone",
            "ammo:arrow-iron",
            "ammo:arrow-steel",
            "ammo:arrow-rune"
        };
        string[] expectedBolts =
        {
            "ammo:bolt",
            "ammo:bolt-bone",
            "ammo:bolt-iron",
            "ammo:bolt-steel",
            "ammo:bolt-rune"
        };
        string[] expectedCartridges = { "ammo:paper-cartridge" };

        return bows.All(id => HasAllAmmunition(
                equipmentCatalog,
                id,
                expectedArrows))
            && crossbows.All(id => HasAllAmmunition(
                equipmentCatalog,
                id,
                expectedBolts))
            && guns.All(id => HasAllAmmunition(
                equipmentCatalog,
                id,
                expectedCartridges))
            && consumedAmmunitionIds.Contains(
                (ItemDefinitionId)"ammo:blasting-charge")
            && consumedAmmunitionIds.Contains(
                (ItemDefinitionId)"ammo:trap-canister");
    }

    private static bool HasAllAmmunition(
        ICombatEquipmentCatalog catalog,
        string weaponId,
        IReadOnlyList<string> expectedItemIds)
    {
        return catalog.TryGet(weaponId, out CombatEquipmentDefinitionSO definition)
            && definition is CombatWeaponSO weapon
            && expectedItemIds.All(expected =>
                weapon.CompatibleAmmunitionItemIds.Any(actual =>
                    actual.Equals((ItemDefinitionId)expected)));
    }

    private static IReadOnlyList<T> LoadAuthoredAssets<T>()
        where T : UnityEngine.Object
    {
        return AssetDatabase.FindAssets($"t:{typeof(T).Name}")
            .Select(AssetDatabase.GUIDToAssetPath)
            .Select(AssetDatabase.LoadAssetAtPath<T>)
            .Where(asset => asset != null)
            .ToArray();
    }

    private static bool VerifyPhysicalAmmunitionReload(
        CombatEquipmentRuntime runtime,
        CombatEquipmentInstance weapon)
    {
        GameObject inventoryObject = new GameObject(
            "CombatEquipment_PhysicalAmmoInventory");
        try
        {
            CharacterCarryInventory inventory =
                inventoryObject.AddComponent<CharacterCarryInventory>();
            inventory.Restore(new CharacterCarryInventorySaveData
            {
                items = new List<CharacterCarriedItemSaveData>
                {
                    new CharacterCarriedItemSaveData
                    {
                        sourceStackId = "test:ammo:arrow-steel",
                        itemId = "ammo:arrow-steel",
                        quantity = 1
                    }
                }
            });

            return runtime.TryReloadFromInventory(
                    weapon.instanceId,
                    inventory,
                    out ItemDefinitionId consumedItemId,
                    out int consumed)
                && consumedItemId.Equals(
                    (ItemDefinitionId)"ammo:arrow-steel")
                && consumed == 1
                && inventory.CountItem("ammo:arrow-steel") == 0
                && runtime.TryConsumeLoadedAmmo(weapon.instanceId);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(inventoryObject);
        }
    }

    private static bool VerifyLoadedAmmunitionIdentityAndMixing(
        CombatEquipmentRuntime runtime)
    {
        CombatEquipmentInstance weapon = runtime.CreateInstance(
            "weapon:repeating-crossbow",
            CombatEquipmentQuality.Normal);
        GameObject inventoryObject = new GameObject(
            "CombatEquipment_MixedAmmoInventory");
        try
        {
            CharacterCarryInventory inventory =
                inventoryObject.AddComponent<CharacterCarryInventory>();
            inventory.Restore(new CharacterCarryInventorySaveData
            {
                items = new List<CharacterCarriedItemSaveData>
                {
                    new CharacterCarriedItemSaveData
                    {
                        sourceStackId = "test:ammo:bolt-steel",
                        itemId = "ammo:bolt-steel",
                        quantity = 2
                    },
                    new CharacterCarriedItemSaveData
                    {
                        sourceStackId = "test:ammo:incendiary-bolt",
                        itemId = "ammo:incendiary-bolt",
                        quantity = 3
                    }
                }
            });

            if (!runtime.TryReloadFromInventory(
                    weapon.instanceId,
                    inventory,
                    out ItemDefinitionId firstType,
                    out int firstCount)
                || !firstType.Equals(
                    (ItemDefinitionId)"ammo:bolt-steel")
                || firstCount != 2
                || !runtime.TryGetInstance(
                    weapon.instanceId,
                    out CombatEquipmentInstance loaded)
                || loaded.loadedAmmunition.ammunitionItemId
                    != "ammo:bolt-steel"
                || loaded.loadedAmmunition.remaining != 2)
            {
                return false;
            }

            // A partially loaded magazine cannot silently change type.
            if (runtime.TryReloadFromInventory(
                    weapon.instanceId,
                    inventory,
                    out _,
                    out _)
                || inventory.CountItem("ammo:incendiary-bolt") != 3)
            {
                return false;
            }

            return runtime.TryConsumeLoadedAmmo(weapon.instanceId)
                && runtime.TryConsumeLoadedAmmo(weapon.instanceId)
                && runtime.TryReloadFromInventory(
                    weapon.instanceId,
                    inventory,
                    out ItemDefinitionId secondType,
                    out int secondCount)
                && secondType.Equals(
                    (ItemDefinitionId)"ammo:incendiary-bolt")
                && secondCount == 3
                && runtime.TryGetInstance(
                    weapon.instanceId,
                    out CombatEquipmentInstance reloaded)
                && reloaded.loadedAmmunition.ammunitionItemId
                    == "ammo:incendiary-bolt"
                && reloaded.loadedAmmunition.remaining == 3;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(inventoryObject);
        }
    }

    private static bool VerifyEquipmentDeathEventBridge()
    {
        ResourceCombatEquipmentCatalog catalog = new ResourceCombatEquipmentCatalog(new ResourceGameContentCatalog(new UnityGameContentRootLoader()));
        CombatEquipmentRuntime runtime = CombatEquipmentEditorTestFactory.Create(
            catalog,
            new WorldItemRepository(
                new GuidPersistentIdGenerator(),
                new DungeonRuntimeAggregateRootStore()),
            new CharacterCarryInventoryRegistry(),
            researchProvider: EditorAllResearchRuntimeProvider.Instance, materialCatalog: EmptyResourceEconomyContentCatalog.Instance, evolutionModules: EmptyEvolutionModuleRegistry.Instance, moduleCatalog: EmptyEquipmentModuleCatalog.Instance, itemStackRuntime: UnavailableEquipmentPhysicalItemGateway.Instance, calendar: new EditorFixedGameCalendar(137, 9));
        GameEventBus events = new GameEventBus();
        CombatEquipmentCharacterDeathConnector connector =
            new CombatEquipmentCharacterDeathConnector(runtime, events);
        GameObject actorObject = new GameObject("CombatEquipmentDeath_Test");

        try
        {
            CharacterActor actor = actorObject.AddComponent<CharacterActor>();
            CharacterAiEditorTestDependencies.Inject(actorObject);
            actor.EnsureRuntimeState();
            actor.Identity.SetPersistentId("character:combat:death:test");

            CombatEquipmentInstance first = runtime.CreateInstance(
                "weapon:dagger",
                CombatEquipmentQuality.Normal);
            if (!runtime.TryAssignToCharacter(
                    actor.Identity.PersistentId,
                    first.instanceId,
                    out _))
            {
                return false;
            }

            connector.Start();
            events.Publish(new CharacterDeathEventFactory(
                    CharacterAiEditorTestDependencies.WorldRegistry,
                    CharacterAiEditorTestDependencies.GameCalendar)
                .Create(actor, CharacterDeathCauseCode.Combat));
            if (!runtime.TryGetInstance(
                    first.instanceId,
                    out CombatEquipmentInstance lost)
                || lost.worldState != CombatEquipmentWorldState.Lost
                || !string.IsNullOrWhiteSpace(lost.ownerCharacterId))
            {
                return false;
            }

            CombatEquipmentInstance second = runtime.CreateInstance(
                "weapon:longsword",
                CombatEquipmentQuality.Normal);
            if (!runtime.TryAssignToCharacter(
                    actor.Identity.PersistentId,
                    second.instanceId,
                    out _))
            {
                return false;
            }

            connector.Dispose();
            events.Publish(new CharacterDeathEventFactory(
                    CharacterAiEditorTestDependencies.WorldRegistry,
                    CharacterAiEditorTestDependencies.GameCalendar)
                .Create(actor, CharacterDeathCauseCode.Combat));
            return runtime.TryGetInstance(
                    second.instanceId,
                    out CombatEquipmentInstance retained)
                && retained.worldState == CombatEquipmentWorldState.Equipped
                && string.Equals(
                    retained.ownerCharacterId,
                    actor.Identity.PersistentId,
                    StringComparison.Ordinal);
        }
        finally
        {
            connector.Dispose();
            UnityEngine.Object.DestroyImmediate(actorObject);
        }
    }

    private sealed class BodyOwnershipClock : IGameClock
    {
        public float Time { get; set; }
        public float DeltaTime => 1f;
        public int FrameCount => (int)Time;
        public bool IsPaused => false;
    }

    public static string VerifyBodyActorOwnershipForBatch(CharacterSO definition)
    {
        if (definition == null || definition.role == CharacterRole.Owner)
            throw new ArgumentException("Ownership fixture requires a regular authored character.", nameof(definition));
        var host = new GameObject("Body owner ID reuse");
        host.SetActive(false);
        try
        {
            host.AddComponent<SpriteRenderer>();
            var actor = host.AddComponent<CharacterActor>();
            CharacterAiEditorTestDependencies.Inject(host);
            actor.EnsureRuntimeState();
            const string oldId = "character:body-owner:old";
            const string newId = "character:body-owner:new";
            actor.Identity.SetPersistentId(oldId);
            actor.Initialize(definition);
            var clock = new BodyOwnershipClock();
            var body = new CharacterBodyHealthRuntime(
                new UnityRealtimeClock(), CharacterAiEditorTestDependencies.WorldRegistry,
                clock, new GameEventBus(), new DynamicFrameWorkBudget(clock, new UnityUiClock()),
                new ResourceAnatomyProfileCatalog(new ResourceGameContentCatalog(new UnityGameContentRootLoader())),
                new DungeonRuntimeAggregateRootStore(), CharacterAiEditorTestDependencies.GameCalendar);
            void SetSuppression(float suppression) => body.ApplySnapshot(actor,
                new CharacterBodyHealthSnapshot(CreateBodyParts(1f, 1f), 0f, suppression, 1f, 1f, 1f, false),
                "body-owner-test");
            CharacterBodyHealthState Read(string id) => body.Capture().characters.Single(state => state.characterId == id);
            SetSuppression(40f);
            actor.Identity.SetPersistentId(newId);
            SetSuppression(20f);
            clock.Time = 1f;
            body.Tick();
            if (Read(oldId).suppression != 40f || Read(newId).suppression != 15f
                || body.ActorUpdatesForEditor != 1)
                throw new InvalidOperationException("Changed-ID actor advanced the previous owner's state.");
            // This local actor is intentionally outside the registry; a matching
            // cached offscreen owner must keep the original time progression.
            clock.Time = 2f;
            body.Tick();
            if (Read(oldId).suppression != 40f || Read(newId).suppression != 10f)
                throw new InvalidOperationException("Matching offscreen owner stopped progressing.");
            actor.Identity.SetPersistentId(oldId);
            body.AddSuppression(actor, 1f);
            clock.Time = 3f;
            body.Tick();
            var saved = body.Capture();
            if (saved.characters.Count != 2 || Read(oldId).suppression != 36f || Read(newId).suppression != 10f
                || body.ActorUpdatesForEditor != 3)
                throw new InvalidOperationException("Rebound owner lost saved state or advanced the other ID.");
            return "PASS_BODY_ACTOR_OWNERSHIP; ID reuse isolates old state; matching offscreen owner progresses; old ID rebind preserves both saved rows; updates=3";
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
    }

    public static string VerifyInstalledPartNodeReadForBatch(CharacterSO definition)
    {
        var host = new GameObject("Installed part node read");
        host.SetActive(false);
        try
        {
            host.AddComponent<SpriteRenderer>();
            var actor = host.AddComponent<CharacterActor>();
            CharacterAiEditorTestDependencies.Inject(host);
            actor.EnsureRuntimeState();
            actor.Identity.SetPersistentId("character:installed-node-read");
            actor.Initialize(definition);
            var clock = new BodyOwnershipClock();
            var body = new CharacterBodyHealthRuntime(new UnityRealtimeClock(),
                CharacterAiEditorTestDependencies.WorldRegistry, clock, new GameEventBus(),
                new DynamicFrameWorkBudget(clock, new UnityUiClock()),
                new ResourceAnatomyProfileCatalog(new ResourceGameContentCatalog(new UnityGameContentRootLoader())),
                new DungeonRuntimeAggregateRootStore(), CharacterAiEditorTestDependencies.GameCalendar);
            body.ApplySnapshot(actor, new CharacterBodyHealthSnapshot(CreateBodyParts(1f, 1f), 0f, 0f, 1f, 1f, 1f, false), "node-read-fixture");
            var query = (ICharacterInstalledPartAnatomyQuery)body;
            int cases = 0;
            void Check()
            {
                var expected = body.GetAnatomySnapshot(actor);
                var actual = query.GetInstalledPartNodes(actor);
                var expectedNodes = expected.Nodes.Where(node => node != null && !string.IsNullOrWhiteSpace(node.installedPartId)).ToArray();
                if (actual.ProfileId != expected.ProfileId
                    || Newtonsoft.Json.JsonConvert.SerializeObject(expectedNodes) != Newtonsoft.Json.JsonConvert.SerializeObject(actual.Nodes))
                    throw new InvalidOperationException("Installed-node read differs from filtered full snapshot.");
                cases++;
            }
            Check();
            var initial = body.Capture();
            var saved = body.Capture();
            var nodes = saved.characters.Single().anatomyNodes;
            if (nodes.Count < 2) throw new InvalidOperationException("Node read fixture needs two authored nodes.");
            nodes[0].installedPartId = "surgical-part:qa-prosthetic";
            nodes[0].installedPartKind = SurgicalPartKind.Prosthetic;
            nodes[0].installedPartEfficiency = .8f;
            nodes[1].installedPartId = "surgical-part:qa-natural";
            nodes[1].installedPartKind = SurgicalPartKind.NaturalOrgan;
            nodes[1].installedPartEfficiency = 1.1f;
            nodes[1].infection = 12f;
            nodes[0].rejectionBurden = 9f;
            body.PublishRestore(body.PrepareRestore(saved));
            Check();
            var detached = query.GetInstalledPartNodes(actor);
            if (detached.Nodes.Length != 2) throw new InvalidOperationException("Installed natural or prosthetic node was omitted.");
            detached.Nodes[0].installedPartId = "corrupt-copy";
            detached.Nodes[0].infection = 99f;
            Check();
            var json = Newtonsoft.Json.JsonConvert.SerializeObject(body.Capture());
            body.PublishRestore(body.PrepareRestore(Newtonsoft.Json.JsonConvert.DeserializeObject<DungeonCharacterBodyHealthSaveData>(json)));
            Check();
            body.PublishRestore(body.PrepareRestore(initial));
            Check();
            if (query.GetInstalledPartNodes(actor).Nodes.Length != 0)
                throw new InvalidOperationException("Restored natural state retained installed nodes.");
            return $"PASS_INSTALLED_NODE_READ; comparisons={cases}; empty/prosthetic/natural/detached mutation/section JSON restore/cleared state; reference=full anatomy nodes and profile";
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
    }

    private static bool VerifyDownedHysteresis()
    {
        GameObject gameObject = new GameObject("V14 Downed Hysteresis Test");
        try
        {
            CharacterActor actor = gameObject.AddComponent<CharacterActor>();
            CharacterAiEditorTestDependencies.Inject(gameObject);
            actor.EnsureRuntimeState();
            actor.Identity.SetPersistentId("character:combat-downed-hysteresis");
            CharacterBodyHealthRuntime bodyHealth =
                new CharacterBodyHealthRuntime(new DungeonStory.Foundation.UnityRealtimeClock(),
                    CharacterAiEditorTestDependencies.WorldRegistry,
                    new UnityGameClock(),
                    new GameEventBus(),
                    new DynamicFrameWorkBudget(
                        new UnityGameClock(),
                        new UnityUiClock()),
                    new ResourceAnatomyProfileCatalog(
                        new ResourceGameContentCatalog(
                            new UnityGameContentRootLoader())),
                    new DungeonRuntimeAggregateRootStore(),
                    CharacterAiEditorTestDependencies.GameCalendar);
            CharacterBodyHealthSnapshot critical = new CharacterBodyHealthSnapshot(
                CreateBodyParts(headAndTorsoRatio: 0.2f, legRatio: 1f),
                bloodLoss: 0f,
                suppression: 0f,
                consciousness: 1f,
                manipulation: 1f,
                mobility: 1f,
                downed: false);
            bodyHealth.ApplySnapshot(actor, critical, "test-critical");
            if (!bodyHealth.GetSnapshot(actor).Downed)
            {
                return false;
            }

            CharacterBodyHealthSnapshot stillCritical = new CharacterBodyHealthSnapshot(
                CreateBodyParts(headAndTorsoRatio: 0.34f, legRatio: 1f),
                bloodLoss: 0f,
                suppression: 0f,
                consciousness: 1f,
                manipulation: 1f,
                mobility: 1f,
                downed: true);
            bodyHealth.ApplySnapshot(actor, stillCritical, "test-threshold");
            if (!bodyHealth.GetSnapshot(actor).Downed)
            {
                return false;
            }

            CharacterBodyHealthSnapshot recovered = new CharacterBodyHealthSnapshot(
                CreateBodyParts(headAndTorsoRatio: 0.35f, legRatio: 1f),
                bloodLoss: 0f,
                suppression: 0f,
                consciousness: 1f,
                manipulation: 1f,
                mobility: 1f,
                downed: true);
            bodyHealth.ApplySnapshot(actor, recovered, "test-recovered");
            return !bodyHealth.GetSnapshot(actor).Downed;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(gameObject);
        }
    }

    private static bool VerifyBodyDamageOwnsDeath()
    {
        GameObject gameObject = new GameObject("V14 Body Damage Ownership Test");
        try
        {
            CharacterActor actor = gameObject.AddComponent<CharacterActor>();
            CharacterAiEditorTestDependencies.Inject(gameObject);
            actor.EnsureRuntimeState();
            actor.Identity.SetPersistentId("character:combat-body-damage-owner");
            var events = new GameEventBus();
            using var vitalsActivities = new CharacterVitalsActivityObserver(
                events,
                CharacterAiEditorTestDependencies.WorldRegistry);
            vitalsActivities.Initialize();
            CharacterBodyHealthRuntime bodyHealth =
                new CharacterBodyHealthRuntime(new DungeonStory.Foundation.UnityRealtimeClock(),
                    CharacterAiEditorTestDependencies.WorldRegistry,
                    new UnityGameClock(),
                    events,
                    new DynamicFrameWorkBudget(
                        new UnityGameClock(),
                        new UnityUiClock()),
                    new ResourceAnatomyProfileCatalog(
                        new ResourceGameContentCatalog(
                            new UnityGameContentRootLoader())),
                    new DungeonRuntimeAggregateRootStore(),
                    CharacterAiEditorTestDependencies.GameCalendar);
            actor.Stats.ConstructCharacterVitals(
                new CharacterStatsVitalsService(
                    bodyHealth,
                    bodyHealth,
                    events,
                    new CharacterDeathEventFactory(
                        CharacterAiEditorTestDependencies.WorldRegistry,
                        CharacterAiEditorTestDependencies.GameCalendar),
                    new NoopOwnerRunLifecycleService()));
            actor.ApplyBodyDamage(actor.MaxHealth * 2f, "body-system-test");
            return !actor.IsDead
                && actor.CurrentHealth >= 1f
                && actor.CurrentLifecycleState != CharacterLifecycleState.Despawned;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(gameObject);
        }
    }

    private static IReadOnlyList<CharacterBodyPartHealthState> CreateBodyParts(
        float headAndTorsoRatio,
        float legRatio)
    {
        return new[]
        {
            CreateBodyPart(CombatBodyPart.Head, 18f, headAndTorsoRatio),
            CreateBodyPart(CombatBodyPart.Torso, 45f, headAndTorsoRatio),
            CreateBodyPart(CombatBodyPart.LeftArm, 22f, 1f),
            CreateBodyPart(CombatBodyPart.RightArm, 22f, 1f),
            CreateBodyPart(CombatBodyPart.LeftLeg, 26f, legRatio),
            CreateBodyPart(CombatBodyPart.RightLeg, 26f, legRatio)
        };
    }

    private static CharacterBodyPartHealthState CreateBodyPart(
        CombatBodyPart bodyPart,
        float health,
        float ratio)
    {
        return new CharacterBodyPartHealthState
        {
            bodyPart = bodyPart,
            maxHealth = health,
            currentHealth = health * Mathf.Clamp01(ratio)
        };
    }

    private static bool VerifyForgeRecipeBridge()
    {
        BuildingSO forge = AssetDatabase.LoadAssetAtPath<BuildingSO>(
            "Assets/Resources/SO/Building/Modular/S08_대장작업대.asset");
        BuildingEquipmentCraftingAbility crafting =
            forge?.GetAbility<BuildingEquipmentCraftingAbility>();
        if (crafting == null)
        {
            return false;
        }

        HashSet<string> recipes = new HashSet<string>(
            crafting.CraftableEquipmentIds,
            StringComparer.Ordinal);
        ResourceCombatEquipmentCatalog catalog = new ResourceCombatEquipmentCatalog(new ResourceGameContentCatalog(new UnityGameContentRootLoader()));
        return catalog.All.All(definition => recipes.Contains(definition.EquipmentId))
            && recipes.Contains(CombatItemDefinitions.ArrowBundleRecipeId)
            && recipes.Contains(CombatItemDefinitions.BoltBundleRecipeId);
    }

    private static bool VerifyLineOfSight()
    {
        Grid grid = new Grid(3, 2);
        GridCombatLineOfSightService service = new GridCombatLineOfSightService(affiliation: null, worldRegistry: null);
        CombatLineOfSightResult closed = service.Evaluate(grid, new Vector2Int(0, 0), new Vector2Int(0, 1));
        grid.SetAreaType(new Vector2Int(0, 0), GridCellAreaType.Entrance);
        grid.SetAreaType(new Vector2Int(0, 1), GridCellAreaType.Entrance);
        CombatLineOfSightResult open = service.Evaluate(grid, new Vector2Int(0, 0), new Vector2Int(0, 1));
        CombatCoverSnapshot front = new CombatCoverSnapshot(CombatCoverHeight.Low, 0.55f, 15f);
        CombatCoverSnapshot side = new CombatCoverSnapshot(CombatCoverHeight.Low, 0.55f, 60f);
        return !closed.HasLineOfSight
            && open.HasLineOfSight
            && Mathf.Approximately(front.GetDirectionalMultiplier(), 1f)
            && Mathf.Approximately(side.GetDirectionalMultiplier(), 0f);
    }

    private static bool VerifyCoverAssets()
    {
        (string path, float chance, float hitPoints, int materials,
            float constructionWork, float repairWork)[] expected =
        {
            ("C01_WoodBarricade", 0.35f, 60f, 5, 476f, 8.4f),
            ("C02_SackBulwark", 0.55f, 90f, 6, 458f, 11.9f),
            ("C03_ArrowScreen", 0.70f, 110f, 8, 463f, 14.7f)
        };

        foreach ((string file, float chance, float hitPoints, int materials,
                     float constructionWork, float repairWork) in expected)
        {
            BuildingSO building = AssetDatabase.LoadAssetAtPath<BuildingSO>(
                $"Assets/Resources/SO/Building/Combat/{file}.asset");
            BuildingCoverAbility cover = building?.GetCoverAbility();
            IReadOnlyList<ItemAmountDefinition> requirements =
                building?.GetConstructionMaterials();
            if (building == null
                || building.runtimeArchetype != BuildingRuntimeArchetypeKind.Generic
                || building.layer != GridLayer.Building
                || cover == null
                || !Mathf.Approximately(cover.blockChance, chance)
                || !Mathf.Approximately(cover.coverHitPoints, hitPoints)
                || !Mathf.Approximately(
                    building.GetRequiredWork(BuiltInWorkTypeIds.Construct),
                    constructionWork)
                || !Mathf.Approximately(
                    building.GetRequiredWork(BuiltInWorkTypeIds.Repair),
                    repairWork)
                || requirements == null
                || requirements.Count != 1
                || requirements[0].Amount != materials
                || requirements[0].ItemId.StartsWith(
                    "stock-item:",
                    StringComparison.Ordinal)
                || building.sprite == null)
            {
                return false;
            }
        }

        return true;
    }

    private static bool VerifyInitialStats()
    {
        IReadOnlyList<CharacterStartingProficiencyExperience> values =
            CharacterStartingProficiencyRules.Create(991);
        CharacterStartingProficiencyRules.Validate(values);
        return values.Count == BuiltInCharacterProficiencyIds.All.Count;
    }

    private static bool VerifySaveContract()
    {
        ResourceDungeonItemCatalogProvider catalog = EditorItemCatalogFactory.Create();
        return DungeonGameSaveData.CurrentVersion >= 16
            && catalog.TryGetDefinition(CombatItemDefinitions.ArrowItemId, out DungeonItemDefinition arrow)
            && catalog.TryGetDefinition(CombatItemDefinitions.BoltItemId, out DungeonItemDefinition bolt)
            && arrow.StockCategory == StockCategory.Ammunition
            && bolt.StockCategory == StockCategory.Ammunition
            && VerifyCanonicalPositiveIdParser(
                typeof(CharacterCombatCommandSaveValidation),
                "TryParseCommandId",
                "combat-command:")
            && VerifyCanonicalPositiveIdParser(
                typeof(DefenseTacticalCoordinator).Assembly.GetType(
                    "DefenseTacticalSaveValidation",
                    throwOnError: true),
                "TryParseReservationId",
                "combat-position:")
            && VerifyCanonicalPositiveIdParser(
                typeof(CharacterMedicalRuntime).Assembly.GetType(
                    "CharacterMedicalSaveValidation",
                    throwOnError: true),
                "TryParseOrderId",
                "medical:")
            && VerifyCanonicalPositiveIdParser(
                typeof(CharacterMedicalRuntime).Assembly.GetType(
                    "EquipmentMaintenanceSaveValidation",
                    throwOnError: true),
                "TryParseRepairOrderId",
                "equipment-repair:",
                canonicalSuffix: "000001")
            && VerifyCanonicalPositiveIdParser(
                typeof(CharacterMedicalRuntime).Assembly.GetType(
                    "EquipmentMaintenanceSaveValidation",
                    throwOnError: true),
                "TryParsePositiveSequence",
                "equipment-maintenance:custom:",
                passesPrefixArgument: true);
    }

    private static bool VerifyCanonicalPositiveIdParser(
        Type validatorType,
        string methodName,
        string prefix,
        bool passesPrefixArgument = false,
        string canonicalSuffix = "1")
    {
        System.Reflection.MethodInfo parser = validatorType.GetMethod(
            methodName,
            System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Static)
            ?? throw new MissingMethodException(validatorType.FullName, methodName);

        return Parse(prefix + canonicalSuffix)
            && (canonicalSuffix == "1"
                || !Parse(prefix + "1")
                && !Parse(prefix + "000000")
                && !Parse(prefix + "0000001"))
            && !Parse(prefix + "+1")
            && !Parse(prefix + "01")
            && !Parse(prefix + "0")
            && !Parse(prefix + " 1");

        bool Parse(string value)
        {
            object[] arguments = passesPrefixArgument
                ? new object[] { value, prefix, 0 }
                : new object[] { value, 0 };
            return (bool)parser.Invoke(null, arguments);
        }
    }

    private static bool VerifyBodyHealthStrictSave()
    {
        GameObject gameObject = new GameObject("V18 Body Health Strict Save Test");
        try
        {
            CharacterActor actor = gameObject.AddComponent<CharacterActor>();
            CharacterAiEditorTestDependencies.Inject(gameObject);
            actor.EnsureRuntimeState();
            actor.Identity.SetPersistentId("character:body-health-strict-save");
            DungeonRuntimeAggregateRootStore root = new DungeonRuntimeAggregateRootStore();
            CharacterBodyHealthRuntime runtime = new CharacterBodyHealthRuntime(new DungeonStory.Foundation.UnityRealtimeClock(),
                CharacterAiEditorTestDependencies.WorldRegistry,
                new UnityGameClock(),
                new GameEventBus(),
                new DynamicFrameWorkBudget(new UnityGameClock(), new UnityUiClock()),
                new ResourceAnatomyProfileCatalog(
                    new ResourceGameContentCatalog(new UnityGameContentRootLoader())),
                root,
                CharacterAiEditorTestDependencies.GameCalendar);
            runtime.ConfigureVitals(actor, 123f, resetCurrentHealth: true);
            CharacterBodyHealthSaveSection section = new CharacterBodyHealthSaveSection(runtime);
            if (section is not IDungeonRollbackFreeSaveSection
                || section.SectionVersion != DungeonCharacterBodyHealthSaveData.CurrentVersion)
            {
                return false;
            }

            string validJson = section.Capture();
            DungeonGameRestoreReport validReport = new DungeonGameRestoreReport();
            section.Restore(validJson, section.SectionVersion, validReport);
            if (!validReport.Success || section.Capture() != validJson)
            {
                return false;
            }

            DungeonCharacterBodyHealthSaveData invalid = JsonUtility.FromJson<
                DungeonCharacterBodyHealthSaveData>(validJson);
            invalid.version--;
            invalid.characters[0].parts.Clear();
            string before = section.Capture();
            bool invalidRejected = false;
            try
            {
                section.StageRestore(
                    JsonUtility.ToJson(invalid),
                    section.SectionVersion,
                    new DungeonGameRestoreReport());
            }
            catch (InvalidOperationException)
            {
                invalidRejected = true;
            }

            bool directRejected = false;
            try
            {
                runtime.PrepareRestore(invalid);
            }
            catch (InvalidOperationException)
            {
                directRejected = true;
            }
            bool legacySectionRejected = false;
            try
            {
                section.ValidatePayload(
                    validJson,
                    section.SectionVersion - 1,
                    new DungeonGameRestoreReport());
            }
            catch (InvalidOperationException)
            {
                legacySectionRejected = true;
            }

            return invalidRejected
                && directRejected
                && legacySectionRejected
                && section.Capture() == before
                && root.PublishedRestoreRevision == 0;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(gameObject);
        }
    }

    public static bool VerifyCharacterMedicalStrictSave()
    {
        DungeonCharacterMedicalSaveData canonical = new()
        {
            version = DungeonCharacterMedicalSaveData.CurrentVersion,
            orderSequence = 1,
            orders = new List<CharacterMedicalOrder>
            {
                new CharacterMedicalOrder
                {
                    orderId = "medical:1",
                    patientId = "character:worker:downed",
                    state = CharacterMedicalOrderState.AwaitingRescue,
                    stabilized = true,
                    statusCode = CharacterMedicalStatusCode.AwaitingRescue
                }
            }
        };
        DungeonGameRestoreReport canonicalReport = new();
        ValidateCharacterMedicalSave(
            canonical,
            canonicalReport);
        DungeonCharacterMedicalSaveData roundTrip =
            JsonUtility.FromJson<DungeonCharacterMedicalSaveData>(
                JsonUtility.ToJson(canonical));

        DungeonCharacterMedicalSaveData legacy =
            JsonUtility.FromJson<DungeonCharacterMedicalSaveData>(
                JsonUtility.ToJson(canonical));
        legacy.version = DungeonCharacterMedicalSaveData.CurrentVersion - 1;
        string legacyBefore = JsonUtility.ToJson(legacy);
        DungeonGameRestoreReport legacyReport = new();
        ValidateCharacterMedicalSave(
            legacy,
            legacyReport);

        DungeonCharacterMedicalSaveData unknownStatus =
            JsonUtility.FromJson<DungeonCharacterMedicalSaveData>(
                JsonUtility.ToJson(canonical));
        unknownStatus.orders[0].statusCode =
            (CharacterMedicalStatusCode)int.MaxValue;
        string unknownBefore = JsonUtility.ToJson(unknownStatus);
        DungeonGameRestoreReport unknownReport = new();
        ValidateCharacterMedicalSave(
            unknownStatus,
            unknownReport);

        DungeonCharacterMedicalSaveData missingOrders =
            JsonUtility.FromJson<DungeonCharacterMedicalSaveData>(
                JsonUtility.ToJson(canonical));
        missingOrders.orders = null;
        string missingBefore = JsonUtility.ToJson(missingOrders);
        DungeonGameRestoreReport missingReport = new();
        ValidateCharacterMedicalSave(missingOrders, missingReport);

        DungeonCharacterMedicalSaveData duplicateOrder =
            JsonUtility.FromJson<DungeonCharacterMedicalSaveData>(
                JsonUtility.ToJson(canonical));
        duplicateOrder.orders.Add(
            JsonUtility.FromJson<CharacterMedicalOrder>(
                JsonUtility.ToJson(duplicateOrder.orders[0])));
        string duplicateBefore = JsonUtility.ToJson(duplicateOrder);
        DungeonGameRestoreReport duplicateReport = new();
        ValidateCharacterMedicalSave(duplicateOrder, duplicateReport);

        DungeonCharacterMedicalSaveData whitespacePatient =
            JsonUtility.FromJson<DungeonCharacterMedicalSaveData>(
                JsonUtility.ToJson(canonical));
        whitespacePatient.orders[0].patientId =
            " character:worker:downed ";
        DungeonGameRestoreReport whitespacePatientReport = new();
        ValidateCharacterMedicalSave(
            whitespacePatient,
            whitespacePatientReport);

        DungeonCharacterMedicalSaveData whitespaceRescuer =
            JsonUtility.FromJson<DungeonCharacterMedicalSaveData>(
                JsonUtility.ToJson(canonical));
        whitespaceRescuer.orders[0].rescuerId =
            " character:worker:rescuer ";
        DungeonGameRestoreReport whitespaceRescuerReport = new();
        ValidateCharacterMedicalSave(
            whitespaceRescuer,
            whitespaceRescuerReport);

        DungeonCharacterMedicalSaveData whitespaceOrderId =
            JsonUtility.FromJson<DungeonCharacterMedicalSaveData>(
                JsonUtility.ToJson(canonical));
        whitespaceOrderId.orders[0].orderId = " medical:1 ";
        DungeonGameRestoreReport whitespaceOrderReport = new();
        ValidateCharacterMedicalSave(
            whitespaceOrderId,
            whitespaceOrderReport);

        DungeonCharacterMedicalSaveData whitespaceFacility =
            JsonUtility.FromJson<DungeonCharacterMedicalSaveData>(
                JsonUtility.ToJson(canonical));
        whitespaceFacility.orders[0].treatmentFacilityId =
            " building:medical:fixture ";
        DungeonGameRestoreReport whitespaceFacilityReport = new();
        ValidateCharacterMedicalSave(
            whitespaceFacility,
            whitespaceFacilityReport);

        DungeonCharacterMedicalSaveData signedOrderId =
            JsonUtility.FromJson<DungeonCharacterMedicalSaveData>(
                JsonUtility.ToJson(canonical));
        signedOrderId.orders[0].orderId = "medical:+1";
        DungeonGameRestoreReport signedOrderReport = new();
        ValidateCharacterMedicalSave(signedOrderId, signedOrderReport);

        DungeonCharacterMedicalSaveData leadingZeroOrderId =
            JsonUtility.FromJson<DungeonCharacterMedicalSaveData>(
                JsonUtility.ToJson(canonical));
        leadingZeroOrderId.orders[0].orderId = "medical:01";
        DungeonGameRestoreReport leadingZeroOrderReport = new();
        ValidateCharacterMedicalSave(
            leadingZeroOrderId,
            leadingZeroOrderReport);

        return canonicalReport.Success
            && roundTrip.version == DungeonCharacterMedicalSaveData.CurrentVersion
            && roundTrip.orders.Single().statusCode
                == CharacterMedicalStatusCode.AwaitingRescue
            && !legacyReport.Success
            && string.Equals(
                legacyBefore,
                JsonUtility.ToJson(legacy),
                StringComparison.Ordinal)
            && !unknownReport.Success
            && string.Equals(
                unknownBefore,
                JsonUtility.ToJson(unknownStatus),
                StringComparison.Ordinal)
            && !missingReport.Success
            && string.Equals(
                missingBefore,
                JsonUtility.ToJson(missingOrders),
                StringComparison.Ordinal)
            && !duplicateReport.Success
            && string.Equals(
                duplicateBefore,
                JsonUtility.ToJson(duplicateOrder),
                StringComparison.Ordinal)
            && !whitespacePatientReport.Success
            && !whitespaceRescuerReport.Success
            && !whitespaceOrderReport.Success
            && !whitespaceFacilityReport.Success
            && !signedOrderReport.Success
            && !leadingZeroOrderReport.Success;
    }

    private static void ValidateCharacterMedicalSave(
        DungeonCharacterMedicalSaveData payload,
        DungeonGameRestoreReport report)
    {
        Type validator = typeof(CharacterMedicalRuntime).Assembly.GetType(
            "CharacterMedicalSaveValidation",
            throwOnError: true);
        System.Reflection.MethodInfo validate = validator.GetMethod(
            "Validate",
            System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.Static);
        validate.Invoke(null, new object[] { payload, report, null, null });
    }

    private static bool VerifyV14CombatLifecycleSave()
    {
        DungeonGameSaveData source = new DungeonGameSaveData();
        DungeonSaveSectionPayload.Write(
            source,
            CharacterMedicalSaveSection.Id,
            DungeonCharacterMedicalSaveData.CurrentVersion,
            DungeonSaveRestorePhase.RuntimeState,
            new DungeonCharacterMedicalSaveData
        {
            version = DungeonCharacterMedicalSaveData.CurrentVersion,
            orderSequence = 3,
            orders = new List<CharacterMedicalOrder>
            {
                new CharacterMedicalOrder
                {
                    orderId = "medical:3",
                    patientId = "character:worker:downed",
                    rescuerId = "character:worker:rescuer",
                    stabilized = true,
                    carried = true,
                    state = CharacterMedicalOrderState.Carrying,
                    statusCode = CharacterMedicalStatusCode.Carrying,
                    requiredTreatmentWork = 36f,
                    completedTreatmentWork = 12f
                }
            }
        });
            DungeonSaveSectionPayload.Write(
            source,
            CharacterCombatCommandSaveSection.Id,
            2,
            DungeonSaveRestorePhase.LateRuntimeState,
            new CharacterCombatCommandSaveData
        {
            commandSequence = 1,
            stanceCharacterIds = new List<string> { "character:worker:rescuer" },
            revisions = new List<CharacterCombatCommandRevisionSaveData>
            {
                new CharacterCombatCommandRevisionSaveData
                {
                    actorId = "character:worker:rescuer",
                    revision = 1
                }
            },
            commands = new List<CharacterCombatCommand>
            {
                new CharacterCombatCommand
                {
                    commandId = "combat-command:1",
                    actorId = "character:worker:rescuer",
                    type = CombatCommandType.Rescue,
                    targetId = "character:worker:downed",
                    state = CharacterCombatCommandState.Executing,
                    revision = 1
                }
            }
        });
        DungeonSaveSectionPayload.Write(
            source,
            DefenseTacticalSaveSection.Id,
            2,
            DungeonSaveRestorePhase.RuntimeState,
            new DefenseTacticalCoordinatorSaveData
        {
            sequence = 1,
            reservations = new List<CombatPositionReservation>
            {
                new CombatPositionReservation
                {
                    reservationId = "combat-position:1",
                    actorId = "character:worker:rescuer",
                    targetId = "character:worker:downed",
                    kind = CombatPositionReservationKind.Rescue,
                    x = 4,
                    y = 2
                }
            }
        });
        DungeonSaveSectionPayload.Write(
            source,
            EquipmentMaintenanceSaveSection.Id,
            EquipmentMaintenanceSaveSection.CurrentVersion,
            DungeonSaveRestorePhase.RuntimeState,
            new CombatEquipmentMaintenanceSaveData
        {
            policySequence = 0,
            orderSequence = 1,
            policies = new List<EquipmentMaintenancePolicyData>
            {
                new EquipmentMaintenancePolicyData
                {
                    id = EquipmentMaintenancePolicyRuntime.StandardPolicyId,
                    displayName = "표준",
                    automaticRepair = true,
                    sendAtDurability = 0.35f,
                    returnAtDurability = 0.9f
                },
                new EquipmentMaintenancePolicyData
                {
                    id = EquipmentMaintenancePolicyRuntime.PreventivePolicyId,
                    displayName = "예방 정비",
                    automaticRepair = true,
                    sendAtDurability = 0.6f,
                    returnAtDurability = 1f
                },
                new EquipmentMaintenancePolicyData
                {
                    id = EquipmentMaintenancePolicyRuntime.ManualPolicyId,
                    displayName = "수동",
                    automaticRepair = false,
                    sendAtDurability = 0f,
                    returnAtDurability = 1f
                }
            },
            orders = new List<CombatEquipmentRepairOrder>
            {
                new CombatEquipmentRepairOrder
                {
                    orderId = "equipment-repair:000001",
                    equipmentInstanceId = "item-instance:test-armor",
                    facilityBuildingId = "building:test-maintenance",
                    materialItemId = "material:test-metal",
                    requiredMaterialAmount = 1,
                    requiredWork = 24f,
                    completedWork = 8f,
                    state = CombatEquipmentRepairOrderState.InProgress
                }
            }
        });
        string json = JsonUtility.ToJson(source);
        DungeonGameSaveData restored = JsonUtility.FromJson<DungeonGameSaveData>(json);
        DungeonCharacterMedicalSaveData medical =
            DungeonSaveSectionPayload.ReadOrNew<DungeonCharacterMedicalSaveData>(
                restored,
                CharacterMedicalSaveSection.Id);
        CharacterCombatCommandSaveData commands =
            DungeonSaveSectionPayload.ReadOrNew<CharacterCombatCommandSaveData>(
                restored,
                CharacterCombatCommandSaveSection.Id);
        DefenseTacticalCoordinatorSaveData tactics =
            DungeonSaveSectionPayload.ReadOrNew<DefenseTacticalCoordinatorSaveData>(
                restored,
                DefenseTacticalSaveSection.Id);
        CombatEquipmentMaintenanceSaveData maintenance =
            DungeonSaveSectionPayload.ReadOrNew<CombatEquipmentMaintenanceSaveData>(
                restored,
                EquipmentMaintenanceSaveSection.Id);
        return restored != null
            && restored.version == DungeonGameSaveData.CurrentVersion
            && medical.version == DungeonCharacterMedicalSaveData.CurrentVersion
            && medical.orders.Single().carried
            && medical.orders.Single().statusCode
                == CharacterMedicalStatusCode.Carrying
            && medical.orders.Single().statusParameters.Count == 0
            && commands.commands.Single().type == CombatCommandType.Rescue
            && tactics.reservations.Single().kind
                == CombatPositionReservationKind.Rescue
            && Mathf.Approximately(
                maintenance.orders.Single().completedWork,
                8f);
    }

    private static CombatWeaponSnapshot CreateRangedWeapon(int loadedAmmo)
    {
        return new CombatWeaponSnapshot(
            "weapon:test-bow",
            "weapon-instance:test-bow",
            CombatEquipmentKind.RangedWeapon,
            new ProjectileVerb
            {
                attackTime = 1f,
                baseDamage = 10f,
                penetration = 6f,
                damageType = CombatDamageType.Pierce,
                projectileSpeed = 15f,
                tracking = 0.05f
            },
            new[]
            {
                new CombatRangeProfile
                {
                    band = CombatRangeBand.Near,
                    accuracyMultiplier = 1f,
                    damageMultiplier = 1f
                },
                new CombatRangeProfile
                {
                    band = CombatRangeBand.Medium,
                    accuracyMultiplier = 1f,
                    damageMultiplier = 1f
                },
                new CombatRangeProfile
                {
                    band = CombatRangeBand.Long,
                    accuracyMultiplier = 0.75f,
                    damageMultiplier = 0.9f
                }
            },
            18,
            CombatEquipmentQuality.Normal,
            CombatItemDefinitions.ArrowItemId,
            1,
            loadedAmmo,
            1f,
            true,
            true,
            true);
    }

    private sealed class SequenceRandom : ICombatRandomSource
    {
        private readonly Queue<float> values;
        private readonly float fallback;

        public SequenceRandom(params float[] values)
        {
            this.values = new Queue<float>(values ?? Array.Empty<float>());
            fallback = values != null && values.Length > 0 ? values[values.Length - 1] : 0.5f;
        }

        public float Next01()
        {
            return values.Count > 0 ? Mathf.Clamp01(values.Dequeue()) : Mathf.Clamp01(fallback);
        }
    }

    private sealed class RecordingEnvironmentExposureCommand :
        ICharacterEnvironmentExposureCommand
    {
        public CharacterId CharacterId { get; private set; }
        public float Amount { get; private set; }
        public int CallCount { get; private set; }

        public bool AddAirborneExposure(CharacterId characterId, float amount)
        {
            CallCount++;
            CharacterId = characterId;
            Amount += Mathf.Max(0f, amount);
            return characterId.IsValid && amount > 0f;
        }

        public bool AddHeatExposure(CharacterId characterId, float amount) =>
            characterId.IsValid && amount > 0f;
    }

    private sealed class NoopOwnerRunLifecycleService :
        IOwnerRunLifecycleService
    {
        public void HandleOwnerDeath(CharacterActor owner, string reason)
        {
        }
    }
}
#endif
