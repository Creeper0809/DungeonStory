using System;
using DungeonStory.World.Simulation;

namespace DungeonStory.World.Residents
{
    internal readonly struct CourtshipParticipant
    {
        internal readonly CharacterSex Sex;
        internal readonly double? Age;
        internal readonly bool FlirtsOutsidePartnership;
        private readonly RomanticPartners preference;

        internal CourtshipParticipant(CharacterSex sex, double? age, RomanticPartners preference, bool flirtsOutsidePartnership)
        {
            Sex = sex;
            Age = age;
            this.preference = preference;
            FlirtsOutsidePartnership = flirtsOutsidePartnership;
        }

        internal bool Accepts(bool sameSex) => preference == RomanticPartners.Either ||
            preference == (sameSex ? RomanticPartners.SameSex : RomanticPartners.DifferentSex);
    }

    internal sealed class CourtshipRules
    {
        private readonly double perNight, maximum, flirt, minimumAge;
        internal readonly double Discomfort, DiscomfortDuration;
        internal readonly int RejectionLoss, WitnessLoss, WitnessRadius;
        internal CourtshipRules(double perNight, double maximum, double flirt, double discomfort, double duration, double age, int rejection, int witness, int radius)
        {
            if (!(perNight >= 0 && perNight <= 1 && maximum >= 0 && maximum <= 1 && flirt >= 0 && flirt <= 1 &&
                discomfort >= 0 && discomfort <= 1 && duration >= 0 && double.IsFinite(duration) && age >= 0 && double.IsFinite(age)) ||
                rejection < 0 || witness < 0 || radius < 0) throw new ArgumentException("Invalid romantic incident settings.");
            this.perNight = perNight; this.maximum = maximum; this.flirt = flirt; Discomfort = discomfort;
            DiscomfortDuration = duration; minimumAge = age; RejectionLoss = rejection; WitnessLoss = witness; WitnessRadius = radius;
        }

        internal (bool First, bool Second) Interest(CourtshipParticipant a, CourtshipParticipant b, bool immediateFamily)
        {
            if (immediateFamily || a.Sex == CharacterSex.Unknown || b.Sex == CharacterSex.Unknown ||
                a.Age < minimumAge || b.Age < minimumAge) return default;
            bool sameSex = a.Sex == b.Sex;
            return (a.Accepts(sameSex), b.Accepts(sameSex));
        }

        internal double NextAffairChance(CourtshipParticipant a, CourtshipParticipant b, bool immediateFamily, int nights)
        {
            if (!BothAdults(a, b)) return 0;
            var interest = Interest(a, b, immediateFamily);
            return interest.First && interest.Second ? Math.Min(maximum, perNight * (1d + nights)) : 0;
        }

        internal bool TryChooseFlirtInitiator(CourtshipParticipant a, CourtshipParticipant b,
            (bool First, bool Second) interest, bool partneredTogether, ref uint random, out bool firstInitiates)
        {
            firstInitiates = false;
            bool offersA = interest.First && a.FlirtsOutsidePartnership;
            bool offersB = interest.Second && b.FlirtsOutsidePartnership;
            if ((!offersA && !offersB) || partneredTogether || !BothAdults(a, b)) return false;
            if (SimulationRandom.NextUnit(ref random) >= flirt) return false;
            firstInitiates = offersA && (!offersB || SimulationRandom.NextUnit(ref random) < .5);
            return true;
        }

        private bool BothAdults(CourtshipParticipant a, CourtshipParticipant b) =>
            a.Age >= minimumAge && b.Age >= minimumAge;
    }
}
