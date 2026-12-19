using System;
using System.Collections.Generic;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Industry;

namespace DungeonStory.World.Campaign
{
    // These are observations, not a second owner of health, facilities or troop rosters.
    public readonly struct CampaignRecoveryView
    {
        public int Residents { get; }
        public int ReadyResidents { get; }
        public int DurableFacilities { get; }
        public double FacilityDamage { get; }
        public double ImpairedResidents { get; }
        public CampaignRecoveryView(int residents, int ready, int facilities, double damaged,double impairedResidents=0)
        {
            if (residents < 0 || ready < 0 || ready > residents || facilities < 0 || !double.IsFinite(damaged) || damaged < 0 || damaged > facilities ||
                !double.IsFinite(impairedResidents)||impairedResidents<0||impairedResidents>residents)
                throw new ArgumentException("Invalid campaign recovery observation.");
            Residents = residents; ReadyResidents = ready; DurableFacilities = facilities; FacilityDamage = damaged;
            ImpairedResidents=impairedResidents;
        }
        internal double Burden => Math.Max(Residents == 0 ? 1 : Math.Max(1 - (double)ReadyResidents / Residents,ImpairedResidents/Residents),
            DurableFacilities == 0 ? 0 : FacilityDamage / DurableFacilities);
    }
    public interface ICampaignRecovery { CampaignRecoveryView ReadRecovery(); }

    public sealed class RaidPacingDefinition
    {
        public double StrainThreshold { get; }
        public double RecoveryThreshold { get; }
        public double ReducedFraction { get; }
        public double IntervalMultiplier { get; }
        public double RecheckInterval { get; }
        public double RecoverySeconds { get; }
        public double RecoveryCooldown { get; }
        public double InvadersPerReadyResident { get; }
        public RaidPacingDefinition(double strainThreshold = .15, double recoveryThreshold = .4,
            double reducedFraction = .5, double intervalMultiplier = 1.5, double recheckInterval = 5,
            double recoverySeconds = 60, double recoveryCooldown = 600, double invadersPerReadyResident = 2)
        {
            if (!double.IsFinite(strainThreshold) || strainThreshold <= 0 || strainThreshold >= 1 ||
                !double.IsFinite(recoveryThreshold) || recoveryThreshold < strainThreshold || recoveryThreshold > 1 ||
                !double.IsFinite(reducedFraction) || reducedFraction <= 0 || reducedFraction > 1 ||
                !double.IsFinite(intervalMultiplier) || intervalMultiplier < 1 ||
                !Positive(recheckInterval) || !Positive(recoverySeconds) || !Positive(recoveryCooldown) || !Positive(invadersPerReadyResident))
                throw new ArgumentException("Invalid raid pacing policy.");
            StrainThreshold = strainThreshold; RecoveryThreshold = recoveryThreshold;
            ReducedFraction = reducedFraction; IntervalMultiplier = intervalMultiplier; RecheckInterval = recheckInterval;
            RecoverySeconds = recoverySeconds; RecoveryCooldown = recoveryCooldown; InvadersPerReadyResident = invadersPerReadyResident;
        }
        private static bool Positive(double value) => double.IsFinite(value) && value > 0;
    }
    [Serializable] public sealed class RaidPacingState { public double recoveryUntil, nextRecoveryAt; }

    internal sealed class RaidPacing
    {
        internal readonly struct Allowance
        {
            internal readonly int Count;
            internal readonly double IntervalMultiplier;
            internal readonly string Reason;
            internal Allowance(int count, double interval = 1, string reason = null)
            { Count = count; IntervalMultiplier = interval; Reason = reason; }
        }
        private readonly RaidPacingDefinition definition;
        private readonly ICampaignRecovery recovery;
        private readonly IGarrisonMobilization troops;
        private readonly IRaidPlanQuery plans;
        private readonly IReadOnlyList<RaidSourceDefinition> sources;
        private double sampledAt = double.NaN, recoveryUntil, nextRecoveryAt;
        private CampaignRecoveryView observation;
        internal RaidPacing(RaidPacingDefinition definition, ICampaignRecovery recovery, IGarrisonMobilization troops, IRaidPlanQuery plans, IReadOnlyList<RaidSourceDefinition> sources = null)
        {
            this.definition = definition;
            this.recovery = recovery ?? throw new ArgumentNullException(nameof(recovery));
            this.troops = troops ?? throw new ArgumentNullException(nameof(troops));
            this.plans = plans;
            this.sources = sources;
        }
        internal double RecheckInterval => definition.RecheckInterval;
        internal Allowance Assess(RaidSourceDefinition source, double now, int? requestedCount = null, bool autonomous = false)
        {
            if (sampledAt != now)
            {
                observation = recovery.ReadRecovery(); sampledAt = now;
                // A damaged building cannot extend respite forever. The cooldown starts after respite ends.
                if (observation.Burden >= definition.RecoveryThreshold && now >= nextRecoveryAt)
                { recoveryUntil = now + definition.RecoverySeconds; nextRecoveryAt = recoveryUntil + definition.RecoveryCooldown; }
            }
            if (now < recoveryUntil) return new(0, reason: "회복 유예 중입니다.");
            if (!troops.TryReadAvailable(source.SiteId, out int available, out string reason, source.Recruitment)) return new(0, reason: reason);
            int supply = Math.Max(0, available - source.RetainedGuards - AwaitingMuster(source));
            int limit = Math.Max(1,(int)Math.Min(int.MaxValue, Math.Floor(observation.ReadyResidents * definition.InvadersPerReadyResident)));
            // In autonomous campaigns the garrison budgets its own force. Recovery only moderates pressure.
            int room = autonomous ? supply : Math.Max(0, limit - plans.CommittedCount);
            bool strained = observation.Burden >= definition.StrainThreshold;
            int requested=requestedCount??source.Plan.Count;
            int desired = strained ? Math.Max(1, (int)Math.Floor(requested * definition.ReducedFraction)) : requested;
            int count = Math.Min(desired, Math.Min(supply, room));
            return count > 0 ? new(count, strained ? definition.IntervalMultiplier : 1) :
                new(0, reason: supply == 0 ? "잔류 병력을 제외하면 동원할 수비대원이 없습니다." : "이미 예정된 습격이 현재 대응 한도에 도달했습니다.");
        }
        private int AwaitingMuster(RaidSourceDefinition source)
        {
            if (source.Recruitment == null) return plans.CountAwaitingMuster(source.SiteId);
            if (sources == null) throw new InvalidOperationException("Recruitment-filtered pacing requires campaign sources.");
            long count = 0;
            foreach (var other in sources)
                if (other.SiteId == source.SiteId && (other.Recruitment == null || other.Recruitment == source.Recruitment))
                    count += plans.CountAwaitingMuster(source.SiteId, other.Id);
            return (int)Math.Min(int.MaxValue, count);
        }
        internal RaidPacingState Capture() => new() { recoveryUntil = recoveryUntil, nextRecoveryAt = nextRecoveryAt };
        internal static void Validate(RaidPacingState state)
        {
            if (state == null || !double.IsFinite(state.recoveryUntil) || state.recoveryUntil < 0 ||
                !double.IsFinite(state.nextRecoveryAt) || state.nextRecoveryAt < state.recoveryUntil)
                throw new ArgumentException("Invalid raid pacing checkpoint.");
        }
        internal void Restore(RaidPacingState state)
        {
            Validate(state);
            recoveryUntil = state.recoveryUntil; nextRecoveryAt = state.nextRecoveryAt; sampledAt = double.NaN;
        }
    }
}
