using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Battlefields
{
    public readonly struct BattlefieldCondition
    {
        public bool Down { get; }
        public bool Wounded { get; }
        public double Walking { get; }
        public BattlefieldCondition(bool down, bool wounded, double walking)
        { Down = down; Wounded = wounded; Walking = walking; }
    }
    public interface IBattlefieldCharacters
    {
        bool TryRead(string id, out BattlefieldCondition condition);
        void AdvanceNeeds(string id, double seconds, bool working);
        bool ChoosesCombat(string id);
        bool TryHit(string id, uint seed, double damage);
        void Record(string id, string outcome, string field, CellCoord cell);
    }
    public sealed class FieldBattleDefinition
    {
        public string Id { get; }
        public BattlefieldLayout Layout { get; }
        public CellCoord LeftEntry { get; }
        public CellCoord RightEntry { get; }
        public double StepSeconds { get; }
        public double StrikeInterval { get; }
        public double StrikeDamage { get; }
        public FieldBattleDefinition(string id, BattlefieldLayout layout, CellCoord left, CellCoord right,
            double stepSeconds, double strikeInterval, double strikeDamage)
        {
            if (string.IsNullOrWhiteSpace(id) || layout == null || !(stepSeconds > 0) || !double.IsFinite(stepSeconds) ||
                !(strikeInterval > 0) || !double.IsFinite(strikeInterval) || !(strikeDamage > 0 && strikeDamage <= 1))
                throw new ArgumentException("Invalid field battle definition.");
            var map = new BattlefieldMap(layout);
            if (left == right || !map.IsWalkable(left) || !map.IsWalkable(right) || map.Route(left, right) == null)
                throw new ArgumentException("Field battle entries must be distinct and connected.");
            Id = id; Layout = layout; LeftEntry = left; RightEntry = right;
            StepSeconds = stepSeconds; StrikeInterval = strikeInterval; StrikeDamage = strikeDamage;
        }
    }
    public enum FieldBattlePhase { Fighting, Withdrawing, Complete }
    public readonly struct BattlefieldMemberView
    {
        public string Id { get; }
        public int Side { get; }
        public CellCoord Cell { get; }
        public bool Down { get; }
        public bool Wounded { get; }
        public bool Withdrawn { get; }
        internal BattlefieldMemberView(BattlefieldMember member, BattlefieldCondition condition)
        { Id = member.Id; Side = member.Side; Cell = member.Movement.Cell; Down = condition.Down; Wounded = condition.Wounded; Withdrawn = member.Withdrawn; }
    }
    public readonly struct BattlefieldView
    {
        public string Id { get; }
        public string Definition { get; }
        public FieldBattlePhase Phase { get; }
        public int WithdrawSide { get; }
        public int WinningSide { get; }
        public string Outcome { get; }
        public IReadOnlyList<BattlefieldMemberView> Members { get; }
        internal BattlefieldView(BattlefieldSession session, BattlefieldMemberView[] members)
        { Id = session.Id; Definition = session.Definition.Id; Phase = session.Phase; WithdrawSide = session.WithdrawSide; WinningSide = session.WinningSide; Outcome = session.Outcome; Members = Array.AsReadOnly(members); }
    }
}
