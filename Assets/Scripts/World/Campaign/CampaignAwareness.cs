using System;

namespace DungeonStory.World.Campaign
{
    public sealed class CampaignAwarenessDefinition
    {
        public double Maximum { get; }
        public double ReturnReportGain { get; }
        public double DecayPerSecond { get; }
        public CampaignAwarenessDefinition(double maximum, double returnReportGain, double decayPerSecond)
        {
            if (!double.IsFinite(maximum) || maximum <= 0 || !double.IsFinite(returnReportGain) || returnReportGain < 0 ||
                !double.IsFinite(decayPerSecond) || decayPerSecond < 0) throw new ArgumentException("Invalid campaign awareness policy.");
            Maximum = maximum; ReturnReportGain = returnReportGain; DecayPerSecond = decayPerSecond;
        }
    }

    // Only confirmed reports change awareness. Losing contact is not knowledge of a battle's outcome.
    internal sealed class CampaignAwareness
    {
        private readonly CampaignAwarenessDefinition definition;
        private double value, evaluatedAt;
        internal CampaignAwareness(CampaignAwarenessDefinition definition, double now) { this.definition = definition; evaluatedAt = now; }
        internal double Read(double now) => definition == null ? 0 : Math.Max(0, value - Math.Max(0, now - evaluatedAt) * definition.DecayPerSecond);
        internal void Returned(double now)
        {
            if (definition == null) return;
            value = Math.Min(definition.Maximum, Read(now) + definition.ReturnReportGain); evaluatedAt = now;
        }
        internal void Validate(double saved)
        {
            if (!double.IsFinite(saved) || saved < 0 || saved > (definition?.Maximum ?? 0)) throw new ArgumentException("Invalid campaign awareness checkpoint.");
        }
        internal void Restore(double saved, double now) { Validate(saved); value = saved; evaluatedAt = now; }
    }
}
