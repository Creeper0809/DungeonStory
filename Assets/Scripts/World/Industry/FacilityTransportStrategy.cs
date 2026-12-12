using System;

namespace DungeonStory.World.Industry
{
    // Shared, immutable policies. The node owns its cargo, filter, dispatch settings and clock.
    internal abstract class FacilityTransportStrategy
    {
        private static readonly FacilityTransportStrategy Passive = new Stationary(false), Store = new Stationary(true);
        private static readonly FacilityTransportStrategy Belt = new Conveyor(null, 0, null);
        private static readonly FacilityTransportStrategy Pipe = new FluidTransfer(null, 0, null);
        private static readonly FacilityTransportStrategy Ejector = new Ejection(null), Processor = new ProductDispatch();

        internal static FacilityTransportStrategy For(TransportRole role) => role switch
        {
            TransportRole.None or TransportRole.FluidSink => Passive,
            TransportRole.Storage => Store,
            TransportRole.Belt => Belt,
            TransportRole.FluidSource or TransportRole.Pipe => Pipe,
            TransportRole.BeltSorter or TransportRole.PipeSorter => throw new ArgumentException("A sorter requires an explicitly authored filter and outputs."),
            TransportRole.Ejector => Ejector,
            TransportRole.Processor => Processor,
            _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Unknown facility transport role.")
        };

        internal static FacilityTransportStrategy Eject(string initialItem) => new Ejection(initialItem);

        internal static FacilityTransportStrategy SortBelt(string filter, int defaultSide, int filteredSide)
        {
            ValidateSorter(filter, defaultSide, filteredSide);
            return new Conveyor(filter, defaultSide, filteredSide);
        }

        internal static FacilityTransportStrategy SortPipe(string filter, int defaultSide, int filteredSide)
        {
            ValidateSorter(filter, defaultSide, filteredSide);
            return new FluidTransfer(filter, defaultSide, filteredSide);
        }

        private static void ValidateSorter(string filter, int defaultSide, int filteredSide)
        {
            if (string.IsNullOrWhiteSpace(filter) || (uint)defaultSide >= 4 || (uint)filteredSide >= 4 || defaultSide == filteredSide)
                throw new ArgumentException("A sorter requires a filter and two distinct local output sides.");
        }

        internal virtual int DefaultOutputSide => 0;
        internal virtual int? FilteredOutputSide => null;
        internal virtual bool Advances => true;
        internal virtual bool IsConveyor => false;
        internal virtual bool IsDispatchStorage => false;
        internal virtual bool RequiresRecipe => false;
        internal virtual bool CanConfigureDispatch => false;
        internal virtual string InitialDispatchItem => null;
        internal virtual string InitialFilter => null;
        internal virtual PortMedium? FilterMedium => null;
        internal virtual float InitialRate => 2;
        internal virtual int OutputSide(FacilityNode node, string cargo) => DefaultOutputSide;
        internal abstract void Prepare(MaterialTransport network, FacilityNode node, double seconds);

        private sealed class Stationary : FacilityTransportStrategy
        {
            internal Stationary(bool storage) { IsDispatchStorage = storage; }
            internal override bool Advances => false;
            internal override bool IsDispatchStorage { get; }
            internal override void Prepare(MaterialTransport network, FacilityNode node, double seconds) { }
        }

        private sealed class Conveyor : FacilityTransportStrategy
        {
            internal Conveyor(string filter, int defaultSide, int? filteredSide)
            {
                InitialFilter = filter;
                DefaultOutputSide = defaultSide;
                FilteredOutputSide = filteredSide;
            }
            internal override bool IsConveyor => true;
            internal override string InitialFilter { get; }
            internal override int DefaultOutputSide { get; }
            internal override int? FilteredOutputSide { get; }
            internal override PortMedium? FilterMedium => FilteredOutputSide.HasValue ? PortMedium.Belt : null;
            internal override int OutputSide(FacilityNode node, string cargo) =>
                FilteredOutputSide is int side && node.MatchesItem(cargo, node.Filter) ? side : DefaultOutputSide;
            internal override void Prepare(MaterialTransport network, FacilityNode node, double seconds)
            {
                if (node.BeltReadyToMove(seconds)) network.OfferBeltCargo(node, node.FirstStockItem());
            }
        }

        private sealed class FluidTransfer : FacilityTransportStrategy
        {
            internal FluidTransfer(string filter, int defaultSide, int? filteredSide)
            {
                InitialFilter = filter;
                DefaultOutputSide = defaultSide;
                FilteredOutputSide = filteredSide;
            }
            internal override float InitialRate => 10;
            internal override string InitialFilter { get; }
            internal override int DefaultOutputSide { get; }
            internal override PortMedium? FilterMedium => FilteredOutputSide.HasValue ? PortMedium.Pipe : null;
            internal override int? FilteredOutputSide { get; }
            internal override int OutputSide(FacilityNode node, string cargo) =>
                FilteredOutputSide is int side && cargo == node.Filter ? side : DefaultOutputSide;
            internal override void Prepare(MaterialTransport network, FacilityNode node, double seconds)
            {
                if (node.UsesNamedReservoirs) return;
                int units = node.TransportAllowance(seconds, node.FluidUnits);
                if (units > 0) network.OfferFluid(node, OutputSide(node, node.FluidKind), units);
            }
        }

        private sealed class Ejection : FacilityTransportStrategy
        {
            internal Ejection(string initialItem) => InitialDispatchItem = initialItem;
            internal override bool CanConfigureDispatch => true;
            internal override string InitialDispatchItem { get; }
            internal override void Prepare(MaterialTransport network, FacilityNode node, double seconds)
            {
                if (node.TransportAllowance(seconds, 1) == 0) return;
                network.OfferEjection(node, node.Item);
            }
        }

        private sealed class ProductDispatch : FacilityTransportStrategy
        {
            internal override bool RequiresRecipe => true;
            internal override void Prepare(MaterialTransport network, FacilityNode node, double seconds)
            {
                if (node.TransportAllowance(seconds, 1) > 0) network.OfferDispatch(node, node, node.FirstDispatchableProduct());
            }
        }
    }
}
