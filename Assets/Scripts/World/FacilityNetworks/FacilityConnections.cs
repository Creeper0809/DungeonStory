using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public sealed class FacilityConnections<TNode> where TNode : FacilityNetworkNode<TNode>
    {
        private readonly Dictionary<CellCoord, List<TNode>> cells = new Dictionary<CellCoord, List<TNode>>();
        private readonly Dictionary<CellCoord, int> reservedPorts = new Dictionary<CellCoord, int>();
        private static readonly int[] Dx = { 1, 0, -1, 0 }, Dy = { 0, 1, 0, -1 };
        private readonly HashSet<TNode> dirtyPower = new HashSet<TNode>();
        private readonly HashSet<TNode> visited = new HashSet<TNode>();
        private readonly List<TNode> circuit = new List<TNode>();
        public bool NeedsPowerRefresh => dirtyPower.Count != 0;

        private static bool HasPort(FacilityNetworkLayout def, PortMedium medium) => (def.Ports(medium, true) | def.Ports(medium, false)) != 0;
        private static bool HasSide(FacilityNetworkLayout d, PortMedium m, int side) =>
            ((d.Ports(m, true) | d.Ports(m, false)) & (1 << side)) != 0;

        public bool Fits(CellCoord origin, FacilityNetworkLayout d, int rotation)
        {
            for (PortMedium m = PortMedium.Power; m <= PortMedium.Belt; m++)
            for (int side = 0; side < 4; side++)
            {
                if (!HasSide(d, m, side)) continue;
                var cell = d.PortCell(origin, rotation, m, side);
                if (reservedPorts.TryGetValue(cell, out int mask) && (mask & (1 << (int)m)) != 0) return false;
                if (!cells.TryGetValue(cell, out var others)) continue;
                foreach (var other in others)
                    for (int os = 0; os < 4; os++)
                        if (HasSide(other.Network, m, os) && other.Network.PortCell(other.Cell, other.Rotation, m, os) == cell) return false;
            }
            return true;
        }

        public bool HasBuildConnection(FacilityNetworkLayout d, CellCoord origin, int rotation, PortMedium medium)
        {
            for (int side = 0; side < 4; side++)
            {
                if (!HasSide(d, medium, side)) continue;
                var cell = d.PortCell(origin, rotation, medium, side);
                if (FindMate(d, rotation, cell, medium, side, null, out _) != null) return true;
            }
            return false;
        }

        private TNode FindMate(FacilityNetworkLayout definition, int rotation, CellCoord cell, PortMedium medium,
            int side, TNode self, out int opposite)
        {
            int absolute = (side + rotation) & 3;
            var next = new CellCoord(cell.X + Dx[absolute], cell.Y + Dy[absolute]);
            opposite = -1;
            if (!cells.TryGetValue(next, out var neighbours)) return null;
            foreach (var neighbour in neighbours)
            {
                if (neighbour == self) continue;
                int facing = (absolute + 2 - neighbour.Rotation) & 3;
                if (neighbour.Network.PortCell(neighbour.Cell, neighbour.Rotation, medium, facing) != next) continue;
                bool sends = (definition.Ports(medium, true) & (1 << side)) != 0 && neighbour.Permits(medium, facing, false);
                bool receives = (definition.Ports(medium, false) & (1 << side)) != 0 && neighbour.Permits(medium, facing, true);
                if (!sends && !receives) continue;
                opposite = facing;
                return neighbour;
            }
            return null;
        }
        public void Reserve(CellCoord cell, FacilityNetworkLayout d, int rotation)
        {
            if (!Fits(cell, d, rotation)) throw new InvalidOperationException("Facility ports overlap an installation or reservation.");
            ChangeReservation(cell, d, rotation, true);
        }
        public void Release(CellCoord cell, FacilityNetworkLayout d, int rotation) => ChangeReservation(cell, d, rotation, false);
        private void ChangeReservation(CellCoord origin, FacilityNetworkLayout d, int rotation, bool add)
        {
            for (PortMedium m = PortMedium.Power; m <= PortMedium.Belt; m++)
            for (int side = 0; side < 4; side++)
            {
                if (!HasSide(d, m, side)) continue;
                var cell = d.PortCell(origin, rotation, m, side);
                int bit = 1 << (int)m;
                reservedPorts.TryGetValue(cell, out int mask);
                int next = add ? mask | bit : mask & ~bit;
                if (next == 0) reservedPorts.Remove(cell); else reservedPorts[cell] = next;
            }
        }

        public void Attach(TNode node)
        {
            if (node.Owner != null || !Fits(node.Cell, node.Network, node.Rotation))
                throw new InvalidOperationException("Facility ports are already connected or occupied.");
            node.Owner = this;
            for (PortMedium medium = PortMedium.Power; medium <= PortMedium.Belt; medium++)
            for (int side = 0; side < 4; side++)
            {
                if (!HasSide(node.Network, medium, side)) continue;
                var cell = node.Network.PortCell(node.Cell, node.Rotation, medium, side);
                if (!cells.TryGetValue(cell, out var members)) cells.Add(cell, members = new List<TNode>(1));
                if (!members.Contains(node)) members.Add(node);
                var other = FindMate(node.Network, node.Rotation, cell, medium, side, node, out int opposite);
                if (other == null) continue;
                node.Connect(medium, side, other);
                other.Connect(medium, opposite, node);
            }
            if (HasPort(node.Network, PortMedium.Power)) dirtyPower.Add(node);
        }

        public void Detach(TNode node)
        {
            if (node.Owner != this) throw new InvalidOperationException("Facility does not belong to this network.");
            node.Owner = null;
            for (PortMedium m = PortMedium.Power; m <= PortMedium.Belt; m++)
            for (int side = 0; side < 4; side++)
            {
                if (!HasSide(node.Network, m, side)) continue;
                var cell = node.Network.PortCell(node.Cell, node.Rotation, m, side);
                if (!cells.TryGetValue(cell, out var members)) continue;
                members.Remove(node);
                if (members.Count == 0) cells.Remove(cell);
            }
            dirtyPower.Remove(node);
            for (PortMedium medium = PortMedium.Power; medium <= PortMedium.Belt; medium++)
                for (int direction = 0; direction < 4; direction++)
                {
                    var other = node.Next(medium, direction);
                    if (other == null) continue;
                    other.Connect(medium, (direction + node.Rotation + 2 - other.Rotation) & 3, null);
                    node.Connect(medium, direction, null);
                    if (medium == PortMedium.Power) dirtyPower.Add(other);
                }
        }

        // Only the circuits touched by construction or demolition need redistribution.
        public void MarkPowerChanged(TNode node)
        {
            if (node.Owner != this) throw new InvalidOperationException("Facility does not belong to this network.");
            dirtyPower.Add(node);
        }
        public void RefreshPower()
        {
            if (dirtyPower.Count == 0) return;
            visited.Clear();
            foreach (var first in dirtyPower)
            {
                if (!visited.Add(first)) continue;
                circuit.Clear();
                circuit.Add(first);
                double supply = 0; long demand = 0; bool hasPriorities = false;
                for (int index = 0; index < circuit.Count; index++)
                {
                    var node = circuit[index];
                    supply += node.Network.Generation * (double)node.SuppliedFraction;
                    hasPriorities |= node.Network.PowerPriority > 0;
                    int requestedDemand = node.RequestedDemand;
                    if (requestedDemand < 0 || requestedDemand > node.Network.Demand)
                        throw new InvalidOperationException("Requested power demand is outside the rated range at " + node.Cell);
                    demand += requestedDemand;
                    for (int side = 0; side < 4; side++)
                    {
                        var neighbour = node.Next(PortMedium.Power, side);
                        if (neighbour != null && visited.Add(neighbour)) circuit.Add(neighbour);
                    }
                }
                if (hasPriorities && supply < demand) circuit.Sort((left, right) => right.Network.PowerPriority.CompareTo(left.Network.PowerPriority));
                int begin = 0;
                while (begin < circuit.Count)
                {
                    int end = begin + 1;
                    long requested = circuit[begin].RequestedDemand;
                    while (end < circuit.Count && (!(hasPriorities && demand > supply) ||
                        circuit[end].Network.PowerPriority == circuit[begin].Network.PowerPriority))
                        requested += circuit[end++].RequestedDemand;
                    float fraction = supply <= 0 ? 0 : requested <= supply ? 1 : (float)(supply / requested);
                    for (int i = begin; i < end; i++)
                        circuit[i].ApplyPowerFraction(fraction, supply, requested);
                    supply = System.Math.Max(0, supply - requested);
                    begin = end;
                }
            }
            dirtyPower.Clear();
            visited.Clear();
            circuit.Clear();
        }
    }
}

