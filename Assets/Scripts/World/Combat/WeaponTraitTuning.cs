using System;

namespace DungeonStory.World.Combat
{
    public readonly struct WeaponRangeDamage
    {
        public WeaponRangeBand Band { get; }
        public double Multiplier { get; }
        public WeaponRangeDamage(WeaponRangeBand band, double multiplier)
        {
            if (!Enum.IsDefined(typeof(WeaponRangeBand), band) || !WeaponRules.Nonnegative(multiplier))
                throw new ArgumentException("Invalid weapon distance multiplier.");
            Band = band; Multiplier = multiplier;
        }
    }

    // Omitted bands have the neutral multiplier. Inputs are copied into a small immutable lookup.
    public sealed class WeaponRangeScaling
    {
        private readonly double[] values;
        internal static readonly WeaponRangeScaling LegacyShotgun = new(new[]
        {
            new WeaponRangeDamage(WeaponRangeBand.Contact, 1.2),
            new WeaponRangeDamage(WeaponRangeBand.Near, 1.1),
            new WeaponRangeDamage(WeaponRangeBand.Medium, .65),
            new WeaponRangeDamage(WeaponRangeBand.Long, .35),
            new WeaponRangeDamage(WeaponRangeBand.OutOfRange, .35)
        });
        internal static readonly WeaponRangeScaling LegacyScatter = new(new[]
        {
            new WeaponRangeDamage(WeaponRangeBand.Contact, 1.35),
            new WeaponRangeDamage(WeaponRangeBand.Near, 1.25),
            new WeaponRangeDamage(WeaponRangeBand.Medium, .8),
            new WeaponRangeDamage(WeaponRangeBand.Long, .45),
            new WeaponRangeDamage(WeaponRangeBand.OutOfRange, .45)
        });
        public WeaponRangeScaling(WeaponRangeDamage[] rows)
        {
            if (rows == null) throw new ArgumentNullException(nameof(rows));
            values = new double[Enum.GetValues(typeof(WeaponRangeBand)).Length];
            Array.Fill(values, 1);
            var seen = new bool[values.Length];
            foreach (var row in rows)
            {
                int index = (int)row.Band;
                if ((uint)index >= values.Length || !WeaponRules.Nonnegative(row.Multiplier) || seen[index])
                    throw new ArgumentException("Invalid or duplicate weapon distance multiplier.");
                seen[index] = true; values[index] = row.Multiplier;
            }
        }
        public double At(WeaponRangeBand band)
        {
            if ((uint)(int)band >= values.Length) throw new ArgumentOutOfRangeException(nameof(band));
            return values[(int)band];
        }
    }

    // Immutable tuning for the existing behavior capabilities; all running use state stays in Equipment.
    public sealed class WeaponTraitTuning
    {
        internal static readonly WeaponTraitTuning Legacy = new();
        public int BurstRounds { get; }
        public double AdditionalRoundDamage { get; }
        public double PoweredMultiplier { get; }
        public double DepletedMultiplier { get; }
        public double PowerCost { get; }
        public double ArmorWearMultiplier { get; }
        public double SuppressionMultiplier { get; }
        public WeaponRangeScaling ShotgunDamage { get; }
        public double PullImpulse { get; }
        public WeaponTraitTuning(int burstRounds = 3, double additionalRoundDamage = .55,
            double poweredMultiplier = 1.15, double depletedMultiplier = .75, double powerCost = 5,
            double armorWearMultiplier = 1.75, double suppressionMultiplier = 1.75,
            WeaponRangeScaling shotgunDamage = null, double pullImpulse = 180)
        {
            if (burstRounds <= 0 || !WeaponRules.Nonnegative(additionalRoundDamage) ||
                !WeaponRules.Nonnegative(poweredMultiplier) || !WeaponRules.Nonnegative(depletedMultiplier) ||
                !WeaponRules.Nonnegative(powerCost) || !WeaponRules.Nonnegative(armorWearMultiplier) ||
                !WeaponRules.Nonnegative(suppressionMultiplier)) throw new ArgumentException("Invalid weapon behavior tuning.");
            BurstRounds = burstRounds; AdditionalRoundDamage = additionalRoundDamage;
            PoweredMultiplier = poweredMultiplier; DepletedMultiplier = depletedMultiplier; PowerCost = powerCost;
            ArmorWearMultiplier = armorWearMultiplier; SuppressionMultiplier = suppressionMultiplier;
            ShotgunDamage = shotgunDamage ?? WeaponRangeScaling.LegacyShotgun;
            if (!WeaponRules.Positive(pullImpulse)) throw new ArgumentException("Invalid pull impulse.");
            PullImpulse = pullImpulse;
        }
    }
}
