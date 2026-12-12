using System;
using System.Collections.Generic;
namespace DungeonStory.World.Residents
{
    public sealed class MoodEffectDefinition
    {
        public string Id { get; }
        public string Label { get; }
        public double Amount { get; }
        public double Seconds { get; }
        public MoodEffectDefinition(string id, double amount, double seconds, string label = null)
        {
            if (string.IsNullOrWhiteSpace(id) || !double.IsFinite(amount) || amount == 0 || Math.Abs(amount) > 1 || !double.IsFinite(seconds) || seconds <= 0)
                throw new ArgumentException("Invalid mood effect.");
            Id = id; Label = string.IsNullOrWhiteSpace(label) ? id : label; Amount = amount; Seconds = seconds;
        }
    }
    [Serializable] public sealed class SavedMoodImpression
    { public string source, effect, label; public double amount, remaining; }
    internal sealed class MoodImpressions
    {
        private sealed class Entry
        { internal string Source, Effect, Label; internal double Amount, Remaining; }
        private readonly List<Entry> active = new();
        internal double Value { get; private set; }
        internal int Count => active.Count;
        internal bool TryApply(string source, MoodEffectDefinition effect)
        {
            foreach (var entry in active)
                if (entry.Source == source) return entry.Effect == effect.Id && entry.Amount == effect.Amount;
            active.Add(new Entry { Source = source, Effect = effect.Id, Label = effect.Label, Amount = effect.Amount, Remaining = effect.Seconds });
            Value += effect.Amount; return true;
        }
        internal void Advance(double seconds)
        {
            for (int i = active.Count - 1; i >= 0; i--)
            {
                var entry = active[i]; entry.Remaining -= seconds;
                if (entry.Remaining > 0) continue;
                Value -= entry.Amount; active.RemoveAt(i);
            }
        }
        internal SavedMoodImpression[] Capture()
        {
            if (active.Count == 0) return null;
            return active.ConvertAll(entry => new SavedMoodImpression { source = entry.Source, effect = entry.Effect, label = entry.Label, amount = entry.Amount, remaining = entry.Remaining }).ToArray();
        }
        internal void Restore(SavedMoodImpression[] rows)
        {
            var prepared = new List<Entry>(); var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows ?? Array.Empty<SavedMoodImpression>())
            {
                if (row == null || string.IsNullOrWhiteSpace(row.source) || !seen.Add(row.source)) throw new ArgumentException("Invalid saved mood source.");
                var effect = new MoodEffectDefinition(row.effect, row.amount, row.remaining, row.label);
                prepared.Add(new Entry { Source = row.source, Effect = effect.Id, Label = effect.Label, Amount = effect.Amount, Remaining = effect.Seconds });
            }
            active.Clear(); active.AddRange(prepared); Value = 0;
            foreach (var entry in active) Value += entry.Amount;
        }
        internal void CopyContributions(List<MoodContribution> target)
        {
            foreach (var entry in active) target.Add(new MoodContribution(entry.Label, entry.Amount));
        }
    }
    public sealed partial class ResidentSystem
    {
        public bool TryApplyMoodEffect(string actor, string source, MoodEffectDefinition effect, out string reason)
        {
            if (string.IsNullOrWhiteSpace(source) || effect == null || actor == null || !profiles.TryGetValue(actor, out var profile))
            { reason = "기분 효과를 받을 인물과 출처가 필요합니다."; return false; }
            bool accepted = profile.Impressions.TryApply(source, effect);
            reason = accepted ? null : "같은 출처의 다른 기분 효과가 이미 적용됐습니다."; return accepted;
        }

        public bool TryReadMoodEffectContribution(string actor, out double value)
        {
            value = 0;
            if (actor == null || !profiles.TryGetValue(actor, out var profile)) return false;
            value = profile.Impressions.Value;
            return true;
        }
    }
}
