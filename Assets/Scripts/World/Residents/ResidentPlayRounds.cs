using System;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    internal enum PlayRoundProgress { Interrupted, Playing, Completed }
    internal delegate ResidentPlayRound CreateResidentPlayRound(ResidentAgent visitor, ResidentAgent host, double seconds);

    internal abstract class ResidentPlayRound
    {
        protected readonly ResidentAgent Visitor, Host;
        protected readonly double Seconds;
        protected CellCoord Meeting;

        protected ResidentPlayRound(ResidentAgent visitor, ResidentAgent host, double seconds)
        {
            Visitor = visitor;
            Host = host;
            Seconds = seconds;
            Meeting = host.Worker.Cell;
        }

        internal virtual MovementResult ArrangeMeeting(ResidentSystem system) => ApproachMeeting(system, 0);
        internal virtual ResidentAgent FirstFinisher => Host;
        internal MovementResult ApproachMeeting(ResidentSystem system, double seconds) =>
            system.Workers.TryMoveForActivity(Visitor.Id, Meeting, seconds);
        internal abstract bool Begin();
        internal abstract PlayRoundProgress Advance(ResidentSystem system, double seconds);
        internal abstract ResidentPlayRole RoleOf(ResidentAgent actor);
    }

    internal sealed class ResidentShopRound : ResidentPlayRound
    {
        private readonly CellCoord counter;
        private bool handingOver;
        private double elapsed;

        internal ResidentShopRound(ResidentAgent buyer, ResidentAgent seller, double seconds) : base(buyer, seller, seconds)
            => counter = seller.Worker.Cell;

        internal override MovementResult ArrangeMeeting(ResidentSystem system)
        {
            int side = Visitor.Worker.Cell.X < counter.X ? -1 : 1;
            var approach = ApproachSide(side);
            return approach == MovementResult.Unreachable ? ApproachSide(-side) : approach;

            MovementResult ApproachSide(int direction)
            {
                Meeting = new CellCoord(counter.X + direction, counter.Y);
                return Visitor.Worker.CanTraverse(new TraversalStep(counter, Meeting))
                    ? ApproachMeeting(system, 0) : MovementResult.Unreachable;
            }
        }

        internal override ResidentPlayRole RoleOf(ResidentAgent actor) => actor == Visitor
            ? (handingOver ? ResidentPlayRole.ShopBuyerReceiving : ResidentPlayRole.ShopBuyerOrdering)
            : (handingOver ? ResidentPlayRole.ShopSellerHandingOver : ResidentPlayRole.ShopSellerTakingOrder);

        internal override bool Begin()
        {
            if (Host.Worker.Cell != counter || Visitor.Worker.Cell != Meeting) return false;
            Visitor.Phase = "가게놀이 · 주문하기";
            Host.Phase = "가게놀이 · 주문받기";
            return true;
        }

        internal override PlayRoundProgress Advance(ResidentSystem system, double seconds)
        {
            if (Host.Worker.Cell != counter || Visitor.Worker.Cell != Meeting) return PlayRoundProgress.Interrupted;
            elapsed += seconds;
            if (elapsed + 1e-9 < Seconds * .5) return PlayRoundProgress.Playing;
            if (handingOver) return PlayRoundProgress.Completed;
            handingOver = true;
            elapsed = 0;
            Visitor.Phase = "가게놀이 · 물건 받기";
            Host.Phase = "가게놀이 · 물건 건네기";
            return PlayRoundProgress.Playing;
        }
    }

    internal sealed class ResidentTagRound : ResidentPlayRound
    {
        private ResidentAgent runner, chaser;
        private CellCoord start, end, pursuit;
        private double activeSeconds;

        internal ResidentTagRound(ResidentAgent visitor, ResidentAgent host, double seconds) : base(visitor, host, seconds)
        { runner = host; chaser = visitor; }

        internal override ResidentPlayRole RoleOf(ResidentAgent actor) =>
            actor == runner ? ResidentPlayRole.TagRunner : ResidentPlayRole.TagChaser;
        internal override ResidentAgent FirstFinisher => runner;

        internal override bool Begin()
        {
            start = pursuit = runner.Worker.Cell;
            var right = EndOfLane(1);
            var left = EndOfLane(-1);
            end = right.X - start.X >= start.X - left.X ? right : left;
            if (end == start) return false;
            SetRoles();
            return true;
        }

        private CellCoord EndOfLane(int direction)
        {
            var from = start;
            double travelled = 0;
            double leg = Math.Min(3, Seconds * .5);
            while (travelled < leg)
            {
                var to = new CellCoord(from.X + direction, from.Y);
                var outward = new TraversalStep(from, to);
                var back = new TraversalStep(to, from);
                if (!runner.Worker.TryGetStepDuration(outward, out var duration) ||
                    !chaser.Worker.CanTraverse(outward) || !runner.Worker.CanTraverse(back) ||
                    !chaser.Worker.CanTraverse(back)) break;
                travelled += duration;
                from = to;
            }
            return from;
        }

        internal override PlayRoundProgress Advance(ResidentSystem system, double seconds)
        {
            var pair = Visitor.Play;
            var run = system.Workers.TryMoveForActivity(runner.Id, end, seconds);
            if (Failed(run) || Visitor.Play != pair) return PlayRoundProgress.Interrupted;
            if (chaser.Worker.Cell == pursuit) pursuit = runner.Worker.Cell;
            var chase = system.Workers.TryMoveForActivity(chaser.Id, pursuit, seconds);
            if (Failed(chase) || Visitor.Play != pair) return PlayRoundProgress.Interrupted;
            activeSeconds += seconds;
            if (run != MovementResult.Arrived || chase != MovementResult.Arrived || chaser.Worker.Cell != end)
                return PlayRoundProgress.Playing;
            if (activeSeconds + 1e-9 >= Seconds) return PlayRoundProgress.Completed;

            (runner, chaser) = (chaser, runner);
            (start, end) = (end, start);
            pursuit = start;
            SetRoles();
            return PlayRoundProgress.Playing;
        }

        private void SetRoles() { runner.Phase = "Running"; chaser.Phase = "Chasing"; }
        private static bool Failed(MovementResult move) =>
            move == MovementResult.Interrupted || move == MovementResult.Unreachable;
    }
}
