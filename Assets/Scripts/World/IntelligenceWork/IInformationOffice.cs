using System.Collections.Generic;

namespace DungeonStory.World.Intelligence
{
    public interface IInformationOffice
    {
        IKnowledgeQuery Knowledge { get; }
        IReadOnlyList<InformationMethod> Methods { get; }
        IReadOnlyList<InformationRequestView> Requests { get; }
        IReadOnlyList<InformationOffer> Offers(string method);
        bool TryRequest(string methodId, string sourceId, string subject, out string reason);
        bool TryCancel(long id, out string reason);
        bool IsInterviewing(string source);
    }
}
