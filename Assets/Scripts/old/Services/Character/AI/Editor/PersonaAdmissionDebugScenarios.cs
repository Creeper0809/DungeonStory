#if UNITY_EDITOR
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using DungeonStory.Foundation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

// Controlled admission with real PlayMode coroutines. Does not invoke a model.
public static class PersonaAdmissionDebugScenarios
{
    private const string Pending = "DungeonStory.PersonaAdmission.Pending";
    private const string Started = "DungeonStory.PersonaAdmission.Started";
    private static IEnumerator verification;

    public static void RequestForBatch()
    {
        Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification,
            "Isolated batch execution is required.");
        Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Play is already active.");
        SessionState.SetBool(Pending, true);
        SessionState.SetString(Started, EditorApplication.timeSinceStartup.ToString(CultureInfo.InvariantCulture));
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        Resume();
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    private static void Resume()
    {
        if (!SessionState.GetBool(Pending, false)) return;
        EditorApplication.update -= Pump;
        EditorApplication.update += Pump;
    }

    private static void Pump()
    {
        try
        {
            Require(EditorApplication.timeSinceStartup - double.Parse(
                SessionState.GetString(Started, "0"), CultureInfo.InvariantCulture) < 90,
                "Persona admission verification timed out.");
            if (!EditorApplication.isPlaying) return;
            verification ??= Verify();
            if (verification.MoveNext()) return;
            string directory = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
            if (string.IsNullOrEmpty(directory))
            {
                string[] args = Environment.GetCommandLineArgs();
                directory = Path.GetDirectoryName(args[Array.IndexOf(args, "-logFile") + 1]);
            }
            Directory.CreateDirectory(directory);
            using (var writer = new StreamWriter(new FileStream(Path.Combine(directory,
                "persona-admission-regression.json"), FileMode.CreateNew)))
                writer.Write("{\"passed\":true,\"playModeCoroutines\":true,\"productionOnEnable\":true,\"reservedAdmission\":true,\"startupAdmission\":true,\"completedPersonaSurvivesDisable\":true,\"modelInvoked\":false,\"lifecycleChecks\":10}");
            Finish(0);
        }
        catch (Exception error) { Debug.LogException(error); Finish(1); }
    }

    private static IEnumerator Verify()
    {
        GameObject holder = null;
        GameObject cameraObject = null;
        GameObject gridObject = null;
        CharacterSO data = null;
        NarrativeRequestContextBuilder contexts = null;
        try
        {
            ResponsiveLlmLaneDebugScenarios.VerifyAdmissionReservation();
            VerifyStartupAdmission();
            cameraObject = new GameObject("PersonaAdmissionCamera", typeof(Camera));
            gridObject = CharacterAiPlanDebugFixtures.EnsureGridForScenario(out _);
            holder = CharacterAiPlanDebugFixtures.CreatePlayActorObject("PersonaAdmissionCustomer");
            data = CharacterAiPlanDebugFixtures.CreateCharacterData(CharacterType.Customer,
                "Admission Customer", "Slime");
            CharacterActor actor = holder.GetComponent<CharacterActor>();
            actor.EnsureRuntimeState();
            actor.Initialize(data);
            CustomerPersonaRuntime persona = actor.PersonaRuntime;
            persona.RestoreGeneratedNarrative(null);
            holder.SetActive(false);
            contexts = NarrativeRequestContextTestFixture.CreateEmpty();
            var queue = new ControlledRuntime();
            persona.ConstructCustomerPersonaRuntime(contexts, queue);
            holder.SetActive(true);
            Require(persona.PersonaRequestInProgress && queue.Calls == 0,
                "Production OnEnable did not retain the busy request.");
            Require(!persona.RequestPersonaIfNeeded() && persona.PersonaRequestInProgress
                && queue.Calls == 0, "Busy capacity lost its pending owner.");
            Require(!persona.RequestPersonaIfNeeded() && queue.Calls == 0,
                "Repeated request duplicated deferred work.");
            queue.Available = true;
            double until = EditorApplication.timeSinceStartup + 2;
            while (queue.Calls == 0 && EditorApplication.timeSinceStartup < until) yield return null;
            Require(queue.Calls == 1 && persona.PersonaRequestInProgress
                && !string.IsNullOrWhiteSpace(persona.LastPrompt), "Capacity release did not submit once.");
            queue.Complete(LocalLlmRequestStatus.Failed);
            until = EditorApplication.timeSinceStartup + 0.4;
            while (EditorApplication.timeSinceStartup < until) yield return null;
            Require(queue.Calls == 1 && !persona.PersonaRequestInProgress
                && persona.LastError.Contains("controlled failure"), "Model failure was hidden or retried.");

            queue.Available = false;
            persona.RequestPersonaIfNeeded();
            persona.RestoreGeneratedNarrative(new DungeonCharacterPersonaNarrativeSaveData
                { personaName = "Restored", flavorText = "Saved prose." });
            queue.Available = true;
            until = EditorApplication.timeSinceStartup + 0.4;
            while (EditorApplication.timeSinceStartup < until) yield return null;
            Require(queue.Calls == 1 && persona.HasGeneratedPersona
                && persona.Persona.traitName == "Restored", "Deferred work replaced restored prose.");

            holder.SetActive(false);
            Require(persona.CaptureGeneratedNarrative()?.personaName == "Restored",
                "Temporary deactivation erased completed persona prose.");
            holder.SetActive(true);
            until = EditorApplication.timeSinceStartup + 0.4;
            while (EditorApplication.timeSinceStartup < until) yield return null;
            Require(queue.Calls == 1 && persona.HasGeneratedPersona && !persona.PersonaRequestInProgress,
                "Reactivation regenerated an already completed persona.");

            persona.RestoreGeneratedNarrative(null);
            queue.Available = false;
            persona.RequestPersonaIfNeeded();
            holder.SetActive(false);
            queue.Available = true;
            until = EditorApplication.timeSinceStartup + 0.4;
            while (EditorApplication.timeSinceStartup < until) yield return null;
            Require(queue.Calls == 1 && !persona.PersonaRequestInProgress,
                "Disabled owner kept a deferred request.");

            queue.State = LocalLlmRuntimeReadinessState.Starting;
            holder.SetActive(true);
            Require(persona.PersonaRequestInProgress && queue.Calls == 1, "Starting host lost pending work.");
            queue.State = LocalLlmRuntimeReadinessState.Ready;
            until = EditorApplication.timeSinceStartup + 2;
            while (queue.Calls == 1 && EditorApplication.timeSinceStartup < until) yield return null;
            Require(queue.Calls == 2, "Ready host did not receive its deferred request.");
            queue.Complete(LocalLlmRequestStatus.Cancelled);

            queue.Available = false;
            persona.RequestPersonaIfNeeded();
            queue.State = LocalLlmRuntimeReadinessState.Failed;
            until = EditorApplication.timeSinceStartup + 2;
            while (persona.PersonaRequestInProgress && EditorApplication.timeSinceStartup < until) yield return null;
            Require(!persona.PersonaRequestInProgress && queue.Calls == 2
                && persona.LastError == "controlled host failure", "Failed host left a permanent pending owner.");
        }
        finally
        {
            if (holder != null) Object.DestroyImmediate(holder);
            if (gridObject != null) Object.DestroyImmediate(gridObject);
            if (cameraObject != null) Object.DestroyImmediate(cameraObject);
            if (data != null) Object.DestroyImmediate(data);
            contexts?.Dispose();
        }
    }

    private static void VerifyStartupAdmission()
    {
        string previous = Environment.GetEnvironmentVariable("DUNGEONSTORY_LIVE_NARRATIVE_CAPTURE");
        GameObject holder = null;
        LocalLlmRequestQueue queue = null;
        FieldInfo startup = typeof(LocalLlmRequestQueue).GetField("hostStartupTask",
            BindingFlags.Instance | BindingFlags.NonPublic);
        try
        {
            Environment.SetEnvironmentVariable("DUNGEONSTORY_LIVE_NARRATIVE_CAPTURE", "1");
            holder = new GameObject("StartupAdmissionQueue");
            queue = holder.AddComponent<LocalLlmRequestQueue>();
            queue.Construct(new UnityUiClock());
            queue.ConfigureIsolatedRequestCapture(_ => { });
            Type completionType = typeof(TaskCompletionSource<>).MakeGenericType(
                startup.FieldType.GetGenericArguments()[0]);
            object completion = Activator.CreateInstance(completionType);
            startup.SetValue(queue, completionType.GetProperty("Task").GetValue(completion));
            int callbacks = 0;
            for (int i = 0; i < 40; i++)
                Require(!queue.GenerateSocialRumorAsync("A real social event.", _ => callbacks++),
                    "A starting host accumulated opportunistic social requests.");
            Require(queue.QueuedCount == 0 && callbacks == 0
                    && queue.LastError.Contains("starting"),
                "Startup rejection was hidden or delivered as an accepted completion.");
            Require(queue.GeneratePersonaAsync("A customer persona.", _ => callbacks++)
                    && queue.GenerateCharacterSkillAsync("A character skill.", _ => callbacks++)
                    && queue.QueuedCount == 2,
                "Startup admission discarded required generation work.");
            startup.SetValue(queue, null);
            queue.ClearForDebug();
            Require(queue.GenerateSocialRumorAsync("A later social event.", _ => { }),
                "Ready capture runtime retained the startup admission rejection.");
        }
        finally
        {
            if (queue != null) startup.SetValue(queue, null);
            if (holder != null) Object.DestroyImmediate(holder);
            Environment.SetEnvironmentVariable("DUNGEONSTORY_LIVE_NARRATIVE_CAPTURE", previous);
        }
    }

    private static void Require(bool valid, string message)
    { if (!valid) throw new InvalidOperationException(message); }

    private static void Finish(int code)
    {
        (verification as IDisposable)?.Dispose();
        verification = null;
        SessionState.SetBool(Pending, false);
        EditorApplication.update -= Pump;
        GameWorldLineageDebugScenarios.Finish(code);
    }

    private sealed class ControlledRuntime : ILocalLlmRuntime, ILocalLlmRuntimeProvider,
        ILocalLlmTransientRequestRuntime, ILocalLlmRuntimeReadiness
    {
        internal bool Available;
        internal int Calls;
        internal LocalLlmRuntimeReadinessState State = LocalLlmRuntimeReadinessState.Ready;
        private Action<LocalLlmResult> callback;
        public bool CanAdmitRealtime => true;
        public bool CanAdmitTransient(string profileId) => Available;
        public LocalLlmRuntimeReadinessSnapshot CaptureReadiness() =>
            new(State, State == LocalLlmRuntimeReadinessState.Failed ? "controlled host failure" : "");
        public bool TryGetRuntime(out ILocalLlmRuntime runtime) { runtime = this; return true; }
        public ILocalLlmRuntime GetRequiredRuntime() => this;
        public bool GenerateTransientAsync(string id, string prompt, string original,
            Func<bool> alive, Action<LocalLlmResult> completed)
        { Require(id == "Persona" && Available && alive(), "Invalid admission."); Calls++; callback = completed; return true; }
        internal void Complete(LocalLlmRequestStatus status)
        { var completed = callback; callback = null; completed(new(status, "", "controlled failure", "")); }
        public bool GeneratePersonaAsync(string p, Action<LocalLlmResult> c) => throw new NotSupportedException();
        public bool GenerateCharacterSkillAsync(string p, Action<LocalLlmResult> c) => throw new NotSupportedException();
        public bool GenerateMacroGoalAsync(string p, Action<LocalLlmResult> c) => throw new NotSupportedException();
        public bool GenerateMoodImpulseAsync(string p, Action<LocalLlmResult> c) => throw new NotSupportedException();
        public bool GenerateSocialRumorAsync(string p, Action<LocalLlmResult> c) => throw new NotSupportedException();
        public bool GenerateFacilityEvolutionAsync(string p, Action<LocalLlmResult> c) => throw new NotSupportedException();
        public bool GenerateCharacterRecordAsync(string p, string o, Action<LocalLlmResult> c) => throw new NotSupportedException();
        public bool GenerateBubbleLineAsync(string p, string o, Action<LocalLlmResult> c) => throw new NotSupportedException();
    }
}
#endif
