using System;
using System.Collections.Generic;

namespace DungeonStory.World.Quests
{
    // Persistence transport only. Runtime never retains caller-owned DTOs.
    [Serializable] public sealed class QuestCheckpoint
    {
        public double WorldTime;
        public QuestInstanceCheckpoint[] Instances;
    }
    [Serializable] public sealed class QuestInstanceCheckpoint
    {
        public string DefinitionKey;
        public string InstanceKey;
        public string IssuerKey;
        public string TargetKey;
        public QuestTargetCheckpoint[] Targets;
        public QuestStatus Status;
        public string StageKey;
        public double Deadline;
        public bool RewardCommitStarted;
        public string Diagnostic;
        public QuestObjectiveCheckpoint[] Objectives;
        public QuestRewardCheckpoint[] Rewards;
    }
    [Serializable] public sealed class QuestTargetCheckpoint { public string SlotKey, InstanceKey; }
    [Serializable] public sealed class QuestObjectiveCheckpoint { public string Key; public double Progress; }
    [Serializable] public sealed class QuestRewardCheckpoint { public string Key; public QuestRewardStatus Status; public string Reason; }

    // Composition owns this handle. UI receives only Commands and Query.
    public sealed class QuestSimulation : IDisposable
    {
        private readonly QuestTracker tracker = new QuestTracker();
        public IQuestCommands Commands { get; }
        public IQuestQuery Query { get; }
        public string LastObserverError => tracker.LastObserverError;
        public event Action<QuestTransition> Transitioned { add => tracker.AddObserver(value); remove => tracker.RemoveObserver(value); }
        private QuestSimulation() { Commands = new CommandPort(tracker); Query = new QueryPort(tracker); }
        private sealed class CommandPort : IQuestCommands
        {
            private readonly QuestTracker tracker;
            internal CommandPort(QuestTracker tracker) { this.tracker = tracker; }
            public bool TryAccept(string key, out string reason) => tracker.TryAccept(key, out reason);
            public bool TryAbandon(string key, out string reason) => tracker.TryAbandon(key, out reason);
            public bool TryClaimRewards(string key, out string reason) => tracker.TryClaimRewards(key, out reason);
            public bool TryRebindTarget(string key, string target, out string reason) => tracker.TryRebindTarget(key, QuestBinding.DefaultTargetSlot, target, out reason);
            public bool TryRebindTarget(string key, string slot, string target, out string reason) => tracker.TryRebindTarget(key, slot, target, out reason);
        }
        private sealed class QueryPort : IQuestQuery
        {
            private readonly QuestTracker tracker;
            internal QueryPort(QuestTracker tracker) { this.tracker = tracker; }
            public int Revision => tracker.Revision;
            public bool HasCompletedDefinition(string key) => tracker.HasCompletedDefinition(key);
            public IReadOnlyList<QuestView> ReadAll() => tracker.ReadAll();
            public bool TryRead(string key, out QuestView view) => tracker.TryRead(key, out view);
        }
        public static QuestSimulation Create() => new QuestSimulation();
        public bool TryOffer(QuestDefinition definition, QuestBinding binding, out string reason) => tracker.TryOffer(definition, binding, out reason);
        public void RequestEvaluation(string instanceKey) => tracker.RequestEvaluation(instanceKey);
        public void RequestAllEvaluations() => tracker.RequestAllEvaluations();
        public void ScheduleEvaluation(string instanceKey, double worldTime) => tracker.ScheduleEvaluation(instanceKey, worldTime);
        public void Advance(double worldTime) => tracker.Advance(worldTime);
        public QuestCheckpoint Capture() => tracker.Capture();
        public bool TryRestore(QuestCheckpoint checkpoint, Func<string, QuestDefinition> resolveDefinition, out string reason) => tracker.TryRestore(checkpoint, resolveDefinition, out reason);
        public void Dispose() => tracker.Dispose();
    }

    internal sealed class QuestInstance : IDisposable
    {
        internal readonly QuestDefinition Definition;
        internal QuestBinding Binding;
        internal Action Changed;
        internal Action<QuestStatus, QuestStatus> StatusChanged;
        internal Action<string> RewardPaid;
        private QuestStatus status;
        internal QuestStatus Status
        {
            get => status;
            set { if (status == value) return; var previous = status; status = value; Changed?.Invoke(); StatusChanged?.Invoke(previous, value); }
        }
        internal int Stage;
        internal double[] Progress;
        internal readonly QuestRewardStatus[] Rewards;
        internal readonly string[] RewardReasons;
        private double deadline;
        internal double Deadline { get => deadline; set { if (deadline == value) return; deadline = value; Changed?.Invoke(); } }
        internal bool RewardCommitStarted;
        private string diagnostic = "";
        internal string Diagnostic { get => diagnostic; set { if (diagnostic == value) return; diagnostic = value; Changed?.Invoke(); } }
        private IQuestConditionRuntime offer;
        private IQuestConditionRuntime accept;
        private IQuestConditionRuntime failure;
        private IQuestObjectiveRuntime[] objectives;

        internal QuestInstance(QuestDefinition definition, QuestBinding binding)
        {
            Definition = definition; Binding = binding; Status = QuestStatus.Offered;
            Progress = new double[definition.Stages[0].Objectives.Count];
            Rewards = new QuestRewardStatus[definition.Rewards.Count]; RewardReasons = new string[Rewards.Length];
        }
        internal void BindConditions()
        {
            offer = Definition.OfferCondition?.Bind(Binding);
            accept = Definition.AcceptCondition?.Bind(Binding);
            failure = Definition.FailureCondition?.Bind(Binding);
            if ((Definition.OfferCondition != null && offer == null) || (Definition.AcceptCondition != null && accept == null) || (Definition.FailureCondition != null && failure == null)) throw new InvalidOperationException("Condition returned no runtime.");
        }
        internal bool CanOffer() => offer == null || offer.Evaluate();
        internal bool CanAccept() => accept == null || accept.Evaluate();
        internal bool HasFailed() => failure != null && failure.Evaluate();
        internal void BindStage()
        {
            ReleaseStage();
            objectives = new IQuestObjectiveRuntime[Definition.Stages[Stage].Objectives.Count];
            for (int i = 0; i < objectives.Length; i++)
                objectives[i] = Definition.Stages[Stage].Objectives[i].Implementation.Bind(Binding) ?? throw new InvalidOperationException("Objective returned no runtime.");
        }
        internal QuestInstance CreateRebound(QuestBinding binding, string slot)
        {
            var next = new QuestInstance(Definition, binding) { Stage = Stage, Deadline = Deadline, Status = Status, RewardCommitStarted = RewardCommitStarted, Diagnostic = Diagnostic };
            next.Progress = (double[])Progress.Clone();
            Array.Copy(Rewards, next.Rewards, Rewards.Length); Array.Copy(RewardReasons, next.RewardReasons, RewardReasons.Length);
            var created = new bool[Progress.Length];
            try
            {
                next.BindConditions();
                if (objectives != null)
                {
                    next.objectives = new IQuestObjectiveRuntime[objectives.Length];
                    bool reset = false;
                    for (int i = 0; i < objectives.Length; i++)
                        if (QuestTargetUsage.Uses(Definition.Stages[Stage].Objectives[i].Implementation, slot))
                        {
                            next.objectives[i] = Definition.Stages[Stage].Objectives[i].Implementation.Bind(binding) ?? throw new InvalidOperationException("Objective returned no runtime.");
                            created[i] = true; next.Progress[i] = 0; reset = true;
                        }
                        else next.objectives[i] = objectives[i];
                    if (reset) next.Status = QuestStatus.Active;
                    for (int i = 0; i < objectives.Length; i++) if (!created[i]) objectives[i] = null;
                }
                return next;
            }
            catch
            {
                if (next.objectives != null) for (int i = 0; i < next.objectives.Length; i++) if (!created[i]) next.objectives[i] = null;
                next.Dispose(); throw;
            }
        }
        internal bool HasRestorableObjectives
        {
            get { if (objectives != null) foreach (var objective in objectives) if (objective is IQuestRestorableObjectiveRuntime) return true; return false; }
        }
        internal void RestoreObjectiveProgress(double time)
        {
            for (int i = 0; i < objectives.Length; i++)
                if (objectives[i] is IQuestRestorableObjectiveRuntime restorable) restorable.RestoreProgress(Progress[i], time);
        }
        internal void Sample(double now)
        {
            if (RewardCommitStarted || (Status != QuestStatus.Active && Status != QuestStatus.Claimable)) return;
            if ((Deadline > 0 && now >= Deadline) || HasFailed()) { Status = QuestStatus.Failed; Dispose(); return; }
            for (;;)
            {
                var stage = Definition.Stages[Stage];
                bool complete = stage.Policy == QuestStagePolicy.All;
                for (int i = 0; i < Progress.Length; i++)
                {
                    double value = objectives[i].Read(now);
                    if (!QuestGuards.Finite(value) || value < 0) throw new InvalidOperationException("Objective returned invalid progress: " + stage.Objectives[i].Key);
                    double previous = Progress[i];
                    Progress[i] = stage.Objectives[i].Mode == QuestObjectiveMode.AccumulatedEvent ? Math.Min(stage.Objectives[i].Required, Progress[i] + value) : Math.Min(stage.Objectives[i].Required, value);
                    if (previous != Progress[i]) Changed?.Invoke();
                    bool met = Progress[i] >= stage.Objectives[i].Required;
                    complete = stage.Policy == QuestStagePolicy.All ? complete && met : complete || met;
                }
                if (!complete) { Status = QuestStatus.Active; return; }
                if (Stage == Definition.Stages.Count - 1) { Status = QuestStatus.Claimable; return; }
                Stage++; Changed?.Invoke(); Progress = new double[Definition.Stages[Stage].Objectives.Count]; BindStage();
            }
        }
        internal bool Claim(double now, out string reason)
        {
            if (!RewardCommitStarted) Sample(now);
            if (Status != QuestStatus.Claimable) { reason = "Quest is not ready to claim."; return false; }
            for (int i = 0; i < Rewards.Length; i++)
            {
                if (Rewards[i] == QuestRewardStatus.Paid) continue;
                if (Rewards[i] == QuestRewardStatus.Ambiguous) { reason = RewardReasons[i]; return false; }
                IQuestRewardRuntime reward = null;
                bool invoking = false;
                try
                {
                    reward = Definition.Rewards[i].Implementation.Bind(Binding) ?? throw new InvalidOperationException("Reward returned no runtime.");
                    invoking = true;
                    if (!reward.TryGrant(out reason)) { invoking = false; SetReward(i, QuestRewardStatus.Pending, reason ?? "Reward rejected."); return false; }
                    invoking = false;
                    SetReward(i, QuestRewardStatus.Paid, ""); RewardCommitStarted = true;
                    ReleaseStage();
                }
                catch (Exception exception)
                {
                    if (invoking) { SetReward(i, QuestRewardStatus.Ambiguous, exception.Message); RewardCommitStarted = true; }
                    else SetReward(i, Rewards[i], exception.Message);
                    Fault("Reward " + Definition.Rewards[i].Key + ": " + exception.Message);
                    reason = Diagnostic; return false;
                }
                finally { reward?.Dispose(); }
            }
            RewardCommitStarted = true; Status = QuestStatus.Completed; Dispose(); reason = ""; return true;
        }
        private void SetReward(int index, QuestRewardStatus value, string reason)
        {
            if (Rewards[index] == value && (RewardReasons[index] ?? "") == (reason ?? "")) return;
            bool newlyPaid = value == QuestRewardStatus.Paid && Rewards[index] != QuestRewardStatus.Paid;
            Rewards[index] = value; RewardReasons[index] = reason; Changed?.Invoke();
            if (newlyPaid) RewardPaid?.Invoke(Definition.Rewards[index].Key);
        }
        internal void Fault(string reason) { Diagnostic = reason; Status = QuestStatus.Faulted; Dispose(); }
        internal void ReleaseStage()
        {
            var previous = objectives; objectives = null;
            if (previous == null) return;
            foreach (var objective in previous) objective?.Dispose();
        }
        public void Dispose() { ReleaseStage(); offer?.Dispose(); accept?.Dispose(); failure?.Dispose(); offer = null; accept = null; failure = null; }
    }

    internal sealed class QuestTracker : IDisposable
    {
        private Dictionary<string, QuestInstance> instances = new Dictionary<string, QuestInstance>(StringComparer.Ordinal);
        private readonly HashSet<string> dirty = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, double> due = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly List<Action<QuestTransition>> observers = new();
        private Action<QuestTransition>[] observerSnapshot = Array.Empty<Action<QuestTransition>>();
        private readonly Queue<QuestTransition> transitions = new();
        public string LastObserverError { get; private set; }
        internal void AddObserver(Action<QuestTransition> observer)
        { if (observer == null) return; observers.Add(observer); observerSnapshot = observers.ToArray(); }
        internal void RemoveObserver(Action<QuestTransition> observer)
        { if (observer == null) return; int index = observers.LastIndexOf(observer); if (index >= 0) { observers.RemoveAt(index); observerSnapshot = observers.ToArray(); } }
        private void Attach(QuestInstance instance)
        {
            instance.Changed = ViewChanged;
            instance.StatusChanged = (previous, status) =>
            {
                QuestTransitionKind kind;
                if (previous == QuestStatus.Offered && status == QuestStatus.Active) kind = QuestTransitionKind.Accepted;
                else if (status == QuestStatus.Failed) kind = QuestTransitionKind.Failed;
                else if (status == QuestStatus.Abandoned) kind = QuestTransitionKind.Abandoned;
                else if (status == QuestStatus.Completed) kind = QuestTransitionKind.Completed;
                else return;
                transitions.Enqueue(new QuestTransition(kind, instance));
            };
            instance.RewardPaid = key => transitions.Enqueue(new QuestTransition(QuestTransitionKind.RewardPaid, instance, key));
        }
        private void Exit()
        {
            try
            {
                while (transitions.Count > 0)
                {
                    var transition = transitions.Dequeue(); var callbacks = observerSnapshot;
                    foreach (var observer in callbacks)
                        try { observer(transition); }
                        catch (Exception exception) { LastObserverError = transition.Binding.InstanceKey + ": " + exception.Message; }
                }
            }
            finally { busy = false; }
        }
        public int Revision { get; private set; }
        private void ViewChanged() { unchecked { Revision++; } }
        private double now;
        private bool busy;
        private bool disposed;
        private bool Enter(out string reason)
        {
            reason = disposed ? "Quest simulation is disposed." : busy ? "Quest command is already in progress." : "";
            if (reason.Length != 0) return false;
            busy = true; return true;
        }
        public bool TryOffer(QuestDefinition definition, QuestBinding binding, out string reason)
        {
            if (!Enter(out reason)) return false;
            QuestInstance candidate = null;
            try
            {
                if (definition == null || binding == null) { reason = "Definition and binding are required."; return false; }
                ValidateTargets(definition, binding);
                if (instances.ContainsKey(binding.InstanceKey)) { reason = "Quest instance key already exists."; return false; }
                if (!definition.Repeatable)
                    foreach (var existing in instances.Values) if (existing.Definition.Key == definition.Key) { reason = "Quest does not permit another occurrence."; return false; }
                candidate = new QuestInstance(definition, binding); candidate.BindConditions();
                if (!candidate.CanOffer()) { reason = "Offer condition is not met."; return false; }
                Attach(candidate); instances.Add(binding.InstanceKey, candidate); ViewChanged(); candidate = null; reason = ""; return true;
            }
            catch (Exception exception) { reason = exception.Message; return false; }
            finally { candidate?.Dispose(); Exit(); }
        }
        public bool TryAccept(string key, out string reason)
        {
            if (!Enter(out reason)) return false;
            QuestInstance instance = null;
            try
            {
                if (!Find(key, out instance, out reason)) return false;
                if (instance.Status != QuestStatus.Offered) { reason = "Quest is not offered."; return false; }
                if (!instance.CanAccept()) { reason = "Acceptance condition is not met."; return false; }
                double deadline = instance.Definition.Duration > 0 ? now + instance.Definition.Duration : 0;
                if (!QuestGuards.Finite(deadline)) { reason = "Quest deadline exceeds supported world time."; return false; }
                instance.Deadline = deadline;
                instance.BindStage(); instance.Status = QuestStatus.Active; instance.Sample(now);
                if (instance.Deadline > 0) ScheduleEvaluation(key, instance.Deadline);
                reason = ""; return true;
            }
            catch (Exception exception) { instance?.Fault(exception.Message); reason = exception.Message; return false; }
            finally { Exit(); }
        }
        public bool TryAbandon(string key, out string reason)
        {
            if (!Enter(out reason)) return false;
            try
            {
                if (!Find(key, out var instance, out reason)) return false;
                if (instance.RewardCommitStarted || (instance.Status != QuestStatus.Offered && instance.Status != QuestStatus.Active && instance.Status != QuestStatus.Claimable)) { reason = "Quest cannot be abandoned."; return false; }
                instance.Status = QuestStatus.Abandoned; instance.Dispose(); reason = ""; return true;
            }
            finally { Exit(); }
        }
        public bool TryRebindTarget(string key, string slotKey, string targetKey, out string reason)
        {
            if (!Enter(out reason)) return false;
            QuestInstance replacement = null;
            try
            {
                if (!Find(key, out var instance, out reason)) return false;
                if (string.IsNullOrWhiteSpace(slotKey) || slotKey != QuestBinding.DefaultTargetSlot && !ContainsSlot(instance.Definition, slotKey)) { reason = "Unknown quest target slot."; return false; }
                if (instance.Status != QuestStatus.Offered && instance.Status != QuestStatus.Active && instance.Status != QuestStatus.Claimable) { reason = "Quest target cannot be changed."; return false; }
                var binding = instance.Binding.WithTarget(slotKey, targetKey);
                if (instance.Binding.ResolveTarget(slotKey) == binding.ResolveTarget(slotKey)) { reason = ""; return true; }
                for (int i = 0; i < instance.Rewards.Length; i++)
                    if (instance.Rewards[i] != QuestRewardStatus.Pending && QuestTargetUsage.Uses(instance.Definition.Rewards[i].Implementation, slotKey)) { reason = "A committed reward target cannot be changed."; return false; }
                if (instance.RewardCommitStarted)
                    foreach (var objective in instance.Definition.Stages[instance.Stage].Objectives)
                        if (QuestTargetUsage.Uses(objective.Implementation, slotKey)) { reason = "Committed objectives cannot be rebound."; return false; }
                replacement = instance.CreateRebound(binding, slotKey);
                instance.Dispose(); Attach(replacement); instances[key] = replacement; ViewChanged(); replacement = null; dirty.Add(key);
                reason = ""; return true;
            }
            catch (Exception exception) { reason = exception.Message; return false; }
            finally { replacement?.Dispose(); Exit(); }
        }
        private static bool ContainsSlot(QuestDefinition definition, string key)
        { foreach (var slot in definition.TargetSlots) if (slot == key) return true; return false; }
        private static void ValidateTargets(QuestDefinition definition, QuestBinding binding)
        {
            foreach (var value in binding.Targets)
                if (value.SlotKey != QuestBinding.DefaultTargetSlot && !ContainsSlot(definition, value.SlotKey)) throw new ArgumentException("Unknown quest target slot: " + value.SlotKey);
            foreach (var slot in definition.TargetSlots) binding.ResolveTarget(slot);
        }
        public bool TryClaimRewards(string key, out string reason)
        {
            if (!Enter(out reason)) return false;
            QuestInstance instance = null;
            try { return Find(key, out instance, out reason) && instance.Claim(now, out reason); }
            catch (Exception exception) { instance?.Fault(exception.Message); reason = exception.Message; return false; }
            finally { Exit(); }
        }
        private bool Find(string key, out QuestInstance instance, out string reason)
        {
            instance = null;
            if (key == null || !instances.TryGetValue(key, out instance)) { reason = "Unknown quest instance."; return false; }
            reason = ""; return true;
        }
        internal void RequestAllEvaluations()
        {
            if (disposed) return;
            foreach (var instance in instances.Values)
                if (!instance.RewardCommitStarted && (instance.Status == QuestStatus.Active || instance.Status == QuestStatus.Claimable)) dirty.Add(instance.Binding.InstanceKey);
        }
        internal void RequestEvaluation(string key) { if (!disposed && key != null) dirty.Add(key); }
        internal void ScheduleEvaluation(string key, double time)
        {
            if (key == null || !QuestGuards.Finite(time) || time < now) throw new ArgumentException("Invalid scheduled evaluation.");
            if (!due.TryGetValue(key, out double prior) || time < prior) due[key] = time;
        }
        internal void Advance(double time)
        {
            if (!QuestGuards.Finite(time) || time < now) throw new ArgumentException("World time must be finite and monotonic.");
            if (!Enter(out var reason)) throw new InvalidOperationException(reason);
            try
            {
                now = time;
                foreach (var pair in due) if (pair.Value <= now) dirty.Add(pair.Key);
                var work = new List<string>(dirty); dirty.Clear();
                foreach (string key in work)
                {
                    if (due.TryGetValue(key, out double evaluationTime) && evaluationTime <= now) due.Remove(key);
                    if (!instances.TryGetValue(key, out var instance)) continue;
                    try
                    {
                        instance.Sample(now);
                        if (!instance.RewardCommitStarted && instance.Deadline > now && (instance.Status == QuestStatus.Active || instance.Status == QuestStatus.Claimable)) ScheduleEvaluation(key, instance.Deadline);
                    }
                    catch (Exception exception) { instance.Fault(exception.Message); }
                }
            }
            finally { Exit(); }
        }
        public bool HasCompletedDefinition(string key)
        {
            foreach (var instance in instances.Values)
                if (instance.Definition.Key == key && instance.Status == QuestStatus.Completed) return true;
            return false;
        }
        public IReadOnlyList<QuestView> ReadAll()
        {
            var result = new List<QuestView>(); foreach (var instance in instances.Values) result.Add(new QuestView(instance)); return result.AsReadOnly();
        }
        public bool TryRead(string key, out QuestView quest)
        {
            quest = null; if (key == null || !instances.TryGetValue(key, out var instance)) return false;
            quest = new QuestView(instance); return true;
        }
        internal QuestCheckpoint Capture()
        {
            if (busy || disposed) throw new InvalidOperationException("Capture requires a quiescent world command boundary.");
            // Timed objectives retain elapsed game time even between their scheduled expiry evaluations.
            foreach (var instance in instances.Values)
                if (instance.HasRestorableObjectives) dirty.Add(instance.Binding.InstanceKey);
            // Drain queued committed inputs before serializing progress, at this same world boundary.
            if (dirty.Count > 0) Advance(now);
            var result = new List<QuestInstanceCheckpoint>();
            foreach (var instance in instances.Values)
            {
                var objectives = new QuestObjectiveCheckpoint[instance.Progress.Length];
                for (int i = 0; i < objectives.Length; i++) objectives[i] = new QuestObjectiveCheckpoint { Key = instance.Definition.Stages[instance.Stage].Objectives[i].Key, Progress = instance.Progress[i] };
                var rewards = new QuestRewardCheckpoint[instance.Rewards.Length];
                for (int i = 0; i < rewards.Length; i++) rewards[i] = new QuestRewardCheckpoint { Key = instance.Definition.Rewards[i].Key, Status = instance.Rewards[i], Reason = instance.RewardReasons[i] };
                var targets = new List<QuestTargetCheckpoint>();
                foreach (var value in instance.Binding.Targets) if (value.SlotKey != QuestBinding.DefaultTargetSlot) targets.Add(new QuestTargetCheckpoint { SlotKey = value.SlotKey, InstanceKey = value.InstanceKey });
                result.Add(new QuestInstanceCheckpoint { Targets = targets.ToArray(), DefinitionKey = instance.Definition.Key, InstanceKey = instance.Binding.InstanceKey, IssuerKey = instance.Binding.IssuerKey, TargetKey = instance.Binding.TargetKey, Status = instance.Status, StageKey = instance.Definition.Stages[instance.Stage].Key, Deadline = instance.Deadline, RewardCommitStarted = instance.RewardCommitStarted, Diagnostic = instance.Diagnostic, Objectives = objectives, Rewards = rewards });
            }
            return new QuestCheckpoint { WorldTime = now, Instances = result.ToArray() };
        }
        internal bool TryRestore(QuestCheckpoint checkpoint, Func<string, QuestDefinition> resolve, out string reason)
        {
            if (!Enter(out reason)) return false;
            var restored = new Dictionary<string, QuestInstance>(StringComparer.Ordinal);
            try
            {
                if (checkpoint == null || checkpoint.Instances == null || resolve == null || !QuestGuards.Finite(checkpoint.WorldTime) || checkpoint.WorldTime < 0) throw new ArgumentException("Invalid quest checkpoint.");
                var singleDefinitions = new HashSet<string>(StringComparer.Ordinal);
                foreach (var row in checkpoint.Instances)
                {
                    if (row == null) throw new ArgumentException("Null quest checkpoint row.");
                    var definition = resolve(row.DefinitionKey);
                    if (definition == null || definition.Key != row.DefinitionKey) throw new ArgumentException("Missing quest definition: " + row.DefinitionKey);
                    if (!definition.Repeatable && !singleDefinitions.Add(definition.Key)) throw new ArgumentException("Duplicate nonrepeatable quest.");
                    var targetBindings = new List<QuestTargetBinding>();
                    if (row.Targets == null)
                    {
                        // The unpublished pre-slot format used one target for every authored relation.
                        foreach (var slot in definition.TargetSlots) if (slot != QuestBinding.DefaultTargetSlot) targetBindings.Add(new QuestTargetBinding(slot, row.TargetKey));
                    }
                    else foreach (var target in row.Targets)
                    {
                        if (target == null || target.SlotKey == QuestBinding.DefaultTargetSlot) throw new ArgumentException("Invalid saved target slot.");
                        targetBindings.Add(new QuestTargetBinding(target.SlotKey, target.InstanceKey));
                    }
                    var restoredBinding = new QuestBinding(row.InstanceKey, row.IssuerKey, row.TargetKey, targetBindings);
                    ValidateTargets(definition, restoredBinding);
                    var instance = new QuestInstance(definition, restoredBinding);
                    if (restored.ContainsKey(row.InstanceKey)) throw new ArgumentException("Duplicate quest instance.");
                    restored.Add(row.InstanceKey, instance);
                    instance.Stage = -1;
                    for (int i = 0; i < definition.Stages.Count; i++) if (definition.Stages[i].Key == row.StageKey) instance.Stage = i;
                    if (instance.Stage < 0 || !Enum.IsDefined(typeof(QuestStatus), row.Status) || !QuestGuards.Finite(row.Deadline) || row.Deadline < 0 || row.Objectives == null || row.Rewards == null) throw new ArgumentException("Invalid quest stage/state.");
                    instance.Status = row.Status; instance.Deadline = row.Deadline; instance.RewardCommitStarted = row.RewardCommitStarted; instance.Diagnostic = row.Diagnostic ?? "";
                    var stage = definition.Stages[instance.Stage];
                    if (row.Objectives.Length != stage.Objectives.Count || row.Rewards.Length != definition.Rewards.Count) throw new ArgumentException("Quest checkpoint shape differs from definition.");
                    instance.Progress = new double[stage.Objectives.Count];
                    var objectiveKeys = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var objective in row.Objectives)
                    {
                        if (objective == null || !objectiveKeys.Add(objective.Key)) throw new ArgumentException("Duplicate/null objective checkpoint.");
                        int index = -1;
                        for (int i = 0; i < stage.Objectives.Count; i++) if (stage.Objectives[i].Key == objective.Key) index = i;
                        if (index < 0 || !QuestGuards.Finite(objective.Progress) || objective.Progress < 0 || objective.Progress > stage.Objectives[index].Required) throw new ArgumentException("Invalid objective progress.");
                        instance.Progress[index] = objective.Progress;
                    }
                    bool paid = false, ambiguous = false, allPaid = true;
                    var rewardKeys = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var reward in row.Rewards)
                    {
                        if (reward == null || !rewardKeys.Add(reward.Key)) throw new ArgumentException("Duplicate/null reward checkpoint.");
                        int index = -1;
                        for (int i = 0; i < definition.Rewards.Count; i++) if (definition.Rewards[i].Key == reward.Key) index = i;
                        if (index < 0 || !Enum.IsDefined(typeof(QuestRewardStatus), reward.Status)) throw new ArgumentException("Invalid reward checkpoint.");
                        instance.Rewards[index] = reward.Status; instance.RewardReasons[index] = reward.Reason ?? "";
                        paid |= reward.Status == QuestRewardStatus.Paid; ambiguous |= reward.Status == QuestRewardStatus.Ambiguous; allPaid &= reward.Status == QuestRewardStatus.Paid;
                    }
                    if ((paid || ambiguous) && !row.RewardCommitStarted || row.RewardCommitStarted && row.Status != QuestStatus.Claimable && row.Status != QuestStatus.Completed && row.Status != QuestStatus.Faulted || row.Status == QuestStatus.Completed && (!allPaid || !row.RewardCommitStarted) || ambiguous && row.Status != QuestStatus.Faulted) throw new ArgumentException("Inconsistent reward commit state.");
                    if ((row.Status == QuestStatus.Claimable || row.RewardCommitStarted) && instance.Stage != definition.Stages.Count - 1) throw new ArgumentException("Reward commit requires final stage.");
                    bool stageMet = stage.Policy == QuestStagePolicy.All;
                    for (int i = 0; i < stage.Objectives.Count; i++)
                        stageMet = stage.Policy == QuestStagePolicy.All ? stageMet && instance.Progress[i] >= stage.Objectives[i].Required : stageMet || instance.Progress[i] >= stage.Objectives[i].Required;
                    if ((row.Status == QuestStatus.Claimable || row.RewardCommitStarted) && !stageMet) throw new ArgumentException("Reward state requires completed final objectives.");
                    if (row.Status == QuestStatus.Offered && (row.Deadline != 0 || instance.Stage != 0 || Array.Exists(instance.Progress, value => value != 0))) throw new ArgumentException("Offered quest has active progress.");
                    if ((row.Status == QuestStatus.Active || row.Status == QuestStatus.Claimable) && ((definition.Duration > 0) != (row.Deadline > 0))) throw new ArgumentException("Quest deadline differs from its definition.");
                    if (row.RewardCommitStarted && !paid && !ambiguous && !(row.Status == QuestStatus.Completed && definition.Rewards.Count == 0)) throw new ArgumentException("Reward commit marker has no committed reward.");
                    if (instance.Status == QuestStatus.Offered || instance.Status == QuestStatus.Active || instance.Status == QuestStatus.Claimable) instance.BindConditions();
                    if (!instance.RewardCommitStarted && (instance.Status == QuestStatus.Active || instance.Status == QuestStatus.Claimable))
                    {
                        instance.BindStage(); instance.RestoreObjectiveProgress(checkpoint.WorldTime);
                    }
                }
                // All bindings validate before replacing the current ledger; restore emits no synthetic events.
                bool viewsChanged = !SameViews(instances, restored);
                foreach (var old in instances.Values) old.Dispose();
                foreach (var candidate in restored.Values) Attach(candidate);
                if (viewsChanged) ViewChanged();
                instances = restored; restored = null; now = checkpoint.WorldTime; dirty.Clear(); due.Clear();
                foreach (var instance in instances.Values)
                    if (!instance.RewardCommitStarted && (instance.Status == QuestStatus.Active || instance.Status == QuestStatus.Claimable))
                    {
                        dirty.Add(instance.Binding.InstanceKey);
                        if (instance.Deadline > now) ScheduleEvaluation(instance.Binding.InstanceKey, instance.Deadline);
                    }
                reason = ""; return true;
            }
            catch (Exception exception) { reason = exception.Message; return false; }
            finally { if (restored != null) foreach (var candidate in restored.Values) candidate.Dispose(); Exit(); }
        }
        private static bool SameViews(Dictionary<string, QuestInstance> first, Dictionary<string, QuestInstance> second)
        {
            if (first.Count != second.Count) return false;
            foreach (var pair in first)
            {
                var a = pair.Value;
                if (!second.TryGetValue(pair.Key, out var b) || a.Definition != b.Definition || a.Binding.IssuerKey != b.Binding.IssuerKey || a.Binding.TargetKey != b.Binding.TargetKey || a.Status != b.Status || a.Stage != b.Stage || a.Deadline != b.Deadline || a.Diagnostic != b.Diagnostic || a.Progress.Length != b.Progress.Length || a.Rewards.Length != b.Rewards.Length) return false;
                if (a.Binding.Targets.Count != b.Binding.Targets.Count) return false;
                foreach (var value in a.Binding.Targets)
                {
                    bool found = false;
                    foreach (var other in b.Binding.Targets) if (value.SlotKey == other.SlotKey && value.InstanceKey == other.InstanceKey) { found = true; break; }
                    if (!found) return false;
                }
                for (int i = 0; i < a.Progress.Length; i++) if (a.Progress[i] != b.Progress[i]) return false;
                for (int i = 0; i < a.Rewards.Length; i++) if (a.Rewards[i] != b.Rewards[i] || (a.RewardReasons[i] ?? "") != (b.RewardReasons[i] ?? "")) return false;
            }
            return true;
        }
        public void Dispose()
        {
            if (busy) throw new InvalidOperationException("Cannot dispose during a quest command.");
            foreach (var instance in instances.Values) instance.Dispose(); if (instances.Count > 0) ViewChanged(); instances.Clear(); dirty.Clear(); due.Clear(); transitions.Clear(); observers.Clear(); observerSnapshot = Array.Empty<Action<QuestTransition>>(); disposed = true;
        }
    }
}
