#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using VContainer;

internal static class MeaningfulFactIdVerifier
{
    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_MEANINGFUL_IDS_QA") == "1";
    private static readonly string[] Groups = { "Empty", "1000", "Saved", "Actual" };
    internal static readonly string[] MarkerNames = Groups.SelectMany(g => new[] { "Audit.MeaningfulIds." + g + ".Before", "Audit.MeaningfulIds." + g + ".After" }).ToArray();
    private static long consumed;

    internal static JObject Controlled()
    {
        var saved = SavedLedgers(); var first = Fact("legacy", "a");
        string projected = CharacterAcquiredTraitEvidenceProjection.Project(first);
        var cases = new[] {
            Ledger(), Ledger(first), Ledger(Fact("legacy", "a"), Fact("legacy", "a")),
            Ledger(Fact("legacy", "a"), Fact("legacy", "b")),
            Ledger(Fact("legacy", "a"), Fact("legacy", "a", (CharacterNarrativeDomain)1)),
            Ledger(Fact("Legacy", "a"), Fact("legacy", "a")),
            Ledger(Fact("legacy", "a"), Fact("legacy", "b", meaningful: false)),
            Ledger(first, Fact(projected, "b"), Fact(projected, "c")),
            Large(), saved[0], saved[1] };
        foreach (var ledger in cases)
        {
            RequireValid(ledger);
            Check(Original(ledger).SetEquals(CharacterAcquiredTraitStateValidator.CollectMeaningfulFactIds(ledger)), "Projected/legacy membership differs.");
        }
        Check(CharacterAcquiredTraitStateValidator.CollectMeaningfulFactIds(cases[2]).Contains("legacy"), "Repeated identical tuple lost its alias.");
        Check(!CharacterAcquiredTraitStateValidator.CollectMeaningfulFactIds(cases[3]).Contains("legacy"), "Ambiguous subject alias was accepted.");
        Check(!CharacterAcquiredTraitStateValidator.CollectMeaningfulFactIds(cases[4]).Contains("legacy"), "Ambiguous domain alias was accepted.");
        Check(CharacterAcquiredTraitStateValidator.CollectMeaningfulFactIds(cases[7]).Contains(projected), "Canonical ID was removed by an alias collision.");
        var missingEvents = Fact("invalid", "a"); missingEvents.sourceEventIds = null;
        var negative = Fact("invalid", "a"); negative.count = -1;
        var wrongMilestone = Fact("invalid", "a"); wrongMilestone.milestoneCount = 0;
        var invalid = new[] { (CharacterNarrativeLedger)null, new CharacterNarrativeLedger { facts = null }, Ledger((CharacterNarrativeFact)null), Ledger(missingEvents), Ledger(negative), Ledger(wrongMilestone) };
        foreach (var ledger in invalid)
        {
            Check(!CharacterAcquiredTraitMeaningfulLedgerValidator.TryValidate(ledger, out var failure), "Invalid fixture was accepted.");
            var issues = CharacterAcquiredTraitStateValidator.ValidatePersistentState(new(), ledger);
            Check(issues.Any(i => i.Code == CharacterAcquiredTraitValidationIssueCode.InvalidLedger && i.Message == failure), "Ledger rejection changed.");
        }
        // Revalidate on the next query after an input mutation; no validity survives a call.
        var changed = Ledger(Fact("changing", "a")); RequireValid(changed);
        changed.facts[0].count = -1;
        Check(CharacterAcquiredTraitStateValidator.ValidatePersistentState(new(), changed).Any(i => i.Code == CharacterAcquiredTraitValidationIssueCode.InvalidLedger), "Ledger validity leaked between calls.");
        return new JObject { ["status"] = "PASS_MEANINGFUL_IDS_CONTROLLED", ["set_comparisons"] = cases.Length,
            ["ledger_failure_cases"] = invalid.Length, ["mutation_revalidated"] = true,
            ["projection_regression"] = EmptyAcquiredProjectionVerifier.Controlled() };
    }

    internal static JObject Actual(IObjectResolver container, IReadOnlyList<CharacterActor> actors)
    {
        var rows = new JArray();
        foreach (var actor in actors.Take(4))
        {
            var ledger = actor.Progression.NarrativeLedger; RequireValid(ledger);
            var ids = CharacterAcquiredTraitStateValidator.CollectMeaningfulFactIds(ledger);
            Check(Original(ledger).SetEquals(ids), "Actual ledger IDs differ.");
            rows.Add(new JObject { ["actor"] = actor.Identity?.PersistentId, ["facts"] = ledger.facts.Count, ["ids"] = ids.Count });
        }
        return new JObject { ["status"] = "PASS_ACTUAL_MEANINGFUL_IDS", ["actors"] = rows,
            ["projection_regression"] = EmptyAcquiredProjectionVerifier.Actual(container, actors) };
    }

    internal static Action CreateRawProbe(IObjectResolver container, CharacterActor actor)
    {
        var inputs = new[] { Ledger(), Large(), SavedLedgers()[0], actor.Progression.NarrativeLedger };
        foreach (var ledger in inputs)
        { RequireValid(ledger); Check(Original(ledger).SetEquals(CharacterAcquiredTraitStateValidator.CollectMeaningfulFactIds(ledger)), "Probe IDs differ."); }
        var markers = MarkerNames.Select(n => new ProfilerMarker(n)).ToArray(); bool reverse = false;
        return () => {
            for (int group = 0; group < inputs.Length; group++)
                if (reverse) { Run(group, false); Run(group, true); } else { Run(group, true); Run(group, false); }
            reverse = !reverse;
        };
        void Run(int group, bool old)
        {
            using (markers[group * 2 + (old ? 0 : 1)].Auto()) for (int call = 0; call < 5; call++)
                consumed += (old ? Original(inputs[group]) : CharacterAcquiredTraitStateValidator.CollectMeaningfulFactIds(inputs[group])).Count;
        }
    }

    // Original meaningful-ID phase, including its redundant second ledger validation.
    private static HashSet<string> Original(CharacterNarrativeLedger ledger)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (CharacterAcquiredTraitMeaningfulLedgerValidator.TryValidate(ledger, out _))
        {
            var facts = ledger.Facts.Where(f => f != null && f.milestoneCount > 0).ToArray();
            var projected = facts.Select(f => (Fact: f, ProjectedId: CharacterAcquiredTraitEvidenceProjection.Project(f))).ToArray();
            ids.UnionWith(projected.Select(p => p.ProjectedId));
            foreach (var group in projected.GroupBy(p => p.Fact.factId?.Trim() ?? string.Empty, StringComparer.Ordinal))
                if (group.Key.Length > 0 && group.Select(p => p.ProjectedId).Distinct(StringComparer.Ordinal).Count() == 1) ids.Add(group.Key);
        }
        return ids;
    }
    private static CharacterNarrativeLedger[] SavedLedgers()
    {
        var actors = AcquiredTraitEffectValidationDebugScenarios.SavedActors();
        return new[] { actors[0]["narrative"].ToObject<CharacterNarrativeLedger>(), actors[2]["narrative"].ToObject<CharacterNarrativeLedger>() };
    }
    private static CharacterNarrativeLedger Large() => new() { facts = Enumerable.Range(0, 1000).Select(i => Fact("qa:fact:" + i / 2, "qa:subject:" + i % 2)).ToList() };
    private static CharacterNarrativeLedger Ledger(params CharacterNarrativeFact[] facts) => new() { facts = facts.ToList() };
    private static CharacterNarrativeFact Fact(string id, string subject, CharacterNarrativeDomain domain = default, bool meaningful = true) => new()
    { domain = domain, factId = id, subjectId = subject, count = meaningful ? 1 : 0, milestoneCount = meaningful ? 1 : 0, sourceEventIds = meaningful ? new() { "qa:event" } : new() };
    private static void RequireValid(CharacterNarrativeLedger ledger) => Check(CharacterAcquiredTraitMeaningfulLedgerValidator.TryValidate(ledger, out _), "Benchmark requires a valid ledger.");
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
#endif
