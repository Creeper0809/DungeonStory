#if UNITY_EDITOR
using System;
using System.Collections.Generic;

// Frozen B35 page/pool implementation, used only as the eager regression oracle.
internal sealed class EagerOutcomeValuePage
{
    public EagerOutcomeValuePage(
        int participantCapacity,
        int metricCapacity,
        int subjectCapacity,
        int tagCapacity,
        int anchorCapacity,
        int provenanceCapacity,
        int factCapacity,
        bool large,
        bool detached = false)
    {
        Participants = new GameplayOutcomeParticipant[participantCapacity];
        Metrics = new GameplayOutcomeMetric[metricCapacity];
        Subjects = new GameplayOutcomeSubjectLink[subjectCapacity];
        InitialSubjects = new GameplayOutcomeSubjectLink[subjectCapacity];
        Tags = new GameplayOutcomeTagId[tagCapacity];
        Anchors = new GameplayOutcomeAnchorRow[anchorCapacity];
        InitialAnchors = new GameplayOutcomeAnchorRow[anchorCapacity];
        Provenance = new GameplayOutcomeProvenanceReference[provenanceCapacity];
        Facts = new GameplayOutcomeFact[factCapacity];
        IsLarge = large;
        IsDetached = detached;
    }

    public int Generation;
    public GameplayOutcomePageState State;
    public bool IsLarge { get; }
    public bool IsDetached { get; }
    public GameplayOutcomeId OutcomeId;
    public GameplayResultKey ResultKey;
    public GameplayOutcomeTypeId OutcomeTypeId;
    public GameplayOperationId OperationId;
    public long Sequence;
    public int AbsoluteDay;
    public int DeliveryMetadataVersion;
    public string DeliveryClockId = string.Empty;
    public long RecordedAbsoluteHour;
    public GameplayOutcomeStatus Status;
    public long WorldEpoch;
    public long OwnerRevision;
    public long CommitGeneration;
    public long PublishedRevision;
    public string DeliveryDelayReason = string.Empty;
    public int PublishedListSlot;
    public GameplayLocationReference Location;
    public GameplayOutcomeCausation Causation;
    public NarrativeMemoryTier StorageTier;
    public int AnchorRevision;
    public long AnchorReservationNonce;
    public bool AnchorReservationActive;
    public long InfluenceReservationNonce;
    public bool InfluenceReservationActive;
    public int RetainedReservationSlot = -1;
    public bool DueIndexDirty;
    public int DeliveryFaultCount;
    public string LastDeliveryFaultCode;
    public string ImmutablePayloadHash;
    public byte[] ImmutablePayloadDigest { get; } = new byte[GameplayOutcomeCanonicalHash.Sha256ByteCount];
    public bool HasImmutablePayloadDigest;
    public GameplayOutcomeParticipant[] Participants { get; }
    public GameplayOutcomeMetric[] Metrics { get; }
    public GameplayOutcomeSubjectLink[] Subjects { get; }
    public GameplayOutcomeSubjectLink[] InitialSubjects { get; }
    public GameplayOutcomeTagId[] Tags { get; }
    public GameplayOutcomeAnchorRow[] Anchors { get; }
    public GameplayOutcomeAnchorRow[] InitialAnchors { get; }
    public GameplayOutcomeProvenanceReference[] Provenance { get; }
    public GameplayOutcomeFact[] Facts { get; }
    public int ParticipantCount;
    public int MetricCount;
    public int SubjectCount;
    public int InitialSubjectCount;
    public int TagCount;
    public int AnchorCount;
    public int InitialAnchorCount;
    public int ProvenanceCount;
    public int FactCount;

    public bool HasCapacity(in OutcomeWriteRequirements requirements) =>
        requirements.ParticipantCount <= Participants.Length
        && requirements.MetricCount <= Metrics.Length
        && requirements.SubjectCount <= Subjects.Length
        && requirements.TagCount <= Tags.Length
        && requirements.AnchorCount <= Anchors.Length
        && requirements.ProvenanceCount <= Provenance.Length
        && requirements.FactCount <= Facts.Length;

    public void Reserve(in OutcomeWriteRequirements requirements)
    {
        Generation++;
        if (Generation <= 0)
            Generation = 1;
        State = GameplayOutcomePageState.Reserved;
        OutcomeId = default;
        ResultKey = requirements.ResultKey;
        OutcomeTypeId = requirements.OutcomeTypeId;
        OperationId = requirements.OperationId;
        Sequence = 0L;
        AbsoluteDay = requirements.AbsoluteDay;
        DeliveryMetadataVersion = 0;
        DeliveryClockId = string.Empty;
        RecordedAbsoluteHour = 0L;
        Status = requirements.Status;
        WorldEpoch = requirements.WorldEpoch;
        OwnerRevision = requirements.OwnerRevision;
        CommitGeneration = -1L;
        PublishedRevision = 0L;
        DeliveryDelayReason = string.Empty;
        PublishedListSlot = -1;
        Location = default;
        Causation = default;
        StorageTier = NarrativeMemoryTier.Recent;
        AnchorRevision = 0;
        AnchorReservationActive = false;
        InfluenceReservationActive = false;
        RetainedReservationSlot = -1;
        DueIndexDirty = false;
        DeliveryFaultCount = 0;
        LastDeliveryFaultCode = string.Empty;
        ImmutablePayloadHash = string.Empty;
        Array.Clear(ImmutablePayloadDigest, 0, ImmutablePayloadDigest.Length);
        HasImmutablePayloadDigest = false;
        PublishedListSlot = -1;
        ParticipantCount = 0;
        MetricCount = 0;
        SubjectCount = 0;
        InitialSubjectCount = 0;
        TagCount = 0;
        AnchorCount = 0;
        InitialAnchorCount = 0;
        ProvenanceCount = 0;
        FactCount = 0;
    }

    public void CaptureImmutableRows()
    {
        Array.Copy(Subjects, InitialSubjects, SubjectCount);
        Array.Copy(Anchors, InitialAnchors, AnchorCount);
        InitialSubjectCount = SubjectCount;
        InitialAnchorCount = AnchorCount;
    }

    public void ClearAndFree()
    {
        Array.Clear(Participants, 0, ParticipantCount);
        Array.Clear(Metrics, 0, MetricCount);
        Array.Clear(Subjects, 0, SubjectCount);
        Array.Clear(InitialSubjects, 0, InitialSubjectCount);
        Array.Clear(Tags, 0, TagCount);
        Array.Clear(Anchors, 0, AnchorCount);
        Array.Clear(InitialAnchors, 0, InitialAnchorCount);
        Array.Clear(Provenance, 0, ProvenanceCount);
        Array.Clear(Facts, 0, FactCount);
        OutcomeId = default;
        ResultKey = default;
        OutcomeTypeId = default;
        OperationId = default;
        DeliveryMetadataVersion = 0;
        DeliveryClockId = string.Empty;
        RecordedAbsoluteHour = 0L;
        PublishedRevision = 0L;
        Location = default;
        Causation = default;
        DeliveryDelayReason = string.Empty;
        LastDeliveryFaultCode = string.Empty;
        ImmutablePayloadHash = string.Empty;
        Array.Clear(ImmutablePayloadDigest, 0, ImmutablePayloadDigest.Length);
        HasImmutablePayloadDigest = false;
        AnchorReservationActive = false;
        InfluenceReservationActive = false;
        RetainedReservationSlot = -1;
        DueIndexDirty = false;
        ParticipantCount = 0;
        MetricCount = 0;
        SubjectCount = 0;
        InitialSubjectCount = 0;
        TagCount = 0;
        AnchorCount = 0;
        InitialAnchorCount = 0;
        ProvenanceCount = 0;
        FactCount = 0;
        State = GameplayOutcomePageState.Free;
    }

    public string MaterializeImmutablePayloadHash()
    {
        if (!HasImmutablePayloadDigest)
            return string.Empty;
        if (string.IsNullOrEmpty(ImmutablePayloadHash))
            ImmutablePayloadHash = GameplayOutcomeCanonicalHash.ToHex(ImmutablePayloadDigest);
        return ImmutablePayloadHash;
    }

    public bool TryLoadDetachedCopy(
        EagerOutcomeValuePage source,
        int generation)
    {
        if (source == null || !IsDetached
            || State != GameplayOutcomePageState.Free
            || source.ParticipantCount > Participants.Length
            || source.MetricCount > Metrics.Length
            || source.SubjectCount > Subjects.Length
            || source.InitialSubjectCount > InitialSubjects.Length
            || source.TagCount > Tags.Length
            || source.AnchorCount > Anchors.Length
            || source.InitialAnchorCount > InitialAnchors.Length
            || source.ProvenanceCount > Provenance.Length
            || source.FactCount > Facts.Length)
            return false;
        Generation = generation;
        State = source.State;
        OutcomeId = source.OutcomeId;
        ResultKey = source.ResultKey;
        OutcomeTypeId = source.OutcomeTypeId;
        OperationId = source.OperationId;
        Sequence = source.Sequence;
        AbsoluteDay = source.AbsoluteDay;
        DeliveryMetadataVersion = source.DeliveryMetadataVersion;
        DeliveryClockId = source.DeliveryClockId;
        RecordedAbsoluteHour = source.RecordedAbsoluteHour;
        Status = source.Status;
        WorldEpoch = source.WorldEpoch;
        OwnerRevision = source.OwnerRevision;
        CommitGeneration = source.CommitGeneration;
        PublishedRevision = source.PublishedRevision;
        DeliveryDelayReason = source.DeliveryDelayReason;
        PublishedListSlot = source.PublishedListSlot;
        Location = source.Location;
        Causation = source.Causation;
        StorageTier = source.StorageTier;
        AnchorRevision = source.AnchorRevision;
        AnchorReservationNonce = source.AnchorReservationNonce;
        AnchorReservationActive = false;
        InfluenceReservationNonce = source.InfluenceReservationNonce;
        InfluenceReservationActive = false;
        DueIndexDirty = source.DueIndexDirty;
        DeliveryFaultCount = source.DeliveryFaultCount;
        LastDeliveryFaultCode = source.LastDeliveryFaultCode;
        ImmutablePayloadHash = source.ImmutablePayloadHash;
        HasImmutablePayloadDigest = source.HasImmutablePayloadDigest;
        ParticipantCount = source.ParticipantCount;
        MetricCount = source.MetricCount;
        SubjectCount = source.SubjectCount;
        InitialSubjectCount = source.InitialSubjectCount;
        TagCount = source.TagCount;
        AnchorCount = source.AnchorCount;
        InitialAnchorCount = source.InitialAnchorCount;
        ProvenanceCount = source.ProvenanceCount;
        FactCount = source.FactCount;
        Array.Copy(source.Participants, Participants, ParticipantCount);
        Array.Copy(source.Metrics, Metrics, MetricCount);
        Array.Copy(source.Subjects, Subjects, SubjectCount);
        Array.Copy(source.InitialSubjects, InitialSubjects, InitialSubjectCount);
        Array.Copy(source.Tags, Tags, TagCount);
        Array.Copy(source.Anchors, Anchors, AnchorCount);
        Array.Copy(source.InitialAnchors, InitialAnchors, InitialAnchorCount);
        Array.Copy(source.Provenance, Provenance, ProvenanceCount);
        Array.Copy(source.Facts, Facts, FactCount);
        Array.Copy(source.ImmutablePayloadDigest, ImmutablePayloadDigest,
            source.ImmutablePayloadDigest.Length);
        return true;
    }
}

internal sealed class EagerOutcomeValuePagePool
{
    private readonly EagerOutcomeValuePage[] pages;
    private readonly int[] freeSmall;
    private readonly int[] freeLarge;
    private readonly List<EagerOutcomeValuePage> detachedPages =
        new List<EagerOutcomeValuePage>();
    private readonly List<int> detachedGenerations = new List<int>();
    private readonly Stack<int> freeDetachedSmall;
    private readonly Stack<int> freeDetachedLarge;
    private int freeSmallCount;
    private int freeLargeCount;

    public EagerOutcomeValuePagePool(GameplayOutcomeBufferLimits limits)
    {
        Limits = limits ?? throw new ArgumentNullException(nameof(limits));
        pages = new EagerOutcomeValuePage[limits.TotalPageCount];
        freeSmall = new int[limits.SmallPageCount];
        freeLarge = new int[limits.LargePageCount];
        freeDetachedSmall = new Stack<int>(limits.RetainedSmallPageCount);
        freeDetachedLarge = new Stack<int>(limits.RetainedLargePageCount);
        int index = 0;
        for (; index < limits.SmallPageCount; index++)
        {
            pages[index] = new EagerOutcomeValuePage(
                limits.SmallParticipants,
                limits.SmallMetrics,
                limits.SmallSubjects,
                limits.SmallTags,
                limits.SmallAnchors,
                limits.SmallProvenance,
                limits.SmallFacts,
                large: false);
            freeSmall[freeSmallCount++] = index;
        }
        for (int large = 0; large < limits.LargePageCount; large++, index++)
        {
            pages[index] = new EagerOutcomeValuePage(
                limits.LargeParticipants,
                limits.LargeMetrics,
                limits.LargeSubjects,
                limits.LargeTags,
                limits.LargeAnchors,
                limits.LargeProvenance,
                limits.LargeFacts,
                large: true);
            freeLarge[freeLargeCount++] = index;
        }
        int retainedIndex = 0;
        for (; retainedIndex < limits.RetainedSmallPageCount; retainedIndex++)
        {
            detachedPages.Add(new EagerOutcomeValuePage(
                limits.SmallParticipants,
                limits.SmallMetrics,
                limits.SmallSubjects,
                limits.SmallTags,
                limits.SmallAnchors,
                limits.SmallProvenance,
                limits.SmallFacts,
                large: false,
                detached: true));
            detachedGenerations.Add(0);
            freeDetachedSmall.Push(retainedIndex);
        }
        for (int retainedLarge = 0;
            retainedLarge < limits.RetainedLargePageCount;
            retainedLarge++, retainedIndex++)
        {
            detachedPages.Add(new EagerOutcomeValuePage(
                limits.LargeParticipants,
                limits.LargeMetrics,
                limits.LargeSubjects,
                limits.LargeTags,
                limits.LargeAnchors,
                limits.LargeProvenance,
                limits.LargeFacts,
                large: true,
                detached: true));
            detachedGenerations.Add(0);
            freeDetachedLarge.Push(retainedIndex);
        }
    }

    public GameplayOutcomeBufferLimits Limits { get; }
    public int FreeSmallCount => freeSmallCount;
    public int FreeLargeCount => freeLargeCount;
    public int TotalCount => pages.Length;
    public int AddressableCount => pages.Length + detachedPages.Count;
    public int PooledInUseCount => pages.Length - freeSmallCount - freeLargeCount;
    public int DetachedInUseCount => detachedPages.Count
        - freeDetachedSmall.Count - freeDetachedLarge.Count;
    public int FreeRetainedSmallCount => freeDetachedSmall.Count;
    public int FreeRetainedLargeCount => freeDetachedLarge.Count;

    public bool TryRent(in OutcomeWriteRequirements requirements, out int pageIndex, out EagerOutcomeValuePage page)
    {
        pageIndex = -1;
        page = null;
        bool fitsSmall = Limits.FitsSmall(requirements);
        if (fitsSmall && freeSmallCount > 0)
        {
            pageIndex = freeSmall[--freeSmallCount];
        }
        else if (Limits.CanFit(requirements) && freeLargeCount > 0)
        {
            pageIndex = freeLarge[--freeLargeCount];
        }
        else if (fitsSmall && freeLargeCount > 0)
        {
            pageIndex = freeLarge[--freeLargeCount];
        }
        else
        {
            return false;
        }

        page = pages[pageIndex];
        Stack<int> retained = page.IsLarge
            ? freeDetachedLarge
            : freeDetachedSmall;
        if (retained.Count == 0)
        {
            if (page.IsLarge)
                freeLarge[freeLargeCount++] = pageIndex;
            else
                freeSmall[freeSmallCount++] = pageIndex;
            pageIndex = -1;
            page = null;
            return false;
        }
        int retainedSlot = retained.Pop();
        page.Reserve(requirements);
        page.RetainedReservationSlot = retainedSlot;
        return true;
    }

    public EagerOutcomeValuePage Get(int pageIndex)
    {
        if (pageIndex < 0)
            return null;
        if (pageIndex < pages.Length)
            return pages[pageIndex];
        int detachedIndex = pageIndex - pages.Length;
        return detachedIndex < detachedPages.Count ? detachedPages[detachedIndex] : null;
    }

    public bool Return(int pageIndex, int expectedGeneration)
    {
        EagerOutcomeValuePage page = Get(pageIndex);
        if (page == null || page.Generation != expectedGeneration || page.State == GameplayOutcomePageState.Free)
            return false;
        if (page.IsDetached)
        {
            int detachedIndex = pageIndex - pages.Length;
            bool detachedLarge = page.IsLarge;
            page.ClearAndFree();
            if (detachedLarge)
                freeDetachedLarge.Push(detachedIndex);
            else
                freeDetachedSmall.Push(detachedIndex);
            return true;
        }
        bool large = page.IsLarge;
        int retainedSlot = page.RetainedReservationSlot;
        page.ClearAndFree();
        if (retainedSlot >= 0)
        {
            if (large)
                freeDetachedLarge.Push(retainedSlot);
            else
                freeDetachedSmall.Push(retainedSlot);
        }
        if (large)
            freeLarge[freeLargeCount++] = pageIndex;
        else
            freeSmall[freeSmallCount++] = pageIndex;
        return true;
    }

    public bool TryPromotePublishedToDetached(
        int pageIndex,
        int expectedGeneration,
        out int detachedPageIndex,
        out EagerOutcomeValuePage detached)
    {
        detachedPageIndex = -1;
        detached = null;
        EagerOutcomeValuePage source = Get(pageIndex);
        if (source == null || source.IsDetached || source.Generation != expectedGeneration
            || source.State != GameplayOutcomePageState.PublishedAcknowledged
            || source.AnchorReservationActive
            || source.InfluenceReservationActive)
            return false;
        int slot;
        int generation;
        if (source.RetainedReservationSlot >= 0)
        {
            slot = source.RetainedReservationSlot;
            generation = detachedGenerations[slot] + 1;
            if (generation <= 0) generation = 1;
            detachedGenerations[slot] = generation;
        }
        else
        {
            return false;
        }
        detached = detachedPages[slot];
        if (!detached.TryLoadDetachedCopy(source, generation))
        {
            // The retained slot was reserved before the owner mutation. Keep
            // that reservation attached to the published source on an
            // unexpected shape/generation failure so a later retry cannot
            // alias the slot with another outcome.
            detached = null;
            return false;
        }
        source.RetainedReservationSlot = -1;
        detachedPageIndex = pages.Length + slot;
        return true;
    }

    public bool TryGrowDetachedAnchorCapacity(
        int pageIndex,
        int expectedGeneration,
        out EagerOutcomeValuePage grown)
    {
        grown = Get(pageIndex);
        // Retained pages are fixed-capacity slabs. Dynamic array replacement
        // here would put GC on the mechanic/evidence commit path; callers get
        // an explicit CapacityDeferred result instead.
        return false;
    }
}

#endif
