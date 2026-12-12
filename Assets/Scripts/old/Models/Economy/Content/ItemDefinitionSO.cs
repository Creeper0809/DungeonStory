using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public abstract class ItemFeatureDefinition
{
    public abstract string FeatureId { get; }

    // Fail closed for future feature kinds. A feature may opt into the generic
    // definition-only production codec only when it introduces no per-instance
    // physical state at output creation time.
    public virtual bool RequiresProductionOutputInstanceState => true;

    public virtual IEnumerable<string> Validate(ItemDefinitionSO owner)
    {
        yield break;
    }
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class ProductionItemFeature : ItemFeatureDefinition
{
    public ResourceItemKind kind;
    public ResourceIngredientTag ingredientTags;
    public bool sharedIntermediate;

    public override string FeatureId => "production";
    public override bool RequiresProductionOutputInstanceState => false;

    public override IEnumerable<string> Validate(ItemDefinitionSO owner)
    {
        if (sharedIntermediate && kind != ResourceItemKind.Intermediate)
        {
            yield return "Shared intermediates must use ResourceItemKind.Intermediate.";
        }
    }
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class MarketItemFeature : ItemFeatureDefinition
{
    [Range(0f, 1f)] public float saleRate = 0.6f;
    public override string FeatureId => "market";
    public override bool RequiresProductionOutputInstanceState => false;
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class ResearchGateItemFeature : ItemFeatureDefinition
{
    [ContentReference(ContentReferenceKind.Research)]
    public string requiredResearchId = string.Empty;
    public override string FeatureId => "research-gate";
    public override bool RequiresProductionOutputInstanceState => false;

    public override IEnumerable<string> Validate(ItemDefinitionSO owner)
    {
        if (string.IsNullOrWhiteSpace(requiredResearchId))
        {
            yield return "Research-gate feature has no research ID.";
        }
    }
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class FoodItemFeature : ItemFeatureDefinition
{
    public MealQualityTier quality = MealQualityTier.Simple;
    public MealQualityBand qualityBand = MealQualityBand.Simple;
    public MealServingRole servingRole = MealServingRole.FullMeal;
    [Min(0f)] public float nutrition;
    public float mood;
    [Min(0f)] public float freshnessSeconds;
    public bool preserved;

    public override string FeatureId => "food";
    public override bool RequiresProductionOutputInstanceState =>
        freshnessSeconds > 0f;
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class MedicineItemFeature : ItemFeatureDefinition
{
    public bool supportsInjuryTreatment;
    [Min(0.1f)] public float treatmentPotency = 1f;
    [Min(0f)] public float infectionReduction;
    [Min(0f)] public float detoxReduction;
    [Min(0f)] public float painReduction;

    public override string FeatureId => "medicine";
    public override bool RequiresProductionOutputInstanceState => false;
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class PackagedLotItemFeature : ItemFeatureDefinition
{
    [Min(1)] public int packageTareGrams = 1;
    public PackageTareDisposition tareDisposition =
        PackageTareDisposition.ReusableContainerReturn;
    [ContentReference(ContentReferenceKind.Item)]
    public string containerItemId = string.Empty;

    public override string FeatureId => "packaged-lot";
    public override bool RequiresProductionOutputInstanceState => false;

    public override IEnumerable<string> Validate(ItemDefinitionSO owner)
    {
        if (packageTareGrams <= 0)
        {
            yield return "Packaged lot tare mass must be positive.";
        }
        if (tareDisposition is PackageTareDisposition.None
            or PackageTareDisposition.BulkInfrastructureNotInUnit)
        {
            yield return "Packaged lot requires a physical tare disposition.";
        }

        bool requiresPhysicalOutput = tareDisposition is
            PackageTareDisposition.ReusableContainerReturn
            or PackageTareDisposition.DisposableWasteByproduct
            or PackageTareDisposition.TransferredWithOutput;
        if (requiresPhysicalOutput
            && (string.IsNullOrWhiteSpace(containerItemId)
                || !string.Equals(
                    containerItemId,
                    containerItemId.Trim(),
                    StringComparison.Ordinal)))
        {
            yield return "Packaged lot physical tare output requires a canonical item ID.";
        }
        if (owner != null
            && string.Equals(owner.ItemId, containerItemId, StringComparison.Ordinal))
        {
            yield return "Packaged lot cannot return itself as its tare output.";
        }

        long totalUnitGrams = 0L;
        bool canonicalMass = owner != null;
        if (canonicalMass)
        {
            try
            {
                totalUnitGrams = PhysicalMassGrams
                    .FromCanonicalKilograms(owner.UnitWeight)
                    .Value;
            }
            catch (Exception exception) when (
                exception is ArgumentOutOfRangeException
                || exception is InvalidOperationException
                || exception is OverflowException)
            {
                canonicalMass = false;
            }
        }
        if (!canonicalMass)
        {
            yield return "Packaged lot owner has no canonical gram mass.";
            yield break;
        }
        if (packageTareGrams >= totalUnitGrams)
        {
            yield return "Packaged lot tare must be smaller than total unit mass.";
        }
    }
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class VaccineItemFeature : ItemFeatureDefinition
{
    [ContentReference(ContentReferenceKind.Disease)]
    public string diseaseId = string.Empty;
    [Min(1)] public int doses = 1;

    public override string FeatureId => "vaccine";
    public override bool RequiresProductionOutputInstanceState => false;

    public override IEnumerable<string> Validate(ItemDefinitionSO owner)
    {
        if (string.IsNullOrWhiteSpace(diseaseId))
        {
            yield return "Vaccine feature has no disease ID.";
        }
        if (doses < 1)
        {
            yield return "Vaccine feature must contain at least one dose.";
        }
    }
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class PathogenSampleItemFeature : ItemFeatureDefinition
{
    [ContentReference(ContentReferenceKind.Disease)]
    public string diseaseId = string.Empty;

    public override string FeatureId => "pathogen-sample";
    public override bool RequiresProductionOutputInstanceState => false;

    public override IEnumerable<string> Validate(ItemDefinitionSO owner)
    {
        if (string.IsNullOrWhiteSpace(diseaseId))
        {
            yield return "Pathogen sample feature has no disease ID.";
        }
    }
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class MedicalProcedureSupplyItemFeature : ItemFeatureDefinition
{
    [ContentReference("SurgicalProcedureSO", "ProcedureId")]
    public string procedureId = string.Empty;
    public override string FeatureId => "medical-procedure-supply";
    public override bool RequiresProductionOutputInstanceState => false;

    public override IEnumerable<string> Validate(ItemDefinitionSO owner)
    {
        if (string.IsNullOrWhiteSpace(procedureId))
        {
            yield return "Medical procedure supply has no procedure ID.";
        }
    }
}

public enum CropTreatmentKind
{
    PestLure = 0,
    BotanicalPesticide = 1,
    Fungicide = 2
}

public readonly struct CropTreatmentPolicy
{
    public CropTreatmentPolicy(
        CropTreatmentKind kind,
        int quantityPerApplication,
        float requiredWork,
        float effectAmount,
        int cooldownDays)
    {
        Kind = kind;
        QuantityPerApplication = quantityPerApplication;
        RequiredWork = requiredWork;
        EffectAmount = effectAmount;
        CooldownDays = cooldownDays;
    }

    public CropTreatmentKind Kind { get; }
    public int QuantityPerApplication { get; }
    public float RequiredWork { get; }
    public float EffectAmount { get; }
    public int CooldownDays { get; }
    public bool IsValid => QuantityPerApplication > 0
        && RequiredWork > 0f
        && !float.IsNaN(RequiredWork)
        && !float.IsInfinity(RequiredWork)
        && EffectAmount > 0f
        && !float.IsNaN(EffectAmount)
        && !float.IsInfinity(EffectAmount)
        && CooldownDays >= 0;
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class CropTreatmentItemFeature : ItemFeatureDefinition
{
    public CropTreatmentKind treatmentKind;
    [Min(1)] public int quantityPerApplication = 1;
    [Min(0.1f)] public float requiredWork = 1f;
    [Min(0.1f)] public float effectAmount = 1f;
    [Min(0)] public int cooldownDays = 1;
    public override string FeatureId => "crop-treatment";
    public override bool RequiresProductionOutputInstanceState => false;

    public CropTreatmentPolicy ToPolicy() => new(
        treatmentKind,
        quantityPerApplication,
        requiredWork,
        effectAmount,
        cooldownDays);

    public override IEnumerable<string> Validate(ItemDefinitionSO owner)
    {
        if (!Enum.IsDefined(typeof(CropTreatmentKind), treatmentKind))
            yield return "Crop treatment kind is invalid.";
        if (!ToPolicy().IsValid)
            yield return "Crop treatment quantity, work, effect, or cooldown is invalid.";
    }
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class SubstanceItemFeature : ItemFeatureDefinition
{
    public string substanceId = string.Empty;
    public SubstanceUseClass useClass;
    [Range(0f, 1f)] public float addictionChance;
    [Range(0f, 1f)] public float overdoseChance;
    [Min(0f)] public float toleranceGain;
    [Min(0f)] public float withdrawalPerHour;
    public float moodEffect;
    public float workSpeedEffect;
    public float combatEffect;
    [Range(0f, 1f)] public float fatigueAccumulationReduction;
    [Min(0f)] public float researchSpeedEffect;
    public bool suppressesPerceivedPain;
    [Min(1f)] public float durationSeconds = 120f;

    public override string FeatureId => "substance";
    public override bool RequiresProductionOutputInstanceState => false;

    public override IEnumerable<string> Validate(ItemDefinitionSO owner)
    {
        if (owner is not ResourceItemDefinitionSO)
        {
            yield return "Substance features require a resource-item definition owner.";
        }

        string normalizedId = substanceId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedId))
        {
            yield return "Substance feature has no stable substance ID.";
        }
        if (durationSeconds < 1f)
        {
            yield return "Substance duration must be at least one second.";
        }
        if (float.IsNaN(fatigueAccumulationReduction)
            || float.IsInfinity(fatigueAccumulationReduction)
            || fatigueAccumulationReduction < 0f
            || fatigueAccumulationReduction > 1f)
        {
            yield return "Substance fatigue accumulation reduction must be finite and between zero and one.";
        }
        if (float.IsNaN(researchSpeedEffect)
            || float.IsInfinity(researchSpeedEffect)
            || researchSpeedEffect < 0f)
        {
            yield return "Substance research speed effect must be finite and nonnegative.";
        }
    }
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class FacilitySupplyItemFeature : ItemFeatureDefinition
{
    [Min(0f)] public float fuelValue;
    [Min(0f)] public float nutritionValue;
    public bool feedEligible;

    public override string FeatureId => "facility-supply";
    public override bool RequiresProductionOutputInstanceState => false;

    public override IEnumerable<string> Validate(ItemDefinitionSO owner)
    {
        if (fuelValue <= 0f && (!feedEligible || nutritionValue <= 0f))
        {
            yield return "Facility-supply feature provides neither fuel nor feed value.";
        }
    }
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class EquipmentItemFeature : ItemFeatureDefinition
{
    [ContentReference("CombatEquipmentDefinitionSO", "EquipmentId")]
    public string equipmentDefinitionId = string.Empty;
    public override string FeatureId => "equipment";

    public override IEnumerable<string> Validate(ItemDefinitionSO owner)
    {
        if (string.IsNullOrWhiteSpace(equipmentDefinitionId))
        {
            yield return "Equipment feature has no equipment definition ID.";
        }

        if (owner.MaxStack != 1)
        {
            yield return "Equipment items must have a max stack of one.";
        }
    }
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class InstalledSurgicalPartEffectItemFeature : ItemFeatureDefinition
{
    public List<GameplayEffectBinding> effects = new();

    public override string FeatureId => "installed-surgical-part-effects";
    public override bool RequiresProductionOutputInstanceState => true;

    public override IEnumerable<string> Validate(ItemDefinitionSO owner)
    {
        if (owner.MaxStack != 1)
        {
            yield return "Surgical parts with installed effects must have a max stack of one.";
        }

        GameplayEffectSourceRef source = new(
            GameplayEffectSourceKind.SurgicalPart,
            owner.ItemId);
        HashSet<string> bindings = new(StringComparer.Ordinal);
        foreach (GameplayEffectBinding binding in effects
                     ?? new List<GameplayEffectBinding>())
        {
            if (binding == null)
            {
                yield return "Installed surgical-part effect binding is null.";
                continue;
            }
            if (!binding.IsValidFor(source, out string reason))
            {
                yield return reason;
            }
            if (!bindings.Add(binding.bindingId?.Trim() ?? string.Empty))
            {
                yield return $"Duplicate installed surgical-part binding '{binding.bindingId}'.";
            }
            if (binding.definition != null
                && binding.definition.Operation is not (
                    GameplayEffectOperation.AddFlat
                    or GameplayEffectOperation.AddPercent
                    or GameplayEffectOperation.Multiply))
            {
                yield return $"Installed surgical-part binding '{binding.bindingId}' uses an unsupported operation.";
            }
        }

        if (bindings.Count == 0)
        {
            yield return "Installed surgical-part effects feature has no bindings.";
        }
    }
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class AmmunitionItemFeature : ItemFeatureDefinition
{
    public string ammunitionKindId = string.Empty;
    public override string FeatureId => "ammunition";
    public override bool RequiresProductionOutputInstanceState => true;

    public override IEnumerable<string> Validate(ItemDefinitionSO owner)
    {
        if (owner != null && !owner.TryGetFeature(out CombatAmmunitionProfileItemFeature _))
            yield return "Ammunition requires an authored combat profile feature.";
        if (string.IsNullOrWhiteSpace(ammunitionKindId)
            || !string.Equals(
                ammunitionKindId,
                ammunitionKindId.Trim(),
                StringComparison.Ordinal))
        {
            yield return "Ammunition feature has a noncanonical ammunition kind ID.";
        }
    }
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class CombatAmmunitionProfileItemFeature : ItemFeatureDefinition
{
    private const CombatSpecialEffectFlags AllEffects =
        CombatSpecialEffectFlags.Burning
        | CombatSpecialEffectFlags.SmokeScreen
        | CombatSpecialEffectFlags.Scatter
        | CombatSpecialEffectFlags.SignalSupport
        | CombatSpecialEffectFlags.ConstructPiercing
        | CombatSpecialEffectFlags.RuneDamage
        | CombatSpecialEffectFlags.Tranquilized
        | CombatSpecialEffectFlags.ManaBlocked;

    [SerializeField] private CombatSpecialEffectFlags effects;
    [SerializeField] private float damageMultiplier = 1f;
    [SerializeField] private float penetrationMultiplier = 1f;
    [SerializeField] private float suppressionMultiplier = 1f;
    [SerializeField] private float statusPotency;
    [SerializeField] private float targetAirborneExposure;
    [SerializeField] private int statusTurns;
    [SerializeField] private bool nonlethal;

    public override string FeatureId => "combat-ammunition-profile";
    public override bool RequiresProductionOutputInstanceState => false;

    public CombatAmmunitionProfile CreateSnapshot()
    {
        foreach (string error in Validate(null))
        {
            throw new InvalidOperationException(
                "Combat ammunition profile is invalid: " + error);
        }

        return new CombatAmmunitionProfile(
            effects,
            damageMultiplier,
            penetrationMultiplier,
            suppressionMultiplier,
            statusPotency,
            statusTurns,
            nonlethal,
            targetAirborneExposure);
    }

    public override IEnumerable<string> Validate(ItemDefinitionSO owner)
    {
        if ((effects & ~AllEffects) != 0)
        {
            yield return "Combat ammunition profile has undefined effect flags.";
        }
        if (!IsFiniteNonnegative(damageMultiplier))
        {
            yield return "Combat ammunition profile damage multiplier must be finite and nonnegative.";
        }
        if (!IsFiniteNonnegative(penetrationMultiplier))
        {
            yield return "Combat ammunition profile penetration multiplier must be finite and nonnegative.";
        }
        if (!IsFiniteNonnegative(suppressionMultiplier))
        {
            yield return "Combat ammunition profile suppression multiplier must be finite and nonnegative.";
        }
        if (!IsFiniteNonnegative(statusPotency))
        {
            yield return "Combat ammunition profile status potency must be finite and nonnegative.";
        }
        if (!IsFiniteNonnegative(targetAirborneExposure))
        {
            yield return "Combat ammunition profile airborne exposure must be finite and nonnegative.";
        }
        if (statusTurns < 0)
        {
            yield return "Combat ammunition profile status turns must be nonnegative.";
        }
    }

#if UNITY_EDITOR
    public void Configure(CombatAmmunitionProfile profile)
    {
        effects = profile.Effects;
        damageMultiplier = profile.DamageMultiplier;
        penetrationMultiplier = profile.PenetrationMultiplier;
        suppressionMultiplier = profile.SuppressionMultiplier;
        statusPotency = profile.StatusPotency;
        statusTurns = profile.StatusTurns;
        nonlethal = profile.Nonlethal;
        targetAirborneExposure = profile.TargetAirborneExposure;
    }
#endif

    private static bool IsFiniteNonnegative(float value) =>
        !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f;
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class InstallationItemFeature : ItemFeatureDefinition
{
    [ContentReference(ContentReferenceKind.BuildingNumeric)]
    public int buildingDefinitionId = -1;
    public override string FeatureId => "facility-installation";

    public override IEnumerable<string> Validate(ItemDefinitionSO owner)
    {
        if (buildingDefinitionId < 0)
        {
            yield return "Facility-installation feature has no building definition ID.";
        }

        if (owner.MaxStack != 1)
        {
            yield return "Facility installation kits must have a max stack of one.";
        }
    }
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class BlueprintItemFeature : ItemFeatureDefinition
{
    [ContentReference("FacilityBlueprintSO", "id", emptyNumericId: -1)]
    public int blueprintDefinitionId = -1;
    [ContentReference(ContentReferenceKind.Research)]
    public string targetResearchId = string.Empty;
    public override string FeatureId => "research-blueprint";

    public override IEnumerable<string> Validate(ItemDefinitionSO owner)
    {
        if (blueprintDefinitionId < 0)
        {
            yield return "Research-blueprint feature has no blueprint definition ID.";
        }

        if (owner.MaxStack != 1)
        {
            yield return "Research blueprints must have a max stack of one.";
        }
    }
}

public static class EvolutionCatalystItemIdentity
{
    private const string CatalystPrefix = "evolution:catalyst:";
    private const string ResiduePrefix = "evolution:residue:";

    public static string BuildCatalyst(string family, int progressionLevel)
    {
        EvolutionCatalystProgression.RequireValid(progressionLevel);
        return $"{CatalystPrefix}{NormalizeFamily(family)}:{progressionLevel}";
    }

    public static string BuildResidue(int progressionLevel)
    {
        EvolutionCatalystProgression.RequireValid(progressionLevel);
        return $"{ResiduePrefix}{progressionLevel}";
    }

    public static bool TryResolve(
        string itemId,
        out string family,
        out int progressionLevel,
        out int potency,
        out bool residue)
    {
        residue = false;
        if (TryResolveCatalyst(
                itemId,
                out family,
                out progressionLevel,
                out potency))
        {
            return true;
        }

        family = string.Empty;
        if (TryResolveResidue(
                itemId,
                out progressionLevel,
                out potency))
        {
            family = "universal";
            residue = true;
            return true;
        }

        return false;
    }

    public static bool TryResolveCatalyst(
        string itemId,
        out string family,
        out int progressionLevel,
        out int potency)
    {
        family = string.Empty;
        progressionLevel = 0;
        potency = 0;
        string normalized = itemId?.Trim() ?? string.Empty;
        if (!normalized.StartsWith(CatalystPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        string payload = normalized.Substring(CatalystPrefix.Length);
        int separator = payload.LastIndexOf(':');
        if (separator <= 0
            || !int.TryParse(
                payload.Substring(separator + 1),
                out progressionLevel)
            || !EvolutionCatalystProgression.IsValid(progressionLevel))
        {
            return false;
        }

        family = NormalizeFamily(payload.Substring(0, separator));
        potency = EvolutionCatalystProgression.GetPotencyGrade(
            progressionLevel);
        return true;
    }

    public static bool TryResolveResidue(
        string itemId,
        out int progressionLevel,
        out int potency)
    {
        progressionLevel = 0;
        potency = 0;
        string normalized = itemId?.Trim() ?? string.Empty;
        if (!normalized.StartsWith(ResiduePrefix, StringComparison.Ordinal)
            || !int.TryParse(
                normalized.Substring(ResiduePrefix.Length),
                out progressionLevel)
            || !EvolutionCatalystProgression.IsValid(progressionLevel))
        {
            return false;
        }

        potency = EvolutionCatalystProgression.GetPotencyGrade(
            progressionLevel);
        return true;
    }

    private static string NormalizeFamily(string family)
    {
        string normalized = family?.Trim().ToLowerInvariant() ?? string.Empty;
        if (normalized.StartsWith("catalyst:", StringComparison.Ordinal))
        {
            normalized = normalized.Substring("catalyst:".Length);
        }

        return string.IsNullOrWhiteSpace(normalized)
            ? "universal"
            : normalized.Replace(':', '-');
    }
}

public static class EvolutionCatalystProgression
{
    public const int MaximumLevel = 21;
    public const int MaximumPotencyGrade = 5;

    public static bool IsValid(int progressionLevel)
    {
        return progressionLevel >= 1 && progressionLevel <= MaximumLevel;
    }

    public static void RequireValid(int progressionLevel)
    {
        if (!IsValid(progressionLevel))
        {
            throw new ArgumentOutOfRangeException(
                nameof(progressionLevel),
                progressionLevel,
                $"Evolution catalyst progression must be 1-{MaximumLevel}.");
        }
    }

    public static int GetPotencyGrade(int progressionLevel)
    {
        RequireValid(progressionLevel);
        return 1
            + (progressionLevel - 1)
            * MaximumPotencyGrade
            / MaximumLevel;
    }
}

[Serializable]
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class EvolutionCatalystItemFeature : ItemFeatureDefinition
{
    public const int MaximumPotency =
        EvolutionCatalystProgression.MaximumPotencyGrade;

    public string family = string.Empty;
    [Range(1, MaximumPotency)] public int potency = 1;
    public bool residue;
    public override string FeatureId => "evolution-catalyst";
    public override bool RequiresProductionOutputInstanceState => false;

    public override IEnumerable<string> Validate(ItemDefinitionSO owner)
    {
        if (!residue && string.IsNullOrWhiteSpace(family))
        {
            yield return "Evolution catalyst has no family.";
        }

        if (potency < 1 || potency > MaximumPotency)
        {
            yield return $"Evolution catalyst potency must be 1-{MaximumPotency}.";
        }

        if (owner == null
            || !EvolutionCatalystItemIdentity.TryResolve(
                owner.ItemId,
                out string expectedFamily,
                out _,
                out int expectedPotency,
                out bool expectedResidue))
        {
            yield return "Evolution catalyst feature requires a catalyst or residue item ID.";
            yield break;
        }

        if (!string.Equals(family, expectedFamily, StringComparison.Ordinal)
            || potency != expectedPotency
            || residue != expectedResidue)
        {
            yield return "Evolution catalyst feature does not match its item ID semantics.";
        }
    }
}

/// <summary>
/// Canonical immutable authoring definition for every physical item. Optional behavior is
/// composed through feature records; per-instance mutable state never belongs on this asset.
/// </summary>
[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public abstract class ItemDefinitionSO : DataScriptableObject
{
    public const string UnifiedResourcePath = "SO";

    [Header("Identity")]
    [ContentIdentity]
    [SerializeField] private string itemId = string.Empty;
    [SerializeField] private string displayName = string.Empty;
    [TextArea, SerializeField] private string description = string.Empty;

    [Header("Physical")]
    [SerializeField] private StockCategory stockCategory = StockCategory.General;
    [Min(0.01f), SerializeField] private float unitWeight = 1f;
    [Min(1), SerializeField] private int maxStack = 75;
    [SerializeField] private Sprite sprite;

    [Header("Economy")]
    [Min(0), SerializeField] private int unitPrice = 1;

    [Header("Capabilities")]
    [SerializeReference] private List<ItemFeatureDefinition> features = new();

    public ItemDefinitionId StableId => new(itemId);
    public string ItemId => StableId.Value;
    public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? ItemId : displayName.Trim();
    public string Description => description?.Trim() ?? string.Empty;
    public StockCategory StockCategory => stockCategory;
    public int UnitPrice => Mathf.Max(0, unitPrice);
    public float UnitWeight => Mathf.Max(0.01f, unitWeight);
    public int MaxStack => Mathf.Max(1, maxStack);
    public Sprite Sprite => sprite;
    public IReadOnlyList<ItemFeatureDefinition> Features => features;

    // Semantic capture reads authored values before gameplay accessors clamp or
    // normalize them, so malformed authority fails instead of hashing a repair.
    internal string AuthoredItemId => itemId;
    internal StockCategory AuthoredStockCategory => stockCategory;
    internal float AuthoredUnitWeight => unitWeight;
    internal int AuthoredMaxStack => maxStack;
    internal int AuthoredUnitPrice => unitPrice;

    public bool TryGetFeature<T>(out T feature) where T : ItemFeatureDefinition
    {
        feature = GetFeatureOrDefault<T>();
        return feature != null;
    }

    public T GetFeatureOrDefault<T>() where T : ItemFeatureDefinition
    {
        if (features == null) return null;
        for (int index = 0; index < features.Count; index++)
            if (features[index] is T match) return match;
        return null;
    }

    public IReadOnlyList<string> ValidateDefinition()
    {
        List<string> errors = new();
        if (!StableId.IsValid)
        {
            errors.Add("Item definition has no stable ID.");
        }

        foreach (IGrouping<string, ItemFeatureDefinition> duplicate in (features ?? new())
                     .Where(feature => feature != null)
                     .GroupBy(feature => feature.FeatureId, StringComparer.Ordinal)
                     .Where(group => group.Count() > 1))
        {
            errors.Add($"Duplicate feature '{duplicate.Key}'.");
        }

        foreach (ItemFeatureDefinition feature in features ?? new())
        {
            if (feature == null)
            {
                errors.Add("Null item feature.");
                continue;
            }

            errors.AddRange(feature.Validate(this).Select(message => $"{feature.FeatureId}: {message}"));
        }

        return errors;
    }

    public DungeonItemDefinition ToDungeonItemDefinition()
    {
        string equipmentId = TryGetFeature(out EquipmentItemFeature equipment)
            ? equipment.equipmentDefinitionId?.Trim() ?? string.Empty
            : string.Empty;
        PackagedLotItemFeature packagedLot =
            GetFeatureOrDefault<PackagedLotItemFeature>();
        return new DungeonItemDefinition(
            ItemId,
            DisplayName,
            Description,
            StockCategory,
            UnitPrice,
            Sprite,
            UnitWeight,
            MaxStack,
            equipmentId,
            this is ResourceItemDefinitionSO resource
                ? resource.Kind
                : ResourceItemKind.Raw,
            packagedLot?.packageTareGrams ?? 0,
            packagedLot?.tareDisposition ?? PackageTareDisposition.None,
            packagedLot?.containerItemId ?? string.Empty);
    }

#if UNITY_EDITOR
    public void ConfigureUnitPrice(int price)
    {
        unitPrice = Mathf.Max(0, price);
    }

    public void ConfigureCore(
        string stableId,
        string name,
        string itemDescription,
        StockCategory category,
        int price,
        float weight,
        int stackLimit,
        Sprite icon = null)
    {
        itemId = ItemDefinitionId.Normalize(stableId);
        displayName = name?.Trim() ?? string.Empty;
        description = itemDescription?.Trim() ?? string.Empty;
        stockCategory = category;
        unitPrice = Mathf.Max(0, price);
        unitWeight = Mathf.Max(0.01f, weight);
        maxStack = Mathf.Max(1, stackLimit);
        sprite = icon;
    }

    public void SetFeature<T>(T feature) where T : ItemFeatureDefinition
    {
        features ??= new List<ItemFeatureDefinition>();
        features.RemoveAll(existing => existing is T);
        if (feature != null)
        {
            features.Add(feature);
        }
    }

    public void RemoveFeature<T>() where T : ItemFeatureDefinition
    {
        features?.RemoveAll(existing => existing is T);
    }
#endif
}
