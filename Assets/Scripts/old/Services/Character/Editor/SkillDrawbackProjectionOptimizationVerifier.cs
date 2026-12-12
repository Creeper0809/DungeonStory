#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using DungeonStory.Characters;
using Unity.Profiling;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

public static class SkillDrawbackProjectionOptimizationVerifier
{
    internal const string BeforeName = "Audit.SkillDrawbacks.Before";
    internal const string AfterName = "Audit.SkillDrawbacks.After";
    private static readonly ProfilerMarker Before = new(ProfilerCategory.Scripts, BeforeName);
    private static readonly ProfilerMarker After = new(ProfilerCategory.Scripts, AfterName);
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo Growth = typeof(CharacterProgression).GetField("growthState", Flags);
    private static int sink = 17;

    private sealed class SettingsProvider : ICharacterSkillSystemSettingsProvider
    {
        public CharacterSkillSystemSettingsSO Settings { get; set; }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly GameObject root = new("Skill drawback projection fixture");
        public readonly CharacterSO Data = ScriptableObject.CreateInstance<CharacterSO>();
        public readonly CharacterSkillSystemSettingsSO Settings = EditorCharacterSkillSettingsFactory.CreateTransientDefaults();
        public readonly CharacterProgression Progression;
        public readonly SettingsProvider Provider;
        public Fixture()
        {
            // Never publish this controlled actor to the live scene population.
            root.SetActive(false);
            CharacterActor actor = root.AddComponent<CharacterActor>();
            CharacterIdentity identity = root.GetComponent<CharacterIdentity>();
            typeof(CharacterActor).GetField("identity", Flags).SetValue(actor, identity);
            typeof(CharacterIdentity).GetField("data", Flags).SetValue(identity, Data);
            Progression = root.GetComponent<CharacterProgression>();
            typeof(CharacterProgression).GetField("actor", Flags).SetValue(Progression, actor);
            Provider = new SettingsProvider { Settings = Settings };
            typeof(CharacterProgression).GetField("settingsProvider", Flags).SetValue(Progression, Provider);
            Data.name = "QA skill drawback owner";
            Data.role = CharacterRole.Regular;
        }
        public string OwnedState()
        {
            var growth = (CharacterGrowthState)Growth.GetValue(Progression);
            return (growth == null ? "<null>" : JsonUtility.ToJson(growth)) + "|" + JsonUtility.ToJson(Data);
        }
        public void Dispose()
        {
            UnityEngine.Object.DestroyImmediate(root);
            UnityEngine.Object.DestroyImmediate(Data);
            UnityEngine.Object.DestroyImmediate(Settings);
        }
    }

    private static string Signature(IReadOnlyList<IGameplayEffectSource> sources)
    {
        var result = new StringBuilder();
        foreach (IGameplayEffectSource source in sources)
        {
            result.Append(source.SourceRef.Kind).Append('|').Append(source.SourceRef.SourceId).Append(':');
            foreach (GameplayEffectBinding effect in source.Effects)
                result.Append(JsonUtility.ToJson(effect)).Append('|').Append(BitConverter.SingleToInt32Bits(effect.value)).Append(';');
        }
        return result.ToString();
    }

    private static string Outcome(Func<CharacterProgression, IReadOnlyList<IGameplayEffectSource>> project,
        CharacterProgression progression)
    {
        try { return "value:" + Signature(project(progression)); }
        catch (Exception error)
        { return "error:" + error.GetType().FullName + "|" + (error as ArgumentException)?.ParamName + "|" + error.Message; }
    }

    private static CharacterSkillInstance Plain(string id) => new()
    {
        id = id, displayName = "부담 없는 스킬", usableFrom = OffenseFormationMask.None,
        modules = new() { null, new() { moduleId = "unused", variantId = "unused" } },
        evidenceBindings = new() { null, new() { facts = new() { null, new() { factId = "fact:test", value = "detached" } } } },
        formulaCapabilities = new() { null, new() { parameters = new() { null, new() { parameterId = "unused", units = 17 } } } }
    };

    // Immutable v5 authority/numbers also used by FormulaFinalReviewDebugScenarios.
    private static CharacterSkillInstance Burden(string id = "skill:qa:burden") => new()
    {
        id = id, ruleId = "qa:archive-v5", displayName = "방어 기억", kind = CharacterSkillKind.Active,
        trigger = CharacterSkillTrigger.ManualCombat, target = CharacterSkillTarget.Self,
        targetingMode = CharacterSkillTargetingMode.Self, effectArea = CharacterSkillEffectArea.Single, areaSize = 1,
        formulaVersion = 5, formulaCatalogSha256 = "adb5e6fea3a46e2e33e1e03bb89120a923811d7099f3b9c5b6fea99397b76333",
        calculatedCost = 4, positiveCost = 5, narrativeBudget = 8, drawbackCredit = 1, drawbackEvidenceQualified = true,
        presentationId = "presentation:qa:archive-v5", mechanicalDescription = "방어 15%, 2턴",
        narrativeFlavor = "옛 전투의 방어 경험이 남아 있다.", evidenceIds = new() { "qa:archive:combat-completed" },
        modules = new() { new() { moduleId = "guard" } },
        formulaCapabilities = new() { new()
        {
            capabilityId = "guard", formatterId = "guard", applicatorId = "guard", parameters = new()
            {
                new() { parameterId = "count", units = 1 }, new() { parameterId = "duration", units = 2 },
                new() { parameterId = "magnitude", units = 150 }, new() { parameterId = "targetCount", units = 1 }
            }
        } },
        drawbackId = "character-skill:drawback:combat-power:+1",
        drawbackEffect = new()
        {
            drawbackModuleId = "character-skill:drawback:combat-power", effectId = "effect:character:combat-power:multiply",
            targetId = "character:combat-power", operation = GameplayEffectOperation.Multiply,
            value = .97f, severityUnits = 1, displayName = "전투 후유증"
        }
    };

    public static string Verify()
    {
        using var fixture = new Fixture();
        int compared = 0, failures = 0;
        void Compare(string name, Func<CharacterGrowthState> make, bool? rejected = null)
        {
            Growth.SetValue(fixture.Progression, make());
            string expected = Outcome(OriginalSkillDrawbackProjection.Project, fixture.Progression);
            string ownerAfter = fixture.OwnedState();
            Growth.SetValue(fixture.Progression, make());
            string actual = Outcome(CharacterSkillDrawbackEffectSourceProjection.Project, fixture.Progression);
            Require(expected == actual && ownerAfter == fixture.OwnedState(), "Projection/state/exception differs: " + name);
            bool failed = expected.StartsWith("error:", StringComparison.Ordinal);
            Require(rejected == null || rejected == failed, "Fixture acceptance differs: " + name + " " + expected);
            compared++;
            if (failed) failures++;
        }
        Require(Outcome(OriginalSkillDrawbackProjection.Project, null)
            == Outcome(CharacterSkillDrawbackEffectSourceProjection.Project, null), "Null progression changed.");
        Compare("null growth", () => null, false);
        Compare("empty", () => new(), false);
        Compare("null collections", () => new() { activeSkills = null, passiveSkills = null }, false);
        Compare("null active root", () => new() { activeSkills = new() { null } }, true);
        Compare("null passive root", () => new() { passiveSkills = new() { null } }, true);
        Compare("unused nested nulls", () => new() { activeSkills = new() { Plain("same"), Plain("same") } }, false);
        Compare("exact absence", () => new() { activeSkills = new() { new() { drawbackEffect = new() } } }, false);
        Compare("null-string absence", () => new() { activeSkills = new() { new() { drawbackEffect = new()
            { drawbackModuleId = null, effectId = null, targetId = null, displayName = null } } } }, false);
        Action<CharacterSkillDrawbackEffectEnvelope>[] partial =
        {
            value => value.drawbackModuleId = "partial", value => value.effectId = "partial",
            value => value.targetId = "partial", value => value.displayName = "partial",
            value => value.value = 0f, value => value.operation = GameplayEffectOperation.Multiply,
            value => value.severityUnits = 2
        };
        for (int i = 0; i < partial.Length; i++)
        {
            int index = i;
            Compare("partial sentinel " + i, () =>
            {
                var skill = Plain("partial"); skill.drawbackEffect = new(); partial[index](skill.drawbackEffect);
                return new() { activeSkills = new() { skill } };
            }, true);
        }
        Compare("active burden", () => new() { activeSkills = new() { Burden() } }, false);
        Compare("passive slot burden", () => new() { passiveSkills = new() { Burden() } }, false);
        Compare("ultimate burden", () => new() { ultimate = Burden() }, false);
        Compare("nonburden ultimate", () => new() { ultimate = Plain("ultimate") }, false);
        Compare("duplicate filtered roots", () => new() { activeSkills = new() { Burden() }, passiveSkills = new() { Burden() } }, true);
        Compare("null wins over duplicate", () => new() { activeSkills = new() { Burden(), Burden() }, passiveSkills = new() { null } }, true);
        Compare("sorted output", () => new() { activeSkills = new() { Burden("z"), Burden("a") } }, false);
        foreach (float value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -0f })
            Compare("invalid effect value", () => { var skill = Burden(); skill.drawbackEffect.value = value;
                return new() { activeSkills = new() { skill } }; }, true);
        foreach (Action<CharacterSkillInstance> change in new Action<CharacterSkillInstance>[]
        {
            skill => skill.formulaVersion = 0, skill => skill.displayName = "", skill => skill.presentationId = "",
            skill => skill.drawbackEffect.effectId = "unknown", skill => skill.drawbackEffect.drawbackModuleId = "unknown",
            skill => skill.drawbackEffect.severityUnits = 0, skill => skill.formulaCapabilities = null,
            skill => skill.modules = null
        })
            Compare("malformed burden", () => { var skill = Burden(); change(skill);
                return new() { activeSkills = new() { skill } }; }, true);
        foreach (string field in new[] { "acquisitionRollbackPending", "traitReactionRollbackPending", "memoryErasureRollbackPending" })
        {
            FieldInfo flag = typeof(CharacterProgression).GetField(field, Flags);
            flag.SetValue(fixture.Progression, true);
            try { Compare(field, () => new() { activeSkills = new() { null } }, true); }
            finally { flag.SetValue(fixture.Progression, false); }
        }
        var inference = new CharacterTraitInferenceTransaction(fixture.Progression);
        typeof(CharacterProgression).GetField("traitInference", Flags).SetValue(fixture.Progression, inference);
        typeof(CharacterTraitInferenceTransaction).GetField("traitInferenceRollbackPending", Flags).SetValue(inference, true);
        Compare("trait inference gate", () => null, true);
        typeof(CharacterProgression).GetField("traitInference", Flags).SetValue(fixture.Progression, null);
        fixture.Provider.Settings = null;
        Compare("settings before growth", () => new() { activeSkills = new() { null } }, true);
        fixture.Provider.Settings = fixture.Settings;
        fixture.Data.role = CharacterRole.Owner;
        Compare("owner fallbacks", () => new(), false);
        FieldInfo ownerSkills = typeof(CharacterSO).GetField("ownerFixedSkills", Flags);
        ownerSkills.SetValue(fixture.Data, new CharacterSkillInstance[] { null });
        Compare("owner validation before active burden", () => new() { activeSkills = new() { new() { drawbackEffect = new() { value = 0f } } } }, true);
        ownerSkills.SetValue(fixture.Data, Enumerable.Repeat(Plain("overflow"), 5).ToArray());
        Compare("excess owner skills", () => new(), true);
        ownerSkills.SetValue(fixture.Data, Array.Empty<CharacterSkillInstance>());
        fixture.Data.role = CharacterRole.Regular;

        Growth.SetValue(fixture.Progression, new CharacterGrowthState { activeSkills = new() { Burden(), Plain("unused") } });
        IReadOnlyList<CharacterSkillInstance> detached = fixture.Progression.CaptureRuntimeStatDrawbackSkills();
        Require(detached.Count == 1, "Filtered capture must contain the actual burden.");
        string frozen = fixture.OwnedState();
        detached[0].drawbackEffect.value = 71f;
        detached[0].modules[0].moduleId = "external";
        detached[0].formulaCapabilities[0].parameters[0].units = 71;
        Require(fixture.OwnedState() == frozen, "Filtered capture exposed owned state.");
        IReadOnlyList<IGameplayEffectSource> projected = CharacterSkillDrawbackEffectSourceProjection.Project(fixture.Progression);
        Require(projected.Count == 1, "Valid burden did not enter shared effects.");
        string signature = Signature(projected);
        projected[0].Effects[0].value = 71f;
        Require(Signature(CharacterSkillDrawbackEffectSourceProjection.Project(fixture.Progression)) == signature
            && fixture.OwnedState() == frozen, "Returned bindings shared state across queries.");

        var rich = Plain("deep-copy"); rich.drawbackEffect = new() { value = 0f };
        Growth.SetValue(fixture.Progression, new CharacterGrowthState { activeSkills = new() { rich } });
        CharacterSkillInstance expectedCopy = fixture.Progression.ActiveSkills.Single();
        CharacterSkillInstance actualCopy = fixture.Progression.CaptureRuntimeStatDrawbackSkills().Single();
        Require(JsonUtility.ToJson(expectedCopy) == JsonUtility.ToJson(actualCopy)
            && actualCopy.usableFrom == OffenseFormationMask.Any, "Matching clone normalization changed.");
        frozen = fixture.OwnedState();
        actualCopy.evidenceBindings[0].facts[1].value = "external";
        actualCopy.evidenceIds.Add("external");
        actualCopy.formulaCapabilities[0].parameters[0].units = 71;
        Require(fixture.OwnedState() == frozen, "Nested evidence/formula capture exposed owned state.");

        Growth.SetValue(fixture.Progression, new CharacterGrowthState
        { activeSkills = new() { Plain("a"), Plain("b"), Plain("c") },
          passiveSkills = new() { Plain("d"), Plain("e") }, ultimate = Plain("u") });
        var before = new List<double>(); var after = new List<double>();
        double Measure(bool current)
        {
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < 256; i++)
            {
                var value = current ? CharacterSkillDrawbackEffectSourceProjection.Project(fixture.Progression)
                    : OriginalSkillDrawbackProjection.Project(fixture.Progression);
                sink = unchecked(sink * 31 + value.Count);
            }
            return (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
        }
        for (int i = 0; i < 3; i++) { Measure(false); Measure(true); }
        for (int i = 0; i < 8; i++)
            if ((i & 1) == 0) { before.Add(Measure(false)); after.Add(Measure(true)); }
            else { after.Add(Measure(true)); before.Add(Measure(false)); }
        return "SKILL_DRAWBACK_FILTERED_CAPTURE=PASS\ncomparisons=" + compared + "\nmatched_failures=" + failures
            + "\nowner_gates=4; owner_fixed_full_validation=preserved; detached_skill_and_binding=PASS"
            + "\ncpu_scope=controlled no-burden3active/2passive/1ultimate with nested data;256calls/sample;3warmups;8alternating samples; no whole-game speed or allocation claim"
            + "\ncpu_before_ms=" + string.Join(",", before.Select(value => value.ToString("R", CultureInfo.InvariantCulture)))
            + "\ncpu_after_ms=" + string.Join(",", after.Select(value => value.ToString("R", CultureInfo.InvariantCulture)))
            + "\nchecksum=" + sink;
    }

    public static Action CreateRawProbe(CharacterProgression progression)
    {
        bool reverse = false;
        return () =>
        {
            IReadOnlyList<IGameplayEffectSource> before = null, after = null;
            for (int turn = 0; turn < 2; turn++)
                if ((turn == 0) == reverse) { using (After.Auto()) after = CharacterSkillDrawbackEffectSourceProjection.Project(progression); }
                else { using (Before.Auto()) before = OriginalSkillDrawbackProjection.Project(progression); }
            reverse = !reverse;
            Require(Signature(before) == Signature(after), "Actual paired skill source projection changed.");
        };
    }

    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
}

// The exact pre-B17 projection is appended below and pinned by the QA binding.
internal static class OriginalSkillDrawbackProjection
{
    private sealed class SkillDrawbackEffectSource : IGameplayEffectSource
    {
        public SkillDrawbackEffectSource(
            string skillId,
            GameplayEffectBinding effect)
        {
            SourceRef = new GameplayEffectSourceRef(
                GameplayEffectSourceKind.Status,
                "character-skill-burden:" + skillId);
            Effects = new[] { effect };
        }

        public GameplayEffectSourceRef SourceRef { get; }
        public IReadOnlyList<GameplayEffectBinding> Effects { get; }
    }

    public static IReadOnlyList<IGameplayEffectSource> Project(
        CharacterProgression progression)
    {
        if (progression == null)
            return Array.Empty<IGameplayEffectSource>();
        CharacterSkillSystemSettingsSO settings = progression.SkillSettings;
        if (settings == null)
            return Array.Empty<IGameplayEffectSource>();

        CharacterSkillInstance[] skills = progression.ActiveSkills
            .Concat(progression.PassiveSkills)
            .Concat(progression.OwnerFixedSkills)
            .Concat(progression.Ultimate == null
                ? Array.Empty<CharacterSkillInstance>()
                : new[] { progression.Ultimate })
            .Where(value => value?.drawbackEffect != null
                && !CharacterSkillDrawbackEffectEnvelope.IsExactSerializedAbsence(
                    value.drawbackEffect))
            .GroupBy(value => value.id, StringComparer.Ordinal)
            .Select(group => group.Single())
            .OrderBy(value => value.id, StringComparer.Ordinal)
            .ToArray();

        List<IGameplayEffectSource> sources = new();
        foreach (CharacterSkillInstance skill in skills)
        {
            if (skill.formulaVersion <
                CharacterSkillFormulaGeneration.RuntimeStatDrawbackFormulaVersion)
                throw new InvalidOperationException(
                    $"Legacy skill '{skill.id}' cannot carry a runtime stat drawback.");
            if (!skill.IsReady)
                throw new InvalidOperationException(
                    $"Unresolved skill '{skill.id}' cannot project a runtime stat drawback.");
            CharacterSkillFormulaGeneration.ValidateRestoredFormulaSkill(
                skill,
                settings);
            CharacterSkillDrawbackEffectEnvelope frozen = skill.drawbackEffect;
            CharacterSkillDrawbackCapabilityDefinition authored =
                settings.FindDrawback(frozen.drawbackModuleId)
                ?? throw new InvalidOperationException(
                    $"Skill '{skill.id}' references an unknown drawback effect.");
            GameplayEffectBinding binding = new GameplayEffectBinding
            {
                bindingId = "skill-burden:" + skill.id + ":" + frozen.effectId,
                definition = authored.effectDefinition,
                value = frozen.value
            };
            GameplayEffectSourceRef sourceRef = new(
                GameplayEffectSourceKind.Status,
                "character-skill-burden:" + skill.id);
            if (!binding.IsValidFor(sourceRef, out string reason))
                throw new InvalidOperationException(
                    $"Skill '{skill.id}' burden cannot enter the gameplay-effect runtime: {reason}.");
            sources.Add(new SkillDrawbackEffectSource(skill.id, binding));
        }
        return sources;
    }
}
#endif
