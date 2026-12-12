using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation.Facts;

[Serializable]
public sealed class SurvivalMealMissedData
{
    public string characterId = string.Empty;
    public int absoluteDay;
    public int completedDay;
    public int consecutiveMisses;
    public int cohortIndex;
    public int cohortSize;

    public SurvivalMealMissedData Clone() => (SurvivalMealMissedData)MemberwiseClone();
    public void Validate()
    {
        var character = new CharacterId(characterId);
        if (!character.IsValid || character.Value != characterId
            || absoluteDay < 2 || completedDay != absoluteDay - 1 || consecutiveMisses < 1
            || cohortSize is < 1 or > SurvivalMealMissedCohortSaveData.MaximumDailyMembers
            || cohortIndex < 0 || cohortIndex >= cohortSize)
            throw new InvalidOperationException("survival-meal-missed-fact-invalid");
    }
}

public sealed class SurvivalMealMissedFact
{
    private readonly SurvivalMealMissedData frozen;
    public SurvivalMealMissedFact(SurvivalMealMissedData source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        source.Validate();
        frozen = source.Clone();
    }
    public SurvivalMealMissedData Snapshot() => frozen.Clone();
}

[Serializable]
public sealed class SurvivalMealMissedPublicationSaveData
{
    public SurvivalMealMissedData fact = new();
    public string publicationKey = string.Empty;
    public SurvivalMealMissedPublicationSaveData Clone() => new()
    { fact = fact?.Clone(), publicationKey = publicationKey };
    public void Validate()
    {
        if (fact == null || !DomainFactValueSyntax.IsText(publicationKey, 1024, false))
            throw new InvalidOperationException("survival-meal-missed-publication-invalid");
        fact.Validate();
    }
}

[Serializable]
public sealed class SurvivalMealMissedCohortSaveData
{
    public const int MaximumMembers = 256;
    public const int MaximumCohorts = 16384;
    public const int MaximumDailyMembers = MaximumMembers * MaximumCohorts;
    public int absoluteDay;
    public bool publicationConfirmed;
    public List<SurvivalMealMissedPublicationSaveData> members = new();
    public SurvivalMealMissedCohortSaveData Clone() => new()
    {
        absoluteDay = absoluteDay, publicationConfirmed = publicationConfirmed,
        members = members?.Select(value => value?.Clone()).ToList()
    };
    public void Validate()
    {
        if (absoluteDay < 2 || members == null || members.Count is < 1 or > MaximumMembers)
            throw new InvalidOperationException("survival-meal-missed-cohort-invalid");
        SurvivalMealMissedData first = members[0]?.fact
            ?? throw new InvalidOperationException("survival-meal-missed-member-missing");
        first.Validate();
        int offset = first.cohortIndex;
        if (offset % MaximumMembers != 0
            || members.Count != Math.Min(MaximumMembers, first.cohortSize - offset))
            throw new InvalidOperationException("survival-meal-missed-partition-invalid");
        string previous = null;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (int index = 0; index < members.Count; index++)
        {
            var member = members[index] ?? throw new InvalidOperationException("survival-meal-missed-member-missing");
            member.Validate();
            if (member.fact.absoluteDay != absoluteDay || member.fact.cohortIndex != offset + index
                || member.fact.cohortSize != first.cohortSize || !keys.Add(member.publicationKey)
                || previous != null && string.CompareOrdinal(previous, member.fact.characterId) >= 0)
                throw new InvalidOperationException("survival-meal-missed-cohort-members-conflict");
            previous = member.fact.characterId;
        }
    }

    public static void ValidateAll(IReadOnlyList<SurvivalMealMissedCohortSaveData> cohorts, int appliedThroughDay)
    {
        if (cohorts == null || cohorts.Count > MaximumCohorts)
            throw new InvalidOperationException("survival-meal-missed-cohort-capacity");
        int day = 0, next = 0, total = 0;
        string previousCharacter = null;
        foreach (var cohort in cohorts)
        {
            if (cohort == null) throw new InvalidOperationException("survival-meal-missed-cohort-null");
            cohort.Validate();
            if (cohort.absoluteDay != day)
            {
                if (next != total || cohort.absoluteDay < day || cohort.absoluteDay > appliedThroughDay)
                    throw new InvalidOperationException("survival-meal-missed-day-incomplete-or-unapplied");
                day = cohort.absoluteDay;
                next = 0;
                total = cohort.members[0].fact.cohortSize;
                previousCharacter = null;
            }
            var first = cohort.members[0].fact;
            if (first.cohortIndex != next || first.cohortSize != total
                || previousCharacter != null && string.CompareOrdinal(previousCharacter, first.characterId) >= 0)
                throw new InvalidOperationException("survival-meal-missed-partition-order-conflict");
            next += cohort.members.Count;
            previousCharacter = cohort.members[cohort.members.Count - 1].fact.characterId;
        }
        if (next != total) throw new InvalidOperationException("survival-meal-missed-day-incomplete");
    }
}
