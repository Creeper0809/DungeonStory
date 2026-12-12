using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Expeditions
{
    public sealed class FortEntrance
    {
        public string Id { get; }
        public string Label { get; }
        public CellCoord Cell { get; }
        public CellCoord GuardCell { get; }
        public bool RequiresGate { get; }
        public bool TargetsGate { get; }
        public string GateId { get; }
        internal double GuardStrength { get; }
        internal double StrikeInterval { get; }
        internal double StrikeDamage { get; }

        public FortEntrance(string id, string label, CellCoord cell, CellCoord guardCell, bool requiresGate,
            bool targetsGate, double guardStrength, double strikeInterval, double strikeDamage, string gateId = null)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) ||
                !double.IsFinite(guardStrength) ||
                guardStrength < 0 || !FortDefinition.Positive(strikeInterval) || !FortDefinition.Unit(strikeDamage))
                throw new ArgumentException("Invalid fortress entrance: " + id);
            Id = id; Label = label; TargetsGate = targetsGate; GateId = gateId;
            Cell = cell; GuardCell = guardCell;
            RequiresGate = requiresGate; GuardStrength = guardStrength;
            StrikeInterval = strikeInterval; StrikeDamage = strikeDamage;
        }
    }

    public sealed class FortDefinition
    {
        public string Id { get; }
        public string Label { get; }
        public double MapX { get; }
        public double MapY { get; }
        public double TravelSeconds { get; }
        public FortLayout Layout { get; }
        public CellCoord DiningCell { get; }
        public IReadOnlyList<FortGuardPost> GuardPosts { get; }
        public IReadOnlyList<GarrisonUnitDefinition> GarrisonUnits { get; }
        public string GuardSpecies { get; }
        public string OwnerFaction { get; }
        public FortRecruitmentDefinition Recruitment { get; }
        public IReadOnlyList<FortRecruitmentDefinition> Recruitments { get; }
        public FortEconomyDefinition Economy { get; }
        public IReadOnlyList<FortSupplyRouteDefinition> SupplyRoutes { get; }
        public IReadOnlyList<FortContainerDefinition> Containers { get; }
        public string RationItem { get; }
        internal int InitialRations { get; }
        public IReadOnlyList<FortEntrance> Entrances { get; }
        internal double GateWork { get; }
        internal double CaptureWork { get; }
        internal static bool Unit(double v) => v >= 0 && v <= 1;
        internal static bool Positive(double v) => double.IsFinite(v) && v > 0;

        public FortDefinition(string id, string label, double mapX, double mapY, double travelSeconds,
            double gateWork, double captureWork, FortLayout layout, CellCoord diningCell, string rationItem, int initialRations, FortGuardPost[] guardPosts = null, GarrisonUnitDefinition[] garrisonUnits = null, FortRecruitmentDefinition recruitment = null, FortRecruitmentDefinition[] additionalRecruitments = null, FortEconomyDefinition economy = null, FortSupplyRouteDefinition[] supplyRoutes = null, FortContainerDefinition[] containers = null, string guardSpecies = null, string ownerFaction = null)
        {
            GuardSpecies = guardSpecies;
            if (ownerFaction != null && string.IsNullOrWhiteSpace(ownerFaction)) throw new ArgumentException("Invalid fortress owner faction.");
            OwnerFaction = ownerFaction;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || !Unit(mapX) || !Unit(mapY) ||
                !Positive(travelSeconds) || layout == null || !double.IsFinite(gateWork) || gateWork < 0 ||
                layout.Gates.Count > 0 && !Positive(gateWork) || !Positive(captureWork) ||
                !layout.IsFloor(diningCell) || string.IsNullOrWhiteSpace(rationItem) || initialRations < 0)
                throw new ArgumentException("Invalid fortress: " + id);
            bool open = false;
            var operable = new HashSet<string>(StringComparer.Ordinal);
            var required = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in layout.Entrances)
            {
                open |= !entry.RequiresGate;
                if (!entry.RequiresGate && entry.TargetsGate) operable.Add(layout.GateFor(entry).Id);
                if (entry.RequiresGate) required.Add(layout.GateFor(entry).Id);
                if (entry.GuardStrength > 0 && !layout.CanReachWithGateClosed(entry.GuardCell, diningCell))
                    throw new ArgumentException($"Dining cell {diningCell} is unreachable from {entry.Id} in {id}.");
            }
            if (!open || !required.IsSubsetOf(operable)) throw new ArgumentException("No open approach to fortress or gate mechanism: " + id);
            var routes = supplyRoutes == null ? Array.Empty<FortSupplyRouteDefinition>() : (FortSupplyRouteDefinition[])supplyRoutes.Clone();
            foreach(var route in routes) if(route == null || route.Source != id) throw new ArgumentException("Supply source must own its route.");
            SupplyRoutes = Array.AsReadOnly(routes);
            var stores = containers == null ? Array.Empty<FortContainerDefinition>() : (FortContainerDefinition[])containers.Clone();
            var storeIds = new HashSet<string>(StringComparer.Ordinal);
            var storeCells = new HashSet<CellCoord>();
            foreach (var store in stores)
                if (store == null || !storeIds.Add(store.Id) || !storeCells.Add(store.Cell) || !layout.IsFloor(store.Cell))
                    throw new ArgumentException("Invalid fortress container placement: " + id);
            Containers = Array.AsReadOnly(stores);
            Id = id; Label = label; MapX = mapX; MapY = mapY; TravelSeconds = travelSeconds;
            Layout = layout;
            DiningCell = diningCell; RationItem = rationItem; InitialRations = initialRations;
            GateWork = gateWork; CaptureWork = captureWork;
            Entrances = layout.Entrances;
            var posts = guardPosts == null ? Array.Empty<FortGuardPost>() : (FortGuardPost[])guardPosts.Clone();
            var postIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var post in posts)
            {
                FortEntrance owner = null;
                if (post != null) foreach (var entry in Entrances) if (entry.Id == post.EntryId) owner = entry;
                if (owner == null || owner.GuardStrength <= 0 || !postIds.Add(post.EntryId)) throw new ArgumentException("Unknown, unstaffed or repeated guard post.");
                var previous = owner.GuardCell;
                foreach (var cell in post.Patrol)
                {
                    if (!layout.IsFloor(cell) || !layout.CanReachWithGateClosed(previous, cell)) throw new ArgumentException("Unreachable guard patrol: " + post.EntryId);
                    previous = cell;
                }
                if (post.RestCell.HasValue && (!layout.IsFloor(post.RestCell.Value) || !layout.CanReachWithGateClosed(owner.GuardCell, post.RestCell.Value)))
                    throw new ArgumentException("Unreachable guard bed: " + post.EntryId);
            }
            GuardPosts = Array.AsReadOnly(posts);
            var units=garrisonUnits==null?Array.Empty<GarrisonUnitDefinition>():(GarrisonUnitDefinition[])garrisonUnits.Clone();
            var unitIds=new HashSet<string>(StringComparer.Ordinal);
            foreach(var unit in units)
            {
                if(unit==null||!unitIds.Add(unit.Id))throw new ArgumentException("Duplicate garrison unit.");
                bool found=false;foreach(var entry in Entrances)if(entry.Id==unit.PostEntryId&&entry.GuardStrength>0)found=true;
                if(!found)throw new ArgumentException("Unknown garrison post: "+unit.PostEntryId);
            }
            GarrisonUnits=Array.AsReadOnly(units);
            var programs = new List<FortRecruitmentDefinition>();
            if (recruitment != null) programs.Add(recruitment);
            if (additionalRecruitments != null) programs.AddRange(additionalRecruitments);
            var programIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var program in programs)
            {
                if (program == null || !programIds.Add(program.Id)) throw new ArgumentException("Duplicate recruitment program: " + id);
                bool found = false;
                foreach (var entry in Entrances) if (entry.Id == program.PostEntryId && entry.GuardStrength > 0) found = true;
                if (!found) throw new ArgumentException("Recruitment refers to an unstaffed or missing fortress post: " + id);
            }
            foreach (var unit in units) if (unit.Recruitment != null && !programIds.Contains(unit.Recruitment))
                throw new ArgumentException("Unknown garrison recruitment program: " + unit.Recruitment);
            if (economy != null) foreach (var recipe in economy.Production)
                if (recipe.Recruitment != null && !programIds.Contains(recipe.Recruitment)) throw new ArgumentException("Unknown manpower production target: " + recipe.Recruitment);
            Recruitments = programs.AsReadOnly(); Economy = economy;
            Recruitment = programs.Count > 0 ? programs[0] : null;
        }
    }
}
