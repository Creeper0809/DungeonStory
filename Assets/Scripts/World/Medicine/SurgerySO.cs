using System;
using DungeonStory.World.Medicine;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Operation")]
    public sealed class SurgerySO : ScriptableObject
    {
        [Serializable] private struct Stage
        {
            public string label;
            [Min(.01f)] public double workSeconds;
            public SurgeryEffectSO effect;
            [Min(1)] public int requiredItemCount;
            [Range(0, 1)] public double baseSuccess;
        }
        [SerializeField] private Stage[] stages = Array.Empty<Stage>();
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        [SerializeField, Min(.01f)] private double workSeconds = 6;
        [SerializeField, Range(0, 1)] private double baseSuccess = .9;
        [SerializeField] private CharacterPerformanceSO operatorSpeed, operatorSuccess;
        [SerializeField] private SurgeryEffectSO effect;
        [Tooltip("Number of the effect's material consumed by one completed attempt.")]
        [SerializeField, Min(1)] private int requiredItemCount = 1;
        [Tooltip("Rescue workers can select this procedure for emergency field care.")]
        [SerializeField] private bool isFieldAid;
        [Tooltip("Clinicians can select this procedure for a rescued patient in a medical bed.")]
        [SerializeField] private bool bedsideCare;

        public string Id => WorldContentKey.Require(id, name);
        public MedicalProcedure Compile(Func<WorldItemSO, string> requireItem, Func<CharacterPerformanceSO, string> requireFormula,
            Predicate<BodyImplantSO> supports, Func<WorldItemSO, string> requireIndividual = null)
        {
            if (stages == null) throw new ArgumentException("Missing operation stage list on " + name);
            string Bind(CharacterPerformanceSO formula)
            {
                if (!formula) return null;
                if (formula.RequiresSkillContext) throw new ArgumentException($"Operation {name}: formula {formula.name} requires a proficiency selector.");
                return requireFormula(formula);
            }
            if (stages.Length > 0)
            {
                var compiled = new MedicalStage[stages.Length];
                for (int i = 0; i < stages.Length; i++)
                {
                    var stage = stages[i];
                    if (!stage.effect) throw new ArgumentException("Missing effect on " + name + " stage " + i);
                    var stageEffect = stage.effect.Compile(requireItem, supports, out var stageItem, requireIndividual);
                    compiled[i] = new MedicalStage(stage.label, stageItem, stage.requiredItemCount, stage.workSeconds, stage.baseSuccess, stageEffect);
                }
                return new MedicalProcedure(Id, displayName, Bind(operatorSpeed), Bind(operatorSuccess), compiled, isFieldAid, bedsideCare);
            }
            if (!effect) throw new ArgumentException("Missing operation effect on " + name);
            var outcome = effect.Compile(requireItem, supports, out var item, requireIndividual);
            return new MedicalProcedure(Id, displayName, item, workSeconds, baseSuccess,
                Bind(operatorSpeed), Bind(operatorSuccess), outcome, isFieldAid, bedsideCare, requiredItemCount);
        }
    }
}
