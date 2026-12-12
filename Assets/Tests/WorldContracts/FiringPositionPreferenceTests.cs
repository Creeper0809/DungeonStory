using System;
using DungeonStory.World.Combat;
using DungeonStory.World.Spatial;
using DungeonStory.World.Tactics;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class FiringPositionPreferenceTests
    {
        private static WeaponSpec Weapon(params WeaponRangeProfile[] ranges) => new(
            "range-preference", new[] { new WeaponVerb(WeaponAttackKind.Melee, WeaponDamageKind.Blunt, 1, 0, 1, 1) },
            ranges, 18, Array.Empty<AmmunitionSpec>(), 0, 0, WeaponModes.Aimed, false, 0, 0, 0, 100,
            new WeaponMaterialSpec("test-material", 1, 1, 1, 1, 1));

        private static FiringPositionSearch Reachable(params CellCoord[] cells) =>
            (Predicate<CellCoord> matches, out CellCoord result) =>
            {
                foreach (var cell in cells)
                    if (matches(cell)) { result = cell; return true; }
                result = default; return false;
            };

        [TestCase(WeaponRangeBand.Contact, 1)]
        [TestCase(WeaponRangeBand.Near, 3)]
        [TestCase(WeaponRangeBand.Medium, 8)]
        public void BestBandRejectsAnEarlierReachableButWeakerLongRange(WeaponRangeBand best, int distance)
        {
            var profiles = new[]
            {
                new WeaponRangeProfile(WeaponRangeBand.Contact, best == WeaponRangeBand.Contact ? 2 : .2, 1),
                new WeaponRangeProfile(WeaponRangeBand.Near, best == WeaponRangeBand.Near ? 2 : .2, 1),
                new WeaponRangeProfile(WeaponRangeBand.Medium, best == WeaponRangeBand.Medium ? 2 : .2, 1),
                new WeaponRangeProfile(WeaponRangeBand.Long, .1, 1)
            };
            var weapon = Weapon(profiles);
            var preferred = new CellCoord(distance, 0);
            Assert.That(EngagementExecutor.TryFindPosition(default, weapon.EffectiveRange, weapon,
                Reachable(new CellCoord(15, 0), preferred), (_, _) => true, out var result), Is.True);
            Assert.That(result, Is.EqualTo(preferred));
        }

        [Test]
        public void PreferenceUsesAccuracyTimesDamageAndTheActualDiagonalDistance()
        {
            var weapon = Weapon(new WeaponRangeProfile(WeaponRangeBand.Near, .9, .5),
                new WeaponRangeProfile(WeaponRangeBand.Medium, .5, 2), new WeaponRangeProfile(WeaponRangeBand.Long, .9, .8));
            var medium = new CellCoord(4, 4);
            Assert.That(EngagementExecutor.TryFindPosition(default, weapon.EffectiveRange, weapon,
                Reachable(new CellCoord(15, 0), new CellCoord(3, 0), medium), (_, _) => true, out var result), Is.True);
            Assert.That(result, Is.EqualTo(medium));
        }

        [Test]
        public void EqualBestBandsBothRemainPreferred()
        {
            var weapon = Weapon(new WeaponRangeProfile(WeaponRangeBand.Near, .5, 2),
                new WeaponRangeProfile(WeaponRangeBand.Medium, 1, 1), new WeaponRangeProfile(WeaponRangeBand.Long, .2, 1));
            foreach (var preferred in new[] { new CellCoord(3, 0), new CellCoord(8, 0) })
            {
                Assert.That(EngagementExecutor.TryFindPosition(default, weapon.EffectiveRange, weapon,
                    Reachable(new CellCoord(15, 0), preferred), (_, _) => true, out var result), Is.True);
                Assert.That(result, Is.EqualTo(preferred));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UnreachableOrOccludedBestBandUsesAnotherLegalBand(bool occluded)
        {
            var weapon = Weapon(new WeaponRangeProfile(WeaponRangeBand.Near, 2, 1), new WeaponRangeProfile(WeaponRangeBand.Long, .5, 1));
            var nearby = new CellCoord(3, 0); var alternate = new CellCoord(15, 0);
            var search = occluded ? Reachable(nearby, alternate) : Reachable(alternate);
            Assert.That(EngagementExecutor.TryFindPosition(default, weapon.EffectiveRange, weapon, search,
                (from, _) => from != nearby, out var result), Is.True);
            Assert.That(result, Is.EqualTo(alternate));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NoLegalVisiblePositionReturnsFailure(bool visible)
        {
            var weapon = Weapon(new WeaponRangeProfile(WeaponRangeBand.Near, 1, 1));
            Assert.That(EngagementExecutor.TryFindPosition(default, weapon.EffectiveRange, weapon,
                visible ? Reachable(new CellCoord(8, 0)) : Reachable(new CellCoord(3, 0)), (_, _) => visible, out _), Is.False);
        }
    }
}

