using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public interface ICharacterAppearance
    {
        bool TryRead(string actor, out CharacterAppearanceView view);
        bool TryDye(string actor, CharacterDyes dyes, out string reason);
    }

    public sealed partial class ActorPopulation
    {
        private sealed class AppearanceAccess : ICharacterAppearance
        {
            private readonly ActorPopulation owner;
            internal AppearanceAccess(ActorPopulation owner) => this.owner = owner;
            public bool TryRead(string actor, out CharacterAppearanceView view) => owner.TryReadAppearance(actor, out view);
            public bool TryDye(string actor, CharacterDyes dyes, out string reason) => owner.TryDyeAppearance(actor, dyes, out reason);
        }
        private ICharacterAppearance appearanceAccess;
        public ICharacterAppearance Appearance => appearanceAccess ??= new AppearanceAccess(this);
        private Dictionary<string, CharacterSpecies> species;
        private string defaultSpecies;

        public void ConfigureSpecies(IReadOnlyList<CharacterSpecies> definitions, string defaultId)
        {
            if (HasActors || species != null || definitions == null) throw new InvalidOperationException("Configure species before actors spawn.");
            var next = new Dictionary<string, CharacterSpecies>(StringComparer.Ordinal);
            foreach (var value in definitions)
            {
                if (value == null || !Bodies.TryReadDefinition(value.BodyPlan, out var plan) || !next.TryAdd(value.Id, value))
                    throw new ArgumentException("Missing body or duplicate species.");
                value.ValidateGeneration(plan);
            }
            if (next.Count != 0 && (defaultId == null || !next.ContainsKey(defaultId)) || next.Count == 0 && defaultId != null)
                throw new ArgumentException("Invalid default species.");
            species = next; defaultSpecies = defaultId;
        }

        private bool TryPrepareAppearance(string bodyPlan, CharacterSex sex, SavedBody saved, CharacterOriginProfile origin,
            out CharacterSpecies definition, out string form, out CharacterDyes dyes)
        {
            definition = null; form = null; dyes = CharacterDyes.Original;
            var record = saved?.appearance;
            if (!string.IsNullOrEmpty(record?.species) && string.IsNullOrWhiteSpace(record.form)) return false;
            if (record != null && !record.hasSeparateClothDyes && (record.trousers != 0 || record.accent != 0)) return false;
            // Old saves and body-only fixtures have no appearance record. Never reinterpret a populated unknown record.
            string id = record?.species ?? origin?.Species;
            bool explicitChoice = !string.IsNullOrEmpty(id);
            if (!explicitChoice && record != null && (record.generatedDyes || record.hasSeparateClothDyes || !string.IsNullOrEmpty(record.form) ||
                !(record.cloth == -1 && record.metal == -1 && record.leather == -1 && record.hair == -1 ||
                  record.cloth == 0 && record.metal == 0 && record.leather == 0 && record.hair == 0)))
                return false;
            id = explicitChoice ? id : defaultSpecies;
            if (id == null) return !explicitChoice;
            if (species == null || !species.TryGetValue(id, out definition)) return false;
            if (definition.BodyPlan != bodyPlan)
            {
                definition = null;
                return !explicitChoice; // Explicit compatibility for existing non-humanoid body rigs.
            }
            if (!definition.SupportsSex(sex)) return false;
            form = !string.IsNullOrEmpty(record?.form) ? record.form : definition.DefaultForm(sex);
            if (explicitChoice && record != null)
                dyes = record.hasSeparateClothDyes
                    ? new(record.cloth, record.metal, record.leather, record.hair, record.trousers, record.accent)
                    : new(record.cloth, record.metal, record.leather, record.hair);
            return definition.Accepts(form, sex) && definition.Accepts(dyes);
        }

        internal bool TryReadAppearance(string id, out CharacterAppearanceView view)
        {
            view = default;
            if (!TryFindIdentity(id, out var actor)) return false;
            view = actor.Appearance; return true;
        }
        internal bool TryDyeAppearance(string id, CharacterDyes dyes, out string reason)
        {
            reason = null;
            if (!TryFindIdentity(id, out var actor)) { reason = "인물을 찾을 수 없습니다."; return false; }
            if (!actor.TryDye(dyes)) { reason = "이 외형에서 사용할 수 없는 색상입니다."; return false; }
            return true;
        }
    }
}
