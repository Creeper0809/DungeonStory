using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    internal sealed class PrimitiveCareSession
    {
        internal readonly CellCoord Cell;
        internal readonly ResidentPrimitiveCareKind Kind;
        internal double Elapsed;
        internal bool Arrived, CompletionFailed;
        internal PrimitiveCareSession(CellCoord cell, ResidentPrimitiveCareKind kind) { Cell = cell; Kind = kind; }
    }

    internal sealed class PrimitiveCarePolicy
    {
        internal readonly ResidentPrimitiveCareKind Kind;
        internal readonly string Resource;
        internal readonly int Units, Need, Hygiene;
        internal readonly double Below, Seconds, Relief, HygieneCost;
        internal readonly MoodEffectDefinition Discomfort;
        internal PrimitiveCarePolicy(ResidentPrimitiveCareKind kind, int need, double below, double seconds,
            double relief, string resource, int units, int hygiene, double hygieneCost, MoodEffectDefinition discomfort)
        {
            Kind = kind; Need = need; Below = below; Seconds = seconds; Relief = relief;
            Resource = resource; Units = units; Hygiene = hygiene; HygieneCost = hygieneCost; Discomfort = discomfort;
        }
        internal bool TryStart(ResidentSystem system, ResidentAgent actor, ResidentActivity care, bool fixationRecovery = false)
        {
            if (!fixationRecovery && (Need >= 0 ? actor.Needs.SatisfactionFraction(Need) > Below : (int)actor.Needs.Hygiene.Body < (int)BodyCleanliness.Foul) ||
                !actor.Worker.CanApproachActivity(actor.Mood.Fixation != null || care?.SurvivalCare == true)) return false;
            bool Matches(CellCoord cell) => !system.IsDangerous(cell) &&
                (Kind == ResidentPrimitiveCareKind.GroundRest || system.PrimitiveCare?.CanUseAt(cell, Kind, Resource, Units) == true);
            if (!system.FindCarePosition(actor, Matches, out var cell, care)) return false;
            if (care != null && !system.TryBeginReservedCare(actor, care)) return false;
            actor.PrimitiveCare = new PrimitiveCareSession(cell, Kind);
            actor.Target = null; actor.Item = null; actor.Elapsed = 0;
            actor.Phase = "Going to emergency care";
            return true;
        }
        internal bool Step(ResidentSystem system, ResidentAgent actor, double seconds, double factor)
        {
            if (factor <= 0) return false;
            var session = actor.PrimitiveCare;
            if (session == null || system.IsDangerous(session.Cell)) return false;
            var movement = system.MoveForCare(actor, session.Cell, seconds);
            if (movement == MovementResult.Moving) return true;
            if (movement != MovementResult.Arrived) return false;
            if (!session.Arrived)
            {
                session.Arrived = true;
                actor.Phase = Kind.ToString();
                ApplyCost(system, actor);
                return true; // Arrival already used this movement step.
            }
            double used = Math.Min(seconds, Math.Max(0, Seconds - session.Elapsed));
            if (Kind == ResidentPrimitiveCareKind.GroundRest)
            {
                actor.Needs.Relieve(Need, Relief * factor * used / Seconds);
                if (Hygiene >= 0 && HygieneCost > 0) system.ExpendPrimitiveHygiene(actor, Hygiene, HygieneCost * used / Seconds);
            }
            session.Elapsed += used;
            if (session.Elapsed + 1e-9 < Seconds) return true;
            bool Apply()
            {
                if (Kind != ResidentPrimitiveCareKind.GroundRest && Need >= 0) actor.Needs.Relieve(Need, Relief * factor);
                if (Kind == ResidentPrimitiveCareKind.OutdoorDefecation)
                    system.ReportHygieneContact(actor.Id, HygieneContact.Toilet, session.Cell);
                if (Kind == ResidentPrimitiveCareKind.RoughWash) system.CompleteRoughWash(actor);
                if (Kind != ResidentPrimitiveCareKind.GroundRest && Hygiene >= 0 && HygieneCost > 0) system.ExpendPrimitiveHygiene(actor, Hygiene, HygieneCost);
                system.RecordCharacterExperience(actor.Id, Discomfort.Label, actor.Worker.Cell);
                return true;
            }
            if (Kind == ResidentPrimitiveCareKind.GroundRest) Apply();
            else if (system.PrimitiveCare?.TryCompleteAt(session.Cell, Kind, Resource, Units, Apply) != true)
            {
                session.CompletionFailed = true;
                actor.CareStatus = Kind == ResidentPrimitiveCareKind.RoughWash ? "간이 세척 실패: 실제 물을 소비할 수 없음" : "야외 배변 실패: 오염을 배출할 수 없음";
                actor.Retry = actor.CareRetry = 1;
            }
            return false;
        }
        private void ApplyCost(ResidentSystem system, ResidentAgent actor) =>
            system.TryApplyMoodEffect(actor.Id, "primitive:" + Kind, Discomfort, out _);
        internal void Stop(ResidentSystem system, ResidentAgent actor)
        {
            actor.PrimitiveCare = null;
            system.Workers.StopActivityMovement(actor.Id);
        }
    }
}
