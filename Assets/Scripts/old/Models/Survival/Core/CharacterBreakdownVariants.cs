using System;
using System.Collections.Generic;

public enum CharacterBreakdownVariant
{
    None = 0,
    FoodBinge = 1,
    FoodSecurityFixation = 2,
    MealProtest = 3,
    ImpulsiveDrink = 4,
    WaterSourceAttachment = 5,
    WaterSearchPanic = 6,
    ExhaustionCollapse = 7,
    BedFixation = 8,
    HypervigilantSleep = 9,
    ReliefPanic = 10,
    AccidentWithdrawal = 11,
    ToiletFixation = 12,
    CompulsiveWash = 13,
    ContaminationAvoidance = 14,
    CleaningFixation = 15,
    LeisureFixation = 16,
    SocialWithdrawal = 17,
    SeekComfort = 18
}

public readonly struct CharacterBreakdownVariantDefinition
{
    public CharacterBreakdownVariantDefinition(
        CharacterBreakdownVariant variant,
        DeprivationKind cause,
        CharacterCondition recoveryNeed,
        string displayName,
        bool requiresAftermath)
    {
        Variant = variant;
        Cause = cause;
        RecoveryNeed = recoveryNeed;
        DisplayName = displayName;
        RequiresAftermath = requiresAftermath;
    }

    public CharacterBreakdownVariant Variant { get; }
    public DeprivationKind Cause { get; }
    public CharacterCondition RecoveryNeed { get; }
    public string DisplayName { get; }
    public bool RequiresAftermath { get; }
}

public static class CharacterBreakdownVariantCatalog
{
    public static IReadOnlyList<CharacterBreakdownVariantDefinition> All { get; } =
        Array.AsReadOnly(new[]
        {
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.FoodBinge, DeprivationKind.Hunger,
                CharacterCondition.HUNGER, "폭식", false),
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.FoodSecurityFixation, DeprivationKind.Hunger,
                CharacterCondition.HUNGER, "식량 확보 집착", false),
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.MealProtest, DeprivationKind.Hunger,
                CharacterCondition.HUNGER, "배급소 앞 항의", false),
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.ImpulsiveDrink, DeprivationKind.Thirst,
                CharacterCondition.THIRST, "충동적 음수", false),
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.WaterSourceAttachment, DeprivationKind.Thirst,
                CharacterCondition.THIRST, "수원 집착", false),
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.WaterSearchPanic, DeprivationKind.Thirst,
                CharacterCondition.THIRST, "물 찾기 패닉", false),
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.ExhaustionCollapse, DeprivationKind.Exhaustion,
                CharacterCondition.SLEEP, "탈진 실신", false),
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.BedFixation, DeprivationKind.Exhaustion,
                CharacterCondition.SLEEP, "침상 집착", false),
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.HypervigilantSleep, DeprivationKind.Exhaustion,
                CharacterCondition.SLEEP, "과민 각성", false),
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.ReliefPanic, DeprivationKind.Bladder,
                CharacterCondition.EXCRETION, "배변 패닉", false),
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.AccidentWithdrawal, DeprivationKind.Bladder,
                CharacterCondition.EXCRETION, "사고 후 위축", true),
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.ToiletFixation, DeprivationKind.Bladder,
                CharacterCondition.EXCRETION, "화장실 집착", false),
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.CompulsiveWash, DeprivationKind.Contamination,
                CharacterCondition.HYGIENE, "강박 세척", false),
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.ContaminationAvoidance, DeprivationKind.Contamination,
                CharacterCondition.HYGIENE, "오염 회피", false),
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.CleaningFixation, DeprivationKind.Contamination,
                CharacterCondition.HYGIENE, "청소 집착", false),
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.LeisureFixation, DeprivationKind.MentalInstability,
                CharacterCondition.FUN, "과몰입", false),
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.SocialWithdrawal, DeprivationKind.MentalInstability,
                CharacterCondition.FUN, "고립·위축", false),
            new CharacterBreakdownVariantDefinition(
                CharacterBreakdownVariant.SeekComfort, DeprivationKind.MentalInstability,
                CharacterCondition.FUN, "위로 요청", false)
        });

    public static bool TryGet(
        CharacterBreakdownVariant variant,
        out CharacterBreakdownVariantDefinition definition)
    {
        for (int index = 0; index < All.Count; index++)
        {
            CharacterBreakdownVariantDefinition candidate = All[index];
            if (candidate.Variant != variant)
                continue;

            definition = candidate;
            return true;
        }

        definition = default;
        return false;
    }
}
