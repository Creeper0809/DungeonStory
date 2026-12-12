using System;

namespace DungeonStory.World.Inventory
{
    // Individual tissue and counted food share the clock, temperature exposure and deadline heap.
    internal sealed class IndividualPreservation : PreservationDeadline
    {
        private readonly StockLifecycle life;
        private readonly PerishabilityDefinition definition;
        private readonly Action expire;
        private StockLifecycle.Exposure exposure;
        private string context;
        private double threshold;
        private bool attached;
        internal bool Spoiled { get; private set; }
        internal double Remaining => Spoiled ? 0 : Math.Max(0, threshold - exposure.At(life.Now));
        internal double Fraction => Math.Clamp(Remaining / definition.Lifetime, 0, 1);
        internal double Seconds => Spoiled ? 0 : exposure.Rate == 0 ? double.PositiveInfinity : Remaining / exposure.Rate;

        internal IndividualPreservation(StockInventory stock, PerishabilityDefinition definition, double remaining, bool spoiled, Action expire)
        {
            if (stock.Lifecycle == null || !double.IsFinite(remaining) || remaining < 0 || remaining > definition.Lifetime || spoiled != (remaining == 0))
                throw new ArgumentException("Invalid individual preservation state.");
            life = stock.Lifecycle; this.definition = definition; this.expire = expire; Spoiled = spoiled;
            Bind(stock.StorageClimate, remaining);
        }
        private void Bind(string destination, double remaining)
        {
            context = destination; exposure = life.Group(context, definition); threshold = exposure.At(life.Now) + remaining;
            if (!Spoiled) { life.Attach(this, context); attached = true; life.Schedule(this); }
        }
        internal bool CanMove(StockInventory receiver) => ReferenceEquals(receiver.Lifecycle, life);
        internal void Move(StockInventory receiver)
        {
            if (!CanMove(receiver)) throw new InvalidOperationException("Individual item has no compatible storage climate.");
            double remaining = Remaining;
            Detach(); Bind(receiver.StorageClimate, remaining);
        }
        internal void Detach()
        { if (attached) { life.Detach(this, context); attached = false; } }
        internal override void RefreshDeadline() => NextDue = Spoiled ? double.PositiveInfinity :
            Remaining <= 0 ? life.Now : exposure.Rate > 0 ? life.Now + Remaining / exposure.Rate : double.PositiveInfinity;
        internal override void Expire()
        {
            if (Spoiled || Remaining > 0 && (exposure.Rate == 0 || life.Now + Remaining / exposure.Rate > life.Now)) return;
            Spoiled = true; Detach(); expire();
        }
    }
}
