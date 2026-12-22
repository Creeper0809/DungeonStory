using System;
using DungeonStory.World.Combat;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Spatial;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Runtime
{
    // Resolves a fortress post to the same physical actor and routine profile used at home.
    internal sealed class FortressCharacters : IExpeditionGuards, IGuardPerception, IExpeditionGuardFormation, ICharacterArmament, ICharacterWeaponUse
    {
        private readonly ActorPopulation actors;
        private readonly Func<string, CharacterOriginProfile> origin;
        private readonly ResidentSimulation residents;
        private readonly WorldAdmissions admissions;
        private readonly ICharacterArmament armament;
        private readonly ICharacterWeaponUse weaponUse;
        private readonly Func<string,string,bool> matchesItem;
        private readonly Action<string, int> ensureBag;
        private readonly List<string> executableRoleActions = new(3);
        private readonly IReadOnlyList<string> offeredRoleActions;

        internal FortressCharacters(ActorPopulation actors, ResidentSimulation residents, WorldAdmissions admissions,
            Func<string,string,bool> matchesItem, ICharacterArmament armament, ICharacterWeaponUse weaponUse, Action<string, int> ensureBag, Func<string, CharacterOriginProfile> origin)
        {
            offeredRoleActions = executableRoleActions.AsReadOnly();
            this.actors = actors; this.origin = origin;
            this.residents = residents;
            this.admissions = admissions;
            this.matchesItem = matchesItem;
            this.armament = armament; this.weaponUse = weaponUse; this.ensureBag = ensureBag;
        }
        public bool TryReadWeapon(string id, out WeaponUseView view) => weaponUse.TryReadWeapon(id, out view);
        public void AdvanceWeapon(WeaponEngagement context, double seconds) => weaponUse.AdvanceWeapon(context, seconds);
        public void InterruptWeapon(string id) => weaponUse.InterruptWeapon(id);
        public bool TryReadAttack(string id, out CharacterAttack attack) => armament.TryReadAttack(id, out attack);

        public void Bind(string id, string fortId, string entryId, bool expectExisting, string species = null)
        {
            if (expectExisting)
            {
                if (residents.Residents.TryReadAllegiance(id, out var side) && side == CharacterAllegiance.Ally) return;
                if (actors.TryFind(id, out _) && residents.Residents.TryReadAllegiance(id,out var existingSide) && existingSide==CharacterAllegiance.Hostile) return;
                if (!actors.TryFindRemote(id, out _) || !residents.BindSavedVisit(id, CharacterAllegiance.Hostile))
                    throw new ArgumentException("Missing fortress character or role: " + id);
                return;
            }
            if (!actors.TryRegisterRemote(id, origin: origin(species))) throw new InvalidOperationException("Cannot create fortress guard: " + id);
            residents.RegisterVisitor(id, CharacterAllegiance.Hostile);
        }

        public void BindFormation(string id,string fort,string entry,IReadOnlyList<string> equipment,bool expectExisting,int equipmentCapacity=8,string species=null) {
            Bind(id,fort,entry,expectExisting,species);
            if (!expectExisting) ensureBag(id, equipmentCapacity);
            if(!expectExisting&&equipment.Count>0&&!actors.ReceiveEquipment(id,equipment))throw new ArgumentException("Invalid garrison equipment: "+id);
        }
        public string SelectAtPost(string id, double seconds, string foodItem, bool foodAvailable, bool bedAvailable, bool working, out string servingActivity)
        {
            servingActivity = null;
            if (!actors.TryFindRemote(id, out var actor)) return null;
            bool captured = admissions.IsCapturedGuard(id);
            residents.AdvanceVisitingNeeds(id, seconds, working && !actor.IsDowned && !captured);
            if (captured) return null;
            if (actor.IsDowned) return null;
            executableRoleActions.Clear();
            executableRoleActions.Add(CharacterActionKeys.Patrol);
            if (foodAvailable && (actor.Autonomy & ResidentAutonomy.Eat) != 0 && residents.TrySelectServing(id, foodItem, matchesItem, true, out servingActivity)) executableRoleActions.Add(CharacterActionKeys.Eat);
            if (bedAvailable && (actor.Autonomy & ResidentAutonomy.Sleep) != 0 && residents.VisitingRest(id) != null) executableRoleActions.Add(CharacterActionKeys.Rest);
            return residents.SelectRoleAction(CharacterRoleKind.Guard, offeredRoleActions);
        }
        public string BeginRest(string id) => residents.VisitingRest(id);
        public bool AdvanceRest(string id, string activity, double seconds, ref double elapsed, out bool completed) =>
            residents.AdvanceVisitingRest(id, activity, seconds, ref elapsed, out completed);

        public bool TryRead(string id, out ExpeditionGuardCondition state)
        {
            state = default;
            if (!residents.Residents.TryReadAllegiance(id, out var side)) return false;
            bool recruited = side == CharacterAllegiance.Ally;
            bool captured = admissions.IsCapturedGuard(id);
            if (!actors.TryFindRemote(id, out var actor) && !recruited && !captured) return false;
            if (actor == null) actors.TryFind(id, out actor);
            residents.TryReadMealSatisfaction(id, out double satisfaction);
            double readiness = actor?.CombatReadiness ?? 0;
            state = new ExpeditionGuardCondition(actor?.IsDowned == true, actor?.Wounded == true, recruited, readiness, satisfaction, actor?.Walking ?? 0, captured);
            return true;
        }

        public bool TryReadCapacity(string guard, string capacity, out double value)
        {
            value = 0;
            return actors.TryFindRemote(guard, out var actor) && actor.TryReadCapacity(capacity, out value);
        }

        public bool TryHit(string id, uint seed, double fraction) => actors.TryHitRemote(id, seed, fraction);

        public bool TryEat(string id, string item, string servingActivity, string fortId, CellCoord diningCell) => actors.TryFindRemote(id, out var actor) && !actor.IsDowned &&
            residents.ConsumeSelectedServing(id, item, servingActivity, matchesItem, fortId, diningCell);

        public bool CanCapture(string id, string prisonId, string escort) => admissions.CanCaptureFortGuard(id, prisonId, escort);
        public bool TryCapture(string id, string fort, string escort, CellCoord cell, string prisonId, out string reason) =>
            admissions.CaptureFortGuard(id, fort, escort, cell, prisonId, out reason);
        public bool ReturnCaptured(string id, Predicate<string> returningEscort) => admissions.ReturnFortGuard(id, returningEscort);

        public void RestoreLegacyReadiness(string id, double remainingFraction) => actors.RestoreRemoteStrength(id, remainingFraction);
    }
}
