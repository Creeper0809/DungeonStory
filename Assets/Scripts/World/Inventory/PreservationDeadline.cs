namespace DungeonStory.World.Inventory
{
    internal abstract class PreservationDeadline
    {
        internal int HeapIndex = -1;
        internal double NextDue { get; private protected set; } = double.PositiveInfinity;
        internal abstract void RefreshDeadline();
        internal abstract void Expire();
    }
}
