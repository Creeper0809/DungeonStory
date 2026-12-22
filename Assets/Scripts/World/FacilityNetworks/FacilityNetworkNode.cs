using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    // Inputs and result of the most recent allocation for this node's priority group.
    public readonly struct FacilityPowerAllocation
    {
        public double AvailableSupply { get; }
        public long GroupRequestedDemand { get; }
        public float Fraction { get; }
        internal FacilityPowerAllocation(double availableSupply, long groupRequestedDemand, float fraction)
        { AvailableSupply = availableSupply; GroupRequestedDemand = groupRequestedDemand; Fraction = fraction; }
    }

    public abstract class FacilityNetworkNode<TNode> where TNode : FacilityNetworkNode<TNode>
    {
        private readonly TNode[] neighbours = new TNode[12];
        internal FacilityConnections<TNode> Owner { get; set; }
        internal FacilityNetworkLayout Network { get; }
        public CellCoord Cell { get; }
        public int Rotation { get; }
        protected internal virtual int RequestedDemand => Network.Demand;
        public float PowerFraction { get; private set; }
        public FacilityPowerAllocation? PowerAllocation { get; private set; }
        protected internal float SuppliedFraction { get; protected set; } = 1;

        protected FacilityNetworkNode(FacilityNetworkLayout network, CellCoord cell, int rotation)
        {
            Network = network ?? throw new System.ArgumentNullException(nameof(network));
            if ((uint)rotation > 3) throw new System.ArgumentOutOfRangeException(nameof(rotation));
            Cell = cell;
            Rotation = rotation;
        }

        public TNode Next(PortMedium medium, int side) => neighbours[(int)medium * 4 + side];
        public bool Permits(PortMedium medium, int side, bool output) => (Network.Ports(medium, output) & (1 << side)) != 0;
        internal void Connect(PortMedium medium, int side, TNode neighbour) => neighbours[(int)medium * 4 + side] = neighbour;

        internal void ApplyPowerFraction(float fraction, double availableSupply, long groupRequestedDemand)
        {
            PowerAllocation = new FacilityPowerAllocation(availableSupply, groupRequestedDemand, fraction);
            if (PowerFraction == fraction) return;
            PowerFraction = fraction;
            OnPowerChanged();
        }

        protected abstract void OnPowerChanged();
    }
}
