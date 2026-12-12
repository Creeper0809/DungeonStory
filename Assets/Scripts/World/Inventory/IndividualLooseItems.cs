using System;
using System.Globalization;

namespace DungeonStory.World.Inventory
{
    public sealed partial class ItemInstances
    {
        private static string LooseKey(string site, int x, int y) => "loose:" + Uri.EscapeDataString(site) + ":" + x.ToString(CultureInfo.InvariantCulture) + ":" + y.ToString(CultureInfo.InvariantCulture);
        public static bool TryReadLooseLocation(string container, out string site, out int x, out int y)
        {
            site = null; x = y = 0;
            if (container == null || !container.StartsWith("loose:", StringComparison.Ordinal)) return false;
            var parts = container.Split(':');
            if (parts.Length != 4 || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out x) || !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out y)) return false;
            site = Uri.UnescapeDataString(parts[1]); return !string.IsNullOrWhiteSpace(site) && container == LooseKey(site, x, y);
        }
        internal bool Drop(string id, long claim, string site, int x, int y, bool releaseHaul = false)
        {
            if (string.IsNullOrWhiteSpace(site) || !entries.TryGetValue(id, out var e) || e.Claim != claim || e.Destination != null || e.Committing) return false;
            string key = LooseKey(site, x, y);
            if (!containers.ContainsKey(key))
            {
                var stock = new StockInventory(int.MaxValue, requiresIdentity: individual);
                bindLooseStorage?.Invoke(stock, site, x, y); RegisterContainer(key, stock);
            }
            return Transfer(id, claim, key, 1, releaseHaul);
        }
        // Uses the same counted stock and outgoing reservation owner as meals and work supplies.
        public long ReadContentsRevision(string container)=>container!=null&&containers.TryGetValue(container,out var stock)?stock.Revision:-1;

        public int AvailableContents(string container, string item) =>
            container != null && !string.IsNullOrWhiteSpace(item) && containers.TryGetValue(container, out var stock) ? stock.Available(item) : 0;

        public bool TryReserveContents(string container, string owner, string item, int maximum, out StockReservation reservation, out int units)
        {
            reservation = default; units = 0;
            if (container == null || maximum <= 0 || !containers.TryGetValue(container, out var stock)) return false;
            units = Math.Min(maximum, stock.Available(item));
            return units > 0 && stock.TryReserve(owner, item, units, out reservation);
        }
        public bool TryReturnContents(string container, string item, int units) => container != null && containers.TryGetValue(container, out var stock) && stock.TryAdd(item, units);
    }
}
