using System;
using DungeonStory.World.Construction;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    internal sealed class CustodyAccess : ICustodyAccess
    {
        internal delegate bool FindPrison(string id, out IPrisonPlace prison);

        private readonly FindPrison findPrison;
        private readonly WorkforceSimulation workers;
        internal CustodyAccess(FindPrison findPrison, WorkforceSimulation workers)
        { this.findPrison = findPrison; this.workers = workers; }

        public bool TryGet(string id, out IPrisonPlace prison) => findPrison(id, out prison);

        public bool TryReserveEscort(string id, CellCoord pickup, out ICustodyGuard guard, Predicate<TraversalPolicy> canDeliver)
        {
            bool found = workers.TryReserveEscort(id, pickup, out var worker, canDeliver);
            guard = worker;
            return found;
        }

        public bool TryReserveAvailableEscort(CellCoord pickup, out ICustodyGuard guard, Predicate<string> available, Predicate<TraversalPolicy> canDeliver)
        {
            bool found = workers.TryReserveAvailableEscort(pickup, out var worker, available, canDeliver);
            guard = worker;
            return found;
        }

        public bool TryRestoreEscort(string id, CellCoord? joinedAt, bool allowObsoleteAssignment, out ICustodyGuard guard)
        {
            bool found = workers.TryRestoreEscort(id, joinedAt, allowObsoleteAssignment, out var worker);
            guard = worker;
            return found;
        }
    }
}
