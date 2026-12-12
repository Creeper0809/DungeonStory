using System;
using System.Collections.Generic;
using DungeonStory.World.Epidemiology;
using DungeonStory.World.Residents;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Battlefields;
using DungeonStory.World.Travel;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    // Projects positions into the exposure engine; disease, immunity and time remain in Actors.
    internal sealed class WorldContacts : ITransmissionWorld
    {
        private readonly ActorPopulation actors;
        private readonly Grid home;
        private readonly ExpeditionMap forts;
        private readonly BattlefieldSimulation battles;
        private readonly TravelParties travel;
        private readonly Dictionary<string, TransmissionParticipant> sampled = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TransmissionParticipant> current = new(StringComparer.Ordinal);
        private readonly List<ExpeditionCharacterLocation> fortLocations = new();
        private readonly List<TravelPartyView> parties = new();
        private readonly List<BodyInfectiousSource> emissions = new();
        private bool currentReady;

        internal WorldContacts(ActorPopulation actors, Grid home, ExpeditionMap forts,
            BattlefieldSimulation battles, TravelParties travel)
        { this.actors = actors; this.home = home; this.forts = forts; this.battles = battles; this.travel = travel; }

        public void CollectParticipants(List<TransmissionParticipant> destination)
        {
            Locate(sampled);
            foreach (var row in sampled) destination.Add(row.Value);
            currentReady = false;
        }
        public void CollectInfectiousSources(string actor, List<InfectiousSource> destination)
        {
            emissions.Clear(); actors.CollectInfectiousSources(actor, emissions);
            foreach (var source in emissions) destination.Add(new InfectiousSource(source.Pathogen, source.Emission, source.Radius));
        }
        public bool HasLineOfContact(TransmissionParticipant source, TransmissionParticipant target)
        {
            if (source.SiteId != target.SiteId || source.CloseContactGroup != target.CloseContactGroup) return false;
            if (source.CloseContactGroup) return true;
            if (source.SiteId == WorldSites.Local) return home.HasLineOfSight(source.Position, target.Position);
            if (battles.TryReadGrid(source.SiteId, out var grid)) return grid.HasLineOfSight(source.Position, target.Position);
            return forts.HasLineOfContact(source.SiteId, source.Position, target.Position);
        }
        public bool TryApplyExposure(string source, string target, string pathogen, double dose)
        {
            // Recheck site membership once per completed window, before the first actual body command.
            if (!currentReady) { Locate(current); currentReady = true; }
            if (!sampled.TryGetValue(source, out var oldSource) || !sampled.TryGetValue(target, out var oldTarget) ||
                !current.TryGetValue(source, out var nowSource) || !current.TryGetValue(target, out var nowTarget) ||
                !SamePlace(oldSource, nowSource) || !SamePlace(oldTarget, nowTarget)) return false;
            return actors.TryExposeToPathogen(target, pathogen, dose);
        }
        private static bool SamePlace(TransmissionParticipant before, TransmissionParticipant now) =>
            before.SiteId == now.SiteId && before.CloseContactGroup == now.CloseContactGroup;

        private void Locate(Dictionary<string, TransmissionParticipant> destination)
        {
            destination.Clear();
            foreach (var actor in actors.Members)
            {
                if (TryLocateBattle(actor.Id, out var location)) destination.Add(actor.Id, location);
                else destination.Add(actor.Id, new TransmissionParticipant(actor.Id, WorldSites.Local, actor.Cell));
            }
            foreach (var actor in actors.RemoteMembers)
                if (TryLocateBattle(actor.Id, out var location)) destination.TryAdd(actor.Id, location);
            fortLocations.Clear(); forts.CollectCharacterLocations(fortLocations);
            foreach (var row in fortLocations)
                destination.TryAdd(row.Actor, new TransmissionParticipant(row.Actor, row.Site, row.Cell));
            parties.Clear(); travel.CollectParties(parties);
            foreach (var party in parties)
                foreach (string actor in party.Members)
                {
                    if (destination.ContainsKey(actor)) continue;
                    if (TryLocateBattle(actor, out var location)) destination.Add(actor, location);
                    else destination.Add(actor, TransmissionParticipant.InCloseContactGroup(actor, party.Following ?? party.Id));
                }
        }
        private bool TryLocateBattle(string actor, out TransmissionParticipant location)
        {
            location = default;
            if (!battles.IsDeployed(actor) || !battles.TryReadLocation(actor, out var site, out var cell)) return false;
            location = new TransmissionParticipant(actor, site, cell); return true;
        }
    }
}
