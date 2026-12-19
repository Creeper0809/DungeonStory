using System;
using System.Collections.Generic;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Industry;
using Source = DungeonStory.World.Campaign.RaidSourcePlanner.Source;

namespace DungeonStory.World.Campaign
{
    // One decision per garrison, even when it has several recruitment routes.
    internal sealed class AutonomousRaidPlanner
    {
        private sealed class Post
        {
            internal readonly string Site;
            internal readonly List<Source> Routes = new();
            internal double Leads, Confidence, Strain, Assistance, ReturnBy;
            internal string SourceId, Observer;
            internal long Plan;
            internal int Strength, Returned;
            internal bool Scouting, RequestedHelp;
            internal Post(string site) => Site = site;

            internal RaidSiteState Capture() => new()
            {
                site = Site, source = SourceId, observer = Observer, planId = Plan, strength = Strength,
                returned = Returned, leads = Leads, confidence = Confidence, strain = Strain,
                assistance = Assistance, returnBy = ReturnBy, scouting = Scouting, requestedHelp = RequestedHelp
            };

            internal void Restore(RaidSiteState row)
            {
                SourceId = row.source; Observer = row.observer; Plan = row.planId;
                Strength = row.strength; Returned = row.returned; Leads = row.leads; Confidence = row.confidence;
                Strain = row.strain; Assistance = row.assistance; ReturnBy = row.returnBy;
                Scouting = row.scouting; RequestedHelp = row.requestedHelp;
            }

            internal void Finish()
            {
                // Missing members create uncertainty. We never infer how, where or by whom they were lost.
                double missing = 1 - (double)Returned / Strength;
                if (missing > 0)
                {
                    Confidence *= 1 - missing * .65;
                    Leads = Math.Min(2, Leads + .25 * missing);
                }
                Strain = Math.Min(1, Strain + (Scouting ? .04 : .38) + .5 * missing);
                SourceId = Observer = null;
                Plan = Strength = Returned = 0;
                ReturnBy = 0;
                Scouting = false;
            }
        }

        private readonly AutonomousRaidDefinition policy;
        private readonly IRaidPlanQuery plans;
        private readonly IRaidReadiness readiness;
        private readonly IGarrisonMobilization troops;
        private readonly Func<int> visits;
        private readonly Func<RaidSourceDefinition, double> travelSeconds;
        private readonly IRaidOriginSupply supply;
        private readonly Dictionary<string, Post> sites = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Post> byRoute = new(StringComparer.Ordinal);
        private int completedVisits;
        private double sampledAt, nextReview, rumorUntil;
        private readonly Func<RaidSourceDefinition, double, RaidPlanDefinition> selectPlan;

        internal AutonomousRaidPlanner(AutonomousRaidDefinition policy, Source[] sources, IRaidPlanQuery plans,
            IRaidReadiness readiness, IGarrisonMobilization troops, Func<int> visits,
            Func<RaidSourceDefinition, double> travelSeconds, IRaidOriginSupply supply, double now, Func<RaidSourceDefinition, double, RaidPlanDefinition> selectPlan)
        {
            this.policy = policy;
            this.selectPlan = selectPlan;
            this.plans = plans;
            this.readiness = readiness;
            this.troops = troops ?? throw new ArgumentNullException(nameof(troops));
            this.visits = visits;
            this.travelSeconds = travelSeconds;
            this.supply = supply;
            sampledAt = nextReview = now;
            foreach (var source in sources)
            {
                string site = source.Definition.SiteId;
                if (!sites.TryGetValue(site, out var post)) sites.Add(site, post = new Post(site));
                post.Routes.Add(source);
                byRoute.Add(source.Definition.Id, post);
                source.NextAt = now;
            }
        }

        internal RaidSignalView ReadSignal()
        {
            RaidSignalKind quiet = sampledAt < rumorUntil ? RaidSignalKind.Rumor : RaidSignalKind.None;
            long scout = 0;
            foreach (var post in sites.Values)
            {
                if (post.Plan > 0 && plans.HasOperationalPlan(post.SourceId))
                {
                    if (!post.Scouting) return new(RaidSignalKind.Mobilizing, post.Plan);
                    scout = post.Plan;
                }
                if (post.RequestedHelp) quiet = RaidSignalKind.Support;
                else if (quiet != RaidSignalKind.Support && post.Strain > .2) quiet = RaidSignalKind.Recovery;
            }
            return scout != 0 ? new(RaidSignalKind.Scouting, scout) : new(quiet);
        }

        internal void Observe(long plan, string actor)
        {
            if (string.IsNullOrWhiteSpace(actor)) throw new ArgumentException("Missing scout identity.");
            foreach (var post in sites.Values)
                if (post.Plan == plan && post.Scouting && plans.HasOperationalPlan(post.SourceId))
                {
                    if (post.Returned != 0 || !string.IsNullOrEmpty(post.Observer))
                        throw new InvalidOperationException("Scout observation already recorded.");
                    post.Observer = actor;
                    return;
                }
            // A previously incapacitated observer can recover after the garrison closed its search.
            // The expired assignment cannot deliver intelligence for another deployment.
            if (plans.TryReadPlan(plan, out var previous) && previous.ObjectiveId == policy.ScoutObjective) return;
            throw new InvalidOperationException("Observation does not belong to a current scouting party.");
        }

        internal bool Receive(string site, string source, long plan, string actor)
        {
            if (plan <= 0 || string.IsNullOrWhiteSpace(actor) || source == null || !byRoute.TryGetValue(source, out var post))
                throw new ArgumentException("Unknown returning deployment.");
            if (post.Plan != plan || post.SourceId != source || post.Returned >= post.Strength) return false;
            post.Returned++;
            bool report = !post.Scouting || post.Observer == actor;
            if (!report) return false;
            // A report received at another fortress is relayed back to the origin.
            post.Confidence = 1;
            post.Leads = Math.Max(.7, post.Leads);
            if (sites.TryGetValue(site, out var destination)) destination.Confidence = 1;
            return true;
        }

        internal void Accept(RaidSourceDefinition source, int count, long plan, bool scouting)
        {
            var post = sites[source.SiteId];
            post.Plan = plan;
            post.SourceId = source.Id;
            post.Strength = count;
            post.Scouting = scouting;
            post.Assistance = 0;
            post.RequestedHelp = false;
            post.Leads *= scouting ? .65 : .35;
        }

        private bool AwaitingReport(Post post, double now)
        {
            if (post.Plan == 0) return false;
            if (plans.HasOperationalPlan(post.SourceId)) return true;
            if (post.Returned < post.Strength)
            {
                if (post.ReturnBy == 0)
                {
                    var route = post.Routes.Find(x => x.Definition.Id == post.SourceId);
                    double duration = travelSeconds?.Invoke(route.Definition) ?? 0;
                    post.ReturnBy = now + policy.ReturnGrace + (double.IsFinite(duration) ? duration : 0);
                }
                if (now < post.ReturnBy) return true;
            }
            post.Finish();
            return false;
        }

        private void AskForSupport(Post origin)
        {
            if (origin.RequestedHelp) return;
            foreach (var other in sites.Values)
            {
                if (origin == other || !readiness.Read(other.Routes[0].Definition.Id).Available) continue;
                // Only firsthand clues travel in a request. Forwarded requests cannot feed back.
                other.Assistance = Math.Max(other.Assistance, Math.Min(1, origin.Confidence + origin.Leads * .5));
                origin.RequestedHelp = true;
            }
        }

        internal bool Decide(double now, double awareness, out Source selected, out bool scouting, out RaidPlanDefinition plan)
        {
            selected = null; scouting = false; plan = null;
            int returnedVisits = visits?.Invoke() ?? 0;
            if (now < nextReview && returnedVisits == completedVisits) return false;
            if (returnedVisits < completedVisits)
                throw new InvalidOperationException("Completed visitor trips moved backwards.");
            double elapsed = now - sampledAt;
            double rumors = (returnedVisits - completedVisits) * policy.RumorPerVisit;
            if (rumors > 0) rumorUntil = now + Math.Min(policy.InformationLifetime, policy.ReturnGrace);
            completedVisits = returnedVisits;
            sampledAt = now;
            nextReview = now + policy.DecisionInterval;
            double decay = Math.Exp(-elapsed / policy.InformationLifetime);
            double best = 0;
            bool occupied = false;
            foreach (var post in sites.Values)
            {
                post.Confidence *= decay;
                post.Assistance *= decay;
                post.Strain *= Math.Exp(-elapsed / post.Routes[0].Definition.RepeatInterval);
                post.Leads = Math.Min(2, post.Leads + rumors);
                occupied |= AwaitingReport(post, now);
            }
            // Compare all eligible routes before committing a force. An existing operation
            // consumes attention even after the last member leaves the local map.
            foreach (var post in sites.Values)
            {
                if (post.Plan != 0 || !readiness.Read(post.Routes[0].Definition.Id).Available) continue;
                double capacity = 0;
                int? meals = supply?.AvailableRations(post.Site);
                foreach (var route in post.Routes)
                {
                    var def = route.Definition;
                    route.Fitness = 0;
                    if (plans.HasOperationalPlan(def.Id) || !troops.TryReadAvailable(post.Site, out int count, out _, def.Recruitment)) continue;
                    int free = count - def.RetainedGuards - plans.CountAwaitingMuster(post.Site);
                    if (free < 1) continue;
                    double travel = travelSeconds?.Invoke(def) ?? 0;
                    if (!double.IsFinite(travel) || travel < 0) continue;
                    double preparedness = readiness.Read(def.Id).PreparationRate / def.MaximumPreparationRate;
                    double effort = (travel + def.Plan.PreparationWork / def.MaximumPreparationRate) / def.RepeatInterval;
                    route.Free = free;
                    // Garrison meals affect willingness to mobilize. Carried items are checked separately.
                    double sustainment = meals.HasValue ? 1 - .5 * free / (meals.Value + (double)free) : 1;
                    route.Fitness = sustainment * free / (free + 1.0) * (1 + preparedness) / (1 + effort);
                    capacity = Math.Max(capacity, route.Fitness);
                }

                // Discovery follows actual patrol capacity and distance, never the day number.
                post.Leads = Math.Min(2, post.Leads + elapsed * policy.SearchRate * capacity);
                if (occupied || plans.OperationalCount > 0) continue;
                double interest = post.Leads + post.Assistance + awareness / (awareness + 20);
                double wait = .5 + post.Strain;
                double scout = interest * (1 - post.Confidence) * policy.Initiative;
                double attack = (interest + post.Confidence) * post.Confidence * policy.Initiative;
                if (capacity <= 0 || post.Strain > .55)
                {
                    if (post.Leads + post.Confidence > .45) AskForSupport(post);
                    continue;
                }
                if (Math.Max(scout, attack) <= wait) continue;
                bool supplied = false, due = false;
                foreach (var route in post.Routes)
                {
                    if (route.Fitness <= 0 || now < route.NextAt) continue;
                    due = true;
                    double advantage = (Math.Max(scout, attack) - wait) * route.Fitness;
                    var roster = selectPlan(route.Definition, now);
                    double commitment = Math.Min(1, attack / (1 + post.Strain + .5 / route.Free));
                    int count = scout > attack ? 1 : Math.Min(route.Free, (int)Math.Ceiling(roster.Count * commitment));
                    var candidate = Prepare(route.Definition, roster, count, scout > attack);
                    if (candidate == null) continue;
                    supplied = true;
                    if (advantage < best || advantage == best && selected != null && route.Sequence >= selected.Sequence) continue;
                    best = advantage;
                    selected = route;
                    scouting = scout > attack;
                    plan = candidate;
                }
                if (supplied) post.RequestedHelp = false;
                else if (due) AskForSupport(post);
            }
            return selected != null;
        }

        internal RaidPlanDefinition Prepare(RaidSourceDefinition source, RaidPlanDefinition plan, int count, bool scouting)
        {
            // Check the combined demand of different troop kinds for the same stock.
            // Actual reservations and bag capacity remain with the departure transaction.
            for (int n = count; n > 0; n--)
            {
                var sized = plan.ForCount(n);
                // Different roster entries may compete for the same recruitment pool.
                bool staffed = true;
                for (int i = 0; i < sized.Roster.Count; i++)
                {
                    var recruit = sized.Roster[i].Recruitment ?? source.Recruitment;
                    if (recruit == null) continue;
                    int need = sized.Roster[i].Count;
                    for (int j = 0; j < i; j++)
                        if ((sized.Roster[j].Recruitment ?? source.Recruitment) == recruit) need += sized.Roster[j].Count;
                    if (!troops.TryReadAvailable(source.SiteId, out int ready, out _, recruit) || ready < need)
                    { staffed = false; break; }
                }
                if (!staffed) continue;
                if (sized.Provisions.Count > 0)
                {
                    if (supply == null) throw new InvalidOperationException("Missing campaign supply query.");
                    var demand = new Dictionary<string, long>(StringComparer.Ordinal);
                    foreach (var item in sized.Provisions)
                        foreach (var row in sized.Roster)
                            if (item.InvaderKind == row.InvaderKind)
                            {
                                demand.TryGetValue(item.Item, out var units);
                                demand[item.Item] = checked(units + (long)item.UnitsPerMember * row.Count);
                            }
                    bool enough = true;
                    foreach (var item in demand)
                        if (item.Value > supply.Available(source.SiteId, item.Key)) { enough = false; break; }
                    if (!enough) continue;
                }
                if (!scouting) return sized;
                var scout = sized.Roster[0];
                var stock = new RaidProvision[sized.Provisions.Count];
                for (int i = 0; i < stock.Length; i++) stock[i] = sized.Provisions[i];
                return new RaidPlanDefinition(policy.ScoutObjective, new[] { scout }, sized.Entry,
                    sized.PreparationWork, sized.AdmissionInterval, stock);
            }
            return null;
        }

        internal AutonomousRaidState Capture()
        {
            var results = new RaidSiteState[sites.Count];
            int i = 0;
            foreach (var post in sites.Values) results[i++] = post.Capture();
            return new AutonomousRaidState { sites = results, sampledAt = sampledAt, nextReview = nextReview, completedVisits = completedVisits, rumorUntil = rumorUntil };
        }

        private static bool Valid(double value, double maximum = double.MaxValue) =>
            double.IsFinite(value) && value >= 0 && value <= maximum;

        internal void Validate(CampaignCheckpoint checkpoint)
        {
            if (checkpoint.autonomyVersion == 0) return;
            var state = checkpoint.autonomy;
            if (state.sites == null || state.sites.Length != sites.Count || state.completedVisits < 0 ||
                !Valid(state.rumorUntil) || !Valid(state.sampledAt, checkpoint.now) || !Valid(state.nextReview) || state.nextReview < state.sampledAt)
                throw new ArgumentException("Invalid autonomous campaign clock or visits.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var missions = new HashSet<long>();
            foreach (var row in state.sites)
            {
                if (row == null || row.site == null || !sites.TryGetValue(row.site, out var post) || !seen.Add(row.site) ||
                    !Valid(row.leads, 2) || !Valid(row.strain, 1) || !Valid(row.confidence, 1) ||
                    !Valid(row.assistance, 1) || !Valid(row.returnBy) || row.planId < 0 || row.returned < 0 ||
                    row.returned > row.strength || row.scouting && row.strength != 1 ||
                    !string.IsNullOrEmpty(row.observer) && (!row.scouting || string.IsNullOrWhiteSpace(row.observer)))
                    throw new ArgumentException("Invalid autonomous garrison record.");
                if (row.planId == 0)
                {
                    if (!string.IsNullOrEmpty(row.source) || row.strength != 0 || row.scouting || row.returnBy != 0)
                        throw new ArgumentException("Unexpected mission data without a campaign plan.");
                    continue;
                }
                if (row.strength < 1 || row.source == null || !byRoute.TryGetValue(row.source, out var owner) ||
                    owner != post || !missions.Add(row.planId) ||
                    !Array.Exists(checkpoint.sources, x => x.source == row.source && x.sequence > 0))
                    throw new ArgumentException("Invalid autonomous campaign deployment.");
                if (plans.TryReadPlan(row.planId, out var plan) &&
                    (plan.SourceId != row.source || row.scouting != (plan.ObjectiveId == policy.ScoutObjective) || plan.Planned != row.strength))
                    throw new ArgumentException("Autonomous campaign mission and Defense plan disagree.");
            }
        }

        internal void Restore(CampaignCheckpoint checkpoint)
        {
            if (checkpoint.autonomyVersion == 0)
            {
                // Legacy plans already accepted by Defense keep their original roster and sequence.
                rumorUntil = 0;
                sampledAt = nextReview = checkpoint.now;
                completedVisits = visits?.Invoke() ?? 0;
                foreach (var post in sites.Values)
                {
                    post.Restore(new RaidSiteState());
                    foreach (var route in post.Routes) if (route.Sequence == 0) route.NextAt = checkpoint.now;
                }
                return;
            }
            var state = checkpoint.autonomy;
            completedVisits = state.completedVisits;
            rumorUntil = state.rumorUntil;
            sampledAt = state.sampledAt;
            nextReview = state.nextReview;
            foreach (var row in state.sites) sites[row.site].Restore(row);
        }
    }
}
