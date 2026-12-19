using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Character Species")]
    public sealed class CharacterSpeciesSO : ScriptableObject
    {
        [Serializable] private struct Form
        { public string id; public CharacterSex sex; }
        [Serializable] private struct AgeForm
        { public double minimumYears; public string femaleForm, maleForm, asexualForm; }
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private BodyPlanSO body;
        [SerializeField, Min(1)] private int dyeCount = 16;
        [SerializeField] private bool randomizeHairDye;
        [SerializeField] private bool randomizeClothDye;
        [SerializeField] private bool separateClothDyes;
        [SerializeField] private string appearanceDyeLabel = "머리·꼬리";
        [SerializeField] private Form[] forms = Array.Empty<Form>();
        [SerializeField] private AgeForm[] ageForms = Array.Empty<AgeForm>();
        public string Id => WorldContentKey.Require(id, name);
        public BodyPlanSO Body => body;
        public CharacterSpecies Compile()
        {
            if (!body || forms == null) throw new ArgumentException("Missing species body/forms: " + name);
            var values = new CharacterSpecies.Form[forms.Length];
            for (int i = 0; i < values.Length; i++) values[i] = new(forms[i].id, forms[i].sex);
            var stages = new CharacterSpecies.AgeForm[ageForms?.Length ?? 0];
            for (int i = 0; i < stages.Length; i++)
                stages[i] = new(ageForms[i].minimumYears, ageForms[i].femaleForm, ageForms[i].maleForm, ageForms[i].asexualForm);
            return new(Id, displayName, body.Id, dyeCount, values, stages, appearanceDyeLabel,
                randomizeHairDye, randomizeClothDye, separateClothDyes);
        }
    }
}
