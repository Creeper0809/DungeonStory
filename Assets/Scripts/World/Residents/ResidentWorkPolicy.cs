using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public static class ResidentWorkKinds
    {
        public const int MaximumPriority = 4;
        public const string Construction = "work:construction";
        public const string Hauling = "work:hauling";
        public const string Harvesting = "work:harvesting";
        public const string Hunting = "work:hunt";
        public const string Butchery = "work:butcher";
        public const string Cooking = "work:cooking";
        public const string Checkout = "work:checkout";
        public const string Production = "work:production";
        public const string Research = "work:research";
        public const string Intelligence = "work:intelligence";
        public const string Cultivation = "work:cultivation";
        public const string Firefighting = "work:firefighting";
        internal static IReadOnlyList<ResidentWorkDefinition> BuiltIn { get; } = Array.AsReadOnly(new[]
        {
            new ResidentWorkDefinition(Construction, "건설", 2), new ResidentWorkDefinition(Hauling, "운반", 2),
            new ResidentWorkDefinition(Harvesting, "채취", 2),
            new ResidentWorkDefinition(Hunting, "사냥", 2), new ResidentWorkDefinition(Butchery, "도축", 2),
            new ResidentWorkDefinition(Cooking, "조리", 3),
            new ResidentWorkDefinition(Checkout, "계산", 3), new ResidentWorkDefinition(Production, "생산", 3),
            new ResidentWorkDefinition(Research, "연구", 3), new ResidentWorkDefinition(Intelligence, "탐문", 3),
            new ResidentWorkDefinition(Cultivation, "재배", 3), new ResidentWorkDefinition(Firefighting, "소방", 3)
        });
        // Existing callers may enumerate the original kinds. A world's full list is Residents.WorkDefinitions.
        public static IReadOnlyList<string> Supported { get; } = ReadBuiltInIds();
        private static IReadOnlyList<string> ReadBuiltInIds()
        {
            var ids = new string[BuiltIn.Count];
            for (int i = 0; i < ids.Length; i++) ids[i] = BuiltIn[i].Id;
            return Array.AsReadOnly(ids);
        }
        internal static FieldWork FieldFor(string kind) => kind switch
        {
            Construction => FieldWork.Construction, Hauling => FieldWork.Hauling,
            Harvesting => FieldWork.Harvesting, Hunting => FieldWork.Hunting,
            Butchery => FieldWork.Butchery, _ => FieldWork.None
        };
    }

    [Flags]
    public enum FieldWork
    {
        None = 0, Construction = 1, Hauling = 2, Harvesting = 4, Hunting = 8, Butchery = 16,
        HarvestOrders = Harvesting | Hunting | Butchery,
        All = Construction | Hauling | HarvestOrders
    }

    [Serializable]
    public sealed class SavedWorkPriority
    {
        public string kind;
        public int priority;
    }

    // Indexed once per settings change. Work selection never sorts or allocates a list of jobs.
    internal sealed class ResidentWorkPolicy
    {
        internal const int Levels = ResidentWorkKinds.MaximumPriority;
        private readonly ResidentWorkCatalog catalog;
        private readonly byte[] priorities;
        private readonly FieldWork[] field = new FieldWork[Levels + 1];
        internal ResidentWorkPolicy(ResidentWorkCatalog catalog)
        {
            this.catalog = catalog;
            priorities = new byte[catalog.Count];
            for (int i = 0; i < priorities.Length; i++) priorities[i] = (byte)catalog.At(i).DefaultPriority;
            Index();
        }
        private ResidentWorkPolicy(ResidentWorkCatalog catalog, byte[] priorities)
        {
            this.catalog = catalog;
            this.priorities = priorities;
            Index();
        }
        private void Index()
        {
            Array.Clear(field, 0, field.Length);
            for (int i = 0; i < priorities.Length; i++) field[priorities[i]] |= catalog.FieldAt(i);
        }
        internal FieldWork FieldsAt(int priority) => field[priority];

        internal bool IsHighestAllowed(string kind)
        {
            int selected = Priority(kind);
            if (selected == 0) return false;
            foreach (int rank in priorities)
                if (rank != 0 && rank < selected) return false;
            return true;
        }
        internal int Priority(string kind)
        {
            int i = catalog.IndexOf(kind);
            return i < 0 ? 0 : priorities[i];
        }
        internal bool TryWith(string kind, int priority, out ResidentWorkPolicy next)
        {
            next = this;
            int i = catalog.IndexOf(kind);
            if (i < 0 || priority < 0 || priority > Levels) return false;
            if (priority == priorities[i]) return true;
            var changed = (byte[])priorities.Clone();
            changed[i] = (byte)priority;
            next = new ResidentWorkPolicy(catalog, changed);
            return true;
        }
        internal SavedWorkPriority[] Capture()
        {
            List<SavedWorkPriority> changes = null;
            for (int i = 0; i < priorities.Length; i++)
                if (priorities[i] != catalog.At(i).DefaultPriority)
                    (changes ??= new()).Add(new SavedWorkPriority { kind = catalog.At(i).Id, priority = priorities[i] });
            return changes?.ToArray();
        }
        internal ResidentWorkPolicy Restore(SavedWorkPriority[] rows)
        {
            var result = this;
            if (rows == null || rows.Length == 0) return result;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows)
                if (row == null || !seen.Add(row.kind) || !result.TryWith(row.kind, row.priority, out result))
                    throw new ArgumentException("Invalid saved resident work priority: " + row?.kind);
            return result;
        }
    }
}
