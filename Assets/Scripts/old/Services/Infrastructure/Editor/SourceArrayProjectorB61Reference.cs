#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using Unity.Profiling;
using UnityEngine;

internal sealed class SourceArrayProjectorB61Reference
{
    private const int MaximumCachedSnapshots = 512;
    private const int MaximumRetainedKeyCapacity = 8192;
    private const int MaximumBuilderLookupLength = 8192;
    private System.Text.StringBuilder revisionKeyBuffer;
    private static readonly ProfilerMarker CollectSourcesMarker = new(ProfilerCategory.Scripts, "CharacterEffects.CollectSources");
    private static readonly ProfilerMarker RevisionKeyMarker = new(ProfilerCategory.Scripts, "CharacterEffects.BuildRevisionKey");
    private static readonly ProfilerMarker KeyIdentityMarker = new("CharacterEffects.RevisionKey.Identity");
    private static readonly ProfilerMarker KeySourceHeaderMarker = new("CharacterEffects.RevisionKey.SourceHeader");
    private static readonly ProfilerMarker KeyBindingSegmentMarker = new("CharacterEffects.RevisionKey.BindingSegment");
    private static readonly ProfilerMarker KeyContextSegmentMarker = new("CharacterEffects.RevisionKey.ContextSegment");
    private static readonly ProfilerMarker KeyBaseValuesSegmentMarker = new("CharacterEffects.RevisionKey.BaseValuesSegment");
    private static readonly ProfilerMarker KeyFinalTextMarker = new("CharacterEffects.RevisionKey.FinalText");
    private static readonly ProfilerMarker CacheProjectMarker = new("CharacterEffects.Cache.ProjectCaptured");
    private static readonly ProfilerMarker CacheLookupMarker = new("CharacterEffects.Cache.Lookup");
    private static readonly ProfilerMarker CacheHitMarker = new("CharacterEffects.Cache.Hit");
    private static readonly ProfilerMarker CacheMissMarker = new("CharacterEffects.Cache.Miss");
    private static readonly ProfilerMarker CacheClearMarker = new("CharacterEffects.Cache.Clear");
    private static readonly ProfilerMarker SelectedTraitsMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.SelectedTraits");
    private static readonly ProfilerMarker AcquiredCaptureMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.AcquiredCapture");
    private static readonly ProfilerMarker AcquiredSettingsMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.AcquiredSettings");
    private static readonly ProfilerMarker AcquiredLedgerMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.AcquiredLedger");
    private static readonly ProfilerMarker AcquiredModulesMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.AcquiredModules");
    private static readonly ProfilerMarker AcquiredProjectMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.AcquiredProject");
    private static readonly ProfilerMarker SkillDrawbackMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.SkillDrawbacks");
    private static readonly ProfilerMarker SpeciesMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.Species");
    private static readonly ProfilerMarker EquipmentMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.Equipment");
    private static readonly ProfilerMarker SurgicalMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.SurgicalParts");
    private static readonly ProfilerMarker StatusMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.Status");
    private static readonly ProfilerMarker ResearchMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.Research");
    private static readonly ProfilerMarker SourceSortMarker = new(ProfilerCategory.Scripts, "CharacterEffects.Sources.Sort");

    private readonly IGameContentDefinitionSource content;
    private readonly ICharacterEquipmentGameplayEffectSourceQuery equipment;
    private readonly ICharacterTransientGameplayEffectSourceQuery transient;
    private readonly ICharacterSurgicalPartGameplayEffectSourceQuery surgicalParts;
    private readonly ExtremeTraitRuntime extremeTraits;
    private readonly IGameClock gameClock;
    // Stored keys are strings. Only a synchronous lookup may borrow the leased builder.
    private readonly Dictionary<object, CharacterDerivedStatsSnapshot> cache =
        new(RevisionKeyComparer.Instance);

    public SourceArrayProjectorB61Reference(
        IGameContentDefinitionSource content,
        ICharacterEquipmentGameplayEffectSourceQuery equipment,
        ICharacterTransientGameplayEffectSourceQuery transient,
        ExtremeTraitRuntime extremeTraits,
        IGameClock gameClock,
        ICharacterSurgicalPartGameplayEffectSourceQuery surgicalParts = null)
    {
        this.content = content ?? throw new ArgumentNullException(nameof(content));
        this.equipment = equipment ?? throw new ArgumentNullException(nameof(equipment));
        this.transient = transient ?? throw new ArgumentNullException(nameof(transient));
        this.extremeTraits = extremeTraits
            ?? throw new ArgumentNullException(nameof(extremeTraits));
        this.gameClock = gameClock ?? throw new ArgumentNullException(nameof(gameClock));
        this.surgicalParts = surgicalParts
            ?? NeutralCharacterSurgicalPartGameplayEffectSourceQuery.Instance;
    }

    public CharacterDerivedStatsSnapshot Project(
        CharacterActor actor,
        IReadOnlyDictionary<string, float> baseValues,
        GameplayEffectContext context = null)
    {
        if (actor == null) throw new ArgumentNullException(nameof(actor));
        if (baseValues == null) throw new ArgumentNullException(nameof(baseValues));
        IGameplayEffectSource[] sources = CollectSources(actor).ToArray();
        return ProjectCaptured(actor, baseValues, context, sources);
    }

    private CharacterDerivedStatsSnapshot ProjectCaptured(
        CharacterActor actor,
        IReadOnlyDictionary<string, float> baseValues,
        GameplayEffectContext context,
        IGameplayEffectSource[] sources)
        => ProjectCapturedCore(actor, baseValues, context, sources, null);

    private CharacterDerivedStatsSnapshot ProjectCapturedCore(
        CharacterActor actor,
        IReadOnlyDictionary<string, float> baseValues,
        GameplayEffectContext context,
        IGameplayEffectSource[] sources,
        GameplayEffectBindingOrderRead bindingOrder)
    {
        using var projectObservation = CacheProjectMarker.Auto();
        GameplayEffectContext effectiveContext = (context ?? new GameplayEffectContext())
            .WithConditions(extremeTraits.GetActiveConditionIds(actor, gameClock.Time));
        string revision = WriteRevisionKey(
            actor,
            sources,
            baseValues,
            effectiveContext,
            true,
            bindingOrder,
            out CharacterDerivedStatsSnapshot cached);
        if (cached != null)
            using (CacheHitMarker.Auto())
                return cached;

        using var missObservation = CacheMissMarker.Auto();
        Dictionary<string, float> values = new(StringComparer.Ordinal);
        List<GameplayEffectContribution> trace = new();
        foreach (KeyValuePair<string, float> target in baseValues
                     .OrderBy(value => value.Key, StringComparer.Ordinal))
        {
            GameplayEffectProjectionResult projection =
                CharacterGameplayEffectProjector.Resolve(
                    target.Key,
                    target.Value,
                    sources,
                    effectiveContext);
            values.Add(target.Key, projection.Value);
            trace.AddRange(projection.Contributions);
        }
        CharacterDerivedStatsSnapshot snapshot = new(revision, values, trace);
        if (cache.Count >= MaximumCachedSnapshots)
            using (CacheClearMarker.Auto())
                cache.Clear();
        cache.Add(revision, snapshot);
        return snapshot;
    }

    // 한 번의 동기 조회만 소유한다. 전역 상태나 다음 호출에 입력을 남기지 않는다.
    internal ReadProjection CreateReadProjection(CharacterActor actor) => new(this, actor);

    internal sealed class ReadProjection
    {
        private readonly SourceArrayProjectorB61Reference owner;
        private readonly CharacterActor actor;
        private IGameplayEffectSource[] sources;
        private GameplayEffectBindingOrderRead bindingOrder;
        private bool projected;

        internal ReadProjection(SourceArrayProjectorB61Reference owner, CharacterActor actor)
        { this.owner = owner; this.actor = actor ?? throw new ArgumentNullException(nameof(actor)); }

        internal bool IsForActor(CharacterActor candidate) => ReferenceEquals(actor, candidate);
        internal bool IsOwnedBy(SourceArrayProjectorB61Reference candidate) => ReferenceEquals(owner, candidate);

        internal CharacterDerivedStatsSnapshot Project(
            IReadOnlyDictionary<string, float> baseValues, GameplayEffectContext context = null)
        {
            if (baseValues == null) throw new ArgumentNullException(nameof(baseValues));
            sources ??= owner.CollectSources(actor).ToArray();
            CharacterDerivedStatsSnapshot snapshot = owner.ProjectCapturedCore(actor, baseValues, context, sources,
                projected && sources.Length > 0
                    ? bindingOrder ??= new GameplayEffectBindingOrderRead(sources.Length)
                    : null);
            projected = true;
            return snapshot;
        }

        internal GameplayEffectProjectionResult ProjectValue(
            string targetId, float baseValue, GameplayEffectContext context = null)
        {
            if (string.IsNullOrWhiteSpace(targetId))
                throw new ArgumentException("Gameplay effect target id is required.", nameof(targetId));
            if (float.IsNaN(baseValue) || float.IsInfinity(baseValue))
                throw new ArgumentOutOfRangeException(nameof(baseValue));
            string target = targetId.Trim();
            var snapshot = Project(new Dictionary<string, float>(StringComparer.Ordinal)
                { [target] = baseValue }, context);
            return new GameplayEffectProjectionResult(snapshot.Get(target, baseValue), snapshot.Contributions);
        }
    }

    public IReadOnlyList<IGameplayEffectSource> CollectSources(CharacterActor actor)
    {
        using var sourceObservation = CollectSourcesMarker.Auto();
        if (actor == null) throw new ArgumentNullException(nameof(actor));
        List<IGameplayEffectSource> sources = new();
        using (SelectedTraitsMarker.Auto())
            sources.AddRange(actor.Progression?.ResolveSelectedTraits()
                ?? Array.Empty<CharacterTraitSO>());
        if (actor.Progression != null)
        {
            CharacterAcquiredTraitAggregateState acquired;
            using (AcquiredCaptureMarker.Auto())
                acquired = actor.Progression.CaptureAcquiredTraitState();
            CharacterAcquiredTraitSettingsSO settings = null;
            using (AcquiredSettingsMarker.Auto())
            {
                if (acquired.HasPersistentData)
                {
                    CharacterAcquiredTraitSettingsSO[] authoredSettings =
                        content.GetAll<CharacterAcquiredTraitSettingsSO>()
                        .Where(value => value != null)
                        .ToArray();
                    if (authoredSettings.Length != 1)
                    {
                        throw new InvalidOperationException(
                            "Non-empty acquired-trait state requires exactly one authored "
                            + $"settings authority, but found {authoredSettings.Length}.");
                    }
                    settings = authoredSettings[0];
                }
            }
            CharacterNarrativeLedger ledger;
            using (AcquiredLedgerMarker.Auto())
                ledger = actor.Progression.CaptureNarrativeLedgerForAcquiredEffects(acquired);
            IReadOnlyList<CharacterAcquiredTraitModuleSO> modules;
            using (AcquiredModulesMarker.Auto())
                modules = content.GetAll<CharacterAcquiredTraitModuleSO>();
            using (AcquiredProjectMarker.Auto())
                sources.AddRange(CharacterAcquiredTraitEffectSourceProjection.Project(acquired, ledger, settings, modules));
            using (SkillDrawbackMarker.Auto())
                sources.AddRange(CharacterSkillDrawbackEffectSourceProjection.Project(actor.Progression));
        }
        using (SpeciesMarker.Auto())
        {
            CharacterSpeciesId speciesId = actor.profile?.PhenotypeSpeciesId ?? default;
            CharacterSpeciesSO species = content.GetAll<CharacterSpeciesSO>()
                .FirstOrDefault(value => value != null
                    && value.DefinitionId.Equals(speciesId));
            if (species != null) sources.Add(species);
        }

        using (EquipmentMarker.Auto())
            sources.AddRange(equipment.GetEquipmentSources(actor) ?? Array.Empty<IGameplayEffectSource>());
        using (SurgicalMarker.Auto())
            sources.AddRange(surgicalParts.GetInstalledPartSources(actor) ?? Array.Empty<IGameplayEffectSource>());
        using (StatusMarker.Auto())
            sources.AddRange(transient.GetStatusSources(actor) ?? Array.Empty<IGameplayEffectSource>());
        using (ResearchMarker.Auto())
            sources.AddRange(transient.GetCompletedResearchSources(actor) ?? Array.Empty<IGameplayEffectSource>());
        using (SourceSortMarker.Auto())
            return sources.Where(value => value != null)
                .OrderBy(value => value.SourceRef.Kind)
                .ThenBy(value => value.SourceRef.SourceId, StringComparer.Ordinal)
                .ToArray();
    }

    public float ProjectIncrementalMultiplier(
        CharacterActor actor,
        string targetId,
        GameplayEffectContext context = null)
    {
        if (actor == null) return 1f;
        GameplayEffectContext effectiveContext = (context
                ?? new GameplayEffectContext())
            .WithConditions(extremeTraits.GetActiveConditionIds(
                actor,
                gameClock.Time));
        IGameplayEffectSource[] sources = CollectSources(actor).ToArray();
        float complete = ProjectValue(actor, targetId, 1f, effectiveContext).Value;
        float embedded = CharacterGameplayEffectProjector.Resolve(
            targetId,
            1f,
            sources.Where(source => source.SourceRef.Kind
                is GameplayEffectSourceKind.Trait
                or GameplayEffectSourceKind.Species),
            new GameplayEffectContext()).Value;
        return CharacterIncrementalGameplayEffectAuthority.Resolve(
            complete,
            embedded);
    }

    /// <summary>
    /// Projects one canonical detailed-stat value from every live gameplay-effect
    /// source. Domain systems use this query when they own the base value and no
    /// legacy CharacterModelModifiers field has already embedded trait/species
    /// effects. The returned value is the authoritative domain input; callers must
    /// not inspect trait IDs or bindings again.
    /// </summary>
    public GameplayEffectProjectionResult ProjectValue(
        CharacterActor actor,
        string targetId,
        float baseValue,
        GameplayEffectContext context = null)
    {
        if (actor == null) throw new ArgumentNullException(nameof(actor));
        if (string.IsNullOrWhiteSpace(targetId))
            throw new ArgumentException(
                "Gameplay effect target id is required.",
                nameof(targetId));
        if (float.IsNaN(baseValue) || float.IsInfinity(baseValue))
            throw new ArgumentOutOfRangeException(nameof(baseValue));

        string normalizedTarget = targetId.Trim();
        CharacterDerivedStatsSnapshot snapshot = Project(
            actor,
            new Dictionary<string, float>(StringComparer.Ordinal)
            {
                [normalizedTarget] = baseValue
            },
            context);
        return new GameplayEffectProjectionResult(
            snapshot.Get(normalizedTarget, baseValue),
            snapshot.Contributions);
    }

    private string BuildRevisionKey(
        CharacterActor actor,
        IReadOnlyList<IGameplayEffectSource> sources,
        IReadOnlyDictionary<string, float> baseValues,
        GameplayEffectContext context)
        => BuildRevisionKeyCore(actor, sources, baseValues, context, false, out _);

    private string BuildRevisionKeyCore(
        CharacterActor actor,
        IReadOnlyList<IGameplayEffectSource> sources,
        IReadOnlyDictionary<string, float> baseValues,
        GameplayEffectContext context,
        bool useCache,
        out CharacterDerivedStatsSnapshot cached)
        => WriteRevisionKey(actor, sources, baseValues, context, useCache, null, out cached);

    private string WriteRevisionKey(
        CharacterActor actor,
        IReadOnlyList<IGameplayEffectSource> sources,
        IReadOnlyDictionary<string, float> baseValues,
        GameplayEffectContext context,
        bool useCache,
        GameplayEffectBindingOrderRead bindingOrder,
        out CharacterDerivedStatsSnapshot cached)
    {
        cached = null;
        using var keyObservation = RevisionKeyMarker.Auto();
        System.Text.StringBuilder value = System.Threading.Interlocked.Exchange(ref revisionKeyBuffer, null)
            ?? new System.Text.StringBuilder(1024);
        try
        {
            using (KeyIdentityMarker.Auto())
                Append(value, actor.Identity?.PersistentId);
            int sourceIndex = 0;
            foreach (IGameplayEffectSource source in sources)
            {
                using (KeySourceHeaderMarker.Auto())
                {
                    Append(value, ((int)source.SourceRef.Kind).ToString());
                    Append(value, source.SourceRef.SourceId);
                }
                using (KeyBindingSegmentMarker.Auto())
                {
                    IReadOnlyList<GameplayEffectBinding> effects = source.Effects
                        ?? Array.Empty<GameplayEffectBinding>();
                    IEnumerable<GameplayEffectBinding> ordered = bindingOrder == null
                        ? effects.Where(item => item != null).OrderBy(item => item.bindingId, StringComparer.Ordinal)
                        : bindingOrder.GetOrderedBindings(sourceIndex, effects);
                    foreach (GameplayEffectBinding binding in ordered)
                    {
                        Append(value, binding.bindingId);
                        Append(value, binding.definition?.EffectId);
                        Append(value, binding.definition?.TargetId);
                        AppendRoundTrip(value, binding.value);
                        Append(value, binding.condition?.ConditionId);
                    }
                }
                sourceIndex++;
            }
            using (KeyContextSegmentMarker.Auto())
                foreach (string condition in context.ActiveConditionIds
                             .OrderBy(item => item, StringComparer.Ordinal))
                    Append(value, condition);
            using (KeyBaseValuesSegmentMarker.Auto())
                foreach (KeyValuePair<string, float> item in baseValues
                             .OrderBy(item => item.Key, StringComparer.Ordinal))
                {
                    Append(value, item.Key);
                    AppendRoundTrip(value, item.Value);
                }
            if (useCache && value.Length <= MaximumBuilderLookupLength)
            {
                using (CacheLookupMarker.Auto())
                    if (cache.TryGetValue(value, out cached))
                        return cached.RevisionKey;
            }
            string text;
            using (KeyFinalTextMarker.Auto())
                text = value.ToString();
            // Large keys retain the materialized-string path and remain valid.
            if (useCache && value.Length > MaximumBuilderLookupLength)
                using (CacheLookupMarker.Auto())
                    cache.TryGetValue(text, out cached);
            return text;
        }
        finally
        {
            // One owner-local scratch buffer; nested calls lease a different instance.
            // Large keys remain valid but must not enlarge the retained scratch budget.
            if (value.Capacity <= MaximumRetainedKeyCapacity)
            {
                value.Clear();
                System.Threading.Interlocked.CompareExchange(ref revisionKeyBuffer, value, null);
            }
        }
    }

    private sealed class RevisionKeyComparer : IEqualityComparer<object>
    {
        internal static readonly RevisionKeyComparer Instance = new();
        private const int CopyWindow = 256;

        public new bool Equals(object left, object right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            if (left is string leftText && right is string rightText)
                return StringComparer.Ordinal.Equals(leftText, rightText);
            if (left is string storedLeft && right is System.Text.StringBuilder lookupRight)
                return Matches(storedLeft, lookupRight);
            if (right is string storedRight && left is System.Text.StringBuilder lookupLeft)
                return Matches(storedRight, lookupLeft);
            int length = Length(left);
            if (length != Length(right)) return false;
            Span<char> leftWindow = stackalloc char[CopyWindow];
            Span<char> rightWindow = stackalloc char[CopyWindow];
            for (int offset = 0; offset < length; offset += CopyWindow)
            {
                int count = Math.Min(CopyWindow, length - offset);
                Copy(left, offset, leftWindow, count);
                Copy(right, offset, rightWindow, count);
                if (!leftWindow.Slice(0, count).SequenceEqual(rightWindow.Slice(0, count)))
                    return false;
            }
            return true;
        }

        public int GetHashCode(object key)
        {
            int length = Length(key);
            if (length > MaximumBuilderLookupLength)
            {
                // Production supplies only materialized strings above the lookup budget.
                // Keep their original ordinal hashing cost as well as their key text.
                string largeText = key as string ?? ((System.Text.StringBuilder)key).ToString();
                return StringComparer.Ordinal.GetHashCode(largeText);
            }
            uint hash = 2166136261;
            if (key is string text)
            {
                for (int i = 0; i < text.Length; i++)
                    hash = unchecked((hash ^ text[i]) * 16777619);
            }
            else
            {
                var builder = (System.Text.StringBuilder)key;
                Span<char> window = stackalloc char[CopyWindow];
                for (int offset = 0; offset < length; offset += CopyWindow)
                {
                    int count = Math.Min(CopyWindow, length - offset);
                    builder.CopyTo(offset, window, count);
                    for (int i = 0; i < count; i++)
                        hash = unchecked((hash ^ window[i]) * 16777619);
                }
            }
            return unchecked((int)hash);
        }

        private static bool Matches(string stored, System.Text.StringBuilder lookup)
        {
            if (stored.Length != lookup.Length) return false;
            Span<char> window = stackalloc char[CopyWindow];
            for (int offset = 0; offset < stored.Length; offset += CopyWindow)
            {
                int count = Math.Min(CopyWindow, stored.Length - offset);
                lookup.CopyTo(offset, window, count);
                if (!window.Slice(0, count).SequenceEqual(stored.AsSpan(offset, count)))
                    return false;
            }
            return true;
        }

        private static int Length(object key) => key switch
        {
            string text => text.Length,
            System.Text.StringBuilder builder => builder.Length,
            _ => throw new ArgumentException("Revision-key lookup requires string or StringBuilder.", nameof(key))
        };

        private static void Copy(object key, int offset, Span<char> target, int count)
        {
            if (key is string text)
                text.AsSpan(offset, count).CopyTo(target);
            else
                ((System.Text.StringBuilder)key).CopyTo(offset, target, count);
        }
    }

    private static void AppendRoundTrip(System.Text.StringBuilder target, float value)
    {
        // Invariant Single R has at most nine significant digits plus sign,
        // decimal point and exponent; 32 also covers NaN and infinities.
        Span<char> formatted = stackalloc char[32];
        if (!value.TryFormat(formatted, out int written, "R",
                System.Globalization.CultureInfo.InvariantCulture))
            throw new InvalidOperationException("Invariant Single R exceeded the revision-key format bound.");
        AppendLength(target, written);
        target.Append(':')
            .Append(formatted.Slice(0, written))
            .Append('|');
    }

    private static void Append(System.Text.StringBuilder target, string value)
    {
        string normalized = value ?? string.Empty;
        AppendLength(target, normalized.Length);
        target.Append(':')
            .Append(normalized)
            .Append('|');
    }

    private static void AppendLength(System.Text.StringBuilder target, int length)
    {
        // String/span lengths are nonnegative Int32 values: at most ten decimal digits.
        // Default formatting keeps the existing Append(Int32) culture semantics.
        Span<char> formatted = stackalloc char[10];
        if (!length.TryFormat(formatted, out int written))
            throw new InvalidOperationException("Nonnegative Int32 length exceeded the revision-key format bound.");
        target.Append(formatted.Slice(0, written));
    }
}
#endif
