using System;
using DungeonStory.World.Combat;
using DungeonStory.World.Battlefields;
using DungeonStory.World.Construction;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    internal sealed class FieldCharacters : IBattlefieldCharacters, ICharacterArmament, ICharacterWeaponUse
    {
        private readonly ActorPopulation actors;
        private readonly ResidentSimulation residents;
        private readonly WorkforceSimulation workforce;
        private readonly ICharacterArmament armament;
        private readonly ICharacterWeaponUse weaponUse;
        private static readonly string[] offered = { CharacterActionKeys.Duty, CharacterActionKeys.Patrol, CharacterActionKeys.RaidObjective };
        internal FieldCharacters(ActorPopulation actors, ResidentSimulation residents, WorkforceSimulation workforce, ICharacterArmament armament, ICharacterWeaponUse weaponUse)
        { this.actors = actors; this.residents = residents; this.workforce = workforce; this.armament = armament; this.weaponUse = weaponUse; }
        public bool TryReadWeapon(string id, out WeaponUseView view) => weaponUse.TryReadWeapon(id, out view);
        public bool TryReadEngagementWeapon(string id,double distance,out WeaponSpec definition) => weaponUse.TryReadEngagementWeapon(id,distance,out definition);
        public void AdvanceWeapon(WeaponEngagement context, double seconds) => weaponUse.AdvanceWeapon(context, seconds);
        public void InterruptWeapon(string id) => weaponUse.InterruptWeapon(id);
        public bool TryReadAttack(string id, out CharacterAttack attack) => armament.TryReadAttack(id, out attack);
        public bool TryRead(string id, out BattlefieldCondition condition)
        {
            condition = default;
            if (actors.TryFindRemote(id, out var actor))
            { condition = new BattlefieldCondition(actor.IsDowned, actor.Wounded, actor.Walking); return true; }
            if (!workforce.TryReadExpeditionCondition(id, out bool down, out bool wounded) || !actors.TryReadExpeditionWalking(id, out double walking)) return false;
            condition = new BattlefieldCondition(down, wounded, walking); return true;
        }
        public void AdvanceNeeds(string id, double seconds, bool working)
        {
            if (actors.TryFindRemote(id, out _)) residents.AdvanceVisitingNeeds(id, seconds, working);
            else residents.AdvanceExpeditionNeeds(id, seconds, working);
        }
        public bool ChoosesCombat(string id)
        {
            if (!residents.Residents.TryReadAllegiance(id, out var side)) throw new InvalidOperationException("Missing battlefield role: " + id);
            var role = side == CharacterAllegiance.Ally ? CharacterRoleKind.Resident : side == CharacterAllegiance.Hostile ? CharacterRoleKind.Invader : CharacterRoleKind.Customer;
            return residents.SelectRoleAction(role, offered) != null;
        }
        public bool TryHit(string id, uint seed, double damage) => actors.TryApplyOffsiteCombatHit(id, seed, damage, out _);
        public void Record(string id, string outcome, string field, CellCoord cell) => residents.RecordExpeditionOutcome(id, outcome, (field, cell));
    }
    internal sealed class FieldEncounterAction : Encounters.IEncounterAction
    {
        public string Id { get; }
        private readonly string definition;
        private readonly BattlefieldSimulation battles;
        internal FieldEncounterAction(string id, string definition, BattlefieldSimulation battles) { Id = id; this.definition = definition; this.battles = battles; }
        public bool TryStart(Encounters.EncounterContext context, out Encounters.EncounterActionResult result, out string reason)
        {
            result = default;
            bool reverse = !context.Facts.Decider.Definition.PlayerControlled && context.Facts.Other.Definition.PlayerControlled;
            var left = reverse ? context.Facts.Other : context.Facts.Decider;
            var right = reverse ? context.Facts.Decider : context.Facts.Other;
            if (!battles.TryBegin(context.Id, definition, left.Members, right.Members, out reason)) return false;
            result = new Encounters.EncounterActionResult(false, context.Id, "평지 전장에서 교전 중이다."); return true;
        }
        public bool TryRead(Encounters.EncounterContext context, string operationId, out Encounters.EncounterActionResult result, out string reason)
        {
            result = default;
            if (operationId != context.Id || !battles.TryRead(operationId, out var battle)) { reason = "조우와 연결된 전장이 없습니다."; return false; }
            bool reverse = !context.Facts.Decider.Definition.PlayerControlled && context.Facts.Other.Definition.PlayerControlled;
            var left = reverse ? context.Facts.Other : context.Facts.Decider;
            var right = reverse ? context.Facts.Decider : context.Facts.Other;
            var redirects = battle.WithdrawSide == 0 ? new[] { new Travel.TravelRedirect(left.Id, left.Origin) } :
                battle.WithdrawSide == 1 ? new[] { new Travel.TravelRedirect(right.Id, right.Origin) } : Array.Empty<Travel.TravelRedirect>();
            var captures = Array.Empty<Travel.TravelCapture>();
            string summary = battle.Outcome;
            if (battle.Phase == FieldBattlePhase.Complete && battle.WinningSide >= 0)
            {
                var winner = battle.WinningSide == 0 ? left : right;
                var loser = battle.WinningSide == 0 ? right : left;
                captures = new[] { new Travel.TravelCapture(winner.Id, loser.Id, context.Id) };
                redirects = new[] { new Travel.TravelRedirect(winner.Id, winner.Origin) };
                summary += $" 포로 {loser.Members.Count}명을 데리고 출발지로 돌아간다.";
            }
            result = new Encounters.EncounterActionResult(battle.Phase == FieldBattlePhase.Complete, operationId, summary, redirects, captures);
            reason = null; return true;
        }
        public bool TryCancel(Encounters.EncounterContext context, string operationId, out Encounters.EncounterActionResult result, out string reason)
        {
            result = default; reason = "조우와 연결된 전장이 없습니다.";
            if (operationId != context.Id || !battles.TryWithdraw(operationId, 0, out reason)) return false;
            return TryRead(context, operationId, out result, out reason);
        }
    }
}
