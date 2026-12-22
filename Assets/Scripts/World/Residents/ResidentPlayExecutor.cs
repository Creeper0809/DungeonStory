using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public enum ResidentPlayRole
    {
        None, TagRunner, TagChaser, ShopBuyerOrdering, ShopSellerTakingOrder, ShopBuyerReceiving, ShopSellerHandingOver
    }

    internal sealed class ResidentPlayGame
    {
        internal readonly CreateResidentPlayRound CreateRound;
        private readonly double beforeAge, xp, ceiling;
        private readonly string skill;

        internal ResidentPlayGame(CreateResidentPlayRound createRound, double beforeAge, string skill, double xp, double ceiling)
        {
            if (createRound == null || !double.IsFinite(beforeAge) || beforeAge < 0 ||
                !double.IsFinite(xp) || !double.IsFinite(ceiling) ||
                (skill == null ? xp != 0 || ceiling != 0 : xp <= 0 || ceiling <= 0))
                throw new ArgumentException("Invalid play game or learning reward.");
            CreateRound = createRound;
            this.beforeAge = beforeAge;
            this.skill = skill;
            this.xp = xp;
            this.ceiling = ceiling;
        }

        internal bool CanPlay(double? firstAge, double? secondAge) =>
            beforeAge == 0 || firstAge < beforeAge && secondAge < beforeAge;

        internal void Reward(IRoutineWorker participant)
        {
            if (skill != null) participant.LearnProficiency(skill, xp, ceiling);
        }
    }

    internal sealed class ResidentPlaySession
    {
        internal readonly ResidentAgent Leader, Partner;
        internal readonly ResidentPlayGame Game;
        internal readonly ResidentPlayRound Round;
        internal bool Playing, Credited;
        internal ResidentConversation Conversation;

        internal ResidentPlaySession(ResidentAgent visitor, ResidentAgent host, ResidentPlayGame game, double seconds)
        {
            Leader = visitor;
            Partner = host;
            Game = game;
            Round = game.CreateRound(visitor, host, seconds);
        }

        internal ResidentPlayRole RoleOf(ResidentAgent actor) =>
            Playing && !Credited ? Round.RoleOf(actor) : ResidentPlayRole.None;
    }

    public sealed partial class ResidentSystem
    {
        private readonly List<ResidentAgent> waitingForPlay = new();
        private readonly List<(long cost, long distance, int order, ResidentAgent agent)> playCandidates = new();
        private readonly List<(long cost, long distance, int order, ResidentAgent agent)> playInviteCandidates = new();
        private long playOfferVersion;

        public ResidentPlayRole ReadPlayRole(string id) => id != null && agents.TryGetValue(id, out var actor)
            ? actor.Play?.RoleOf(actor) ?? ResidentPlayRole.None : ResidentPlayRole.None;

        internal void OfferPlay(ResidentAgent actor)
        {
            waitingForPlay.Add(actor);
            playOfferVersion++;
        }

        internal void WithdrawPlay(ResidentAgent actor) => waitingForPlay.Remove(actor);

        private bool TryMatchWaiting(ResidentAgent actor, ResidentPlayExecutor executor, bool requestPartner = true)
        {
            if (actor.LastPlayOfferChecked == playOfferVersion) return false;
            actor.LastPlayOfferChecked = playOfferVersion;
            playCandidates.Clear();
            var here = actor.Worker.Cell;
            for (int i = 0; i < waitingForPlay.Count; i++)
            {
                var other = waitingForPlay[i];
                if (other == actor || other.Activity?.Executor != executor || other.Play != null ||
                    other.ComfortingResident != null || !other.CanAct(executor) || !other.Worker.CanMoveForActivity) continue;
                var there = other.Worker.Cell;
                long distance = Math.Abs((long)here.X - there.X) + Math.Abs((long)here.Y - there.Y);
                long cost = distance - executor.DistanceBonus(AffinityBetween(actor.Id, other.Id));
                playCandidates.Add((cost, distance, i, other));
            }
            playCandidates.Sort((left, right) =>
            {
                int cost = left.cost.CompareTo(right.cost);
                if (cost != 0) return cost;
                int distance = left.distance.CompareTo(right.distance);
                return distance == 0 ? left.order.CompareTo(right.order) : distance;
            });
            foreach (var entry in playCandidates)
            {
                var partner = entry.agent;
                var game = executor.SelectGame(actor.PlaySessions, partner.PlaySessions, ReadAge?.Invoke(actor.Id), ReadAge?.Invoke(partner.Id));
                if (game == null) continue;
                var pair = executor.CreateSession(actor, partner, game, Math.Max(BreakdownUseMultiplier(actor), BreakdownUseMultiplier(partner)));
                var move = pair.Round.ArrangeMeeting(this);
                if (move == MovementResult.Interrupted) break;
                if (move == MovementResult.Unreachable) continue;
                WithdrawPlay(actor);
                WithdrawPlay(partner);
                actor.Play = partner.Play = pair;
                actor.Partner = partner; partner.Partner = actor;
                actor.Phase = partner.Phase = "Meeting";
                break;
            }
            playCandidates.Clear();
            if (actor.Play == null && requestPartner && actor.Mood.Episode is { Completed: false } episode &&
                episode.Kind == ResidentBreakdownKind.LeisureFixation && episode.Definition.Recovery.Executor == executor)
                return TryRequestPlayPartner(actor, executor);
            return true;
        }

        private bool TryRequestPlayPartner(ResidentAgent actor, ResidentPlayExecutor executor)
        {
            playInviteCandidates.Clear();
            var here=actor.Worker.Cell;
            for(int i=0;i<order.Count;i++)
            {
                var other=order[i];
                if(other==actor || other.Play!=null || other.Partner!=null || other.ComfortingResident!=null ||
                    other.Mood.Fixation!=null || other.Responding || other.ReceivingAssistedRest || other.Worker.Paused ||
                    !other.CanAct(executor) || !other.Worker.CanYieldForCare || !other.Worker.CanMoveForActivity ||
                    other.Worker.HasCargo || DirectedWork?.HasOrder(other.Id)==true ||
                    executor.SelectGame(actor.PlaySessions,other.PlaySessions,ReadAge?.Invoke(actor.Id),ReadAge?.Invoke(other.Id))==null)continue;
                var context=new ResidentDecisionContext(other.Needs,FreeTimeFor(other),Workers.HasWork);
                bool needsCare=false;
                foreach(var care in routine.CareActivities)
                    if(care.SurvivalCare && care.NeedsCare(in context)){needsCare=true;break;}
                if(needsCare || other.Activity?.Executor.SupportsCareTakeover==true)continue;
                var there=other.Worker.Cell;
                long distance=Math.Abs((long)here.X-there.X)+Math.Abs((long)here.Y-there.Y);
                playInviteCandidates.Add((distance-executor.DistanceBonus(AffinityBetween(actor.Id,other.Id)),distance,i,other));
            }
            playInviteCandidates.Sort((left,right)=>{
                int cost=left.cost.CompareTo(right.cost);if(cost!=0)return cost;
                int distance=left.distance.CompareTo(right.distance);return distance!=0?distance:left.order.CompareTo(right.order);
            });
            foreach(var candidate in playInviteCandidates)
            {
                var partner=candidate.agent;
                if(!Workers.InterruptForRoutine(partner.Id))continue;
                EndActivity(partner);
                // This synchronous request borrows the existing partner permission until the normal matcher
                // either creates a real session or Stop clears it. No reward or time is granted here.
                partner.Partner=actor;
                if(!executor.Start(this,partner)){partner.Partner=null;continue;}
                partner.Activity=actor.Activity;
                TryMatchWaiting(actor,executor,false);
                if(actor.Play!=null)
                {
                    if(partner.Play!=actor.Play)EndActivity(partner);
                    playInviteCandidates.Clear();return true;
                }
                EndActivity(partner);
            }
            playInviteCandidates.Clear();
            return false;
        }

    }

    internal sealed class ResidentPlayExecutor : ResidentExecutor
    {
        internal override ResidentAutonomy RequiredAutonomy => ResidentAutonomy.Move | ResidentAutonomy.Play;
        private readonly double seconds;
        private readonly int affinityGain, needSlot, cellsPerAffinity, maximumDistanceBonus;
        private readonly double relief;
        private readonly ResidentPlayGame[] games;

        internal ResidentPlayExecutor(double seconds, int affinityGain, int needSlot, double relief, int cellsPerAffinity,
            int maximumDistanceBonus, ResidentPlayGame[] games)
        {
            if (!double.IsFinite(seconds) || seconds <= 0 || affinityGain < 0 || cellsPerAffinity < 0 || maximumDistanceBonus < 0)
                throw new ArgumentException("Invalid paired play duration or affinity gain.");
            this.seconds = seconds;
            this.affinityGain = affinityGain;
            this.cellsPerAffinity = cellsPerAffinity;
            this.maximumDistanceBonus = maximumDistanceBonus;
            this.needSlot = needSlot;
            this.relief = relief;
            this.games = games;
        }

        internal ResidentPlayGame SelectGame(int firstPlayed, int secondPlayed, double? firstAge, double? secondAge)
        {
            int eligible = 0;
            foreach (var game in games) if (game.CanPlay(firstAge, secondAge)) eligible++;
            if (eligible == 0) return null;
            int index = Math.Min(firstPlayed, secondPlayed) % eligible;
            foreach (var game in games)
                if (game.CanPlay(firstAge, secondAge) && index-- == 0) return game;
            return null;
        }

        internal ResidentPlaySession CreateSession(ResidentAgent visitor, ResidentAgent host, ResidentPlayGame game, double multiplier = 1) =>
            new ResidentPlaySession(visitor, host, game, seconds * multiplier);

        internal long DistanceBonus(int affinity) => Math.Clamp((long)affinity * cellsPerAffinity, -maximumDistanceBonus, maximumDistanceBonus);

        internal override ResidentScheduleSlot ScheduleCategory => ResidentScheduleSlot.Leisure;
        internal override bool Start(ResidentSystem system, ResidentAgent actor)
        {
            if (!AllowsPlayTime(system, actor) || actor.ComfortingResident != null || !actor.Worker.CanMoveForActivity) return false;
            actor.Phase = "Waiting for partner";
            actor.Elapsed = 0;
            system.OfferPlay(actor);
            return true;
        }

        internal override bool Step(ResidentSystem system, ResidentAgent actor, double dt)
        {
            if (!AllowsPlayTime(system, actor) || !actor.Worker.CanMoveForActivity) return false;
            var pair = actor.Play;
            if (pair == null)
            {
                actor.Elapsed += dt;
                return actor.Elapsed < Math.Max(3, seconds * 2);
            }
            if (!pair.Leader.Worker.CanMoveForActivity || !pair.Partner.Worker.CanMoveForActivity) return false;
            if (pair.Leader != actor) return true;
            if (pair.Credited) return system.AdvanceConversation(pair, dt);
            if (!pair.Playing)
            {
                var meet = pair.Round.ApproachMeeting(system, dt);
                if (meet == MovementResult.Moving) return true;
                if (meet != MovementResult.Arrived || actor.Play != pair) return false;
                return pair.Playing = pair.Round.Begin();
            }

            switch (pair.Round.Advance(system, dt))
            {
                case PlayRoundProgress.Playing: return true;
                case PlayRoundProgress.Completed: return Complete(system, pair);
                default: return false;
            }
        }

        private bool Complete(ResidentSystem system, ResidentPlaySession pair)
        {
            pair.Credited = true;
            if (needSlot >= 0)
            {
                pair.Partner.Needs.Relieve(needSlot, relief);
                pair.Leader.Needs.Relieve(needSlot, relief);
            }
            pair.Game.Reward(pair.Partner.Worker);
            pair.Game.Reward(pair.Leader.Worker);
            var first = pair.Round.FirstFinisher;
            system.CreditPlay(first, first == pair.Leader ? pair.Partner : pair.Leader, affinityGain);
            return system.BeginConversation(pair);
        }

        private bool AllowsPlayTime(ResidentSystem system, ResidentAgent actor) => system.FreeTimeFor(actor) ||
            actor.Mood.Episode is { Completed: false } episode && episode.Definition.Recovery.Executor == this ||
            actor.Partner?.Mood.Episode is { Completed: false } partnerEpisode && partnerEpisode.Definition.Recovery.Executor == this;

        internal override void Stop(ResidentSystem system, ResidentAgent actor)
        {
            var pair = actor.Play;
            var other = actor.Partner;
            if (pair == null) system.WithdrawPlay(actor);
            else system.EndConversation(pair);
            if (pair != null && other != null && other.Play == pair)
            {
                system.Workers.StopActivityMovement(other.Id);
                other.Partner = null; other.Play = null; other.Elapsed = 0; other.Target = null;
                other.Activity = null; other.Phase = other.Worker.Paused ? "Paused" : "Idle";
            }
            system.Workers.StopActivityMovement(actor.Id);
            actor.Partner = null; actor.Play = null; actor.Elapsed = 0; actor.Target = null;
            actor.Phase = actor.Worker.Paused ? "Paused" : "Idle";
        }
    }
}
