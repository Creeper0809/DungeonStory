using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    // Definition keys and choices only. Textures, layers and masks belong to Presentation.
    public sealed class CharacterSpecies
    {
        public readonly struct Form
        {
            public string Id { get; }
            public CharacterSex Sex { get; }
            public Form(string id, CharacterSex sex)
            {
                if (string.IsNullOrWhiteSpace(id) || !CharacterSexValues.IsKnown(sex))
                    throw new ArgumentException("Invalid character form.");
                Id = id; Sex = sex;
            }
        }
        public string Id { get; }
        public string Label { get; }
        public readonly struct AgeForm
        {
            public double MinimumYears { get; }
            public string FemaleForm { get; }
            public string MaleForm { get; }
            public string AsexualForm { get; }
            public AgeForm(double minimumYears, string femaleForm, string maleForm, string asexualForm = null)
            { MinimumYears = minimumYears; FemaleForm = femaleForm; MaleForm = maleForm; AsexualForm = asexualForm; }
        }
        private readonly AgeForm[] ageForms;
        private readonly bool randomizeHairDye, randomizeClothDye;
        public string BodyPlan { get; }
        public int DyeCount { get; }
        public string AppearanceDyeLabel { get; }
        internal bool SeparateClothDyes { get; }
        public IReadOnlyList<Form> Forms { get; }
        public CharacterSpecies(string id, string label, string bodyPlan, int dyeCount, IReadOnlyList<Form> forms,
            IReadOnlyList<AgeForm> ageForms = null, string appearanceDyeLabel = "머리·꼬리",
            bool randomizeHairDye = false, bool randomizeClothDye = false, bool separateClothDyes = false)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(bodyPlan) ||
                dyeCount < 1 || dyeCount > 256 || forms == null || forms.Count == 0 || string.IsNullOrWhiteSpace(appearanceDyeLabel))
                throw new ArgumentException("Invalid species definition.");
            var copy = new Form[forms.Count]; var ids = new HashSet<string>(StringComparer.Ordinal);
            bool female = false, male = false, asexual = false;
            for (int i = 0; i < copy.Length; i++)
            {
                var form = forms[i];
                if (string.IsNullOrWhiteSpace(form.Id) || !ids.Add(form.Id) || !CharacterSexValues.IsKnown(form.Sex))
                    throw new ArgumentException("Invalid or duplicate species form.");
                copy[i] = form; female |= form.Sex == CharacterSex.Female; male |= form.Sex == CharacterSex.Male;
                asexual |= form.Sex == CharacterSex.Asexual;
            }
            Id = id; Label = label; BodyPlan = bodyPlan; DyeCount = dyeCount; Forms = Array.AsReadOnly(copy);
            AppearanceDyeLabel = appearanceDyeLabel;
            this.randomizeHairDye = randomizeHairDye;
            this.randomizeClothDye = randomizeClothDye;
            SeparateClothDyes = separateClothDyes;
            this.ageForms = new AgeForm[ageForms?.Count ?? 0];
            for (int i = 0; i < this.ageForms.Length; i++)
            {
                var stage = ageForms[i];
                if (!double.IsFinite(stage.MinimumYears) || stage.MinimumYears < 0 ||
                    (i == 0 ? stage.MinimumYears != 0 : stage.MinimumYears <= this.ageForms[i - 1].MinimumYears) ||
                    female && !Accepts(stage.FemaleForm, CharacterSex.Female) || male && !Accepts(stage.MaleForm, CharacterSex.Male) ||
                    asexual && !Accepts(stage.AsexualForm, CharacterSex.Asexual))
                    throw new ArgumentException("Invalid species age form on " + id);
                this.ageForms[i] = stage;
            }
        }
        internal string FormAt(string selected, CharacterSex sex, double years, out int stageRevision)
        {
            stageRevision = 0;
            for (int i = ageForms.Length - 1; i >= 0; i--)
                if (years >= ageForms[i].MinimumYears)
                {
                    stageRevision = i + 1;
                    return sex switch
                    {
                        CharacterSex.Female => ageForms[i].FemaleForm,
                        CharacterSex.Male => ageForms[i].MaleForm,
                        CharacterSex.Asexual => ageForms[i].AsexualForm,
                        _ => throw new ArgumentException("Unknown character sex.", nameof(sex))
                    };
                }
            return selected;
        }
        internal bool Accepts(string form, CharacterSex sex)
        { foreach (var value in Forms) if (value.Id == form && value.Sex == sex) return true; return false; }
        internal bool SupportsSex(CharacterSex sex)
        { foreach (var form in Forms) if (form.Sex == sex) return true; return false; }
        internal void ValidateGeneration(BodyPlan plan)
        {
            foreach (var sex in CharacterSexValues.Known)
            {
                if (!plan.CanGenerateSex(sex)) continue;
                if (!SupportsSex(sex)) throw new ArgumentException("Species lacks a form for a sex generated by its body plan: " + Id + "/" + sex);
            }
        }
        internal string DefaultForm(CharacterSex sex)
        { foreach (var value in Forms) if (value.Sex == sex) return value.Id; throw new ArgumentException("Unsupported character sex."); }
        internal CharacterDyes RollDyes(int? originSeed, Random unseeded)
        {
            if (!randomizeHairDye && !randomizeClothDye) return CharacterDyes.Original;
            // Keep the palette draws independent of the candidate's skill and sex rolls.
            var random = originSeed.HasValue ? new Random(originSeed.Value ^ 0x445945) : unseeded;
            int hair = randomizeHairDye ? random.Next(DyeCount) : -1;
            int cloth = randomizeClothDye ? random.Next(DyeCount) : -1;
            if (!SeparateClothDyes || !randomizeClothDye) return new CharacterDyes(cloth, -1, -1, hair);
            int trousers = random.Next(DyeCount);
            int accent = random.Next(DyeCount);
            return new CharacterDyes(cloth, -1, -1, hair, trousers, accent);
        }
        internal bool Accepts(CharacterDyes dyes) => Valid(dyes.Cloth) && Valid(dyes.Metal) && Valid(dyes.Leather) && Valid(dyes.Hair) &&
            (SeparateClothDyes ? Valid(dyes.Trousers) && Valid(dyes.Accent) : dyes.Trousers == dyes.Cloth && dyes.Accent == dyes.Cloth);
        private bool Valid(int row) => row >= -1 && row < DyeCount;
    }

    public readonly struct CharacterDyes : IEquatable<CharacterDyes>
    {
        public int Cloth { get; }
        public int Metal { get; }
        public int Leather { get; }
        public int Hair { get; }
        public int Trousers { get; }
        public int Accent { get; }
        public static CharacterDyes Original => new(-1, -1, -1, -1);
        public CharacterDyes(int cloth, int metal, int leather, int hair)
            : this(cloth, metal, leather, hair, cloth, cloth) { }
        public CharacterDyes(int cloth, int metal, int leather, int hair, int trousers, int accent)
        { Cloth = cloth; Metal = metal; Leather = leather; Hair = hair; Trousers = trousers; Accent = accent; }
        public bool Equals(CharacterDyes other) => Cloth == other.Cloth && Metal == other.Metal && Leather == other.Leather &&
            Hair == other.Hair && Trousers == other.Trousers && Accent == other.Accent;
        public override bool Equals(object obj) => obj is CharacterDyes other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Cloth, Metal, Leather, Hair, Trousers, Accent);
    }

    public readonly struct CharacterAppearanceView
    {
        public string Species { get; }
        public string SpeciesLabel { get; }
        public string AppearanceDyeLabel { get; }
        public bool SeparateClothDyes { get; }
        public string Form { get; }
        public CharacterDyes Dyes { get; }
        public long Revision { get; }
        internal CharacterAppearanceView(CharacterSpecies species, string form, CharacterDyes dyes, long revision)
        {
            Species = species?.Id; SpeciesLabel = species?.Label; AppearanceDyeLabel = species?.AppearanceDyeLabel;
            SeparateClothDyes = species?.SeparateClothDyes == true;
            Form = form; Dyes = dyes; Revision = revision;
        }
    }

    [Serializable] public sealed class SavedCharacterAppearance
    {
        public string species, form;
        public int cloth = -1, metal = -1, leather = -1, hair = -1;
        // Missing fields mean one shared cloth color. Both -1 and 0 are valid explicit selections.
        public bool hasSeparateClothDyes;
        public int trousers, accent;
        // Absent on older saves, whose non-original dyes were always player edits.
        public bool generatedDyes;
    }
}
