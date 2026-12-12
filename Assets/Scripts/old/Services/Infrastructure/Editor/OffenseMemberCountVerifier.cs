#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using VContainer;

internal static class OffenseMemberCountVerifier
{
    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_OFFENSE_MEMBER_COUNT_QA") == "1";
    internal const string BeforeName = "Audit.OffenseMemberCount.Before", AfterName = "Audit.OffenseMemberCount.After";
    private static long consumed;

    internal static JObject VerifyActual(IObjectResolver container)
    {
        var actualWorld = container.Resolve<ICharacterWorldQuery>();
        var performance = new CountingPerformance(container.Resolve<ICharacterPerformanceQuery>());
        var standings = container.Resolve<ICharacterSettlementStandingQuery>();
        var world = new World { Characters = actualWorld.Characters.ToArray() };
        var query = new OffenseExpeditionMemberQuery(world, performance, standings);
        var cases = new JArray();
        Compare("Actual");
        int expected = query.GetAvailableMemberCount();
        Check(expected > 0, "Actual party has no eligible expedition members.");
        world.Characters = actualWorld.Characters.Concat(actualWorld.Characters).Append(null).ToArray();
        Compare("DuplicateAndNull");
        Check(query.GetAvailableMemberCount() == expected, "Duplicates changed the count.");
        var excluded = actualWorld.Characters.Where(actor => !OffenseExpeditionService.CanJoinExpedition(actor, out _)
            || !standings.CanJoinExpedition(actor, out _)).ToArray();
        Check(excluded.Length > 0, "Actual party has no excluded candidate.");
        world.Characters = excluded;
        Compare("ExcludedOnly");
        Check(query.GetAvailableMemberCount() == 0, "Excluded candidates were counted.");
        world.Characters = Array.Empty<CharacterActor>();
        Compare("Empty");
        world.Characters = actualWorld.Characters;
        Compare("Repopulated");
        Check(query.GetAvailableMemberCount() == expected, "Population changes were not observed immediately.");

        var runtimeQuery = container.Resolve<IOffenseExpeditionMemberQuery>();
        Check(runtimeQuery.GetAvailableMemberCount() == expected, "Injected count query differs.");
        var snapshot = container.Resolve<IOffenseQuery>().Capture();
        Check(snapshot.IsAvailable && snapshot.AvailableMemberCount == expected, "Campaign summary count differs.");
        return new JObject { ["status"] = "PASS_OFFENSE_MEMBER_COUNT", ["worldActors"] = actualWorld.Characters.Count,
            ["availableMembers"] = expected, ["excludedActors"] = excluded.Length, ["cases"] = cases,
            ["summaryCount"] = snapshot.AvailableMemberCount, ["cacheAdded"] = false };

        void Compare(string name)
        {
            performance.Calls = 0;
            var listed = query.GetAvailableMemberActors();
            int listCalls = performance.Calls;
            performance.Calls = 0;
            int count = query.GetAvailableMemberCount();
            Check(count == listed.Count, name + ": count differs from the sorted list.");
            Check(listCalls == listed.Count * 5 && performance.Calls == 0, name + ": unexpected performance evaluation.");
            cases.Add(new JObject { ["case"] = name, ["count"] = count,
                ["listPerformanceEvaluations"] = listCalls, ["countPerformanceEvaluations"] = performance.Calls });
        }
    }

    internal static Action CreateRawProbe(IObjectResolver container)
    {
        var query = container.Resolve<IOffenseExpeditionMemberQuery>();
        for (int warm = 0; warm < 3; warm++)
        { consumed += query.GetAvailableMemberActors().Count; consumed += query.GetAvailableMemberCount(); }
        var before = new ProfilerMarker(BeforeName);
        var after = new ProfilerMarker(AfterName);
        bool reverse = false;
        return () =>
        {
            if (reverse) { Count(); List(); } else { List(); Count(); }
            reverse = !reverse;
        };
        void List() { using (before.Auto()) for (int i = 0; i < 5; i++) consumed += query.GetAvailableMemberActors().Count; }
        void Count() { using (after.Auto()) for (int i = 0; i < 5; i++) consumed += query.GetAvailableMemberCount(); }
    }

    private sealed class World : ICharacterWorldQuery
    {
        public int CharacterVersion => 1;
        public IReadOnlyList<CharacterActor> Characters { get; set; }
    }

    private sealed class CountingPerformance : ICharacterPerformanceQuery
    {
        private readonly ICharacterPerformanceQuery inner;
        internal int Calls;
        internal CountingPerformance(ICharacterPerformanceQuery inner) { this.inner = inner; }
        public CharacterFunctionalCapacitySnapshot GetFunctionalCapacities(CharacterActor actor)
        { Calls++; return inner.GetFunctionalCapacities(actor); }
        public CharacterPerformanceSnapshot Evaluate(CharacterActor actor, string id, float factor = 1f, GameplayEffectContext context = null)
        { Calls++; return inner.Evaluate(actor, id, factor, context); }
        public CharacterPerformanceSnapshot Evaluate(CharacterActor actor, string id, CharacterPerformanceEvaluationContext context)
        { Calls++; return inner.Evaluate(actor, id, context); }
        public CharacterPerformanceSnapshot EvaluateWork(CharacterActor actor, WorkTypeId work, CharacterPerformanceResultChannel channel, CharacterPerformanceEvaluationContext context)
        { Calls++; return inner.EvaluateWork(actor, work, channel, context); }
        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateDomain(CharacterActor actor, CharacterPerformanceFormulaDomain domain)
        { Calls++; return inner.EvaluateDomain(actor, domain); }
        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateMany(CharacterActor actor, IReadOnlyList<string> ids, CharacterPerformanceEvaluationContext context = null)
        { Calls++; return inner.EvaluateMany(actor, ids, context); }
        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateManyValues(CharacterActor actor, IReadOnlyList<string> ids, CharacterPerformanceEvaluationContext context = null)
        { Calls++; return inner.EvaluateManyValues(actor, ids, context); }
    }

    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
}
#endif
