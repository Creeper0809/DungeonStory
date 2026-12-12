#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;
using VContainer;
using VContainer.Internal;
using VContainer.Unity;

internal static class FacilityPresentationIdleVerifier
{
    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_FACILITY_PRESENTATION_QA") == "1";
    internal const string MarkerName = "Audit.FacilityPresentation.Idle";
    private static FacilityFormulaEvolutionPresentationRuntime actual;
    private static int calls;

    internal static JObject Verify(IObjectResolver container)
    {
        container.Resolve<IGameSpeedController>().SetPaused(true);
        var scene = container.Resolve<FacilityFeatureSceneRuntimeReferences>();
        Check(scene.Evolution != null && container.Resolve<ILocalLlmRuntimeProvider>().TryGetRuntime(out _), "Actual presentation runtime is not ready.");
        var buildings = container.Resolve<IBuildingWorldQuery>().Buildings;
        Check(!buildings.Any(value => value != null && !value.isDestroy
            && value.GetComponent<FacilityEvolutionStateComponent>()?.PendingFormulaPresentation != null), "Idle measurement has a pending presentation.");
        actual = container.Resolve<ContainerLocal<IReadOnlyList<ITickable>>>().Value.OfType<FacilityFormulaEvolutionPresentationRuntime>().Single();
        for (int warm = 0; warm < 3; warm++) actual.Tick();
        var hosts = new List<GameObject>();
        try
        {
            var first = Facility(hosts, "a-ready", true); var second = Facility(hosts, "d-ready", true);
            var empty = Facility(hosts, "b-empty", true); var missing = Facility(hosts, "c-no-state", false);
            var exhausted = Facility(hosts, "0-exhausted", true);
            string firstId = Begin(first, 'a'), secondId = Begin(second, 'd'), exhaustedId = Begin(exhausted, 'f');
            var exhaustedState = exhausted.GetComponent<FacilityEvolutionStateComponent>();
            for (int failure = 0; failure < 5; failure++)
                Check(exhaustedState.TryRegisterFormulaPresentationFailure(exhaustedId, "qa:failure", out _), "Failure fixture was not registered.");
            var generator = new RecordingRuntime();
            var runtime = new FacilityFormulaEvolutionPresentationRuntime(new World { Entries = new[] { second, missing, empty, first, exhausted } },
                generator, scene, new Clock());
            runtime.Tick();
            Check(generator.Prompts.Count == 1 && HasId(generator.Prompts[0], firstId), "Dispatch did not select the first live pending ID.");
            runtime.Tick();
            Check(generator.Prompts.Count == 2 && HasId(generator.Prompts[1], secondId), "In-flight owner blocked the next pending ID.");
            runtime.Tick();
            Check(generator.Prompts.Count == 2, "In-flight or exhausted presentation was submitted again.");
            Check(exhaustedState.TryResumeFormulaPresentation(exhaustedId), "Exhausted pending could not resume.");
            runtime.Tick();
            Check(generator.Prompts.Count == 3 && HasId(generator.Prompts[2], exhaustedId), "Resumed pending was not submitted.");
            runtime.Tick();
            Check(generator.Prompts.Count == 3, "Resumed in-flight pending was duplicated.");
            return new JObject { ["status"] = "PASS_FACILITY_PRESENTATION_IDLE_AND_ORDER", ["actualBuildings"] = buildings.Count,
                ["actualPending"] = 0, ["actualRuntimeReady"] = true, ["orderedIds"] = new JArray(firstId, secondId, exhaustedId),
                ["queuedPrompts"] = new JArray(generator.Prompts), ["inFlightSkipped"] = true,
                ["failureCapSkippedAndResumeSubmitted"] = true,
                ["scope"] = "Actual injected idle Tick; inactive controlled owners and recording LLM submissions verify sorted selection, in-flight skip, five-failure cap and manual resume. No callbacks, model inference, mechanical commit or whole-world save/restore claim." };
        }
        finally { foreach (var host in hosts) UnityEngine.Object.DestroyImmediate(host); }
    }

    internal static Action CreateRawProbe()
    {
        calls = 0; var marker = new ProfilerMarker(MarkerName);
        return () => { using (marker.Auto()) { calls++; actual.Tick(); } };
    }
    internal static JObject Counters() => new() { ["calls"] = calls, ["ticksPerMarker"] = 1 };
    private static bool HasId(string prompt, string id) => prompt.Contains("presentationId=" + id, StringComparison.Ordinal);
    private static BuildableObject Facility(List<GameObject> hosts, string id, bool state)
    {
        var host = new GameObject("QA presentation " + id); host.SetActive(false); hosts.Add(host);
        var facility = host.AddComponent<BuildableObject>(); facility.RestorePersistentIdentity(new BuildingInstanceId("building:qa-presentation-" + id));
        if (state) host.AddComponent<FacilityEvolutionStateComponent>().ReplaceInstanceEvolution(new FacilityEvolutionState { facilityPersistentId = facility.PersistentInstanceId.Value });
        return facility;
    }
    private static string Begin(BuildableObject facility, char id)
    {
        string presentationId = "presentation:facility:" + new string(id, 64);
        const string evidenceId = "fact:qa:facility-presentation";
        facility.GetComponent<FacilityEvolutionStateComponent>().BeginFormulaPresentation(new FacilityEvolutionFormulaPresentationPendingSnapshot {
            recipeId = "recipe:qa", sourceFacilityPersistentId = facility.PersistentInstanceId.Value, presentationId = presentationId,
            node = new EvolutionNode { formulaVersion = 1, presentationId = presentationId,
                presentationState = EquipmentEvolutionPresentationState.PresentationPending, mechanicalDescription = "고정된 시설 효과의 표현",
                evidenceIds = new() { evidenceId }, gameplayOutcomeEvidence = new() { new GameplayOutcomeEvidenceBindingSnapshot {
                    publicFactId = evidenceId, canonicalFactText = "시설의 업무 기록이 남았다." } } } });
        return presentationId;
    }
    private sealed class Clock : IUiClock { public float Time => 0; public float DeltaTime => 0; }
    private sealed class World : IBuildingWorldQuery
    {
        internal BuildableObject[] Entries; public int BuildingVersion => 0;
        public IReadOnlyList<BuildableObject> Buildings => Entries;
    }
    private sealed class RecordingRuntime : ILocalLlmRuntimeProvider, ILocalLlmRuntime
    {
        internal readonly List<string> Prompts = new();
        public bool TryGetRuntime(out ILocalLlmRuntime runtime) { runtime = this; return true; }
        public ILocalLlmRuntime GetRequiredRuntime() => this;
        public bool GenerateFacilityEvolutionAsync(string prompt, Action<LocalLlmResult> callback) { Prompts.Add(prompt); return true; }
        public bool GenerateCharacterSkillAsync(string p, Action<LocalLlmResult> c) => throw new NotSupportedException();
        public bool GeneratePersonaAsync(string p, Action<LocalLlmResult> c) => throw new NotSupportedException();
        public bool GenerateMacroGoalAsync(string p, Action<LocalLlmResult> c) => throw new NotSupportedException();
        public bool GenerateMoodImpulseAsync(string p, Action<LocalLlmResult> c) => throw new NotSupportedException();
        public bool GenerateSocialRumorAsync(string p, Action<LocalLlmResult> c) => throw new NotSupportedException();
        public bool GenerateCharacterRecordAsync(string p, string o, Action<LocalLlmResult> c) => throw new NotSupportedException();
        public bool GenerateBubbleLineAsync(string p, string o, Action<LocalLlmResult> c) => throw new NotSupportedException();
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
#endif
