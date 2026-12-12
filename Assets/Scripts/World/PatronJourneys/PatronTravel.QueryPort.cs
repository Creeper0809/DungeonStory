using System.Collections.Generic;
namespace DungeonStory.World.PatronJourneys
{
    public sealed partial class PatronTravel
    {
        private IPatronTraffic queryPort;
        public IPatronTraffic Query => queryPort ??= new QueryPort(this);
        private sealed class QueryPort : IPatronTraffic
        {
            private readonly PatronTravel owner;
            internal QueryPort(PatronTravel owner) => this.owner = owner;
            public bool Enabled => owner.Enabled;
            public long Revision => owner.Revision;
            public int CompletedTrips => owner.CompletedTrips;
            public IReadOnlyList<PatronRouteDefinition> Routes => owner.Routes;
            public void CollectTrips(List<PatronTripView> destination) => owner.CollectTrips(destination);
        }
    }
}
