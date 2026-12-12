using System.Collections.Generic;
namespace DungeonStory.World.JourneyCare
{
    public sealed partial class JourneyCare
    {
        private IJourneyCare commandPort;
        public IJourneyCare Commands => commandPort ??= new CommandPort(this);
        private sealed class CommandPort : IJourneyCare
        {
            private readonly JourneyCare owner;
            internal CommandPort(JourneyCare owner) => this.owner = owner;
            public IReadOnlyList<JourneyCareDefinition> Definitions => owner.Definitions;
            public bool TryCamp(string party, out string reason) => owner.TryCamp(party, out reason);
            public bool TryResume(string party, out string reason) => owner.TryResume(party, out reason);
            public bool TryRead(string party, out JourneyCareView view) => owner.TryRead(party, out view);
        }
    }
}
