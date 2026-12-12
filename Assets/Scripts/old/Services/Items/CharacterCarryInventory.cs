using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VContainer;
using Unity.Profiling;

public interface ICharacterCarryInventoryRegistry
{
    void Register(CharacterCarryInventory inventory);
    void Unregister(CharacterCarryInventory inventory);
    CharacterCarryInventory Find(CharacterId characterId);
    IReadOnlyList<CharacterCarryInventory> All { get; }
}

public sealed class CharacterCarryInventoryRegistry :
    ICharacterRuntimeTransientStateRegistry,
    IDisposable
{
    private sealed class CharacterSkillState
    {
        public readonly HashSet<string> ExecutingKeys =
            new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<string> ExecutedEventKeys =
            new HashSet<string>(StringComparer.Ordinal);
        public WorkTypeId ActiveWorkTypeId;
        public float WorkSpeedMultiplier = 1f;
    }

    private readonly HashSet<CharacterCarryInventory> activeInventories =
        new HashSet<CharacterCarryInventory>();
    private readonly Dictionary<CharacterId, CharacterSkillState> skillStates =
        new Dictionary<CharacterId, CharacterSkillState>();
    private bool disposed;

    public IReadOnlyList<CharacterCarryInventory> All
    {
        get
        {
            if (disposed) return Array.Empty<CharacterCarryInventory>();
            activeInventories.RemoveWhere(inventory => inventory == null);
            return activeInventories
                .OrderBy(inventory => inventory.CharacterId.Value, StringComparer.Ordinal)
                .ToArray();
        }
    }

    public void Register(CharacterCarryInventory inventory)
    {
        if (!disposed && inventory != null) activeInventories.Add(inventory);
    }

    public void Unregister(CharacterCarryInventory inventory)
    {
        if (!disposed && inventory != null) activeInventories.Remove(inventory);
    }

    public CharacterCarryInventory Find(CharacterId characterId)
    {
        if (disposed || !characterId.IsValid) return null;
        activeInventories.RemoveWhere(inventory => inventory == null);
        return activeInventories.FirstOrDefault(inventory =>
            inventory.CharacterId.Equals(characterId));
    }

    public bool TryEnter(CharacterId characterId, string key)
    {
        ThrowIfDisposed();
        RequireCharacterId(characterId);
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        CharacterSkillState state = GetOrCreateSkillState(characterId);
        if (state.ExecutingKeys.Contains(key)
            || state.ExecutedEventKeys.Contains(key))
        {
            return false;
        }

        state.ExecutingKeys.Add(key);
        state.ExecutedEventKeys.Add(key);
        return true;
    }

    public void Exit(CharacterId characterId, string key)
    {
        // Scope disposal may precede CharacterActor.OnDisable during scene
        // teardown. Exit is a cleanup operation, so repeating it after the
        // registry has discarded all state is already satisfied.
        if (disposed) return;
        if (!characterId.IsValid || string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        if (skillStates.TryGetValue(characterId, out CharacterSkillState state))
        {
            state.ExecutingKeys.Remove(key);
        }
    }

    public void BeginWork(
        CharacterId characterId,
        WorkTypeId workTypeId,
        float speedMultiplier)
    {
        ThrowIfDisposed();
        RequireCharacterId(characterId);
        CharacterSkillState state = GetOrCreateSkillState(characterId);
        state.ActiveWorkTypeId = workTypeId;
        state.WorkSpeedMultiplier = CharacterSkillWorkSpeedAuthority
            .RequireRuntimeMultiplier(speedMultiplier);
    }

    public void EndWork(CharacterId characterId)
    {
        // EndWork is deliberately idempotent across the DI-scope/MonoBehaviour
        // teardown boundary. Starting new work after disposal still fails in
        // BeginWork, but ending an already-discarded run must not throw.
        if (disposed) return;
        if (!characterId.IsValid
            || !skillStates.TryGetValue(characterId, out CharacterSkillState state))
        {
            return;
        }

        state.ActiveWorkTypeId = default;
        state.WorkSpeedMultiplier = 1f;
    }

    public float GetWorkSpeedMultiplier(CharacterId characterId)
    {
        // Unlike carry lookup, which is teardown-safe and reports no active
        // inventory after scope disposal, this is a skill-state query. A
        // disposed scoped owner must never masquerade as a valid neutral
        // state, otherwise stale roots remain observationally usable.
        ThrowIfDisposed();
        return characterId.IsValid
            && skillStates.TryGetValue(characterId, out CharacterSkillState state)
            && state.ActiveWorkTypeId.IsValid
                ? CharacterSkillWorkSpeedAuthority.RequireRuntimeMultiplier(
                    state.WorkSpeedMultiplier)
                : 1f;
    }

    public void Reset(CharacterId characterId)
    {
        if (disposed) return;
        if (characterId.IsValid)
        {
            skillStates.Remove(characterId);
        }
    }

    public void ResetAll()
    {
        if (disposed) return;
        skillStates.Clear();
    }

    public void Dispose()
    {
        if (disposed) return;
        activeInventories.Clear();
        skillStates.Clear();
        disposed = true;
    }

    private CharacterSkillState GetOrCreateSkillState(CharacterId characterId)
    {
        if (!skillStates.TryGetValue(characterId, out CharacterSkillState state))
        {
            state = new CharacterSkillState();
            skillStates.Add(characterId, state);
        }

        return state;
    }

    private static void RequireCharacterId(CharacterId characterId)
    {
        if (!characterId.IsValid)
        {
            throw new InvalidOperationException(
                "Character skill execution state requires a persistent character ID.");
        }
    }

    private void ThrowIfDisposed()
    {
        if (disposed)
        {
            throw new ObjectDisposedException(nameof(CharacterCarryInventoryRegistry));
        }
    }
}

[DisallowMultipleComponent]
public sealed class CharacterCarryInventory : MonoBehaviour, ICombatAmmunitionInventory
{
    private static readonly ProfilerMarker HarnessLookupMarker = new(ProfilerCategory.Scripts, "CharacterCarry.HarnessLookup");
    internal sealed class ExactPhysicalTransferCandidate
    {
        internal readonly struct Entry
        {
            internal Entry(
                int index,
                CharacterCarriedItemSaveData live,
                CharacterCarriedItemSaveData snapshot)
            {
                Index = index;
                Live = live;
                Snapshot = snapshot;
            }

            internal int Index { get; }
            internal CharacterCarriedItemSaveData Live { get; }
            internal CharacterCarriedItemSaveData Snapshot { get; }
        }

        private readonly CharacterCarryInventory owner;
        private readonly Entry[] entries;
        private bool published;
        private bool completed;

        internal ExactPhysicalTransferCandidate(
            CharacterCarryInventory owner,
            IEnumerable<Entry> entries)
        {
            this.owner = owner;
            this.entries = entries.OrderBy(value => value.Index).ToArray();
        }

        internal IReadOnlyList<CharacterCarriedItemSaveData> Items =>
            Array.AsReadOnly(entries
                .Select(value => CloneCarriedItem(value.Snapshot))
                .ToArray());

        internal bool TryPublish(out string failureReason)
        {
            failureReason = string.Empty;
            if (completed)
            {
                failureReason = "carry-exact-removal-already-completed";
                return false;
            }
            if (published)
                return true;
            if (entries.Length == 0
                || entries.Any(value => value.Index < 0
                    || value.Index >= owner.carriedItems.Count
                    || !ReferenceEquals(
                        owner.carriedItems[value.Index],
                        value.Live)))
            {
                failureReason = "carry-exact-removal-source-changed";
                return false;
            }
            for (int index = entries.Length - 1; index >= 0; index--)
                owner.carriedItems.RemoveAt(entries[index].Index);
            published = true;
            return true;
        }

        internal void Rollback()
        {
            if (!published || completed)
                return;
            foreach (Entry entry in entries)
                owner.carriedItems.Insert(entry.Index, entry.Live);
            published = false;
        }

        internal void Complete()
        {
            if (!published || completed)
                return;
            completed = true;
            owner.Changed?.Invoke();
        }
    }

    [SerializeField] private List<CharacterCarriedItemSaveData> carriedItems =
        new List<CharacterCarriedItemSaveData>();

    private CharacterActor actor;
    private IDungeonItemCatalogProvider catalogProvider;
    private IPhysicalItemMassQuery massQuery;
    private IItemHaulingSettingsProvider haulingSettingsProvider;
    private ICharacterCarryInventoryRegistry registry;
    private IEnvironmentalWorkwearQuery environmentalWorkwear;
    private IEnvironmentalWorkwearCommand environmentalWorkwearCommands;
    private IEquippedApparelPhysicalMassQuery equippedApparelMass;

    public IReadOnlyList<CharacterCarriedItemSaveData> Items =>
        carriedItems.Select(CloneCarriedItem).ToArray();
    public Vector2Int OwnerGridPosition => actor != null
        ? actor.GetNowXY()
        : Vector2Int.RoundToInt(transform.position);

    public List<CharacterCarriedItemSaveData> AdvanceCarriedFoodFreshness(
        IItemDefinitionCatalog itemCatalog,
        float elapsedSeconds)
    {
        List<CharacterCarriedItemSaveData> spoiled = new();
        float elapsed = Mathf.Max(0f, elapsedSeconds);
        if (itemCatalog == null || elapsed <= 0f)
            return spoiled;
        bool changed = false;
        for (int index = carriedItems.Count - 1; index >= 0; index--)
        {
            CharacterCarriedItemSaveData carried = carriedItems[index];
            if (carried == null
                || carried.quantity <= 0
                || !itemCatalog.TryGet(
                    (ItemDefinitionId)carried.itemId,
                    out ItemDefinitionSO definition)
                || definition == null
                || !definition.TryGetFeature(out FoodItemFeature food)
                || food.freshnessSeconds <= 0f)
            {
                continue;
            }
            ItemInstanceComponentSaveData component =
                (carried.components ?? new List<ItemInstanceComponentSaveData>())
                .FirstOrDefault(value => value != null
                    && string.Equals(
                        value.componentTypeId,
                        ItemInstanceComponentIds.Freshness,
                        StringComparison.Ordinal));
            if (component == null)
            {
                component = new ItemInstanceComponentSaveData
                {
                    componentTypeId = ItemInstanceComponentIds.Freshness,
                    schemaVersion = 2,
                    affectsStacking = true,
                    values = new List<ItemStateValueSaveData>()
                };
                carried.components ??= new List<ItemInstanceComponentSaveData>();
                carried.components.Add(component);
            }
            component.values ??= new List<ItemStateValueSaveData>();
            ItemStateValueSaveData remaining = component.values.FirstOrDefault(value =>
                value != null
                && string.Equals(value.key, "remaining-seconds", StringComparison.Ordinal));
            ItemStateValueSaveData preserved = component.values.FirstOrDefault(value =>
                value != null
                && string.Equals(value.key, "preserved", StringComparison.Ordinal));
            if (remaining == null)
            {
                remaining = new ItemStateValueSaveData
                {
                    key = "remaining-seconds",
                    kind = ItemStateValueKind.Decimal,
                    decimalValue = food.freshnessSeconds
                };
                component.values.Add(remaining);
            }
            if (preserved == null)
            {
                preserved = new ItemStateValueSaveData
                {
                    key = "preserved",
                    kind = ItemStateValueKind.Boolean,
                    booleanValue = food.preserved
                };
                component.values.Add(preserved);
            }
            double rate = preserved.booleanValue ? 0.25d : 1d;
            remaining.kind = ItemStateValueKind.Decimal;
            remaining.decimalValue = Math.Max(
                0d,
                remaining.decimalValue - elapsed * rate);
            changed = true;
            if (remaining.decimalValue > 0d && carried.contamination <= 0.01f)
                continue;
            spoiled.Add(CloneCarriedItem(carried));
            carriedItems.RemoveAt(index);
        }
        if (changed) Changed?.Invoke();
        return spoiled;
    }

    private static CharacterCarriedItemSaveData CloneCarriedItem(
        CharacterCarriedItemSaveData item) => new()
    {
        carriedStackId = item?.carriedStackId ?? string.Empty,
        sourceStackId = item?.sourceStackId ?? string.Empty,
        ownerOperationId = item?.ownerOperationId ?? string.Empty,
        itemInstanceId = item?.itemInstanceId ?? string.Empty,
        itemId = item?.itemId ?? string.Empty,
        quantity = Mathf.Max(0, item?.quantity ?? 0),
        wasteOrigin = item?.wasteOrigin ?? WasteOriginKind.Unknown,
        contamination = Mathf.Clamp(item?.contamination ?? 0f, 0f, 100f),
        components = (item?.components ?? new List<ItemInstanceComponentSaveData>())
            .Where(component => component != null)
            .Select(component => component.Clone())
            .ToList()
    };

    private static bool HasPreparedOutputCustody(
        CharacterCarriedItemSaveData item) =>
        item != null
        && FacilityOutputExactRouteCustodyCodec.HasAnyCustody(item.components);

    private static FacilityOutputExactRouteBypassException
        CreatePreparedOutputCustodyBypass(string operation) => new(
            FacilityOutputExactRouteFailureCode.ProtectedRouteBypass,
            operation);
    public bool HasItems => carriedItems.Any(item => item != null && item.quantity > 0);
    internal CharacterId CharacterId
    {
        get
        {
            if (actor == null)
            {
                actor = GetComponent<CharacterActor>();
            }
            return actor?.Identity?.TypedPersistentId ?? default;
        }
    }
    public event Action Changed;

    private void Awake()
    {
        actor = GetComponent<CharacterActor>();
    }

    private void OnEnable()
    {
        registry?.Register(this);
    }

    private void OnDisable()
    {
        registry?.Unregister(this);
    }

    [Inject]
    public void Construct(ICharacterCarryInventoryRegistry registry)
    {
        this.registry?.Unregister(this);
        this.registry = registry
            ?? throw new ArgumentNullException(nameof(registry));
        if (isActiveAndEnabled) registry.Register(this);
    }

    [Inject]
    public void ConstructHaulingHarness(
        IEnvironmentalWorkwearQuery environmentalWorkwear,
        IEnvironmentalWorkwearCommand environmentalWorkwearCommands)
    {
        this.environmentalWorkwear = environmentalWorkwear
            ?? throw new ArgumentNullException(nameof(environmentalWorkwear));
        this.environmentalWorkwearCommands = environmentalWorkwearCommands
            ?? throw new ArgumentNullException(nameof(environmentalWorkwearCommands));
    }

    [Inject]
    public void ConstructEquippedApparelMass(
        IEquippedApparelPhysicalMassQuery equippedApparelMass)
    {
        this.equippedApparelMass = equippedApparelMass
            ?? throw new ArgumentNullException(nameof(equippedApparelMass));
    }

    public static CharacterCarryInventory Ensure(CharacterActor actor)
    {
        if (actor == null)
        {
            return null;
        }

        CharacterCarryInventory inventory = actor.GetComponent<CharacterCarryInventory>();
        if (inventory == null && Application.isPlaying)
        {
            inventory = actor.gameObject.AddComponent<CharacterCarryInventory>();
        }

        return inventory;
    }

    public void Configure(
        IDungeonItemCatalogProvider catalogProvider,
        IPhysicalItemMassQuery massQuery,
        IItemHaulingSettingsProvider haulingSettingsProvider,
        ICharacterCarryInventoryRegistry registry)
    {
        this.catalogProvider = catalogProvider
            ?? throw new ArgumentNullException(nameof(catalogProvider));
        this.massQuery = massQuery
            ?? throw new ArgumentNullException(nameof(massQuery));
        this.haulingSettingsProvider = haulingSettingsProvider
            ?? throw new ArgumentNullException(nameof(haulingSettingsProvider));
        Construct(registry);
    }

    public float GetBaseCarryLimit() => GetBaseCarryLimitCore(null);

    private float GetBaseCarryLimitCore(CharacterFunctionalCapacitySnapshot capacities)
    {
        if (actor == null)
        {
            actor = GetComponent<CharacterActor>();
        }
        CharacterStats stats = actor?.Stats
            ?? throw new InvalidOperationException(
                "Carry capacity requires an initialized character runtime.");
        const string performanceId = "performance:survival:haul-capacity";
        CharacterPerformanceSnapshot performance = (capacities == null
            ? stats.EvaluatePerformanceValue(performanceId)
            : stats.EvaluatePerformanceValueWithCapacities(performanceId, capacities))
            ?? throw new InvalidOperationException(
                "Carry-capacity performance authority returned no snapshot.");
        if (!string.Equals(
                performance.FormulaId,
                performanceId,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Carry-capacity performance authority returned the wrong formula. "
                + $"actual={performance.FormulaId ?? "<missing>"}");
        }
        if (!performance.IsApplicable)
        {
            CharacterPerformanceFailure failure = performance.Failure;
            bool requiredCapacityUnavailable = failure != null
                && performance.Value == 0f
                && string.Equals(
                    failure.Code,
                    "RequiredFunctionalCapacityBelowThreshold",
                    StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(failure.CapacityId)
                && !float.IsNaN(failure.CurrentValue)
                && !float.IsInfinity(failure.CurrentValue)
                && failure.CurrentValue >= 0f
                && !float.IsNaN(failure.RequiredValue)
                && !float.IsInfinity(failure.RequiredValue)
                && failure.RequiredValue > 0f
                && failure.CurrentValue < failure.RequiredValue;
            if (requiredCapacityUnavailable)
            {
                return 0f;
            }

            throw new InvalidOperationException(
                "Carry-capacity performance is unavailable without a valid "
                + "required-functional-capacity failure. "
                + $"code={failure?.Code ?? "<missing>"}");
        }
        if (performance.Failure != null)
        {
            throw new InvalidOperationException(
                "Applicable carry-capacity performance cannot contain a failure. "
                + $"code={performance.Failure.Code}");
        }

        return CharacterCarryTuning.ResolveSoftCapacityKilograms(
            performance.Value,
            IsHaulingHarnessEquipped());
    }

    public bool TryPrepareHaulingHarness(out bool equippedForThisRun)
    {
        equippedForThisRun = false;
        if (actor == null
            || environmentalWorkwear == null
            || environmentalWorkwearCommands == null
            || !CharacterId.IsValid)
        {
            return false;
        }

        if (TryGetEquippedHaulingHarness(out _))
        {
            return true;
        }

        bool equipped = environmentalWorkwearCommands.TryEquip(
            actor,
            "workwear:hauling-harness",
            out _);
        equippedForThisRun = equipped;
        return equipped;
    }

    public void CompleteHaulingHarness(bool equippedForThisRun, bool applyWear)
    {
        if (!equippedForThisRun
            || environmentalWorkwear == null
            || environmentalWorkwearCommands == null
            || !CharacterId.IsValid)
        {
            return;
        }

        if (applyWear
            && TryGetEquippedHaulingHarness(
                out WorldItemStackSnapshot stack))
        {
            IWorldItemStackRuntime physicalItems = actor.WorldItemStackRuntime;
            float current = DurableToolItemRules.ReadCurrentDurability(
                stack.ItemId,
                stack.Components);
            physicalItems.TrySetInstanceComponent(
                stack.StackId,
                DurableToolItemRules.CreateDurability(
                    stack.ItemId,
                    current - 1f));
        }

        environmentalWorkwearCommands.TryUnequip(CharacterId, out _);
    }

    private bool IsHaulingHarnessEquipped() =>
        TryGetEquippedHaulingHarness(out _);

    private bool TryGetEquippedHaulingHarness(
        out WorldItemStackSnapshot stack)
    {
        using var observation = HarnessLookupMarker.Auto();
        stack = null;
        IWorldItemStackRuntime physicalItems = actor?.WorldItemStackRuntime;
        if (!CharacterId.IsValid || physicalItems == null)
        {
            return false;
        }

        string destination = CharacterApparelAggregate.EquippedDestinationPrefix
            + CharacterId.Value;
        if (physicalItems is IWorldItemSingleUnitSnapshotQuery singleUnitQuery)
            return singleUnitQuery.TryFindFirstSingleUnit(
                DurableToolItemRules.HaulingHarness, destination, out stack);

        stack = physicalItems.GetAllStacks()
            .Where(candidate => candidate != null
                && candidate.Quantity == 1
                && string.Equals(
                    candidate.ItemId,
                    DurableToolItemRules.HaulingHarness,
                    StringComparison.Ordinal)
                && string.Equals(
                    candidate.DestinationId,
                    destination,
                    StringComparison.Ordinal))
            .OrderBy(candidate => candidate.ItemInstanceId, StringComparer.Ordinal)
            .FirstOrDefault();
        return stack != null;
    }

    public float GetMaxAllowedWeight(IItemHaulingSettingsProvider settingsProvider)
    {
        float multiplier = (settingsProvider
            ?? throw new ArgumentNullException(nameof(settingsProvider)))
            .MaxCarryMultiplier;
        return GetBaseCarryLimit()
            * CharacterCarryTuning.ClampMaxCarryMultiplier(multiplier);
    }

    public float GetMaxAllowedWeight() =>
        GetMaxAllowedWeight(RequireHaulingSettings());

    public float GetCurrentWeight(IDungeonItemCatalogProvider catalogProvider)
    {
        if (catalogProvider == null)
        {
            throw new ArgumentNullException(nameof(catalogProvider));
        }

        IPhysicalItemMassQuery requiredMass = RequireMassQuery();
        long totalGrams = equippedApparelMass == null || !CharacterId.IsValid
            ? 0L
            : equippedApparelMass.GetEquippedMassGrams(CharacterId);
        foreach (CharacterCarriedItemSaveData item in carriedItems)
        {
            if (item == null || item.quantity <= 0)
            {
                continue;
            }

            PhysicalItemMassSubject subject = PhysicalItemMassSubjectAdapter.Create(
                requiredMass,
                (ItemDefinitionId)item.itemId,
                item.itemInstanceId,
                item.components);
            PhysicalMassGrams lineMass = requiredMass
                .GetStackUnitMass((ItemDefinitionId)item.itemId, subject)
                .Multiply(item.quantity);
            totalGrams = checked(totalGrams + lineMass.Value);
        }

        return totalGrams / 1000f;
    }

    public float GetCurrentWeight() => GetCurrentWeight(RequireCatalog());

    public float GetMoveSpeedMultiplier(
        IDungeonItemCatalogProvider catalogProvider,
        IItemHaulingSettingsProvider settingsProvider) =>
        GetMoveSpeedMultiplierCore(catalogProvider, settingsProvider, null);

    internal float GetMoveSpeedMultiplierWithCapacities(CharacterFunctionalCapacitySnapshot capacities) =>
        GetMoveSpeedMultiplierCore(RequireCatalog(), RequireHaulingSettings(), capacities);

    private float GetMoveSpeedMultiplierCore(IDungeonItemCatalogProvider catalogProvider,
        IItemHaulingSettingsProvider settingsProvider, CharacterFunctionalCapacitySnapshot capacities)
    {
        if (settingsProvider == null) throw new ArgumentNullException(nameof(settingsProvider));
        float current = GetCurrentWeight(catalogProvider);
        // An initialized empty carrier is unburdened even when its capacity is0.
        if (current == 0f && actor?.Stats != null) return 1f;
        float baseLimit = GetBaseCarryLimitCore(capacities);
        float maxCarryMultiplier = settingsProvider.MaxCarryMultiplier;
        float maxAllowed = baseLimit
            * CharacterCarryTuning.ClampMaxCarryMultiplier(maxCarryMultiplier);
        if (baseLimit == 0f)
        {
            return current <= 0f ? 1f : 0f;
        }
        if (current <= baseLimit)
        {
            return 1f;
        }

        float t = Mathf.InverseLerp(baseLimit, maxAllowed, current);
        return Mathf.Lerp(1f, 0.45f, Mathf.Clamp01(t));
    }

    public float GetMoveSpeedMultiplier() =>
        GetMoveSpeedMultiplier(RequireCatalog(), RequireHaulingSettings());

    public float GetLoadRatio(
        IDungeonItemCatalogProvider catalogProvider,
        IItemHaulingSettingsProvider settingsProvider)
    {
        float maxAllowed = Mathf.Max(0.01f, GetMaxAllowedWeight(settingsProvider));
        return Mathf.Clamp01(GetCurrentWeight(catalogProvider) / maxAllowed);
    }

    public float GetLoadRatio() =>
        GetLoadRatio(RequireCatalog(), RequireHaulingSettings());

    private IDungeonItemCatalogProvider RequireCatalog() => catalogProvider
        ?? throw new InvalidOperationException(
            $"{nameof(CharacterCarryInventory)} requires an item catalog.");

    private IPhysicalItemMassQuery RequireMassQuery() => massQuery
        ?? throw new InvalidOperationException(
            $"{nameof(CharacterCarryInventory)} requires a physical mass query.");

    private IItemHaulingSettingsProvider RequireHaulingSettings() =>
        haulingSettingsProvider
        ?? throw new InvalidOperationException(
            $"{nameof(CharacterCarryInventory)} requires hauling settings.");

    public int GetMaxAcceptableQuantity(
        string itemId,
        int requestedQuantity,
        IDungeonItemCatalogProvider catalogProvider,
        IItemHaulingSettingsProvider settingsProvider)
    {
        return GetMaxAcceptableQuantity(
            itemId,
            string.Empty,
            null,
            requestedQuantity,
            catalogProvider,
            settingsProvider);
    }

    public int GetMaxAcceptableQuantity(
        string itemId,
        string itemInstanceId,
        IReadOnlyList<ItemInstanceComponentSaveData> components,
        int requestedQuantity,
        IDungeonItemCatalogProvider catalogProvider,
        IItemHaulingSettingsProvider settingsProvider)
    {
        int safeQuantity = Mathf.Max(0, requestedQuantity);
        if (safeQuantity == 0)
        {
            return 0;
        }

        _ = catalogProvider ?? this.catalogProvider
            ?? throw new InvalidOperationException(
                $"{nameof(CharacterCarryInventory)} requires an item catalog.");
        IPhysicalItemMassQuery requiredMass = RequireMassQuery();
        PhysicalItemMassSubject subject = PhysicalItemMassSubjectAdapter.Create(
            requiredMass,
            (ItemDefinitionId)itemId,
            itemInstanceId,
            components);
        float unitWeight = requiredMass
            .GetStackUnitMass((ItemDefinitionId)itemId, subject)
            .Value / 1000f;
        float remainingWeight = Mathf.Max(0f, GetMaxAllowedWeight(settingsProvider) - GetCurrentWeight(catalogProvider));
        return Mathf.Clamp(Mathf.FloorToInt(remainingWeight / unitWeight), 0, safeQuantity);
    }

    public bool TryAdd(
        string sourceStackId,
        string itemId,
        int quantity,
        IDungeonItemCatalogProvider catalogProvider,
        IItemHaulingSettingsProvider settingsProvider,
        out string failureReason)
    {
        return TryAddPartialStack(
            sourceStackId,
            itemId,
            quantity,
            catalogProvider,
            settingsProvider,
            out _,
            out failureReason)
            && string.IsNullOrWhiteSpace(failureReason);
    }

    public bool TryAddPartialStack(
        string sourceStackId,
        string itemId,
        int quantity,
        IDungeonItemCatalogProvider catalogProvider,
        IItemHaulingSettingsProvider settingsProvider,
        out int acceptedQuantity,
        out string failureReason)
    {
        return TryAddPartialStack(
            sourceStackId,
            itemId,
            quantity,
            catalogProvider,
            settingsProvider,
            WasteOriginKind.Unknown,
            0f,
            out acceptedQuantity,
            out failureReason);
    }

    public bool TryAddPartialStack(
        string sourceStackId,
        string itemId,
        int quantity,
        IDungeonItemCatalogProvider catalogProvider,
        IItemHaulingSettingsProvider settingsProvider,
        WasteOriginKind wasteOrigin,
        float contamination,
        out int acceptedQuantity,
        out string failureReason)
    {
        return TryAddPartialStack(
            sourceStackId,
            string.Empty,
            itemId,
            quantity,
            catalogProvider,
            settingsProvider,
            wasteOrigin,
            contamination,
            null,
            out acceptedQuantity,
            out failureReason);
    }

    public bool TryAddPartialStack(
        string sourceStackId,
        string itemInstanceId,
        string itemId,
        int quantity,
        IDungeonItemCatalogProvider catalogProvider,
        IItemHaulingSettingsProvider settingsProvider,
        WasteOriginKind wasteOrigin,
        float contamination,
        IReadOnlyList<ItemInstanceComponentSaveData> components,
        out int acceptedQuantity,
        out string failureReason)
    {
        return TryAddLeasedPartialStack(
            string.Empty,
            sourceStackId,
            string.Empty,
            itemInstanceId,
            itemId,
            quantity,
            catalogProvider,
            settingsProvider,
            wasteOrigin,
            contamination,
            components,
            out acceptedQuantity,
            out failureReason);
    }

    public bool TryAddLeasedPartialStack(
        string carriedStackId,
        string sourceStackId,
        string ownerOperationId,
        string itemInstanceId,
        string itemId,
        int quantity,
        IDungeonItemCatalogProvider catalogProvider,
        IItemHaulingSettingsProvider settingsProvider,
        WasteOriginKind wasteOrigin,
        float contamination,
        IReadOnlyList<ItemInstanceComponentSaveData> components,
        out int acceptedQuantity,
        out string failureReason)
    {
        failureReason = string.Empty;
        ItemInstanceId typedInstanceId = (ItemInstanceId)itemInstanceId;
        DungeonItemDefinition definition = ResolveDefinition(
            itemId,
            catalogProvider ?? this.catalogProvider);
        if (!string.IsNullOrWhiteSpace(itemInstanceId)
            && (!typedInstanceId.IsValid || definition.MaxStack != 1 || quantity != 1))
        {
            acceptedQuantity = 0;
            failureReason = "invalid unique item identity";
            return false;
        }
        acceptedQuantity = GetMaxAcceptableQuantity(
            itemId,
            itemInstanceId,
            components,
            quantity,
            catalogProvider,
            settingsProvider);
        if (acceptedQuantity <= 0)
        {
            failureReason = "carry limit";
            return false;
        }

        string incomingSignature = typedInstanceId.IsValid
            ? $"{ItemStackSignature.Create(itemId, components)}#instance={typedInstanceId.Value}"
            : ItemStackSignature.Create(itemId, components);
        CharacterCarriedItemSaveData existing = carriedItems.FirstOrDefault(item => item != null
            && string.IsNullOrWhiteSpace(carriedStackId)
            && string.IsNullOrWhiteSpace(item.carriedStackId)
            && string.Equals(
                item.ownerOperationId,
                ownerOperationId?.Trim() ?? string.Empty,
                StringComparison.Ordinal)
            && string.Equals(item.itemId, itemId, StringComparison.Ordinal)
            && string.Equals(item.sourceStackId, sourceStackId, StringComparison.Ordinal)
            && string.Equals(item.itemInstanceId, typedInstanceId.Value, StringComparison.Ordinal)
            && item.wasteOrigin == wasteOrigin
            && Mathf.Abs(item.contamination - contamination) < 0.01f
            && string.Equals(
                item.GetStackSignature(),
                incomingSignature,
                StringComparison.Ordinal));
        if (existing == null)
        {
            carriedItems.Add(new CharacterCarriedItemSaveData
            {
                carriedStackId = carriedStackId?.Trim() ?? string.Empty,
                sourceStackId = sourceStackId ?? string.Empty,
                ownerOperationId = ownerOperationId?.Trim() ?? string.Empty,
                itemInstanceId = typedInstanceId.IsValid ? typedInstanceId.Value : string.Empty,
                itemId = itemId ?? string.Empty,
                quantity = acceptedQuantity,
                wasteOrigin = wasteOrigin,
                contamination = Mathf.Clamp(contamination, 0f, 100f),
                components = (components ?? Array.Empty<ItemInstanceComponentSaveData>())
                    .Where(component => component != null)
                    .Select(component => component.Clone())
                    .ToList()
            });
        }
        else
        {
            existing.quantity += acceptedQuantity;
        }

        if (acceptedQuantity < quantity)
        {
            failureReason = "carry limit";
        }

        Changed?.Invoke();
        return acceptedQuantity > 0;
    }

    public int CountItem(string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return 0;
        }

        return carriedItems
            .Where(item => item != null
                && item.quantity > 0
                && string.Equals(item.itemId, itemId, StringComparison.Ordinal))
            .Sum(item => item.quantity);
    }

    public bool TryConsumeItem(string itemId, int quantity)
    {
        int remaining = Mathf.Max(0, quantity);
        int consumable = carriedItems
            .Where(item => item != null
                && item.quantity > 0
                && !HasPreparedOutputCustody(item)
                && string.Equals(item.itemId, itemId, StringComparison.Ordinal))
            .Sum(item => item.quantity);
        if (remaining <= 0 || consumable < remaining)
        {
            return false;
        }

        for (int index = carriedItems.Count - 1; index >= 0 && remaining > 0; index--)
        {
            CharacterCarriedItemSaveData item = carriedItems[index];
            if (item == null
                || item.quantity <= 0
                || HasPreparedOutputCustody(item)
                || !string.Equals(item.itemId, itemId, StringComparison.Ordinal))
            {
                continue;
            }

            int consumed = Mathf.Min(remaining, item.quantity);
            item.quantity -= consumed;
            remaining -= consumed;
            if (item.quantity <= 0)
            {
                carriedItems.RemoveAt(index);
            }
        }

        bool consumedAll = remaining == 0;
        if (consumedAll)
        {
            Changed?.Invoke();
        }

        return consumedAll;
    }

    public bool TryTakeItem(
        string itemId,
        out CharacterCarriedItemSaveData taken)
    {
        taken = null;
        for (int index = 0; index < carriedItems.Count; index++)
        {
            CharacterCarriedItemSaveData item = carriedItems[index];
            if (item == null
                || item.quantity <= 0
                || HasPreparedOutputCustody(item)
                || !string.Equals(item.itemId, itemId, StringComparison.Ordinal))
            {
                continue;
            }

            taken = new CharacterCarriedItemSaveData
            {
                carriedStackId = item.carriedStackId,
                sourceStackId = item.sourceStackId,
                ownerOperationId = item.ownerOperationId,
                itemInstanceId = item.itemInstanceId,
                itemId = item.itemId,
                quantity = 1,
                wasteOrigin = item.wasteOrigin,
                contamination = item.contamination,
                components = (item.components
                        ?? new List<ItemInstanceComponentSaveData>())
                    .Where(component => component != null)
                    .Select(component => component.Clone())
                    .ToList()
            };
            item.quantity--;
            if (item.quantity <= 0)
            {
                carriedItems.RemoveAt(index);
            }

            Changed?.Invoke();
            return true;
        }

        return false;
    }

    internal bool TryPrepareExactSourceStackConsumption(
        string sourceStackId,
        string itemId,
        ItemInstanceId expectedInstanceId,
        out ExactPhysicalTransferCandidate candidate,
        out string failureReason)
    {
        candidate = null;
        failureReason = string.Empty;
        string source = sourceStackId?.Trim() ?? string.Empty;
        string item = itemId?.Trim() ?? string.Empty;
        if (source.Length == 0
            || item.Length == 0
            || !expectedInstanceId.IsValid)
        {
            failureReason = "carry-exact-equipment-request-invalid";
            return false;
        }

        int index = carriedItems.FindIndex(value => value != null
            && value.quantity == 1
            && !HasPreparedOutputCustody(value)
            && string.Equals(value.sourceStackId, source, StringComparison.Ordinal)
            && string.Equals(value.itemId, item, StringComparison.Ordinal)
            && string.Equals(
                value.itemInstanceId,
                expectedInstanceId.Value,
                StringComparison.Ordinal));
        if (index < 0
            || carriedItems.Count(value => value != null
                && value.quantity > 0
                && string.Equals(
                    value.itemInstanceId,
                    expectedInstanceId.Value,
                    StringComparison.Ordinal)) != 1)
        {
            failureReason = "carry-exact-equipment-source-missing-or-conflicting";
            return false;
        }

        CharacterCarriedItemSaveData live = carriedItems[index];
        candidate = new ExactPhysicalTransferCandidate(
            this,
            new[]
            {
                new ExactPhysicalTransferCandidate.Entry(
                    index,
                    live,
                    CloneCarriedItem(live))
            });
        return true;
    }

    public bool TryConsumeSourceStack(string sourceStackId, string itemId, int quantity = 1)
    {
        int remaining = Mathf.Max(0, quantity);
        int requested = remaining;
        if (remaining <= 0 || string.IsNullOrWhiteSpace(sourceStackId))
        {
            return false;
        }

        int available = carriedItems
            .Where(item => item != null
                && item.quantity > 0
                && !HasPreparedOutputCustody(item)
                && string.Equals(item.sourceStackId, sourceStackId, StringComparison.Ordinal)
                && (string.IsNullOrWhiteSpace(itemId)
                    || string.Equals(item.itemId, itemId, StringComparison.Ordinal)))
            .Sum(item => item.quantity);
        if (available < remaining)
        {
            return false;
        }

        for (int index = carriedItems.Count - 1; index >= 0 && remaining > 0; index--)
        {
            CharacterCarriedItemSaveData item = carriedItems[index];
            if (item == null
                || item.quantity <= 0
                || HasPreparedOutputCustody(item)
                || !string.Equals(item.sourceStackId, sourceStackId, StringComparison.Ordinal)
                || (!string.IsNullOrWhiteSpace(itemId)
                    && !string.Equals(item.itemId, itemId, StringComparison.Ordinal)))
            {
                continue;
            }

            int consumed = Mathf.Min(remaining, item.quantity);
            item.quantity -= consumed;
            remaining -= consumed;
            if (item.quantity <= 0)
            {
                carriedItems.RemoveAt(index);
            }
        }

        bool consumedAll = remaining == 0;
        if (remaining < requested)
        {
            Changed?.Invoke();
        }

        return consumedAll;
    }

    public bool TryConsumeCarriedStack(
        string carriedStackId,
        string itemId,
        int quantity = 1)
    {
        string normalizedStackId = carriedStackId?.Trim() ?? string.Empty;
        int remaining = Mathf.Max(0, quantity);
        int requested = remaining;
        if (normalizedStackId.Length == 0 || remaining <= 0)
            return false;

        int available = carriedItems
            .Where(item => item != null
                && item.quantity > 0
                && !HasPreparedOutputCustody(item)
                && string.Equals(
                    item.carriedStackId,
                    normalizedStackId,
                    StringComparison.Ordinal)
                && (string.IsNullOrWhiteSpace(itemId)
                    || string.Equals(item.itemId, itemId, StringComparison.Ordinal)))
            .Sum(item => item.quantity);
        if (available < remaining)
            return false;

        for (int index = carriedItems.Count - 1;
             index >= 0 && remaining > 0;
             index--)
        {
            CharacterCarriedItemSaveData item = carriedItems[index];
            if (item == null
                || item.quantity <= 0
                || HasPreparedOutputCustody(item)
                || !string.Equals(
                    item.carriedStackId,
                    normalizedStackId,
                    StringComparison.Ordinal)
                || !string.IsNullOrWhiteSpace(itemId)
                && !string.Equals(item.itemId, itemId, StringComparison.Ordinal))
            {
                continue;
            }

            int consumed = Mathf.Min(remaining, item.quantity);
            item.quantity -= consumed;
            remaining -= consumed;
            if (item.quantity <= 0)
                carriedItems.RemoveAt(index);
        }

        if (remaining != requested)
            Changed?.Invoke();
        return remaining == 0;
    }

    public List<CharacterCarriedItemSaveData> RemoveAllItems()
    {
        if (carriedItems.Any(item => item != null
                && item.quantity > 0
                && HasPreparedOutputCustody(item)))
        {
            throw CreatePreparedOutputCustodyBypass(
                "CharacterCarryInventory.RemoveAllItems");
        }

        return RemoveAllItemsForPhysicalTransfer();
    }

    public List<CharacterCarriedItemSaveData> RemoveItemsOwnedByOperations(
        IReadOnlyCollection<string> ownerOperationIds)
    {
        HashSet<string> owners = new HashSet<string>(
            (ownerOperationIds ?? Array.Empty<string>())
                .Select(value => value?.Trim() ?? string.Empty)
                .Where(value => value.Length > 0),
            StringComparer.Ordinal);
        List<CharacterCarriedItemSaveData> result = new List<CharacterCarriedItemSaveData>();
        if (owners.Count == 0)
        {
            return result;
        }

        if (carriedItems.Any(item => item != null
                && item.quantity > 0
                && owners.Contains(item.ownerOperationId?.Trim() ?? string.Empty)
                && HasPreparedOutputCustody(item)))
        {
            throw CreatePreparedOutputCustodyBypass(
                "CharacterCarryInventory.RemoveItemsOwnedByOperations");
        }

        return RemoveItemsOwnedByOperationsForPhysicalTransfer(owners);
    }

    internal List<CharacterCarriedItemSaveData> RemoveAllItemsForPhysicalTransfer()
    {
        List<CharacterCarriedItemSaveData> result = carriedItems
            .Where(item => item != null && item.quantity > 0)
            .Select(CloneCarriedItem)
            .ToList();
        if (carriedItems.Count > 0)
        {
            carriedItems.Clear();
            Changed?.Invoke();
        }
        return result;
    }

    internal List<CharacterCarriedItemSaveData>
        RemoveItemsOwnedByOperationsForPhysicalTransfer(
            IReadOnlyCollection<string> ownerOperationIds)
    {
        HashSet<string> owners = ownerOperationIds is HashSet<string> exactOwners
            ? exactOwners
            : new HashSet<string>(
                (ownerOperationIds ?? Array.Empty<string>())
                    .Select(value => value?.Trim() ?? string.Empty)
                    .Where(value => value.Length > 0),
                StringComparer.Ordinal);
        List<CharacterCarriedItemSaveData> result = new();
        if (owners.Count == 0)
        {
            return result;
        }

        for (int index = carriedItems.Count - 1; index >= 0; index--)
        {
            CharacterCarriedItemSaveData item = carriedItems[index];
            if (item == null
                || item.quantity <= 0
                || !owners.Contains(item.ownerOperationId?.Trim() ?? string.Empty))
            {
                continue;
            }

            result.Add(CloneCarriedItem(item));
            carriedItems.RemoveAt(index);
        }

        result.Reverse();
        if (result.Count > 0)
        {
            Changed?.Invoke();
        }
        return result;
    }

    internal bool TryPrepareCapacityRoutingExactPhysicalTransfer(
        IReadOnlyList<ProductionCapacityRoutingDrainActorCarrySaveData>
            expectedCarries,
        out ExactPhysicalTransferCandidate candidate,
        out string failureReason)
    {
        candidate = null;
        failureReason = string.Empty;
        ProductionCapacityRoutingDrainActorCarrySaveData[] expected =
            (expectedCarries
                ?? Array.Empty<ProductionCapacityRoutingDrainActorCarrySaveData>())
            .Where(value => value != null)
            .OrderBy(value => value.carriedStackId, StringComparer.Ordinal)
            .ToArray();
        CharacterCarriedItemSaveData[] positive = carriedItems
            .Where(value => value != null && value.quantity > 0)
            .ToArray();
        if (expected.Length == 0
            || expected.Select(value => value.carriedStackId)
                .Distinct(StringComparer.Ordinal).Count() != expected.Length)
        {
            failureReason = "capacity-routing-carry-expectation-invalid";
            return false;
        }
        if (positive.Length != expected.Length)
        {
            failureReason = "capacity-routing-mixed-or-extra-carried-cargo";
            return false;
        }

        List<ExactPhysicalTransferCandidate.Entry> entries = new(expected.Length);
        foreach (ProductionCapacityRoutingDrainActorCarrySaveData expectation in
                 expected)
        {
            int index = carriedItems.FindIndex(value => value != null
                && value.quantity > 0
                && string.Equals(
                    value.carriedStackId,
                    expectation.carriedStackId,
                    StringComparison.Ordinal));
            if (index < 0)
            {
                failureReason = "capacity-routing-carried-stack-missing:"
                    + expectation.carriedStackId;
                return false;
            }
            CharacterCarriedItemSaveData live = carriedItems[index];
            string signature = ProductionCapacityRoutingDrainFingerprint
                .CreateActorCarryStackSignature(
                    live.itemId,
                    live.itemInstanceId,
                    live.components);
            if (!string.Equals(
                    live.sourceStackId,
                    expectation.sourceStackId,
                    StringComparison.Ordinal)
                || !string.Equals(
                    live.ownerOperationId,
                    expectation.haulIntentOperationId,
                    StringComparison.Ordinal)
                || live.quantity != expectation.quantity
                || !string.Equals(
                    signature,
                    expectation.stackSignature,
                    StringComparison.Ordinal))
            {
                failureReason = "capacity-routing-carried-row-conflict:"
                    + expectation.carriedStackId;
                return false;
            }
            entries.Add(new ExactPhysicalTransferCandidate.Entry(
                index,
                live,
                CloneCarriedItem(live)));
        }

        candidate = new ExactPhysicalTransferCandidate(this, entries);
        return true;
    }

    internal void DiscardAllItemsForRestoredWorldReplacement()
    {
        if (carriedItems.Count == 0)
            return;
        carriedItems.Clear();
        Changed?.Invoke();
    }

    /// <summary>
    /// Relinquishes a retiring scene actor's current-world carry after the
    /// detached restore actor for the same persistent character has received
    /// the restored snapshot. The two inventories are intentionally allowed to
    /// differ: loading an older save replaces current-world state. This is an
    /// authority handoff, not an item drop, so OnDisable must see the retiring
    /// inventory empty and must never materialize discarded-current-world items
    /// into the restored item repository.
    /// </summary>
    public bool TryRelinquishToRestoredAuthority(
        CharacterCarryInventory restoredReplacement,
        out string failureReason)
    {
        failureReason = string.Empty;
        if (restoredReplacement == null || restoredReplacement == this)
        {
            failureReason = "restored replacement inventory unavailable";
            return false;
        }

        CharacterId retiringId = CharacterId;
        CharacterId replacementId = restoredReplacement.CharacterId;
        if (!retiringId.IsValid
            || !replacementId.IsValid
            || !retiringId.Equals(replacementId))
        {
            failureReason =
                $"restore authority character mismatch "
                + $"{retiringId.Value}!={replacementId.Value}";
            return false;
        }

        if (carriedItems.Count > 0)
        {
            carriedItems.Clear();
            Changed?.Invoke();
        }
        return true;
    }

    public CharacterCarryInventorySaveData Capture()
    {
        return new CharacterCarryInventorySaveData
        {
            items = carriedItems
                .Where(item => item != null && item.quantity > 0)
                .Select(item => new CharacterCarriedItemSaveData
                {
                    carriedStackId = item.carriedStackId,
                    sourceStackId = item.sourceStackId,
                    ownerOperationId = item.ownerOperationId,
                    itemInstanceId = item.itemInstanceId,
                    itemId = item.itemId,
                    quantity = Mathf.Max(0, item.quantity),
                    wasteOrigin = item.wasteOrigin,
                    contamination = item.contamination,
                    components = (item.components ?? new List<ItemInstanceComponentSaveData>())
                        .Where(component => component != null)
                        .Select(component => component.Clone())
                        .ToList()
                })
                .ToList()
        };
    }

    public void Restore(CharacterCarryInventorySaveData snapshot)
    {
        List<CharacterCarriedItemSaveData> restoredItems = new();
        HashSet<string> restoredInstanceIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (CharacterCarriedItemSaveData item in snapshot?.items ?? new List<CharacterCarriedItemSaveData>())
        {
            if (item == null || item.quantity <= 0 || string.IsNullOrWhiteSpace(item.itemId))
            {
                continue;
            }

            ItemInstanceId itemInstanceId = (ItemInstanceId)item.itemInstanceId;
            if (!string.IsNullOrWhiteSpace(item.itemInstanceId)
                && (!itemInstanceId.IsValid
                    || item.quantity != 1
                    || !restoredInstanceIds.Add(itemInstanceId.Value)))
            {
                throw new InvalidOperationException(
                    $"Invalid or duplicate carried item-instance ID '{item.itemInstanceId}'.");
            }

            restoredItems.Add(new CharacterCarriedItemSaveData
            {
                carriedStackId = item.carriedStackId?.Trim() ?? string.Empty,
                sourceStackId = item.sourceStackId ?? string.Empty,
                ownerOperationId = item.ownerOperationId?.Trim() ?? string.Empty,
                itemInstanceId = itemInstanceId.IsValid
                    ? itemInstanceId.Value
                    : string.Empty,
                itemId = item.itemId.Trim(),
                quantity = Mathf.Max(0, item.quantity),
                wasteOrigin = item.wasteOrigin,
                contamination = Mathf.Clamp(item.contamination, 0f, 100f),
                components = (item.components ?? new List<ItemInstanceComponentSaveData>())
                    .Where(component => component != null)
                    .Select(component => component.Clone())
                    .ToList()
            });
        }

        carriedItems.Clear();
        carriedItems.AddRange(restoredItems);
        Changed?.Invoke();
    }

    private static DungeonItemDefinition ResolveDefinition(
        string itemId,
        IDungeonItemCatalogProvider catalogProvider)
    {
        return (catalogProvider
                ?? throw new InvalidOperationException(
                    "Character carry inventory requires an item catalog."))
            .GetDefinition(itemId);
    }
}
