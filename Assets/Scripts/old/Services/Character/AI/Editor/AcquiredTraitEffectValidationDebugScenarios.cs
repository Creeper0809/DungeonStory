#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using Unity.Profiling;
using UnityEngine;

public static class AcquiredTraitEffectValidationDebugScenarios
{
    internal const string ActiveProbeName = "Audit.AcquiredEffectFixture.Active";
    internal const string PendingProbeName = "Audit.AcquiredEffectFixture.Pending";
    private static readonly ProfilerMarker ActiveProbe = new(ProfilerCategory.Scripts, ActiveProbeName);
    private static readonly ProfilerMarker PendingProbe = new(ProfilerCategory.Scripts, PendingProbeName);

    internal static JArray SavedActors()
    {
        const string source = "Artifacts/QA/R80Latency-20261028-r1/soak-r17/unity-evidence/persistent-data/Saves/r80-extended-soak-final.json";
        JObject save = JObject.Parse(File.ReadAllText(source));
        return (JArray)JObject.Parse((string)save["sections"]
            .Single(value => (string)value["sectionId"] == "characters.world")["payloadJson"])["actors"];
    }

    public static string VerifyWorldSaveValidationForBatch(ICharacterWorldSaveService service, Grid grid)
    {
        DungeonCharacterWorldSaveData payload = service.Capture(grid);
        service.ValidateRestorePayloadShape(payload);
        DungeonCharacterSaveData actor = payload.actors.First(value =>
            value.acquiredTraits?.pendingRequests?.Count > 0);
        CharacterAcquiredTraitAggregateState original = actor.acquiredTraits;
        int checks = 1;
        void Reject(string label, Action mutation)
        {
            actor.acquiredTraits = original.Clone();
            mutation();
            bool rejected = false;
            try { service.ValidateRestorePayloadShape(payload); }
            catch (InvalidOperationException) { rejected = true; }
            finally { actor.acquiredTraits = original; }
            Require(rejected, "Character save accepted " + label + ".");
            checks++;
        }
        Reject("negative revision", () => actor.acquiredTraits.revision = -1);
        Reject("invalid pending packet hash", () => actor.acquiredTraits.pendingRequests[0].candidatePacketHash = "invalid");
        Reject("missing frozen public context", () => actor.acquiredTraits.pendingRequests[0].publicContext = null);
        Reject("invalid pending formula", () => actor.acquiredTraits.pendingRequests[0].formulaVersion = -1);
        try
        {
            actor.acquiredTraits = new CharacterAcquiredTraitAggregateState();
            service.ValidateRestorePayloadShape(payload);
            checks++;
            actor.acquiredTraits.revision = -1;
            bool rejected = false;
            try { service.ValidateRestorePayloadShape(payload); }
            catch (InvalidOperationException) { rejected = true; }
            Require(rejected, "Character save accepted an invalid empty trait state.");
            checks++;
        }
        finally { actor.acquiredTraits = original; }
        service.ValidateRestorePayloadShape(payload);
        checks++;
        return "ACQUIRED_SAVE_VALIDATION_PASS checks=" + checks
            + "; actualCapture/validPending/invalidRevision/hash/context/formula/empty/restore=true; source=capturedDTO; liveStateUntouched=true";
    }

    public static void VerifyForBatch()
    {
        JArray actors = SavedActors();
        var modules = Definitions<CharacterAcquiredTraitModuleSO>();
        var settings = Definitions<CharacterAcquiredTraitSettingsSO>();
        int active = 0, pending = 0;
        foreach (JToken actor in actors)
        {
            if (active > 0 && pending > 0) break;
            var state = actor["acquiredTraits"].ToObject<CharacterAcquiredTraitAggregateState>();
            var ledger = actor["narrative"].ToObject<CharacterNarrativeLedger>();
            if (!state.HasPersistentData) continue;
            if ((state.instances.Count == 0 || active > 0)
                && (state.pendingRequests.Count == 0 || pending > 0)) continue;
            CharacterAcquiredTraitSettingsSO authority = settings.Single(value =>
                Reference(state, ledger, value, modules).Count == 0);
            Compare(state, ledger, authority, modules);
            Compare(state, ledger, null, modules);
            Compare(state, ledger, authority, modules.Concat(new CharacterAcquiredTraitModuleSO[] { null }).ToArray());
            var broken = state.Clone(); broken.revision = -1;
            Compare(broken, ledger, authority, modules);
            Compare(state, new CharacterNarrativeLedger { facts = null }, authority, modules);
            Compare(null, ledger, authority, modules);
            active += state.instances.Count > 0 ? 1 : 0;
            pending += state.pendingRequests.Count > 0 ? 1 : 0;
        }
        Require(active > 0 && pending > 0, "Original fixture no longer covers active and pending acquired traits.");
    }

    public static Action CreateRawProbe() => CreateRawProbe(out _);

    public static Action CreateRawProbe(out NarrativePublicContextMaterial representativeContext)
    {
        var modules = Definitions<CharacterAcquiredTraitModuleSO>();
        var settings = Definitions<CharacterAcquiredTraitSettingsSO>();
        var inputs = new List<(CharacterAcquiredTraitAggregateState State, CharacterNarrativeLedger Ledger,
            CharacterAcquiredTraitSettingsSO Settings, bool Active, int ExpectedSources)>();
        bool active = false, pending = false;
        foreach (JToken actor in SavedActors())
        {
            if (active && pending) break;
            var state = actor["acquiredTraits"].ToObject<CharacterAcquiredTraitAggregateState>();
            if (!state.HasPersistentData) continue;
            bool hasActive = state.CaptureActiveInstances().Any();
            bool useActive = !active && hasActive;
            bool usePending = !pending && !hasActive && state.pendingRequests.Count > 0;
            if (!useActive && !usePending) continue;
            var ledger = actor["narrative"].ToObject<CharacterNarrativeLedger>();
            var authority = settings.Single(value => Reference(state, ledger, value, modules).Count == 0);
            // These are actual retained V1 public-context requests, with their
            // complete ledger and frozen numeric/evidence data. No world writes.
            Require(state.pendingRequests.Any(value => value.publicContextVersion == 1),
                "Stored phase probe requires the original V1 public context.");
            int count = CharacterAcquiredTraitEffectSourceProjection.Project(state, ledger, authority, modules).Count;
            Require(useActive ? count > 0 : count == 0, "Stored phase probe lost its active/pending distinction.");
            inputs.Add((state, ledger, authority, useActive, count));
            active |= useActive; pending |= usePending;
        }
        Require(active && pending && inputs.Count == 2, "Stored phase probe requires one active and one pending-only input.");
        representativeContext = inputs.Single(value => !value.Active).State.pendingRequests
            .First(value => value.publicContextVersion == 1).RestorePublicContext();
        return () =>
        {
            foreach (var input in inputs)
            {
                int count;
                using ((input.Active ? ActiveProbe : PendingProbe).Auto())
                    count = CharacterAcquiredTraitEffectSourceProjection.Project(
                        input.State, input.Ledger, input.Settings, modules).Count;
                Require(count == input.ExpectedSources, "Stored phase probe changed its projection.");
            }
        };
    }

    private static void Compare(CharacterAcquiredTraitAggregateState state, CharacterNarrativeLedger ledger,
        CharacterAcquiredTraitSettingsSO settings, CharacterAcquiredTraitModuleSO[] modules)
    {
        int enumerations = 0;
        IEnumerable<CharacterAcquiredTraitModuleSO> Counted()
        { enumerations++; foreach (var module in modules) yield return module; }
        var expected = Reference(state, ledger, settings, modules);
        var actual = CharacterAcquiredTraitStateValidator.ValidateForEffectProjection(
            state, ledger, settings, Counted(), out var captured);
        Require(expected.Select(value => value.ToString()).SequenceEqual(actual.Select(value => value.ToString())),
            "Effect validation changed an original issue or its order.");
        bool structurallyValid = CharacterAcquiredTraitStateValidator.ValidatePersistentState(state, ledger).Count == 0;
        Require(enumerations == (structurallyValid ? 1 : 0),
            "Definitions were enumerated before structural rejection or more than once.");
        Require(!structurallyValid || captured.SequenceEqual(modules),
            "Definition order or identities changed during validation.");
    }

    // 변경 전 효과 조회의 두 단계 검증을 참조값으로 유지한다.
    private static IReadOnlyList<CharacterAcquiredTraitValidationIssue> Reference(
        CharacterAcquiredTraitAggregateState state, CharacterNarrativeLedger ledger,
        CharacterAcquiredTraitSettingsSO settings, CharacterAcquiredTraitModuleSO[] modules)
    {
        var structural = CharacterAcquiredTraitStateValidator.ValidatePersistentState(state, ledger);
        return structural.Count > 0 ? structural
            : CharacterAcquiredTraitStateValidator.ValidateWithDefinitions(state, ledger, settings, modules);
    }

    internal static T[] Definitions<T>() where T : ScriptableObject =>
        AssetDatabase.FindAssets("t:" + typeof(T).Name, new[] { "Assets/Resources/SO" })
            .Select(AssetDatabase.GUIDToAssetPath).Select(AssetDatabase.LoadAssetAtPath<T>)
            .Where(value => value != null).OrderBy(AssetDatabase.GetAssetPath, StringComparer.Ordinal).ToArray();

    private static void Require(bool value, string message)
    { if (!value) throw new InvalidOperationException(message); }
}
#endif
