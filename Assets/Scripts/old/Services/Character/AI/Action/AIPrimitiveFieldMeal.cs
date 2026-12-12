using UnityEngine;

[CreateAssetMenu(menuName = "DungeonStory/AI/Action/Primitive Field Meal", order = 0)]
public sealed class AIPrimitiveFieldMeal : AIPrimitiveSurvivalAction
{
    private static readonly CharacterAiActionDescriptor ActionDescriptor = new(
        CharacterAiBranch.Eat,
        "야전식 섭취",
        CharacterAiActionTags.SelfCare,
        "survival:primitive");
    public override CharacterAiActionDescriptor Descriptor => ActionDescriptor;
#if UNITY_EDITOR
    internal static System.Action<CharacterActor, bool, bool, bool, string> EligibilityObservedForDiagnostics;
#endif
    public override bool CanStart(CharacterActor actor)
    {
        string reason = string.Empty;
        bool needsMeal = actor?.DeprivationQuery?.NeedsPrimitiveMeal(actor, out reason) == true;
        bool pathPending = false;
        bool allowed = needsMeal && CanUsePrimitiveFallback(
            actor, FacilityRole.Meal, CharacterCondition.HUNGER, out pathPending);
#if UNITY_EDITOR
        EligibilityObservedForDiagnostics?.Invoke(actor, needsMeal, allowed, pathPending, reason);
#endif
        return allowed;
    }
    public override float AdjustScore(CharacterActor actor, float baseScore) =>
        PrimitiveScore(actor, CharacterCondition.HUNGER, baseScore);
    public override void Execute(CharacterActor actor)
    {
        if (RevalidateAtExecution(actor))
        {
            actor?.DeprivationCommands?.TryRunPrimitiveMeal(actor, out _);
        }
    }
}
