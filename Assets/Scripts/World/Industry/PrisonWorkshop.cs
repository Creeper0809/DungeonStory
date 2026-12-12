using System;

namespace DungeonStory.World.Industry
{
    internal sealed class PrisonWorkshop : DungeonStory.World.Runtime.IPrisonTerms
    {
        public int Places { get; }
        public int InterviewsForConsent { get; }
        public double InterviewInterval { get; }
        public double SurrenderHealth { get; }
        public string FormId { get; }
        public string WorkPerformance { get; }
        public string SecondaryWorkSkill { get; }
        public string CarryPerformance { get; }
        public string Product => Work.Outputs[0].item;
        internal double MealSeconds { get; }
        internal readonly FacilityRecipe Work;

        internal PrisonWorkshop(int places, int interviews, double interval, double surrenderHealth, string formId, FacilityRecipe work,
            string workPerformance, string secondaryWorkSkill, string carryPerformance, double mealSeconds = 20)
        {
            if (places <= 0 || interviews <= 0 || !double.IsFinite(interval) || interval <= 0 ||
                !(surrenderHealth >= 0 && surrenderHealth <= 1) || string.IsNullOrWhiteSpace(formId) || work == null)
                throw new ArgumentException("Invalid prison workshop or conversion rules.");
            Places = places;
            InterviewsForConsent = interviews;
            InterviewInterval = interval;
            SurrenderHealth = surrenderHealth;
            FormId = formId;
            Work = work;
            WorkPerformance = workPerformance;
            SecondaryWorkSkill = secondaryWorkSkill;
            CarryPerformance = carryPerformance;
            if (!double.IsFinite(mealSeconds) || mealSeconds <= 0) throw new ArgumentException("Invalid prison meal duration.");
            MealSeconds = mealSeconds;
        }
    }
}
