using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Production
{
    public interface IQueuedProductionRecipe : IProductionRecipe
    {
        string Key { get; }
        string Product { get; }
    }

    // A station owns ordered requests and their independently reserved unfinished batches.
    public sealed class ProductionQueue<TRecipe> where TRecipe : class, IQueuedProductionRecipe
    {
        private sealed class Entry
        {
            internal long Id;
            internal TRecipe Recipe;
            internal ProductionOrder Order;
            internal int Completed;
            internal double Progress;
            internal int Priority;
            internal string AssignedWorker;
        }
        private readonly List<Entry> orders = new();
        private long nextId;
        public long LastId => nextId;
        private IReadOnlyList<ProductionQueueEntry> published, publishedWorkpieces;
        private int nextPriority;
        private bool selected = true;
        public void Deselect() { selected=false;published=publishedWorkpieces=null; }
        public long CurrentId => Head?.Id ?? 0;
        private Entry Head => orders.Count == 0 ? null : orders[0];
        public TRecipe CurrentRecipe => Head?.Recipe;
        public int Completed => Head?.Completed ?? 0;
        public double Progress => Head?.Progress ?? 0;
        public int InProgress => Head?.Order.InProgress ?? 0;
        public bool InputsExpired => selected && (Head?.Order.InputsExpired ?? false);

        public static bool AcceptsTarget(TRecipe recipe, int target) =>
            recipe != null && recipe.UnitsPerBatch > 0 && target > 0 && target % recipe.UnitsPerBatch == 0;
        public bool TryEnqueue(TRecipe recipe, int target)
        {
            if (!AcceptsTarget(recipe, target)) return false;
            orders.Add(new Entry { Id = ++nextId, Recipe = recipe, Order = new ProductionOrder(target), Priority = nextPriority++ });
            published = publishedWorkpieces = null;
            return true;
        }
        public bool TryStart(StockExchange stock, string owner)
        {
            if (Head == null || !Head.Order.TryStart(Completed, new ProductionBatchInputs(CurrentRecipe, stock), owner + "/order/" + Head.Id)) return false;
            published = publishedWorkpieces = null;
            return true;
        }
        public void AdvanceWork(double fraction)
        {
            if (InProgress == 0 || !double.IsFinite(fraction) || fraction < 0 || Progress + fraction >= 1)
                throw new ArgumentException("Invalid work on a reserved production batch.");
            Head.Progress += fraction;
            // Active progress is read directly. Stored workpieces change only on queue commands.
        }
        public double ReadProgress(int index) => orders[index].Progress;
        public void FinishBatch()
        {
            var entry = Head ?? throw new InvalidOperationException("No active production order.");
            int units = entry.Order.InProgress;
            entry.Order.Finish();
            entry.Completed += units;
            entry.Progress = 0;
            if (entry.Completed == entry.Order.Target) { orders.RemoveAt(0);NormalizePriorities(); }
            published = publishedWorkpieces = null;
        }
        public void StopBatch()
        {
            if (InProgress > 0) Head.Order.Cancel();
            if (Head != null) Head.Progress = 0;
            published = publishedWorkpieces = null;
        }
        public void StopAllBatches()
        {
            foreach (var entry in orders)
            {
                if (entry.Order.InProgress > 0) entry.Order.Cancel();
                entry.Progress = 0;
            }
            published = publishedWorkpieces = null;
        }
        public bool ReleaseExpiredStoredBatches()
        {
            bool changed = false;
            for (int i = selected ? 1 : 0; i < orders.Count; i++)
                if (orders[i].Order.InputsExpired)
                { orders[i].Order.Cancel(); orders[i].Progress = 0; changed = true; }
            if (changed) published = publishedWorkpieces = null;
            return changed;
        }
        private int IndexOf(long id)
        {
            for(int i=0;i<orders.Count;i++)if(orders[i].Id==id)return i;
            return -1;
        }
        public bool CancelOrder() => Head != null && CancelOrder(Head.Id);
        public bool CancelOrder(long id)
        {
            int index = IndexOf(id);
            if (index < 0) return false;
            if (orders[index].Order.InProgress > 0) orders[index].Order.Cancel();
            orders.RemoveAt(index); NormalizePriorities();
            published = publishedWorkpieces = null;
            return true;
        }
        public bool Select(long id)
        {
            int index = IndexOf(id);
            if (index < 0) return false;
            if (index == 0) { selected=true;published=publishedWorkpieces=null;return true; }
            var entry = orders[index]; orders.RemoveAt(index); orders.Insert(0, entry); selected=true;
            published = publishedWorkpieces = null;
            return true;
        }
        private void NormalizePriorities()
        {
            var sorted=new List<Entry>(orders);sorted.Sort((a,b)=>a.Priority.CompareTo(b.Priority));
            for(int i=0;i<sorted.Count;i++)sorted[i].Priority=i;
            nextPriority=sorted.Count;
        }
        public bool MoveBefore(long id, long beforeId)
        {
            int index = IndexOf(id);
            if(index < 0 || beforeId != 0 && IndexOf(beforeId) < 0) return false;
            if(id == beforeId) return true;
            var sorted = new List<Entry>(orders); sorted.Sort((a,b) => a.Priority.CompareTo(b.Priority));
            var entry = orders[index]; sorted.Remove(entry);
            int target = beforeId == 0 ? sorted.Count : sorted.FindIndex(row => row.Id == beforeId);
            sorted.Insert(target,entry);
            for(int i=0;i<sorted.Count;i++) sorted[i].Priority=i;
            nextPriority=sorted.Count; published=publishedWorkpieces=null; return true;
        }
        public bool AssignWorker(long id, string worker)
        {
            int index=IndexOf(id);
            if(index<0 || worker!=null && string.IsNullOrWhiteSpace(worker))return false;
            orders[index].AssignedWorker=worker; published=publishedWorkpieces=null; return true;
        }
        public bool AllowsWorker(long id,string worker)
        { int index=IndexOf(id);return index>=0 && (orders[index].AssignedWorker==null || orders[index].AssignedWorker==worker); }
        public bool IsHigherPriority(long id,long current)
        { int index=IndexOf(id),active=IndexOf(current);return index>=0 && (active<0 || orders[index].Priority<orders[active].Priority); }
        public bool HasHigherPriority
        { get { if(Head!=null)foreach(var entry in orders)if(entry.Priority<Head.Priority)return true;return false; } }
        public long FindReady(Func<TRecipe, bool> canStart, string worker=null, bool ignoreWorker=true)
        {
            Entry best=null;
            foreach (var entry in orders)
                if ((ignoreWorker || entry.AssignedWorker==null || entry.AssignedWorker==worker) &&
                    (best==null || entry.Priority<best.Priority) &&
                    (entry.Order.InProgress > 0 && !entry.Order.InputsExpired || canStart(entry.Recipe))) best=entry;
            return best?.Id ?? 0;
        }
        public void RestoreSettings(int index,int priority,string worker)
        {
            if(priority<0 || priority>=orders.Count || worker!=null && string.IsNullOrWhiteSpace(worker))
                throw new ArgumentException("Invalid saved production priority or worker.");
            orders[index].Priority=priority;orders[index].AssignedWorker=worker;published=publishedWorkpieces=null;
        }
        public void RestoreIdentities(IReadOnlyList<long> ids, long lastId)
        {
            if (ids == null || ids.Count != orders.Count || lastId < 0 || lastId == long.MaxValue)
                throw new ArgumentException("Invalid saved production identities.");
            var unique = new HashSet<long>();
            foreach (long id in ids)
                if (id <= 0 || id > lastId || !unique.Add(id)) throw new ArgumentException("Invalid saved production identity.");
            for (int i = 0; i < ids.Count; i++) orders[i].Id = ids[i];
            nextId = lastId; published = publishedWorkpieces = null;
        }
        public static ProductionQueue<TRecipe> Restore(IEnumerable<(TRecipe recipe, int target)> entries, int completed)
        {
            var queue = new ProductionQueue<TRecipe>();
            foreach (var (recipe, target) in entries)
                if (!queue.TryEnqueue(recipe, target)) throw new ArgumentException("Invalid saved production order.");
            if (queue.Head == null)
            { if (completed != 0) throw new ArgumentException("Completed quantity without an order."); }
            else queue.RestoreOrder(0, completed);
            return queue;
        }
        public void RestoreOrder(int index, int completed)
        {
            var entry = orders[index];
            if (entry.Order.InProgress > 0 || completed < 0 || completed >= entry.Order.Target || completed % entry.Recipe.UnitsPerBatch != 0)
                throw new ArgumentException("Invalid completed production quantity.");
            entry.Completed = completed; published = publishedWorkpieces = null;
        }
        public bool RestoreBatch(int index, StockExchange stock, string owner, double progress)
        {
            var entry = orders[index];
            if (!double.IsFinite(progress) || progress < 0 || progress >= 1) throw new ArgumentException("Invalid saved workpiece progress.");
            if (!entry.Order.TryStart(entry.Completed, new ProductionBatchInputs(entry.Recipe, stock), owner + "/order/" + entry.Id)) return false;
            entry.Progress = progress; published = publishedWorkpieces = null; return true;
        }
        public ProductionOrderView Read(TRecipe defaultRecipe, bool requiresResident) =>
            new ProductionOrderView(CurrentRecipe ?? defaultRecipe, requiresResident, Head?.Order, Completed, orders.Count, false);
        public IReadOnlyList<ProductionQueueEntry> ReadWorkpieces()
        {
            if (orders.Count == 0) return Array.Empty<ProductionQueueEntry>();
            if (publishedWorkpieces != null) return publishedWorkpieces;
            var entries = new ProductionQueueEntry[orders.Count];
            for (int i = 0; i < orders.Count; i++)
            {
                var entry = orders[i];
                entries[i] = new ProductionQueueEntry(entry.Id, entry.Recipe, entry.Order.Target, entry.Completed,
                    entry.Order.InProgress, i==0 && selected ? 0 : entry.Progress,i==0 && selected,entry.Priority,entry.AssignedWorker);
            }
            return publishedWorkpieces = Array.AsReadOnly(entries);
        }
        public IReadOnlyList<ProductionQueueEntry> ReadQueue()
        {
            if(published!=null)return published;
            var entries=new List<ProductionQueueEntry>(ReadWorkpieces());
            entries.Sort((a,b)=>a.Priority.CompareTo(b.Priority));
            return published=entries.AsReadOnly();
        }
    }
}
