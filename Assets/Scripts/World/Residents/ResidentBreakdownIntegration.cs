using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public sealed partial class ResidentSystem
    {
        internal bool IsEpisodeCare(ResidentAgent actor, ResidentExecutor executor) => actor.Mood.Episode is { } episode &&
            (episode.Definition.Recovery.Executor == executor || episode.Definition.Aftercare?.Executor == executor);
        private Predicate<CellCoord> CleanCarePath(ResidentAgent actor)
        {
            var episode = actor.Mood.Episode;
            if (episode?.Kind != ResidentBreakdownKind.ContaminationAvoidance) return null;
            return episode.CleanPath ??= cell => BreakdownWorld != null && BreakdownWorld.PollutionAt(cell) <= 0;
        }

        internal MovementResult MoveForCare(ResidentAgent actor, CellCoord cell, double seconds)
        {
            bool holdingCargo = actor.Mood.Fixation != null || actor.Activity?.SurvivalCare == true;
            var allowed = CleanCarePath(actor);
            var scope = CareAccess(actor);
            return allowed == null ? Workers.TryMoveForActivity(actor.Id, cell, seconds, holdingCargo, scope) :
                Workers.TryMoveForActivityAvoiding(actor.Id, cell, seconds, allowed, holdingCargo, scope);
        }

        private static TraversalAccessScope CareAccess(ResidentAgent actor, ResidentActivity care = null) =>
            (care ?? actor.Activity)?.SurvivalCare == true ? TraversalAccessScope.CareReturn : TraversalAccessScope.GeneralWork;

        internal bool FindCarePosition(ResidentAgent actor, Predicate<CellCoord> matches, out CellCoord cell, ResidentActivity care = null)
        {
            var allowed = CleanCarePath(actor);
            var scope = CareAccess(actor, care);
            return allowed == null ? Workers.TryFindActivityPosition(actor.Id, matches, out cell, scope) :
                Workers.TryFindActivityPositionAvoiding(actor.Id, matches, allowed, out cell, scope);
        }

        internal bool TryBeginEpisodeNaturalIntake(ResidentAgent actor, string item, int units, ResidentActivity care)
        {
            var episode = actor.Mood.Episode;
            if (episode == null || NaturalIntake == null ||
                (care == null ? !actor.Worker.CanApproachActivity(true) : !CanYieldToCare(actor, care))) return false;
            CellCoord bank;
            if (episode.Kind == ResidentBreakdownKind.WaterSourceAttachment || episode.Kind == ResidentBreakdownKind.WaterSearchPanic)
            {
                if (!episode.Cell.HasValue || !NaturalIntake.CanDrinkAt(episode.Cell.Value, item, units)) return false;
                bank = episode.Cell.Value;
            }
            else if (!FindCarePosition(actor, at => !IsDangerous(at) && NaturalIntake.CanDrinkAt(at, item, units), out bank, care)) return false;
            if (care != null && !TryBeginReservedCare(actor, care)) return false;
            actor.NaturalIntakeTarget = bank; actor.Item = item; actor.Target = null;
            actor.RestaurantMeal = false; actor.Elapsed = 0; actor.CareStatus = null;
            actor.Phase = "Going to water bank";
            return true;
        }

        private void ReleaseComfortHelper(ResidentAgent helper)
        {
            string owner = helper.ComfortingResident;
            helper.ComfortingResident = null;
            if (owner != null && agents.TryGetValue(owner, out var actor) && actor.Mood.Episode is { } episode && episode.Helper == helper.Id)
                ReleaseComfort(actor, episode);
        }

        private void ReleaseBreakdownOwnership(ResidentAgent actor)
        {
            ReleaseComfortHelper(actor);
            var episode = actor.Mood.Episode;
            if (episode == null) return;
            ReleaseComfort(actor, episode);
            BreakdownWorld?.CancelFood(actor.Id);
            if (episode.HoldingSeat)
            {
                Services.EndVisit(episode.Target, actor.Id, false);
                episode.HoldingSeat = false;
            }
        }
    }
}
