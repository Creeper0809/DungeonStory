using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Expeditions
{
    public sealed partial class ExpeditionMap
    {
        private readonly List<FortSupplyRoute> supplyRoutes = new();
        private IFortSupplyTransport supplyTransport;
        private IReadOnlyList<FortSupplyRouteView> supplyViews;
        private SavedFortSupplyRoute[] pendingSupplyRestore;
        public IReadOnlyList<FortSupplyRouteView> Supplies => supplyViews ??= new SnapshotList<FortSupplyRoute, FortSupplyRouteView>(supplyRoutes, value => new(value));
        internal void BindSupplyTransport(IFortSupplyTransport transport) => supplyTransport = transport;
        private bool OwnsSupplyParty(string id)
        {
            foreach (var route in supplyRoutes) if (route.Party == id) return true;
            // Items restore after mission ownership. These records are validated against cargo then.
            if (pendingSupplyRestore != null) foreach (var route in pendingSupplyRestore) if (route?.party == id) return true;
            return false;
        }
        private void InitializeSupplyRoutes(SavedFortSupplyRoute[] saved = null)
        {
            if (Region == null)
            {
                if (saved?.Length > 0) throw new ArgumentException("Saved supply routes require their regional map.");
                return; // Local-only worlds have no regional journeys.
            }
            var ids = new HashSet<string>(StringComparer.Ordinal); var used = new HashSet<string>(StringComparer.Ordinal);
            var parties = new HashSet<string>(StringComparer.Ordinal);
            foreach (var fort in Forts) foreach (var definition in fort.SupplyRoutes)
            {
                if (!Region.TryGetSite(definition.Source, out _) || !Region.TryGetSite(definition.Destination, out _)) continue;
                if (!ids.Add(definition.Id) || FindFort(definition.Destination)?.Economy == null || fort.Economy == null)
                    throw new ArgumentException("Supply routes need unique IDs and regional depots: " + definition.Id);
                SavedFortSupplyRoute record = null;
                if (saved != null)
                {
                    foreach (var row in saved) if (row != null && row.route == definition.Id)
                    { if (!used.Add(row.route)) throw new ArgumentException("Duplicate supply route state."); record = row; }
                    if (record == null) continue; // Old saves retain the routes they actually owned.
                }
                if (!string.IsNullOrEmpty(record?.party) && !parties.Add(record.party)) throw new ArgumentException("Supply party is owned by two routes.");
                supplyRoutes.Add(new FortSupplyRoute(definition, Region, travel.Parties, supplyTransport, record));
            }
            if (saved != null && used.Count != saved.Length) throw new ArgumentException("Unknown saved supply route.");
        }
        private void AdvanceSupply(double seconds)
        {
            HexCoord? blockade = Mode == ExpeditionMode.Travel && Phase == ExpeditionPhase.Waiting && ReadJourney(out var player) &&
                !player.IsCaptive && !player.Held && player.Members.Count > 0 ? player.Cell : null;
            foreach (var route in supplyRoutes)
                route.Advance(seconds, IsCaptured(route.Definition.Source) || IsCaptured(route.Definition.Destination), blockade);
        }
        private SavedFortSupplyRoute[] CaptureSupply()
        { var result = new SavedFortSupplyRoute[supplyRoutes.Count]; for (int i=0;i<result.Length;i++) result[i]=supplyRoutes[i].Capture(); return result; }
    }
}
