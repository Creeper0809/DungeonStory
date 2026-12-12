namespace DungeonStory.World.Trade
{
    public interface IInformationPayment
    {
        bool TryPay(string sourceId, int price, out string reason);
    }
}
