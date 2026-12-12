using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public enum VisitingIntakeProgress { Running, Completed, Failed }

    public interface IVisitingIntake
    {
        bool TryBeginIntake(string id, Func<CellCoord, long?> routeCost, out IVisitingIntakeSession session);
    }

    public interface IVisitingIntakeSession
    {
        CellCoord Destination { get; }
        string ActivityId { get; }
        string Item { get; }
        bool CountsAsMeal { get; }
        VisitingIntakeProgress AdvanceAt(double seconds);
        void Cancel();
    }

    public sealed partial class ResidentSystem
    {
        // Like the resident's PickupMeal, this intent and its unconsumed claim are not saved.
        // A restored world re-evaluates the saved needs against its unchanged physical stock.
        private readonly Dictionary<string, VisitingIntakeSession> visitingIntakes = new(StringComparer.Ordinal);
        private readonly List<VisitingIntakeChoice> visitingIntakeChoices = new();
        private static readonly Comparison<VisitingIntakeChoice> compareVisitingIntakes = CompareVisitingIntakes;
        private static int CompareVisitingIntakes(VisitingIntakeChoice a, VisitingIntakeChoice b)
        {
            int urgency = b.Score.CompareTo(a.Score);
            return urgency != 0 ? urgency : string.CompareOrdinal(a.Activity.Id, b.Activity.Id);
        }
        private readonly struct VisitingIntakeChoice
        {
            internal readonly ResidentActivity Activity;
            internal readonly ResidentConsumeExecutor Executor;
            internal readonly ResidentServiceRequest Request;
            internal readonly double Score;
            internal VisitingIntakeChoice(ResidentActivity activity, ResidentConsumeExecutor executor, ResidentServiceRequest request, double score)
            { Activity = activity; Executor = executor; Request = request; Score = score; }
        }

        internal bool TryBeginVisitingIntake(string id, Func<CellCoord, long?> routeCost, out IVisitingIntakeSession session)
        {
            session = null;
            if (id == null || routeCost == null || routine == null || visitingIntakes.ContainsKey(id) ||
                FoodPickup is not IRoutedResidentFoodPickup pickup || !profiles.TryGetValue(id, out var profile) ||
                agents.ContainsKey(id) || LocateCharacter?.Invoke(id) == null) return false;
            var needs = GetCharacterNeeds(id, profile);
            var context = new ResidentDecisionContext(needs, IsFreeTime, false);
            visitingIntakeChoices.Clear();
            foreach (var activity in routine.Activities)
                if (activity.Executor is ResidentConsumeExecutor consume &&
                    consume.TryOfferVisitingPickup(this, id, needs, in context, activity, out var request, out double score))
                    visitingIntakeChoices.Add(new VisitingIntakeChoice(activity, consume, request, score));
            visitingIntakeChoices.Sort(compareVisitingIntakes);
            foreach (var choice in visitingIntakeChoices)
            {
                if (!pickup.TryReserve(id, choice.Request, routeCost, out var destination, out var item)) continue;
                var active = new VisitingIntakeSession(this, id, choice.Activity, choice.Executor, destination, item, pickup.MatchesItem);
                visitingIntakes.Add(id, active);
                session = active;
                return true;
            }
            return false;
        }

        private sealed class VisitingIntakeSession : IVisitingIntakeSession
        {
            private readonly ResidentSystem owner;
            private readonly string id;
            private readonly ResidentConsumeExecutor executor;
            private readonly ResidentActivity activity;
            private readonly Func<string, string, bool> matches;
            private double elapsed;
            private VisitingIntakeProgress progress = VisitingIntakeProgress.Running;
            public CellCoord Destination { get; }
            public string ActivityId => activity.Id;
            public string Item { get; }
            public bool CountsAsMeal => executor.VisitingPickupCountsAsMeal;
            internal VisitingIntakeSession(ResidentSystem owner, string id, ResidentActivity activity,
                ResidentConsumeExecutor executor, CellCoord destination, string item, Func<string, string, bool> matches)
            { this.owner = owner; this.id = id; this.activity = activity; this.executor = executor; Destination = destination; Item = item; this.matches = matches; }

            public VisitingIntakeProgress AdvanceAt(double seconds)
            {
                if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
                if (progress != VisitingIntakeProgress.Running) return progress;
                if (owner.LocateCharacter?.Invoke(id) != Destination || owner.IsDangerous(Destination) || !owner.profiles.TryGetValue(id, out var profile) ||
                    !executor.CanApplyServing(owner, id, owner.GetCharacterNeeds(id, profile)))
                { Cancel(); return progress; }
                elapsed += seconds;
                if (elapsed < executor.VisitingPickupSeconds) return progress;
                bool consumed = owner.FoodPickup.TryConsume(id, (item, units) =>
                    item == Item && units == 1 && owner.LocateCharacter?.Invoke(id) == Destination &&
                    owner.ConsumeSelectedServing(id, item, ActivityId, matches));
                if (!consumed) { Cancel(); return progress; }
                executor.ApplyVisitingPickupDiscomfort(owner, id);
                progress = VisitingIntakeProgress.Completed;
                owner.visitingIntakes.Remove(id);
                return progress;
            }
            public void Cancel()
            {
                if (progress != VisitingIntakeProgress.Running) return;
                progress = VisitingIntakeProgress.Failed;
                if (owner.visitingIntakes.TryGetValue(id, out var active) && ReferenceEquals(active, this))
                {
                    owner.FoodPickup.Cancel(id);
                    owner.visitingIntakes.Remove(id);
                }
            }
        }
    }
}
