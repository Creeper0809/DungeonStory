using DungeonStory.World.Spatial;
using System;
using DungeonStory.World.Combat;
using DungeonStory.World.Construction;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Runtime
{
    internal sealed class ExpeditionRoster : IExpeditionRoster, IExpeditionPacks, ICharacterArmament, ICharacterWeaponUse
    {
        private readonly WorkforceSimulation workforce;
        private readonly ActorPopulation actors;
        private readonly ResidentSimulation residents;
        private readonly MedicalSimulation medical;
        private readonly WorldStationWork stations;
        private readonly Predicate<string> deployed;
        private readonly ICharacterArmament armament;
        private readonly ICharacterWeaponUse weaponUse;
        internal ExpeditionRoster(WorkforceSimulation workforce, ResidentSimulation residents, MedicalSimulation medical, WorldStationWork stations, ActorPopulation actors, Predicate<string> deployed, ICharacterArmament armament, ICharacterWeaponUse weaponUse)
        { this.workforce = workforce; this.residents = residents; this.medical = medical; this.stations = stations; this.actors = actors; this.deployed = deployed; this.armament = armament; this.weaponUse = weaponUse; }
        public bool TryReadWeapon(string id, out WeaponUseView view) => weaponUse.TryReadWeapon(id, out view);
        public void AdvanceWeapon(WeaponEngagement context, double seconds) => weaponUse.AdvanceWeapon(context, seconds);
        public void InterruptWeapon(string id) => weaponUse.InterruptWeapon(id);
        public bool TryReadAttack(string id, out CharacterAttack attack) => armament.TryReadAttack(id, out attack);
        public DungeonStory.World.Inventory.ITravelPack Pack(string actor) => workforce.TryReadExpeditionPack(actor, out var pack) ? pack : null;

        private bool FreeFromAssignments(string id) => !medical.Occupies(id) && !stations.HasOtherAssignment(null, id);
        public double Walking(string id) => actors.TryReadExpeditionWalking(id, out var walking) ? walking :
            throw new InvalidOperationException("Missing expedition body: " + id);
        public void AdvanceNeeds(string id, double seconds, bool working)
        { if (!deployed(id)) residents.AdvanceExpeditionNeeds(id, seconds, working); }
        public bool CanLeave(string id) => FreeFromAssignments(id) && workforce.CanLeaveForExpedition(id) && residents.CanLeaveForExpedition(id);
        public bool TryLeave(string id) => CanLeave(id) && Transfer(id, false);
        public bool TryRestoreAway(string id) => FreeFromAssignments(id) && Transfer(id, true);
        private bool Transfer(string id, bool restoring)
        {
            if (!(restoring ? residents.RestoreExpeditionAway(id) : residents.SetExpeditionAway(id, true))) return false;
            if (restoring ? workforce.RestoreExpeditionAway(id) : workforce.SetExpeditionAway(id, true)) return true;
            if (!residents.SetExpeditionAway(id, false)) throw new InvalidOperationException("Cannot roll back expedition departure: " + id);
            return false;
        }
        public void Return(string id)
        {
            if (!workforce.SetExpeditionAway(id, false) || !residents.SetExpeditionAway(id, false))
                throw new InvalidOperationException("Cannot return expedition resident: " + id);
        }
        public bool TryHit(string id, uint seed, double fraction) => workforce.TryApplyExpeditionHit(id, seed, fraction, out _);
        public bool TryReadCondition(string id, out bool down, out bool wounded) => workforce.TryReadExpeditionCondition(id, out down, out wounded);
        public void Record(string id, string detail, (string site, CellCoord cell)? field) => residents.RecordExpeditionOutcome(id, detail, field);
    }
}
