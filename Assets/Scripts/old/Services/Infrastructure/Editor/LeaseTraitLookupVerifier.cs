#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;
using VContainer;
using static ExtremeTraitRuleAccess;

internal static class LeaseTraitLookupVerifier
{
    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_LEASE_LOOKUP_QA") == "1";
    internal static readonly string[] MarkerNames = new[] { "None100", "TenIdle100", "AllIdle100", "AllLive100", "Paused100" }
        .SelectMany(group => new[] { "Audit.LeaseLookup." + group + ".Before", "Audit.LeaseLookup." + group + ".After" }).ToArray();
    private static readonly List<GameObject> Hosts = new();
    private static Group[] groups;
    private static long consumed;

    internal static JObject VerifyActual(IObjectResolver container)
    {
        var actors = container.Resolve<ICharacterWorldQuery>().Characters.Where(a => a != null && !a.IsDead).ToArray();
        Check(actors.Length > 0, "Actual actors missing.");
        int actualTraits = 0;
        foreach (var actor in actors)
        {
            var oldRule = OldResolveRule<ProductionLimitBreakRule>(actor, 305, ExtremeTraitRuntime.ProductionLimitBreakRuleId, out var oldTrait);
            var newRule = ResolveRule<ProductionLimitBreakRule>(actor, 305, ExtremeTraitRuntime.ProductionLimitBreakRuleId, out var newTrait, initializedOnly: true);
            Check(ReferenceEquals(oldRule, newRule) && oldTrait == newTrait, "Actual selected trait lookup differs.");
            if (newRule != null) actualTraits++;
        }
        var ordinary = Fixture(actors[0], 101, "ordinary");
        var production = Fixture(actors[0], 305, "production");
        var before = new CharacterIdentityStateStore(); var after = new CharacterIdentityStateStore();
        var oldCommands = new ExtremeTraitRuntime(before); var newCommands = new ExtremeTraitRuntime(after);
        foreach (var runtime in new[] { oldCommands, newCommands })
            Check(runtime.TryBeginProductionLimitBreak(production, "qa:lease", 10f, out _), "Lease did not begin.");
        Compare(14f, false);
        foreach (var runtime in new[] { oldCommands, newCommands })
            Check(runtime.RefreshProductionLimitBreak(production, "qa:lease", 14f), "Matching work did not renew lease.");
        Compare(18f, false); Compare(19f, false);
        var saved = JsonConvert.DeserializeObject<CharacterIdentityRuntimeStateSaveData[]>(JsonConvert.SerializeObject(before.Capture()));
        var traits = production.Progression.ResolveSelectedTraits();
        before.Restore(saved, traits); after.Restore(saved, traits);
        var clock = new Clock { Time = 19f, IsPaused = true };
        var world = new World(new[] { production });
        var nativeClock = new ExtremeTraitLeaseClock(newCommands, world, clock);
        nativeClock.Tick(); nativeClock.Tick();
        Check(Snapshot(before) == Snapshot(after), "Paused boundary changed lease state.");
        clock.Time = 19.01f; clock.IsPaused = false;
        OldTick(before, world, clock); nativeClock.Tick();
        Check(Snapshot(before) == Snapshot(after) && !Read<ProductionLimitBreakRuntimeState>(after,
            production, traits[0], ExtremeTraitRuntime.ProductionLimitBreakRuleId).active, "Restored lease expiry differs.");
        Compare(20f, false);

        foreach (var runtime in new[] { oldCommands, newCommands })
        {
            Check(!runtime.CanBeginProductionLimitBreak(production, "qa:cooldown", 20f), "Aftermath cooldown disappeared.");
        }
        before.Restore(Array.Empty<CharacterIdentityRuntimeStateSaveData>(), traits);
        after.Restore(Array.Empty<CharacterIdentityRuntimeStateSaveData>(), traits);
        foreach (var runtime in new[] { oldCommands, newCommands })
        {
            runtime.TryBeginProductionLimitBreak(production, "qa:end", 30f, out _);
            runtime.EndProductionLimitBreak(production, "other", 31f);
        }
        Compare(35f, false);
        foreach (var runtime in new[] { oldCommands, newCommands }) runtime.EndProductionLimitBreak(production, "qa:end", 35f);
        Compare(36f, false);
        ApplyTrait(production, 101);
        Check(!OldExpire(before, production, 100f) && !newCommands.ExpireProductionLimitBreak(production, 100f), "Removed trait still expired.");
        ApplyTrait(production, 305);
        Check(ResolveRule<ProductionLimitBreakRule>(production, 305, ExtremeTraitRuntime.ProductionLimitBreakRuleId,
            out _, initializedOnly: true) != null, "Reapplied trait was hidden by stale lookup.");
        Check(!OldExpire(before, ordinary, 100f) && !newCommands.ExpireProductionLimitBreak(ordinary, 100f), "Unrelated trait was treated as production limit break.");
        CompareRule<LastStandRule>(301, ExtremeTraitRuntime.LastStandRuleId);
        CompareRule<ForbiddenResearchLeapRule>(302, ExtremeTraitRuntime.ForbiddenLeapRuleId);
        CompareRule<MiracleSurgeryRule>(303, ExtremeTraitRuntime.MiracleSurgeryRuleId);
        CompareRule<GoldenHarvestRule>(304, ExtremeTraitRuntime.GoldenHarvestRuleId);
        CompareRule<ProductionLimitBreakRule>(305, ExtremeTraitRuntime.ProductionLimitBreakRuleId);
        CompareRule<ArcaneOverchargeRule>(306, ExtremeTraitRuntime.ArcaneOverchargeRuleId);
        ApplyTrait(production, 305);
        Check(ResolveRule<LastStandRule>(production, 305, ExtremeTraitRuntime.ProductionLimitBreakRuleId, out _) == null
            && ResolveRule<ProductionLimitBreakRule>(production, 305, "wrong-rule", out _) == null,
            "Invalid capability contract was accepted.");

        groups = new[] {
            new Group(ordinary, production, 0, false, false), new Group(ordinary, production, 10, false, false),
            new Group(ordinary, production, 100, false, false), new Group(ordinary, production, 100, true, false),
            new Group(ordinary, production, 100, true, true) };
        foreach (var group in groups)
        {
            OldTick(group.Before, group.World, group.Clock); group.AfterClock.Tick();
            Check(Snapshot(group.Before) == Snapshot(group.After), "Benchmark lease states differ.");
        }
        return new JObject { ["status"] = "PASS_LEASE_TRAIT_LOOKUP", ["actual_actor_comparisons"] = actors.Length,
            ["actual_trait305_count"] = actualTraits, ["renewal_and_exact_deadline"] = true,
            ["identity_payload_json_restore"] = true, ["paused_boundary_and_resumed_expiry"] = true,
            ["aftermath_end_and_trait_change"] = true,
            ["shared_rule_types_compared"] = 6, ["invalid_rule_contracts_rejected"] = true,
            ["benchmark_scope"] = "100-entry controlled worlds reuse two initialized fixture actors; 0/10/100 percent production trait, saved inactive/live leases and pause. Not a full 100-actor game." };

        void Compare(float now, bool expected)
        {
            Check(OldExpire(before, production, now) == expected && newCommands.ExpireProductionLimitBreak(production, now) == expected,
                "Lease expiry result changed at " + now);
            Check(Snapshot(before) == Snapshot(after), "Lease state changed at " + now);
        }
        void CompareRule<TRule>(int id, string ruleId) where TRule : CharacterIdentityRule
        {
            ApplyTrait(production, id);
            var old = OldResolveRule<TRule>(production, id, ruleId, out var oldTrait);
            var normal = ResolveRule<TRule>(production, id, ruleId, out var normalTrait);
            var initialized = ResolveRule<TRule>(production, id, ruleId, out var initializedTrait, initializedOnly: true);
            Check(old != null && ReferenceEquals(old, normal) && ReferenceEquals(old, initialized)
                && oldTrait == normalTrait && oldTrait == initializedTrait, "Shared capability lookup differs for " + id);
        }
    }

    internal static Action CreateRawProbe()
    {
        Check(groups != null, "Lease fixture was not prepared.");
        var markers = MarkerNames.Select(name => new ProfilerMarker(name)).ToArray(); bool reverse = false;
        return () => {
            for (int group = 0; group < groups.Length; group++)
                if (reverse) { Run(group, false); Run(group, true); } else { Run(group, true); Run(group, false); }
            reverse = !reverse;
        };
        void Run(int index, bool before)
        {
            var group = groups[index];
            using (markers[index * 2 + (before ? 0 : 1)].Auto()) for (int call = 0; call < 5; call++)
            { if (before) OldTick(group.Before, group.World, group.Clock); else group.AfterClock.Tick(); consumed++; }
        }
    }

    internal static void Cleanup()
    {
        groups = null;
        foreach (var host in Hosts) if (host != null) UnityEngine.Object.DestroyImmediate(host);
        Hosts.Clear();
    }

    private static CharacterActor Fixture(CharacterActor source, int traitId, string suffix)
    {
        var host = new GameObject("QA lease " + suffix); host.SetActive(false); Hosts.Add(host);
        var actor = host.AddComponent<CharacterActor>(); CharacterAiEditorTestDependencies.Inject(host);
        actor.EnsureRuntimeState(); actor.Initialize(source.Identity.Data); actor.Identity.SetPersistentId("character:qa:lease:" + suffix);
        ApplyTrait(actor, traitId); return actor;
    }
    private static void ApplyTrait(CharacterActor actor, int id) => actor.Progression.ApplyPreparedIdentity(
        "Lease lookup QA", "audit", new[] { id }, CharacterPotentialGrade.Ordinary, id, autoChooseDrafts: false);
    private static string Snapshot(CharacterIdentityStateStore store) => JsonConvert.SerializeObject(store.Capture());
    private static void OldTick(CharacterIdentityStateStore store, ICharacterWorldQuery world, IGameClock clock)
    { foreach (var actor in world.Characters) if (actor != null && !actor.IsDead) OldExpire(store, actor, clock.Time); }
    // Previous expiry body; the only production change is the rule lookup mode.
    private static bool OldExpire(CharacterIdentityStateStore store, CharacterActor actor, float elapsed)
    {
        var rule = OldResolveRule<ProductionLimitBreakRule>(actor, 305, ExtremeTraitRuntime.ProductionLimitBreakRuleId, out var trait);
        if (rule == null) return false;
        var state = Read<ProductionLimitBreakRuntimeState>(store, actor, trait, ExtremeTraitRuntime.ProductionLimitBreakRuleId);
        float now = Mathf.Max(0f, elapsed);
        if (!state.active || state.activeLeaseUntilSeconds >= now) return false;
        state.active = false; state.activeLeaseUntilSeconds = 0f; state.aftermathUntilSeconds = now + DaysToSeconds(rule.aftermathDays);
        Write(store, actor, trait, ExtremeTraitRuntime.ProductionLimitBreakRuleId, state); return true;
    }
    private static TRule OldResolveRule<TRule>(CharacterActor actor, int traitId, string ruleId, out CharacterTraitSO trait)
        where TRule : CharacterIdentityRule
    {
        if (!CharacterTraitIdentityRuleContract.TryGetExpectedKey(traitId, typeof(TRule), nameof(CharacterIdentityRule.ruleId), out string expected)
            || !string.Equals(ruleId, expected, StringComparison.Ordinal)) { trait = null; return null; }
        trait = actor?.Progression?.ResolveSelectedTraits().FirstOrDefault(value => value != null && value.id == traitId);
        return trait?.identityRules?.OfType<TRule>().FirstOrDefault(value => string.Equals(value.ruleId, expected, StringComparison.Ordinal));
    }
    private sealed class Group
    {
        internal readonly CharacterIdentityStateStore Before = new(), After = new();
        internal readonly World World; internal readonly Clock Clock;
        internal readonly ExtremeTraitLeaseClock AfterClock;
        internal Group(CharacterActor ordinary, CharacterActor production, int count, bool live, bool paused)
        {
            World = new World(Enumerable.Range(0, 100).Select(i => i < count ? production : ordinary).ToArray());
            Clock = new Clock { Time = 12f, IsPaused = paused };
            foreach (var store in new[] { Before, After })
            {
                var runtime = new ExtremeTraitRuntime(store);
                runtime.TryBeginProductionLimitBreak(production, "qa:benchmark", 10f, out _);
                if (!live) runtime.EndProductionLimitBreak(production, "qa:benchmark", 11f);
            }
            AfterClock = new ExtremeTraitLeaseClock(new ExtremeTraitRuntime(After), World, Clock);
        }
    }
    private sealed class World : ICharacterWorldQuery
    { internal World(CharacterActor[] actors) { Characters = actors; } public int CharacterVersion => 1; public IReadOnlyList<CharacterActor> Characters { get; } }
    private sealed class Clock : IGameClock
    { public float Time { get; set; } public bool IsPaused { get; set; } public float DeltaTime => IsPaused ? 0f : 0.01f; public int FrameCount => 1; }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
#endif
