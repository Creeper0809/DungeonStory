using System;

namespace DungeonStory.World.Residents
{
    public readonly struct CharacterAttack
    {
        public double InjuryFraction { get; }
        public double Interval { get; }
        public double Range { get; }
        public CharacterAttack(double injuryFraction, double interval, double range)
        {
            if (!(double.IsFinite(injuryFraction) && injuryFraction >= 0 && injuryFraction <= 1) || !double.IsFinite(interval) || interval <= 0 || !double.IsFinite(range) || range <= 0)
                throw new ArgumentException("Invalid character attack.");
            InjuryFraction = injuryFraction; Interval = interval; Range = range;
        }
    }
    public interface ICharacterArmament
    {
        bool TryReadAttack(string actor, out CharacterAttack attack);
    }
}
