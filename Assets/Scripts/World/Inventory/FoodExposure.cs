using System;
using System.Collections.Generic;

namespace DungeonStory.World.Inventory
{
    public readonly struct FoodExposure
    {
        public string Pathogen { get; }
        public double DosePerUnit { get; }
        public FoodExposure(string pathogen, double dosePerUnit)
        {
            if (string.IsNullOrWhiteSpace(pathogen) || !double.IsFinite(dosePerUnit) || dosePerUnit <= 0)
                throw new ArgumentException("Food exposure needs a pathogen and a finite positive dose.");
            Pathogen = pathogen; DosePerUnit = dosePerUnit;
        }
    }
    public readonly struct FoodExposureDose
    {
        public string Pathogen { get; }
        public double Dose { get; }
        internal FoodExposureDose(string pathogen, double dose) { Pathogen = pathogen; Dose = dose; }
    }
    [Serializable] public sealed class SavedFoodExposure
    {
        public string pathogen;
        public double dosePerUnit;
    }
    internal static class FoodExposureValues
    {
        internal static bool TryCopy(IReadOnlyList<FoodExposure> values, out FoodExposure[] copy)
        {
            copy = Array.Empty<FoodExposure>();
            if (values == null || values.Count == 0) return true;
            var staged = new FoodExposure[values.Count]; var names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < values.Count; i++)
            {
                var value = values[i];
                if (string.IsNullOrWhiteSpace(value.Pathogen) || !double.IsFinite(value.DosePerUnit) || value.DosePerUnit <= 0 || !names.Add(value.Pathogen)) return false;
                staged[i] = value;
            }
            Array.Sort(staged, (a,b) => StringComparer.Ordinal.Compare(a.Pathogen,b.Pathogen)); copy = staged; return true;
        }
        internal static FoodExposure[] Restore(SavedFoodExposure[] values)
        {
            if (values == null || values.Length == 0) return Array.Empty<FoodExposure>();
            var staged = new FoodExposure[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                var value = values[i] ?? throw new ArgumentException("Missing saved food exposure.");
                staged[i] = new FoodExposure(value.pathogen,value.dosePerUnit);
            }
            if (!TryCopy(staged,out var copy)) throw new ArgumentException("Duplicate or invalid saved food exposure.");
            return copy;
        }
        internal static SavedFoodExposure[] Save(IReadOnlyList<FoodExposure> values)
        {
            var result = new SavedFoodExposure[values.Count];
            for (int i=0;i<result.Length;i++) result[i] = new SavedFoodExposure { pathogen=values[i].Pathogen,dosePerUnit=values[i].DosePerUnit };
            return result;
        }
        internal static bool Same(FoodExposure[] a,FoodExposure[] b)
        {
            if (a.Length!=b.Length) return false;
            for(int i=0;i<a.Length;i++) if(a[i].Pathogen!=b[i].Pathogen || a[i].DosePerUnit!=b[i].DosePerUnit) return false;
            return true;
        }
        internal static bool TryAdd(FoodExposure[] original,FoodExposure[] added,out FoodExposure[] result)
        {
            var values=new SortedDictionary<string,double>(StringComparer.Ordinal);
            foreach(var value in original) values.Add(value.Pathogen,value.DosePerUnit);
            foreach(var value in added)
            {
                values.TryGetValue(value.Pathogen,out double prior); double next=prior+value.DosePerUnit;
                if(!double.IsFinite(next)){result=null;return false;} values[value.Pathogen]=next;
            }
            result=new FoodExposure[values.Count];int i=0;
            foreach(var pair in values) result[i++]=new FoodExposure(pair.Key,pair.Value);
            return true;
        }
    }
    public sealed partial class StockInventory
    {
        public bool TracksFood(string item) => IsPerishable(item);
        // Newest means descending lot ID, including IDs allocated by a physical split.
        public bool TryMarkFoodExposure(string item,int newestUnits,FoodExposure[] exposures)
        {
            if(retired || string.IsNullOrWhiteSpace(item) || newestUnits<=0 || !IsPerishable(item) || perishables==null ||
                !FoodExposureValues.TryCopy(exposures,out var values) || !perishables.TryMarkFoodExposure(item,newestUnits,values)) return false;
            if(values.Length>0) NotifyContentsChanged();
            return true;
        }
        internal IReadOnlyList<FoodExposure> ReadLotFoodExposures(int index) => perishables.ReadFoodExposures(index);
        internal IReadOnlyList<FoodExposureDose> ReadFoodExposures(OutgoingStockLedger.Ticket ticket) =>
            ReservationState(ticket)==StockReservationState.Held && perishables!=null ? perishables.ReadFoodExposures(ticket) : Array.Empty<FoodExposureDose>();
    }
    public readonly partial struct StockReservation
    {
        public IReadOnlyList<FoodExposureDose> ReadFoodExposures() => stock?.ReadFoodExposures(ticket) ?? Array.Empty<FoodExposureDose>();
    }
}
