using System.Collections.Generic;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Intelligence
{
    public interface IKnowledgeQuery
    {
        IReadOnlyList<InformationReport> Reports { get; }
        IReadOnlyList<PartySighting> KnownParties { get; }
        double Now { get; }
        long Revision { get; }
        long PartyRevision { get; }
        bool IsEnabled { get; }
        bool IsKnown(HexCoord cell);
        bool HasSite(string id);
        bool TryReadForecast(string subject, out InformationForecast view);
    }
}
