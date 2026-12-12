using System;

/// <summary>Presentation only: select authored reactions to committed activity facts.</summary>
public sealed class CharacterBubbleTemplateBank
{
    public const int MaxCharacters = 24;
    private readonly ICharacterNarrativeTextQuery text;
    private static readonly char[] UnsafeNameCharacters = { '<', '>', '{', '}', '\n', '\r' };
    private readonly string[] recent = new string[3];
    private uint sequence;
    private int nextRecent;
    public string LastKey { get; private set; } = string.Empty;

    public CharacterBubbleTemplateBank(ICharacterNarrativeTextQuery text, int seed = 0)
    {
        this.text = text ?? throw new ArgumentNullException(nameof(text));
        sequence = unchecked((uint)seed);
    }

    public bool TryBuildLine(CharacterActivityEvent activity, float mood, float patience,
        CharacterBreakdownKind breakdown, out string line)
    {
        line = string.Empty;
        LastKey = string.Empty;
        if (activity == null || !activity.VisibleToPlayer || !activity.BubbleEligible)
            return false;
        // A dead speaker cannot react to their own death notification.
        if (activity.ActionId == "health:death") return false;
        string key = ResolveKey(activity, mood, patience, breakdown);
        if (key == null) return false;
        var choices = text.GetVariants("Bubble." + key);
        int start = (int)(sequence++ % (uint)choices.Count);
        for (int i = 0; i < choices.Count; i++)
        {
            string candidate = choices[(start + i) % choices.Count];
            if (candidate.Contains("{target}"))
            {
                string target = activity.TargetName;
                if (string.IsNullOrWhiteSpace(target) || target.IndexOfAny(UnsafeNameCharacters) >= 0)
                    continue;
                candidate = candidate.Replace("{target}", target.Trim());
            }
            if (candidate.Length == 0 || candidate.Length > MaxCharacters || Array.IndexOf(recent, candidate) >= 0)
                continue;
            line = candidate;
            LastKey = key;
            recent[nextRecent++ % recent.Length] = line;
            return true;
        }
        // Exhausted recent candidates: omit this incidental bubble, do not repeat or invent one.
        return false;
    }

    public static string ResolveKey(CharacterActivityEvent a, float mood, float patience,
        CharacterBreakdownKind breakdown)
    {
        if (a.ActionId == "survival/breakdown")
            return a.ReasonCode switch {
                "Hunger" => "Breakdown.Eat", "Thirst" => "Breakdown.Drink",
                "Bladder" => "Breakdown.Relief", "Contamination" => "Breakdown.Wash",
                "Exhaustion" => "Breakdown.Sleep", _ => "Breakdown.Overwhelmed"
            };
        if (breakdown != CharacterBreakdownKind.None)
            return breakdown switch {
                CharacterBreakdownKind.DesperateEat => "Breakdown.Eat",
                CharacterBreakdownKind.DesperateDrink => "Breakdown.Drink",
                CharacterBreakdownKind.DesperateRelief => "Breakdown.Relief",
                CharacterBreakdownKind.DesperateWash => "Breakdown.Wash",
                CharacterBreakdownKind.Collapse => "Breakdown.Sleep",
                _ => "Breakdown.Overwhelmed"
            };
        if (a.OutcomeId == CharacterActivityOutcomes.Failed || a.OutcomeId == CharacterActivityOutcomes.Blocked)
            return patience < 0.85f ? "Blocked.Impatient" : "Blocked";
        if (a.OutcomeId == CharacterActivityOutcomes.Cancelled) return "Cancelled";
        if (a.ActionId == "macro:complain" || a.ActionId == "staff-discontent"
            || a.ReasonCode == "species-discontent")
            return a.Sentiment > 0f ? "Calmed" : "Discontent";
        if (a.ActionId == "health:damage") return "Hurt";
        if (a.ActionId == "health:heal") return "Healed";
        if (a.OutcomeId == CharacterActivityOutcomes.Completed)
        {
            switch (a.ActionId)
            {
                case "survival:field-meal": return "Ate";
                case "survival:drink": case "survival:routine-drink": return "Drank";
                case "survival:floor-rest": return "Rested";
                case "survival:bucket-wash": return "Washed";
                case "survival:field-relief": case "survival:temporary-toilet": return "Relieved";
            }
        }
        switch (a.KindId)
        {
            case CharacterActivityKinds.Work:
            case CharacterActivityKinds.Stock:
                if (a.OutcomeId == CharacterActivityOutcomes.Completed)
                    return mood < 35f ? "WorkDone.Low" : mood > 70f ? "WorkDone.High" : "WorkDone";
                return "Working";
            case CharacterActivityKinds.FacilityUse:
            case CharacterActivityKinds.Shopping:
                return a.OutcomeId == CharacterActivityOutcomes.Completed ? "Used" : "Visiting";
            case CharacterActivityKinds.Health: return "SelfCare";
            case CharacterActivityKinds.Wait: return patience < 0.85f ? "Wait.Impatient" : "Wait";
            case CharacterActivityKinds.Social: return mood < 35f ? "Social.Low" : "Social";
            case CharacterActivityKinds.Combat: return "Combat";
            case CharacterActivityKinds.Command: return "Command";
            case CharacterActivityKinds.Duty: return "Duty";
            case CharacterActivityKinds.Lifecycle:
                return a.OutcomeId == CharacterActivityOutcomes.Returned ? "Returned"
                    : a.OutcomeId == CharacterActivityOutcomes.Departed ? "Departing" : "Changed";
            case CharacterActivityKinds.FreeText: return "Observed";
            default: return null;
        }
    }
}
