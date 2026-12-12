using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Fire
{
    // Registration belongs to the place assembly. Public consumers receive one capability each.
    public sealed class FireSimulation
    {
        private sealed class Site
        {
            internal readonly string Id;
            internal readonly CellCoord Cell;
            internal readonly FireMaterialDefinition Material;
            internal double Fuel, Intensity, Exposure, PendingExposure;
            internal long Generation;
            internal int ActiveIndex = -1;
            internal Site(string id, CellCoord cell, FireMaterialDefinition material)
            { Id = id; Cell = cell; Material = material; Fuel = material.Fuel; }
            internal FireView View => new(Id, Cell, Fuel, Intensity, Generation);
        }

        private readonly struct Emission
        {
            internal readonly CellCoord Cell;
            internal readonly string Id;
            internal readonly string GasChannel;
            internal readonly double Burned;
            internal readonly float Heat, Smoke;
            internal Emission(Site site, double burned)
            { Id = site.Id; GasChannel = site.Material.GasChannel; Burned = burned; Cell = site.Cell; Heat = (float)(site.Material.HeatPerFuel * burned); Smoke = (float)(site.Material.SmokePerFuel * burned); }
        }

        private sealed class QueryAccess : IFireQuery
        {
            private readonly FireSimulation owner;
            internal QueryAccess(FireSimulation owner) => this.owner = owner;
            public long Revision => owner.revision;
            public long ExposureRevision => owner.exposureRevision;
            public int Count => owner.sites.Count;
            public int BurningCount => owner.active.Count;
            public FireView ReadAt(int index) => owner.sites[index].View;
            public FireView ReadBurningAt(int index) => owner.active[index].View;
            public bool TryRead(string id, out FireView value)
            {
                value = default;
                if (id == null || !owner.byId.TryGetValue(id, out var site)) return false;
                value = site.View; return true;
            }
            public bool TryReadExposure(CellCoord cell, out FireExposure exposure)
            {
                exposure = default;
                if (!owner.byCell.TryGetValue(cell, out var occupants)) return false;
                double damagePerSecond = 0, burningSeconds = 0;
                bool burning = false;
                for (int i = 0; i < occupants.Count; i++)
                {
                    var site = occupants[i];
                    if (site.ActiveIndex < 0) continue;
                    burning = true;
                    damagePerSecond = Math.Max(damagePerSecond, site.Material.ContactDamagePerSecond * site.Intensity);
                    burningSeconds = Math.Max(burningSeconds, site.Material.BurningSeconds);
                }
                if (!burning) return false;
                exposure = new FireExposure(damagePerSecond, burningSeconds);
                return true;
            }
        }

        private sealed class IgnitionAccess : IFireIgnition
        {
            private readonly FireSimulation owner;
            internal IgnitionAccess(FireSimulation owner) => this.owner = owner;
            public bool TryExpose(string id, double dose) => owner.TryExpose(id, dose);
            public bool CanExposeAt(CellCoord cell, double dose) => owner.CanExposeAt(cell, dose);
            public bool TryExposeAt(CellCoord cell, double dose) => owner.TryExposeAt(cell, dose);
        }

        private sealed class ResponseAccess : IFireResponse
        {
            private readonly FireSimulation owner;
            internal ResponseAccess(FireSimulation owner) => this.owner = owner;
            public bool TrySuppress(string id, long generation, double units) => owner.TrySuppress(id, generation, units);
        }

        private readonly Func<CellCoord, CellCoord, bool> canSpread;
        private readonly Action<CellCoord, float, string, float> emit;
        private readonly Action<string, double> burnedFuel;
        private readonly Dictionary<string, Site> byId = new(StringComparer.Ordinal);
        private readonly Dictionary<CellCoord, List<Site>> byCell = new();
        private readonly List<Site> sites = new(), active = new(), step = new(), exposed = new();
        private readonly List<Emission> emissions = new();
        private long revision, exposureRevision;
        private bool advancing;
        public IFireQuery Query { get; }
        public IFireIgnition Ignition { get; }
        public IFireResponse Response { get; }

        public FireSimulation(Func<CellCoord, CellCoord, bool> canSpread, Action<CellCoord, float, string, float> emit, Action<string, double> burnedFuel = null)
        {
            this.canSpread = canSpread ?? throw new ArgumentNullException(nameof(canSpread));
            this.emit = emit ?? throw new ArgumentNullException(nameof(emit));
            this.burnedFuel = burnedFuel;
            Query = new QueryAccess(this); Ignition = new IgnitionAccess(this); Response = new ResponseAccess(this);
        }

        public bool Register(string id, CellCoord cell, FireMaterialDefinition material)
        {
            RequireIdle();
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Missing fire target ID.", nameof(id));
            if (material == null) throw new ArgumentNullException(nameof(material));
            if (byId.ContainsKey(id)) return false;
            var site = new Site(id, cell, material);
            byId.Add(id, site); sites.Add(site);
            if (!byCell.TryGetValue(cell, out var occupants)) byCell.Add(cell, occupants = new List<Site>());
            occupants.Add(site); revision++;
            return true;
        }

        public bool Remove(string id)
        {
            RequireIdle();
            if (id == null || !byId.TryGetValue(id, out var site)) return false;
            Deactivate(site);
            byId.Remove(id); sites.Remove(site);
            var occupants = byCell[site.Cell]; occupants.Remove(site);
            if (occupants.Count == 0) byCell.Remove(site.Cell);
            revision++; return true;
        }

        private bool TryExpose(string id, double dose)
        {
            RequireIdle();
            if (id == null || !double.IsFinite(dose) || dose <= 0 || !byId.TryGetValue(id, out var site) ||
                !CanReceiveExposure(site)) return false;
            Expose(site, dose);
            return true;
        }

        private static bool CanReceiveExposure(Site site) => site.Fuel > 0 && (site.Generation != long.MaxValue || site.Intensity > 0);
        private bool CanExposeAt(CellCoord cell, double dose)
        {
            if (advancing || !double.IsFinite(dose) || dose <= 0 || !byCell.TryGetValue(cell, out var occupants)) return false;
            foreach (var site in occupants) if (CanReceiveExposure(site)) return true;
            return false;
        }
        private bool TryExposeAt(CellCoord cell, double dose)
        {
            RequireIdle();
            if (!CanExposeAt(cell, dose)) return false;
            foreach (var site in byCell[cell]) if (CanReceiveExposure(site)) Expose(site, dose);
            return true;
        }

        private void Expose(Site site, double dose)
        {
            if (site.Intensity > 0 || site.Fuel <= 0 || site.Generation == long.MaxValue) return;
            site.Exposure = Math.Min(site.Material.IgnitionDose, site.Exposure + dose);
            if (site.Exposure >= site.Material.IgnitionDose)
            {
                site.Intensity = 1; site.Generation++;
                Activate(site);
            }
            revision++;
        }

        private bool TrySuppress(string id, long generation, double units)
        {
            RequireIdle();
            if (id == null || !double.IsFinite(units) || units <= 0 || !byId.TryGetValue(id, out var site) ||
                site.Intensity <= 0 || site.Generation != generation) return false;
            double intensity = Math.Max(0, site.Intensity - units * site.Material.SuppressionPerUnit);
            if (intensity == site.Intensity) return false;
            site.Intensity = intensity;
            if (site.Intensity == 0) { site.Exposure = 0; Deactivate(site); }
            else exposureRevision++;
            revision++; return true;
        }

        public void Advance(double seconds)
        {
            RequireIdle();
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (seconds == 0 || active.Count == 0) return;
            advancing = true;
            try
            {
                step.AddRange(active);
                foreach (var site in step)
                {
                    double burned = Math.Min(site.Fuel, site.Material.BurnPerSecond * site.Intensity * seconds);
                    if (burned == 0) continue;
                    site.Fuel -= burned;
                    emissions.Add(new Emission(site, burned));
                    Spread(site.Cell, -1, 0, burned); Spread(site.Cell, 1, 0, burned);
                    Spread(site.Cell, 0, -1, burned); Spread(site.Cell, 0, 1, burned);
                    if (site.Fuel == 0) { site.Intensity = 0; site.Exposure = 0; Deactivate(site); }
                    revision++;
                }
                // Ignition after all original burners have advanced prevents same-step cascades.
                foreach (var target in exposed) Expose(target, target.PendingExposure);
                foreach (var emission in emissions)
                {
                    emit(emission.Cell, emission.Heat, emission.GasChannel, emission.Smoke);
                    burnedFuel?.Invoke(emission.Id, emission.Burned);
                }
            }
            finally
            {
                foreach (var target in exposed) target.PendingExposure = 0;
                step.Clear(); exposed.Clear(); emissions.Clear(); advancing = false;
            }
        }

        private void Spread(CellCoord origin, int dx, int dy, double dose)
        {
            long x = (long)origin.X + dx, y = (long)origin.Y + dy;
            if (x < int.MinValue || x > int.MaxValue || y < int.MinValue || y > int.MaxValue) return;
            var cell = new CellCoord((int)x, (int)y);
            if (!byCell.TryGetValue(cell, out var occupants) || !canSpread(origin, cell)) return;
            foreach (var target in occupants)
            {
                if (target.Fuel <= 0 || target.Intensity > 0 || target.Generation == long.MaxValue) continue;
                if (target.PendingExposure == 0) exposed.Add(target);
                target.PendingExposure = Math.Min(target.Material.IgnitionDose, target.PendingExposure + dose);
            }
        }

        private void Activate(Site site)
        {
            if (site.ActiveIndex >= 0) return;
            site.ActiveIndex = active.Count; active.Add(site);
            exposureRevision++;
        }

        private void Deactivate(Site site)
        {
            int index = site.ActiveIndex;
            if (index < 0) return;
            int last = active.Count - 1;
            var moved = active[last]; active[index] = moved; moved.ActiveIndex = index;
            active.RemoveAt(last); site.ActiveIndex = -1;
            exposureRevision++;
        }

        public SavedFire[] Capture()
        {
            RequireIdle();
            var saved = new SavedFire[sites.Count];
            for (int i = 0; i < saved.Length; i++)
            {
                var site = sites[i];
                saved[i] = new SavedFire { id = site.Id, fuel = site.Fuel, intensity = site.Intensity,
                    generation = site.Generation, exposure = site.Exposure };
            }
            return saved;
        }

        public void Restore(SavedFire[] saved)
        {
            RequireIdle();
            if (saved == null || saved.Length != sites.Count) throw new ArgumentException("Fire targets do not match registration.", nameof(saved));
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in saved)
            {
                if (row == null || row.id == null || !seen.Add(row.id) || !byId.TryGetValue(row.id, out var site) || !Valid(row, site.Material))
                    throw new ArgumentException("Invalid saved fire target: " + row?.id, nameof(saved));
            }
            active.Clear();
            foreach (var row in saved)
            {
                var site = byId[row.id];
                site.Fuel = row.fuel; site.Intensity = row.intensity; site.Generation = row.generation;
                site.Exposure = row.exposure; site.ActiveIndex = -1;
                if (site.Intensity > 0) Activate(site);
            }
            revision++; exposureRevision++;
        }

        private static bool Valid(SavedFire row, FireMaterialDefinition material)
        {
            if (!double.IsFinite(row.fuel) || row.fuel < 0 || row.fuel > material.Fuel ||
                !double.IsFinite(row.intensity) || row.intensity < 0 || row.intensity > 1 ||
                !double.IsFinite(row.exposure) || row.exposure < 0 || row.exposure > material.IgnitionDose || row.generation < 0) return false;
            if (row.generation == 0 && row.fuel != material.Fuel) return false;
            if (row.fuel == 0) return row.intensity == 0 && row.exposure == 0;
            return row.intensity > 0 ? row.generation > 0 && row.exposure == material.IgnitionDose : row.exposure < material.IgnitionDose;
        }

        private void RequireIdle()
        {
            if (advancing) throw new InvalidOperationException("Cannot mutate or save fire state during Advance callbacks.");
        }
    }
}
