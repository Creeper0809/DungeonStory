using System;
using DungeonStory.World.Travel;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class IncomingRouteSO : ScriptableObject
    {
        [SerializeField] private TravelPartySO party;
        [SerializeField] private WorldSiteSO origin;

        internal TravelPartySO Party => party;
        internal WorldSiteSO Origin => origin;

        internal JourneyOriginDefinition CompileOrigin()
        {
            if (!party) throw new ArgumentException("Missing incoming travel party on " + name);
            if (!origin) throw new ArgumentException("Missing incoming origin site on " + name);
            CampaignContentCompiler.CompileTravelParties(new[] { party });
            return new JourneyOriginDefinition(party.Id, origin.Id);
        }
    }
}
