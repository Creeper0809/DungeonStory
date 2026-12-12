using System;
using System.Collections.Generic;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Encounters
{
    public enum EncounterPhase { Choosing, Running, Completing, Complete }
    public readonly struct EncounterChoiceView
    {
        public string Id { get; }
        public string Label { get; }
        internal EncounterChoiceView(EncounterOption option) { Id = option.Id; Label = option.Label; }
    }
    public readonly struct EncounterView
    {
        public string Id { get; }
        public string OperationId { get; }
        public string Decider { get; }
        public string Other { get; }
        public HexCoord Cell { get; }
        public EncounterPhase Phase { get; }
        public string Summary { get; }
        public string Problem { get; }
        public bool CanChoose { get; }
        public IReadOnlyList<EncounterChoiceView> Choices { get; }
        internal EncounterView(EncounterSession session, EncounterFacts facts)
        {
            Id = session.Id; OperationId = session.Operation; Decider = facts.Decider.Definition.Label; Other = facts.Other.Definition.Label;
            Cell = session.Cell; Phase = session.Phase; Summary = session.Summary; Problem = session.Problem;
            CanChoose = session.Phase == EncounterPhase.Choosing && facts.Decider.Definition.PlayerControlled;
            if (CanChoose)
            {
                var choices = new EncounterChoiceView[session.Rule.Options.Count];
                for (int i = 0; i < choices.Length; i++) choices[i] = new EncounterChoiceView(session.Rule.Options[i]);
                Choices = Array.AsReadOnly(choices);
            }
            else Choices = Array.Empty<EncounterChoiceView>();
        }
    }
    public readonly struct EncounterObservation
    {
        public string Observer { get; }
        public string Target { get; }
        public string Label { get; }
        public string Faction { get; }
        public HexCoord Cell { get; }
        public double ObservedAt { get; }
        public bool PlayerObserved { get; }
        public bool Hostile { get; }
        internal EncounterObservation(EncounterFacts facts, double now)
        {
            Observer = facts.Decider.Id; Target = facts.Other.Id; Label = facts.Other.Definition.Label;
            Faction = facts.Other.Definition.Faction; Cell = facts.Other.Cell; ObservedAt = now;
            PlayerObserved = facts.Decider.Definition.PlayerControlled;
            Hostile = facts.Relation == FactionDisposition.Hostile;
        }
    }
}
