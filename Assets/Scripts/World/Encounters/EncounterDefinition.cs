using System;
using System.Collections.Generic;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Encounters
{
    public enum FactionDisposition { Neutral, Friendly, Hostile }

    public readonly struct FactionRelation
    {
        public string Observer { get; }
        public string Target { get; }
        public FactionDisposition Disposition { get; }
        public FactionRelation(string observer, string target, FactionDisposition disposition)
        {
            EncounterValidation.Text(observer); EncounterValidation.Text(target);
            if (!Enum.IsDefined(typeof(FactionDisposition), disposition)) throw new ArgumentOutOfRangeException(nameof(disposition));
            Observer = observer; Target = target; Disposition = disposition;
        }
    }

    public sealed class FactionRelations
    {
        private readonly Dictionary<(string, string), FactionDisposition> values = new();
        private readonly FactionDisposition unspecified;
        public FactionRelations(IReadOnlyList<FactionRelation> relations, FactionDisposition unspecified)
        {
            if (!Enum.IsDefined(typeof(FactionDisposition), unspecified)) throw new ArgumentOutOfRangeException(nameof(unspecified));
            this.unspecified = unspecified;
            foreach (var row in relations ?? throw new ArgumentNullException(nameof(relations)))
                if (!values.TryAdd((row.Observer, row.Target), row.Disposition)) throw new ArgumentException("Duplicate directional faction relation.");
        }
        public FactionDisposition Between(string observer, string target) =>
            values.TryGetValue((observer, target), out var value) ? value : unspecified;
    }

    public readonly struct EncounterFacts
    {
        public TravelPartyView Decider { get; }
        public TravelPartyView Other { get; }
        public FactionDisposition Relation { get; }
        public bool SawOther { get; }
        public bool SeenByOther { get; }
        public HexCoord Cell { get; }
        public EncounterFacts(TravelPartyView decider, TravelPartyView other, FactionDisposition relation, bool sawOther, bool seenByOther, HexCoord cell)
        { Decider = decider; Other = other; Relation = relation; SawOther = sawOther; SeenByOther = seenByOther; Cell = cell; }
    }

    public abstract class EncounterCondition
    {
        public abstract bool Matches(EncounterFacts facts);
    }
    public sealed class OtherPartyEncounterCondition : EncounterCondition
    {
        private readonly string definition;
        public OtherPartyEncounterCondition(string definition) { EncounterValidation.Text(definition); this.definition = definition; }
        public override bool Matches(EncounterFacts facts) => facts.Other.Definition.Id == definition;
    }
    public sealed class RelationEncounterCondition : EncounterCondition
    {
        private readonly FactionDisposition relation;
        public RelationEncounterCondition(FactionDisposition relation)
        {
            if (!Enum.IsDefined(typeof(FactionDisposition), relation)) throw new ArgumentOutOfRangeException(nameof(relation));
            this.relation = relation;
        }
        public override bool Matches(EncounterFacts facts) => facts.Relation == relation;
    }
    public sealed class SightingEncounterCondition : EncounterCondition
    {
        private readonly bool observerMustSee, mustBeSeen;
        public SightingEncounterCondition(bool observerMustSee, bool mustBeSeen)
        { this.observerMustSee = observerMustSee; this.mustBeSeen = mustBeSeen; }
        public override bool Matches(EncounterFacts facts) => (!observerMustSee || facts.SawOther) && (!mustBeSeen || facts.SeenByOther);
    }

    public abstract class EncounterVisibility
    {
        public abstract int SearchRadius { get; }
        public abstract bool CanObserve(HexWorld map, TravelPartyView observer, TravelPartyView target, HexCoord? contact = null);
    }
    public sealed class DistanceEncounterVisibility : EncounterVisibility
    {
        public override int SearchRadius { get; }
        public DistanceEncounterVisibility(int radius)
        { if (radius < 0) throw new ArgumentOutOfRangeException(nameof(radius)); SearchRadius = radius; }
        public override bool CanObserve(HexWorld map, TravelPartyView observer, TravelPartyView target, HexCoord? contact = null) =>
            contact.HasValue || observer.Cell.DistanceTo(target.Cell) <= SearchRadius;
    }

    public readonly struct EncounterContext
    {
        public string Id { get; }
        public EncounterFacts Facts { get; }
        public EncounterContext(string id, EncounterFacts facts) { Id = id; Facts = facts; }
    }

    // Execution progress belongs to the invoked domain. The encounter saves its operation ID.
    public interface IEncounterAction
    {
        string Id { get; }
        bool TryStart(EncounterContext context, out EncounterActionResult result, out string reason);
        bool TryRead(EncounterContext context, string operationId, out EncounterActionResult result, out string reason);
        bool TryCancel(EncounterContext context, string operationId, out EncounterActionResult result, out string reason);
    }

    public readonly struct EncounterActionResult
    {
        public bool Completed { get; }
        public string OperationId { get; }
        public string Summary { get; }
        public IReadOnlyList<TravelRedirect> Destinations { get; }
        public IReadOnlyList<TravelCapture> Captures { get; }
        public EncounterActionResult(bool completed, string operationId, string summary, IReadOnlyList<TravelRedirect> destinations = null,
            IReadOnlyList<TravelCapture> captures = null)
        {
            if (!completed && string.IsNullOrWhiteSpace(operationId)) throw new ArgumentException("A running encounter requires an operation ID.");
            Completed = completed; OperationId = operationId; Summary = summary ?? "";
            if (destinations == null) Destinations = Array.Empty<TravelRedirect>();
            else
            {
                var copy = new TravelRedirect[destinations.Count]; for (int i = 0; i < copy.Length; i++) copy[i] = destinations[i];
                Destinations = Array.AsReadOnly(copy);
            }
            if (captures == null) Captures = Array.Empty<TravelCapture>();
            else
            {
                if (!completed && captures.Count != 0) throw new ArgumentException("Only a completed encounter can transfer prisoners.");
                var copy = new TravelCapture[captures.Count]; for (int i = 0; i < copy.Length; i++) copy[i] = captures[i];
                Captures = Array.AsReadOnly(copy);
            }
        }
    }

    public sealed class EncounterOption
    {
        public string Id { get; }
        public string Label { get; }
        public IEncounterAction Action { get; }
        public EncounterOption(string id, string label, IEncounterAction action)
        { EncounterValidation.Text(id); EncounterValidation.Text(label); Id = id; Label = label; Action = action ?? throw new ArgumentNullException(nameof(action)); }
    }
    public sealed class EncounterRule
    {
        public string Id { get; }
        public IReadOnlyList<EncounterOption> Options { get; }
        public string AutomaticChoice { get; }
        private readonly EncounterCondition[] conditions;
        public EncounterRule(string id, IReadOnlyList<EncounterCondition> conditions, IReadOnlyList<EncounterOption> options, string automaticChoice = null)
        {
            EncounterValidation.Text(id);
            if (conditions == null || options == null || options.Count == 0) throw new ArgumentException("Encounter conditions and choices are required.");
            Id = id; this.conditions = new EncounterCondition[conditions.Count];
            for (int i = 0; i < conditions.Count; i++) this.conditions[i] = conditions[i] ?? throw new ArgumentException("Null encounter condition.");
            var choices = new EncounterOption[options.Count]; var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < choices.Length; i++)
            { choices[i] = options[i] ?? throw new ArgumentException("Null encounter option."); if (!ids.Add(choices[i].Id)) throw new ArgumentException("Duplicate encounter choice."); }
            Options = Array.AsReadOnly(choices);
            AutomaticChoice = automaticChoice;
            if (!string.IsNullOrWhiteSpace(automaticChoice) && !ids.Contains(automaticChoice))
                throw new ArgumentException("Automatic encounter choice is not offered by this rule.");
        }
        public bool Matches(EncounterFacts facts)
        { foreach (var condition in conditions) if (!condition.Matches(facts)) return false; return true; }
    }
    public sealed class EncounterPartyPolicy
    {
        public string PartyDefinition { get; }
        public EncounterVisibility Visibility { get; }
        public IReadOnlyList<EncounterRule> Rules { get; }
        public EncounterPartyPolicy(string partyDefinition, EncounterVisibility visibility, IReadOnlyList<EncounterRule> rules)
        {
            EncounterValidation.Text(partyDefinition); PartyDefinition = partyDefinition;
            Visibility = visibility ?? throw new ArgumentNullException(nameof(visibility));
            if (rules == null || rules.Count == 0) throw new ArgumentException("A party requires encounter rules.");
            var copy = new EncounterRule[rules.Count]; var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < copy.Length; i++)
            { copy[i] = rules[i] ?? throw new ArgumentException("Null encounter rule."); if (!ids.Add(copy[i].Id)) throw new ArgumentException("Duplicate encounter rule."); }
            Rules = Array.AsReadOnly(copy);
        }
    }

    public sealed class PassEncounterAction : IEncounterAction
    {
        public string Id { get; }
        public PassEncounterAction(string id) { EncounterValidation.Text(id); Id = id; }
        public bool TryStart(EncounterContext context, out EncounterActionResult result, out string reason)
        { result = new EncounterActionResult(true, null, "서로 길을 비켜 지나갔다."); reason = null; return true; }
        public bool TryRead(EncounterContext context, string operationId, out EncounterActionResult result, out string reason)
        { result = default; reason = "지나가기는 진행 중인 작업을 만들지 않습니다."; return false; }
        public bool TryCancel(EncounterContext context, string operationId, out EncounterActionResult result, out string reason) =>
            TryRead(context, operationId, out result, out reason);
    }
    public sealed class RetreatEncounterAction : IEncounterAction
    {
        public string Id { get; }
        public RetreatEncounterAction(string id) { EncounterValidation.Text(id); Id = id; }
        public bool TryStart(EncounterContext context, out EncounterActionResult result, out string reason)
        {
            var party = context.Facts.Decider;
            result = new EncounterActionResult(true, null, "조우를 피해 출발지로 철수했다.", new[] { new TravelRedirect(party.Id, party.Origin) });
            reason = null; return true;
        }
        public bool TryRead(EncounterContext context, string operationId, out EncounterActionResult result, out string reason)
        { result = default; reason = "회피는 여행 경로에 반영됩니다."; return false; }
        public bool TryCancel(EncounterContext context, string operationId, out EncounterActionResult result, out string reason) =>
            TryRead(context, operationId, out result, out reason);
    }
    internal static class EncounterValidation
    {
        internal static void Text(string value)
        { if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Missing encounter identity or label."); }
    }
}
