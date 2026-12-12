#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.Foundation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VContainer;

public static class NarrativeContextLifetimeDebugScenarios
{
    internal const string SharedHeaderAfterName = "Audit.SkillHeader.FreshShared";

    internal static Action CreateSharedHeaderProbe(IObjectResolver services,
        IReadOnlyList<CharacterActor> population, out string report)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var growthField = typeof(CharacterProgression).GetField("growthState", flags);
        int DraftCount(CharacterActor actor) => ((CharacterGrowthState)growthField.GetValue(actor.Progression))?.drafts?.Count ?? 0;
        var actors = population.Where(actor => actor != null && actor.Progression != null && !actor.IsDead)
            .OrderByDescending(DraftCount).Take(2).ToArray();
        Require(actors.Length == 2 && actors.All(actor => DraftCount(actor) > 0), "Header comparison requires two actual nonempty-draft actors.");
        var generator = services.Resolve<ICharacterSkillGenerationService>();
        var contexts = services.Resolve<ICharacterSkillNarrativeContext>();
        var inputs = actors.Select(actor =>
        {
            var draft = generator.CreateDraft(actor.Progression, CharacterSkillKind.Active, 5);
            return (Actor: actor, Draft: draft, Material: CharacterSkillPromptBuilder.BuildModuleSelectionPublicMaterial(contexts, actor.Progression, draft));
        }).ToArray();
        foreach (var input in inputs)
        {
            var expected = LegacyCaptureHeader(input.Actor.Progression, input.Draft, input.Material);
            var actual = CharacterSkillRequestContextSnapshot.Capture(input.Actor.Progression, input.Draft, input.Material);
            Require(JsonUtility.ToJson(expected) == JsonUtility.ToJson(actual), "Header values changed.");
            var saved = input.Draft.Clone(); saved.requestContextVersion = 1; saved.requestContext = actual;
            var restored = JsonUtility.FromJson<CharacterSkillDraft>(JsonUtility.ToJson(saved));
            Require(restored.RestoreRequestPublicContext().SemanticHash == input.Material.SemanticHash, "Persisted header did not restore exact context.");
            string currentJson = DungeonCharacterWorldSaveCodec.SerializeFields(saved);
            Require(!Newtonsoft.Json.Linq.JObject.Parse(currentJson).ContainsKey("requestContextHash"),
                "New request data still carries a redundant header hash.");
            var legacy = Newtonsoft.Json.Linq.JObject.Parse(currentJson);
            legacy["requestContextHash"] = "obsolete-legacy-header-hash";
            var legacyRestored = DungeonSaveJson.Deserialize<CharacterSkillDraft>(legacy.ToString());
            Require(JsonUtility.ToJson(legacyRestored.requestContext) == JsonUtility.ToJson(saved.requestContext)
                && legacyRestored.RestoreRequestPublicContext().SemanticHash == input.Material.SemanticHash,
                "Legacy data with an unused header hash did not preserve its frozen values.");
            restored.requestContext.characterName = string.Empty;
            Reject<InvalidOperationException>(() => restored.RestoreRequestPublicContext());
            var wrong = input.Draft.Clone(); wrong.ownerBinding.persistentId += ":foreign";
            Reject<InvalidOperationException>(() => LegacyCaptureHeader(input.Actor.Progression, wrong, input.Material));
            Reject<InvalidOperationException>(() => CharacterSkillRequestContextSnapshot.Capture(input.Actor.Progression, wrong, input.Material));
        }
        using (var fixture = new ActorFixture("character:header-fallback", "Header fallback"))
        using (var scope = new AuthorityScope(fixture.Actor, "Human", 12, fixture.Actor, fixture.Actor))
        {
            var owner = fixture.Actor.Progression;
            CharacterAiEditorTestDependencies.GetOwnedNarrativeForFixture(owner).facts.Add(new CharacterNarrativeFact
            {
                domain = CharacterNarrativeDomain.Work, factId = "work:header-name", subjectId = "facility:header-name",
                outcome = "completed", count = 1, milestoneCount = 1, lastDay = 1
            });
            var material = scope.Context.BuildPublicMaterialForActor(LocalLlmRequestProfiles.CharacterSkill.Id, fixture.Actor, true, true);
            var draft = new CharacterSkillDraft { requestKey = "skill:header-fallback",
                ownerBinding = CharacterNarrativeRequestOwnerBinding.Capture(owner) };
            var actorField = typeof(CharacterProgression).GetField("actor", flags);
            var growth = (CharacterGrowthState)growthField.GetValue(owner);
            var priorActor = actorField.GetValue(owner); string priorName = growth.displayName;
            try
            {
                actorField.SetValue(owner, null); growth.displayName = "Fallback header";
                var expected = LegacyCaptureHeader(owner, draft, material);
                var actual = CharacterSkillRequestContextSnapshot.Capture(owner, draft, material);
                Require(actual.characterName == "Fallback header" && JsonUtility.ToJson(expected) == JsonUtility.ToJson(actual), "Actorless header name fallback changed.");
                growth.displayName = string.Empty;
                Reject<InvalidOperationException>(() => LegacyCaptureHeader(owner, draft, material));
                Reject<InvalidOperationException>(() => CharacterSkillRequestContextSnapshot.Capture(owner, draft, material));
            }
            finally { actorField.SetValue(owner, priorActor); growth.displayName = priorName; }
        }
        var detached = new CharacterSkillGenerationService(contexts, services.Resolve<ICharacterSkillSystemSettingsProvider>(),
            services.Resolve<ILocalLlmRuntimeProvider>(), services.Resolve<IUiClock>());
        var build = (MaterialBuild)typeof(CharacterSkillGenerationService).GetMethod("TryBuildLivePublicMaterial", flags)
            .CreateDelegate(typeof(MaterialBuild), detached);
        int consumed = 0;
        NarrativePublicContextMaterial Fresh((CharacterActor Actor, CharacterSkillDraft Draft, NarrativePublicContextMaterial Material) input, bool shared)
        {
            if (!shared) consumed += input.Actor.Progression.GrowthState.drafts.Count;
            var draft = input.Draft.Clone();
            Require(build(input.Actor.Progression, draft, out var material, out string failure, null), "Fresh header build failed: " + failure);
            return material;
        }
        foreach (var input in inputs)
            Require(JsonUtility.ToJson(Fresh(input, false).CaptureSnapshot()) == JsonUtility.ToJson(Fresh(input, true).CaptureSnapshot()), "Full fresh material changed.");
        report = "PASS_SHARED_SKILL_HEADER; actualActors=2; draftCounts=" + string.Join(",", actors.Select(DraftCount))
            + "; headerValues=equal; persistedRestore=equal; legacyHashField=ignored; newHashField=absent; invalidHeader/foreignOwner=rejected; controlledFallback/blankName=equal; freshMaterial=equal; requestHeaderHash=removed";
        var headerBefore = new Unity.Profiling.ProfilerMarker("Audit.SkillHeader.HeaderTwo");
        var headerAfter = new Unity.Profiling.ProfilerMarker("Audit.SkillHeader.HeaderShared");
        var freshBefore = new Unity.Profiling.ProfilerMarker("Audit.SkillHeader.FreshTwo");
        var freshAfter = new Unity.Profiling.ProfilerMarker(SharedHeaderAfterName);
        int calls = 0;
        return () =>
        {
            if (++calls > 6) return;
            if ((calls & 1) == 0) { Read(false); Read(true); } else { Read(true); Read(false); }
            void Read(bool shared)
            {
                using ((shared ? headerAfter : headerBefore).Auto())
                    for (int pass = 0; pass < 22; pass++) foreach (var input in inputs)
                    {
                        var value = shared ? CharacterSkillRequestContextSnapshot.Capture(input.Actor.Progression, input.Draft, input.Material)
                            : LegacyCaptureHeader(input.Actor.Progression, input.Draft, input.Material);
                        consumed += value.characterName.Length;
                    }
                using ((shared ? freshAfter : freshBefore).Auto())
                    foreach (var input in inputs) consumed += Fresh(input, shared).PublicFacts.Count;
            }
        };
    }

    private static CharacterSkillRequestContextSnapshot LegacyCaptureHeader(
        CharacterProgression progression, CharacterSkillDraft draft, NarrativePublicContextMaterial material)
    {
        var snapshot = new CharacterSkillRequestContextSnapshot
        {
            version = 1,
            publicContext = material.CaptureSnapshot(),
            characterName = progression.Actor?.Identity?.DisplayName,
            origin = progression.GrowthState.origin ?? string.Empty,
            species = progression.Actor?.SpeciesTag ?? string.Empty,
            potential = CharacterSkillDisplay.Potential(progression.GrowthState.potentialGrade)
        };
        if (string.IsNullOrWhiteSpace(snapshot.characterName))
            snapshot.characterName = progression.GrowthState.displayName ?? "인물";
        if (string.IsNullOrWhiteSpace(snapshot.characterName))
            throw new InvalidOperationException("CharacterSkill request context requires a nonblank character name.");
        LegacyValidateHeaderOwner(material, draft);
        return snapshot;
    }

    private static void LegacyValidateHeaderOwner(NarrativePublicContextMaterial material, CharacterSkillDraft draft)
    {
        if (material.ProfileId != LocalLlmRequestProfiles.CharacterSkill.Id
            || material.SubjectKind != NarrativePublicSubjectKind.Character
            || material.SubjectId != draft.ownerBinding.persistentId)
            throw new InvalidOperationException("CharacterSkill frozen public context does not match its profile and owner.");
    }

    internal const string SharedGrowthAfterName = "Audit.PublicGrowth.MaterialShared";

    internal static Action CreateSharedGrowthProbe(IObjectResolver services,
        IReadOnlyList<CharacterActor> population, out string report)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var field = typeof(CharacterProgression).GetField("growthState", flags);
        int DraftCount(CharacterActor actor) => ((CharacterGrowthState)field.GetValue(actor.Progression))?.drafts?.Count ?? 0;
        // Read the count for selection only; never mutate or retain the owned state.
        var actors = population.Where(actor => actor != null && actor.Progression != null && !actor.IsDead)
            .OrderByDescending(DraftCount).Take(2).ToArray();
        Require(actors.Length == 2 && actors.All(actor => DraftCount(actor) > 0),
            "Shared growth comparison requires two actual actors with nonempty drafts.");
        var builder = services.Resolve<NarrativeRequestContextBuilder>();
        (string Origin, int KeyGrade, int LabelGrade) Read(CharacterActor actor, bool shared)
        {
            if (shared)
            {
                var growth = actor.Progression.GrowthState;
                return (growth.origin, (int)growth.potentialGrade, (int)growth.potentialGrade);
            }
            return (actor.Progression.GrowthState.origin,
                (int)actor.Progression.GrowthState.potentialGrade,
                (int)actor.Progression.GrowthState.potentialGrade);
        }
        int consumed = 0;
        NarrativePublicContextMaterial Material(CharacterActor actor, bool shared)
        {
            // The caller body is unchanged apart from sharing one snapshot.
            // Reconstruct its two removed copies before the current public call.
            if (!shared)
            {
                var first = actor.Progression.GrowthState;
                var second = actor.Progression.GrowthState;
                consumed += first.drafts.Count + second.drafts.Count;
            }
            return builder.BuildPublicMaterialForActor(LocalLlmRequestProfiles.CharacterSkill.Id, actor, true, true);
        }
        foreach (var actor in actors)
        {
            Require(Read(actor, false).Equals(Read(actor, true)), "Origin/potential fields changed.");
            Require(JsonUtility.ToJson(Material(actor, false).CaptureSnapshot())
                == JsonUtility.ToJson(Material(actor, true).CaptureSnapshot()), "Complete public context changed.");
            int count = DraftCount(actor);
            string origin = actor.Progression.GrowthState.origin;
            var detached = actor.Progression.GrowthState;
            detached.drafts.Clear(); detached.origin = "qa-detached-copy";
            Require(DraftCount(actor) == count && actor.Progression.GrowthState.origin == origin,
                "Public growth snapshot no longer isolates owner state.");
        }
        report = "PASS_PUBLIC_GROWTH_SHARED; actualActors=2; draftCounts=" + string.Join(",", actors.Select(DraftCount))
            + "; fields=equal; fullMaterialSnapshots=equal; detachedMutation=ownerUnchanged; reference=three reads vs one, and two removed copies plus unchanged current public caller; no new getter/cache/save change";
        var readBefore = new Unity.Profiling.ProfilerMarker("Audit.PublicGrowth.ReadThree");
        var readAfter = new Unity.Profiling.ProfilerMarker("Audit.PublicGrowth.ReadShared");
        var materialBefore = new Unity.Profiling.ProfilerMarker("Audit.PublicGrowth.MaterialThree");
        var materialAfter = new Unity.Profiling.ProfilerMarker(SharedGrowthAfterName);
        int calls = 0;
        return () =>
        {
            if (++calls > 6) return;
            if ((calls & 1) == 0) { Sample(false); Sample(true); } else { Sample(true); Sample(false); }
            void Sample(bool shared)
            {
                using ((shared ? readAfter : readBefore).Auto())
                    for (int pass = 0; pass < 22; pass++) foreach (var actor in actors)
                    {
                        var value = Read(actor, shared);
                        consumed += (value.Origin?.Length ?? 0) + value.KeyGrade + value.LabelGrade;
                    }
                using ((shared ? materialAfter : materialBefore).Auto())
                    foreach (var actor in actors) consumed += Material(actor, shared).PublicFacts.Count;
            }
        };
    }

    internal const string PublicMaterialAfterName = "Audit.PublicMaterial.FreshAfter";
    private delegate bool EntityLookup(string id, out NarrativePublicEntityInput entity);
    private delegate bool MaterialBuild(CharacterProgression owner, CharacterSkillDraft draft,
        out NarrativePublicContextMaterial material, out string failure, NarrativePublicContextMaterial restored);

    internal static Action CreatePublicMaterialProbe(IObjectResolver services,
        IReadOnlyList<CharacterActor> population, out string report)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var builder = services.Resolve<NarrativeRequestContextBuilder>();
        var world = services.Resolve<ICharacterWorldQuery>();
        var lifetime = services.Resolve<ICharacterLifetimeQuery>();
        EntityLookup Bind(NarrativeRequestContextBuilder value) => (EntityLookup)typeof(NarrativeRequestContextBuilder)
            .GetMethod("TryResolveCharacterEntity", flags).CreateDelegate(typeof(EntityLookup), value);
        var lookup = Bind(builder);
        string Result(EntityLookup read, string id)
        {
            try { return read(id, out var entity) ? entity.EntityId + "|" + entity.Kind + "|" + entity.DisplayName : "absent"; }
            catch (InvalidOperationException error) { return "invalid:" + error.Message; }
        }
        using (var first = new ActorFixture("character:lookup-same", "같은 이름"))
        using (var replica = new ActorFixture("character:lookup-same", "같은 이름"))
        using (var conflict = new ActorFixture("character:lookup-same", "다른 이름"))
        {
            void Check(CharacterActor[] live, CharacterActor[] retained, string id, bool invalid = false)
            {
                var view = new WorldView(live, retained);
                using var context = new NarrativeRequestContextBuilder(services.Resolve<ICharacterNarrativeQuery>(),
                    services.Resolve<ICharacterLifeQuery>(), services.Resolve<ICharacterNarrativeCatalog>(), view, view);
                EntityLookup before = (string target, out NarrativePublicEntityInput entity) => LegacyResolve(view, view, target, out entity);
                string expected = Result(before, id), actual = Result(Bind(context), id);
                Require(expected == actual && actual.StartsWith("invalid:", StringComparison.Ordinal) == invalid,
                    "Participant absence, duplicate identity or public-name conflict changed.");
            }
            Check(new[] { first.Actor }, new[] { first.Actor, replica.Actor }, " character:lookup-same ");
            Check(Array.Empty<CharacterActor>(), new[] { first.Actor }, "character:lookup-same");
            Check(new[] { first.Actor }, new[] { replica.Actor }, "character:lookup-absent");
            Check(new[] { first.Actor }, new[] { conflict.Actor }, "character:lookup-same", true);
        }
        var actors = population.Where(actor => actor != null && actor.Progression != null && !actor.IsDead).Take(2).ToArray();
        Require(actors.Length == 2, "Public material comparison needs two actual actors.");
        string[] ids = actors.SelectMany(actor => actor.Progression.NarrativeLedger.Facts.Select(fact => fact.subjectId)
                .Append(actor.Identity.PersistentId)).Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim()).Distinct(StringComparer.Ordinal).Take(16).ToArray();
        EntityLookup oldLookup = (string id, out NarrativePublicEntityInput entity) => LegacyResolve(world, lifetime, id, out entity);
        foreach (string id in ids) Require(Result(oldLookup, id) == Result(lookup, id), "Actual participant projection changed.");
        var addFacts = (Action<ICollection<NarrativePublicFactInput>, CharacterActor, string>)typeof(NarrativeRequestContextBuilder)
            .GetMethod("AddAuthoritativePublicFacts", flags).CreateDelegate(typeof(Action<ICollection<NarrativePublicFactInput>, CharacterActor, string>), builder);
        var culture = (Func<CharacterActor, string>)typeof(NarrativeRequestContextBuilder)
            .GetMethod("ResolveCultureOrSpecies", flags).CreateDelegate(typeof(Func<CharacterActor, string>), builder);
        var oldProjection = new NarrativePublicCharacterProjection(addFacts, culture, id => oldLookup(id, out var entity) ? entity : null);
        var currentProjection = new NarrativePublicCharacterProjection(addFacts, culture, id => lookup(id, out var entity) ? entity : null);
        NarrativePublicContextMaterial Project(NarrativePublicCharacterProjection projection, CharacterActor actor) =>
            projection.Build(LocalLlmRequestProfiles.CharacterSkill.Id, actor, true, true, null, null, false);
        foreach (var actor in actors)
            Require(JsonUtility.ToJson(Project(oldProjection, actor).CaptureSnapshot())
                == JsonUtility.ToJson(Project(currentProjection, actor).CaptureSnapshot()), "Actual complete public material changed.");
        var generator = services.Resolve<ICharacterSkillGenerationService>();
        var detached = new CharacterSkillGenerationService(services.Resolve<ICharacterSkillNarrativeContext>(),
            services.Resolve<ICharacterSkillSystemSettingsProvider>(), services.Resolve<ILocalLlmRuntimeProvider>(), services.Resolve<IUiClock>());
        var build = (MaterialBuild)typeof(CharacterSkillGenerationService).GetMethod("TryBuildLivePublicMaterial", flags)
            .CreateDelegate(typeof(MaterialBuild), detached);
        var drafts = actors.SelectMany(actor => new[] { CharacterSkillKind.Active, CharacterSkillKind.Passive }
            .Select(kind => (Actor: actor, Draft: generator.CreateDraft(actor.Progression, kind, kind == CharacterSkillKind.Active ? 5 : 1)))).ToArray();
        NarrativePublicContextMaterial Fresh((CharacterActor Actor, CharacterSkillDraft Draft) sample, bool previous)
        {
            var draft = sample.Draft.Clone();
            Require(build(sample.Actor.Progression, draft, out var material, out string failure, null), "Fresh material failed: " + failure);
            if (previous) CharacterSkillPromptBuilder.BuildNarrativeEvidenceReferences(draft, material);
            return material;
        }
        foreach (var sample in drafts)
        {
            var material = Fresh(sample, true);
            Require(JsonUtility.ToJson(material.CaptureSnapshot()) == JsonUtility.ToJson(Fresh(sample, false).CaptureSnapshot()),
                "Fresh skill public material changed.");
            var frozen = sample.Draft.Clone();
            Require(build(sample.Actor.Progression, frozen, out _, out _, null), "Could not freeze current request.");
            var restored = JsonUtility.FromJson<CharacterSkillDraft>(JsonUtility.ToJson(frozen));
            Require(build(sample.Actor.Progression, restored, out var resumed, out _, null)
                && resumed.SemanticHash == material.SemanticHash, "Restored request lost exact public context.");
            var invalid = sample.Draft.Clone();
            invalid.moduleSelectionOffers[0].evidenceFactIds.Add("skill-evidence:qa-missing");
            Require(!build(sample.Actor.Progression, invalid, out _, out _, null), "Fresh request accepted missing selected evidence.");
            Require(!build(sample.Actor.Progression, invalid, out _, out _, material), "Restored material bypassed evidence validation.");
        }
        report = $"PASS_PUBLIC_MATERIAL_LOCAL_READ; actualActors=2; participantTargets={ids.Length}; controlledNames=4; fullMaterialSnapshots=2; fresh/restored/missingEvidence={drafts.Length}; no queue/model/save schema change; reference=previous participant method and removed extra fresh reference check";
        var lookupBefore = new Unity.Profiling.ProfilerMarker("Audit.PublicMaterial.LookupBefore");
        var lookupAfter = new Unity.Profiling.ProfilerMarker("Audit.PublicMaterial.LookupAfter");
        var projectionBefore = new Unity.Profiling.ProfilerMarker("Audit.PublicMaterial.ProjectionBefore");
        var projectionAfter = new Unity.Profiling.ProfilerMarker("Audit.PublicMaterial.ProjectionAfter");
        var freshBefore = new Unity.Profiling.ProfilerMarker("Audit.PublicMaterial.FreshBefore");
        var freshAfter = new Unity.Profiling.ProfilerMarker(PublicMaterialAfterName);
        int calls = 0, consumed = 0;
        return () =>
        {
            if (++calls > 6) return;
            if ((calls & 1) == 0) { Read(false); Read(true); } else { Read(true); Read(false); }
            void Read(bool current)
            {
                using ((current ? lookupAfter : lookupBefore).Auto())
                    for (int pass = 0; pass < 22; pass++) foreach (string id in ids)
                        if ((current ? lookup : oldLookup)(id, out var entity)) consumed += entity.DisplayName.Length;
                using ((current ? projectionAfter : projectionBefore).Auto())
                    foreach (var actor in actors) consumed += Project(current ? currentProjection : oldProjection, actor).PublicFacts.Count;
                using ((current ? freshAfter : freshBefore).Auto())
                    foreach (var sample in drafts) consumed += Fresh(sample, !current).PublicFacts.Count;
            }
        };
    }

    internal static Action CreateRequiredPriorityProbe(IObjectResolver services,
        IReadOnlyList<CharacterActor> population, out string report)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var builder = services.Resolve<NarrativeRequestContextBuilder>();
        var addAuthority = (Action<ICollection<NarrativePublicFactInput>, CharacterActor, string>)typeof(NarrativeRequestContextBuilder)
            .GetMethod("AddAuthoritativePublicFacts", flags).CreateDelegate(typeof(Action<ICollection<NarrativePublicFactInput>, CharacterActor, string>), builder);
        var culture = (Func<CharacterActor, string>)typeof(NarrativeRequestContextBuilder)
            .GetMethod("ResolveCultureOrSpecies", flags).CreateDelegate(typeof(Func<CharacterActor, string>), builder);
        var lookup = (EntityLookup)typeof(NarrativeRequestContextBuilder)
            .GetMethod("TryResolveCharacterEntity", flags).CreateDelegate(typeof(EntityLookup), builder);
        var projection = new NarrativePublicCharacterProjection(addAuthority, culture, id => lookup(id, out var entity) ? entity : null);
        var addActor = (Action<ICollection<NarrativePublicFactInput>, CharacterActor, string>)typeof(NarrativePublicCharacterProjection)
            .GetMethod("AddActorFacts", flags | System.Reflection.BindingFlags.Static)
            .CreateDelegate(typeof(Action<ICollection<NarrativePublicFactInput>, CharacterActor, string>));
        var addProgression = (Action<ICollection<NarrativePublicFactInput>, IDictionary<string, NarrativePublicEntityInput>,
            CharacterProgression, string, ISet<string>, IEnumerable<NarrativeLedgerPublicationDescriptor>>)typeof(NarrativePublicCharacterProjection)
            .GetMethod("AddProgressionPublicFacts", flags).CreateDelegate(typeof(Action<ICollection<NarrativePublicFactInput>,
                IDictionary<string, NarrativePublicEntityInput>, CharacterProgression, string, ISet<string>,
                IEnumerable<NarrativeLedgerPublicationDescriptor>>), projection);
        var actors = population.Where(actor => actor != null && actor.Progression != null && !actor.IsDead).Take(2).ToArray();
        Require(actors.Length == 2, "Required priority comparison needs two actual actors.");
        var samples = actors.Select(actor =>
        {
            string subject = actor.Identity.PersistentId;
            var entities = new Dictionary<string, NarrativePublicEntityInput>(StringComparer.Ordinal)
            { [subject] = new NarrativePublicEntityInput(subject, NarrativePublicEntityKind.Character, actor.Identity.DisplayName) };
            var facts = new List<NarrativePublicFactInput>();
            addActor(facts, actor, subject);
            addAuthority(facts, actor, subject);
            addProgression(facts, entities, actor.Progression, subject, new HashSet<string>(StringComparer.Ordinal), null);
            var required = facts.Where(fact => fact.EventData != null).Take(2)
                .Select(fact => NarrativePublicContextFactory.BuildProjectedFactId(fact.Domain, fact.OriginalFactId, fact.SourceSubjectId))
                .ToHashSet(StringComparer.Ordinal);
            Require(required.Count > 0, "Actual public material has no event to prioritize.");
            return (Actor: actor, Subject: subject, Entities: entities.Values.ToArray(), Facts: facts,
                Required: required, Culture: culture(actor));
        }).ToArray();
        List<NarrativePublicFactInput> PreviousPriority(IEnumerable<NarrativePublicFactInput> facts, ISet<string> required) =>
            facts.Select(fact => required.Contains(NarrativePublicContextFactory.BuildProjectedFactId(
                    fact.Domain, fact.OriginalFactId, fact.SourceSubjectId))
                ? new NarrativePublicFactInput(fact.Domain, fact.OriginalFactId, fact.SourceSubjectId,
                    fact.Text, Math.Max(10000, fact.Priority), fact.Category, fact.PublicSubjectId,
                    fact.Outcome, fact.LastDay, fact.Count, fact.MilestoneCount, fact.TotalValue, fact.EventData)
                : fact).ToList();
        NarrativePublicContextMaterial Build(string subject, string style, IEnumerable<NarrativePublicEntityInput> entities,
            IEnumerable<NarrativePublicFactInput> facts, ISet<string> required, bool current) =>
            NarrativePublicContextFactory.Build(LocalLlmRequestProfiles.CharacterSkill.Id, subject,
                NarrativePublicSubjectKind.Character, style, true, true, entities,
                current ? facts : PreviousPriority(facts, required),
                "public-context:character:v2:required-representative-priority-ordinal-cap24",
                requiredProjectedFactIds: current ? required : null);
        string Snapshot(NarrativePublicContextMaterial material) => JsonUtility.ToJson(material.CaptureSnapshot());
        foreach (var sample in samples)
        {
            var before = Build(sample.Subject, sample.Culture, sample.Entities, sample.Facts, sample.Required, false);
            var after = Build(sample.Subject, sample.Culture, sample.Entities, sample.Facts, sample.Required, true);
            Require(Snapshot(before) == Snapshot(after), "Normalized priority changed material JSON/hash/selection.");
            var legacyNormalizer = (Delegate)typeof(PublicFactTupleOptimizationVerifier)
                .GetMethod("CurrentNormalize", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                .Invoke(null, null);
            var normalized = (NarrativePublicFact[])legacyNormalizer.DynamicInvoke(sample.Facts, after.Entities);
            Require(normalized.Length == sample.Facts.Count, "Existing normalization verifier lost its bound input.");
            Require(Snapshot(after) == Snapshot(NarrativePublicContextFactory.Restore(after.CaptureSnapshot())),
                "Public material JSON/hash did not survive snapshot restoration.");
            Require(Snapshot(after) == Snapshot(builder.BuildSkillMaterialWithRequiredFacts(sample.Actor.Progression, sample.Required)),
                "Actual skill producer did not use the same required-fact priority.");
        }
        const string fixtureSubject = "character:required-priority";
        var fixtureEntities = new[] { new NarrativePublicEntityInput(fixtureSubject, NarrativePublicEntityKind.Character, "우선순위 검사") };
        var fixtureFacts = Enumerable.Range(0, 27).Select(index => new NarrativePublicFactInput(
            "Work", "fact-" + index, fixtureSubject, "사건 " + index, index == 0 ? 12000 : index / 3,
            NarrativePublicFactCategory.Memory, fixtureSubject, "completed", 1, 1, 1, null,
            new NarrativePublicEventInput("", fixtureSubject, fixtureSubject, "Work", "completed", 1, 1, null))).ToArray();
        foreach (var required in new[] { new HashSet<string>(StringComparer.Ordinal),
            new HashSet<string>(new[] { NarrativePublicContextFactory.BuildProjectedFactId("Work", "fact-1", fixtureSubject) }, StringComparer.Ordinal),
            new HashSet<string>(new[] { NarrativePublicContextFactory.BuildProjectedFactId("Work", "fact-0", fixtureSubject) }, StringComparer.Ordinal) })
            Require(Snapshot(Build(fixtureSubject, samples[0].Culture, fixtureEntities, fixtureFacts, required, false))
                == Snapshot(Build(fixtureSubject, samples[0].Culture, fixtureEntities, fixtureFacts, required, true)),
                "Empty required set, cap selection, ordinal ties or existing higher priority changed.");
        bool rejected = false;
        try { builder.BuildSkillMaterialWithRequiredFacts(samples[0].Actor.Progression, new[] { "public-fact:missing" }); }
        catch (InvalidOperationException error)
        { rejected = error.Message == "Required exact narrative tuple has no selected readable public event."; }
        Require(rejected, "Missing required event changed its failure.");
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PUBLIC_PREPARATION_REUSE") == "1")
        {
            var eventsAfter = (Func<IEnumerable<NarrativePublicFact>, NarrativePublicEvent[]>)typeof(NarrativePublicContextFactory)
                .GetMethod("BuildEvents", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                .CreateDelegate(typeof(Func<IEnumerable<NarrativePublicFact>, NarrativePublicEvent[]>));
            var projectedId = (Func<CharacterNarrativeFact, string>)typeof(NarrativePublicCharacterProjection)
                .GetMethod("BuildProgressionProjectedFactId", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                .CreateDelegate(typeof(Func<CharacterNarrativeFact, string>));
            var materials = samples.Select(s => Build(s.Subject, s.Culture, s.Entities, s.Facts, s.Required, true)).ToArray();
            var emptyRequired = new HashSet<string>(StringComparer.Ordinal);
            for (int index = 0; index < samples.Length; index++)
            {
                var sample = samples[index]; var material = materials[index];
                Require(Newtonsoft.Json.JsonConvert.SerializeObject(PreviousValidatedEvents(material.PublicFacts, material.Entities))
                    == Newtonsoft.Json.JsonConvert.SerializeObject(eventsAfter(material.PublicFacts)),
                    "Validated event projection changed fields or order.");
                string original = sample.Actor.Progression.NarrativeLedger.Facts.First(fact => fact != null).factId;
                var requiredOriginal = builder.BuildPublicMaterialForProgression(LocalLlmRequestProfiles.CharacterSkill.Id,
                    sample.Actor.Progression, true, true, new[] { original });
                Require(requiredOriginal.PublicFacts.Any(fact => fact.OriginalFactId == original && fact.Priority >= 1000)
                    && requiredOriginal.Events.Any(value => requiredOriginal.PublicFacts.Any(fact =>
                        fact.OriginalFactId == original && fact.FactId == value.FactId)),
                    "Required original evidence lost its representative priority or readable event.");
            }
            void Reject(Action action)
            {
                bool participantRejected = false;
                try { action(); }
                catch (InvalidOperationException error)
                { participantRejected = error.Message == "Public event contains an unresolved actor or target entity."; }
                Require(participantRejected, "Unresolved event participant escaped public input normalization.");
            }
            foreach (bool actorMissing in new[] { true, false })
            {
                var invalid = new NarrativePublicFactInput("Work", "missing-participant", fixtureSubject, "잘못된 참여자", 1,
                    NarrativePublicFactCategory.Memory, fixtureSubject, "completed", 1, 1, 1, null,
                    new NarrativePublicEventInput("", actorMissing ? "character:missing" : fixtureSubject,
                        actorMissing ? fixtureSubject : "character:missing", "Work", "completed", 1, 1, null));
                Reject(() => Build(fixtureSubject, samples[0].Culture, fixtureEntities, new[] { invalid }, emptyRequired, true));
                var invalidSnapshot = JsonUtility.FromJson<NarrativePublicContextMaterialSnapshot>(Snapshot(materials[0]));
                Require(invalidSnapshot.events.Count > 0, "Participant restore test has no saved event.");
                if (actorMissing) invalidSnapshot.events[0].actorId = "character:missing";
                else invalidSnapshot.events[0].targetId = "character:missing";
                Reject(() => NarrativePublicContextFactory.Restore(invalidSnapshot));
            }
            report = "PASS_PUBLIC_PREPARATION_REUSE; actualActors=2; ledgerCounts="
                + string.Join(",", samples.Select(s => s.Actor.Progression.NarrativeLedger.Facts.Count))
                + "; fullMaterial/hash/selection/producer/restore=equal; legacyNormalizer=bound; originalEvidence=retained; eventFields/order=equal; unresolvedActor/targetBuild/restore=4rejections; reference=removed empty-set SHA calls and exact previous event projection; nativeScope=two component preparation steps, not whole material";
            var outerBefore = new Unity.Profiling.ProfilerMarker("Audit.PublicMaterial.FreshBefore");
            var outerAfter = new Unity.Profiling.ProfilerMarker(PublicMaterialAfterName);
            var factsBefore = new Unity.Profiling.ProfilerMarker("Audit.PublicPreparation.FactsBefore");
            var factsAfter = new Unity.Profiling.ProfilerMarker("Audit.PublicPreparation.FactsAfter");
            var eventsBefore = new Unity.Profiling.ProfilerMarker("Audit.PublicPreparation.EventsBefore");
            var eventsCurrent = new Unity.Profiling.ProfilerMarker("Audit.PublicPreparation.EventsAfter");
            int iterations = 0, total = 0;
            return () =>
            {
                if (++iterations > 6) return;
                if ((iterations & 1) == 0) { Read(false); Read(true); } else { Read(true); Read(false); }
                void Read(bool current)
                {
                    // Capture outside the measured scope; the current projection still takes its own ledger snapshot.
                    var ledgerInputs = samples.Select(s => s.Actor.Progression.NarrativeLedger.Facts.Where(fact => fact != null).ToArray()).ToArray();
                    using ((current ? outerAfter : outerBefore).Auto())
                    {
                        using ((current ? factsAfter : factsBefore).Auto())
                            for (int i = 0; i < samples.Length; i++)
                            {
                                var sample = samples[i];
                                var input = new List<NarrativePublicFactInput>();
                                var entities = sample.Entities.ToDictionary(entity => entity.EntityId, StringComparer.Ordinal);
                                addProgression(input, entities, sample.Actor.Progression, sample.Subject, emptyRequired, null);
                                if (!current)
                                    foreach (var fact in ledgerInputs[i])
                                        if (emptyRequired.Contains(projectedId(fact))) total++;
                                total += input.Count;
                            }
                        using ((current ? eventsCurrent : eventsBefore).Auto())
                            foreach (var material in materials)
                                total += (current ? eventsAfter(material.PublicFacts)
                                    : PreviousValidatedEvents(material.PublicFacts, material.Entities)).Length;
                    }
                }
            };
        }
        report = "PASS_NORMALIZED_REQUIRED_PRIORITY; actualActors=2; factCounts=" + string.Join(",", samples.Select(s => s.Facts.Count))
            + "; requiredCounts=" + string.Join(",", samples.Select(s => s.Required.Count))
            + "; fullFactoryJson/hash/selection=equal; actualBuilderJson=equal; legacyNormalizer=bound; snapshotRestore=equal; controlledSelection=3; missingRequired=rejected; nativeScope=factory stage on captured actual inputs; reference=previous priority loop plus unchanged factory normalization";
        var beforeMarker = new Unity.Profiling.ProfilerMarker("Audit.PublicMaterial.FreshBefore");
        var afterMarker = new Unity.Profiling.ProfilerMarker(PublicMaterialAfterName);
        int calls = 0, consumed = 0;
        return () =>
        {
            if (++calls > 6) return;
            if ((calls & 1) == 0) { Read(false); Read(true); } else { Read(true); Read(false); }
            void Read(bool current)
            {
                using ((current ? afterMarker : beforeMarker).Auto())
                    foreach (var sample in samples)
                        consumed += Build(sample.Subject, sample.Culture, sample.Entities, sample.Facts, sample.Required, current).PublicFacts.Count;
            }
        };
    }

    private static NarrativePublicEvent[] PreviousValidatedEvents(
        IEnumerable<NarrativePublicFact> facts,
        IReadOnlyCollection<NarrativePublicEntity> entities)
    {
        HashSet<string> entityIds = entities.Select(value => value.EntityId)
            .ToHashSet(StringComparer.Ordinal);
        NarrativePublicEvent[] result = facts
            .Where(value => value.EventData != null)
            .Select(value =>
            {
                NarrativePublicEventInput input = value.EventData;
                if ((input.ActorId.Length > 0 && !entityIds.Contains(input.ActorId))
                    || (input.TargetId.Length > 0 && !entityIds.Contains(input.TargetId)))
                {
                    throw new InvalidOperationException(
                        $"Public event for '{value.FactId}' has an orphan participant.");
                }
                return new NarrativePublicEvent(
                    value.FactId,
                    input.EvidenceId,
                    input.ActorId,
                    input.TargetId,
                    input.EventType,
                    input.Outcome,
                    input.Day,
                    input.Count,
                    input.Generation);
            })
            .ToArray();
        if (result.Length > NarrativePublicContextFactory.MaximumEvents)
            throw new InvalidOperationException(
                $"Public event selection exceeds the schema limit of {NarrativePublicContextFactory.MaximumEvents}.");
        return result;
    }

    private static bool LegacyResolve(
        ICharacterWorldQuery authoritativeWorld, ICharacterLifetimeQuery authoritativeLifetime,
        string persistentId,
        out NarrativePublicEntityInput entity)
    {
        entity = null;
        string target = persistentId?.Trim() ?? string.Empty;
        if (target.Length == 0) return false;
        CharacterActor[] candidates = authoritativeWorld.Characters
            .Concat(authoritativeLifetime.AllCharacters)
            .Where(value => value?.Identity != null
                && string.Equals(value.Identity.PersistentId, target, StringComparison.Ordinal))
            .Distinct()
            .ToArray();
        if (candidates.Length == 0) return false;
        string[] names = candidates
            .Select(value => value.Identity.DisplayName?.Trim() ?? string.Empty)
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (names.Length != 1)
        {
            throw new InvalidOperationException(
                $"Character participant '{target}' has conflicting or missing public names.");
        }
        entity = new NarrativePublicEntityInput(
            target,
            NarrativePublicEntityKind.Character,
            names[0]);
        return true;
    }

    private const string Pending = "DungeonStory.NarrativeContextLifetime.Pending";
    private const string Started = "DungeonStory.NarrativeContextLifetime.Started";
    private static IEnumerator preparationVerification;
    private static int preparedRequestIndex;

    public static void RequestActualContainerForBatch()
    {
        Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification,
            "Narrative context verification requires isolated batch execution.");
        Require(!EditorApplication.isPlayingOrWillChangePlaymode, "PlayMode is already active.");
        Require(!File.Exists(EvidencePath("narrative-context-lifetime.json")), "Report already exists.");
        preparedRequestIndex = 0;
        preparationVerification = null;
        SessionState.SetBool(Pending, true);
        SessionState.SetString(Started, EditorApplication.timeSinceStartup.ToString(CultureInfo.InvariantCulture));
        EditorSceneManager.OpenScene("Assets/Scenes/GameplayScene.unity", OpenSceneMode.Single);
        Resume();
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    private static void Resume()
    {
        if (!SessionState.GetBool(Pending, false)) return;
        EditorApplication.update -= Pump;
        EditorApplication.update += Pump;
    }

    private static void Pump()
    {
        if (!SessionState.GetBool(Pending, false)) return;
        try
        {
            double started = double.Parse(SessionState.GetString(Started, ""), CultureInfo.InvariantCulture);
            Require(EditorApplication.timeSinceStartup - started <= 60, "Gameplay container readiness timed out.");
            if (!EditorApplication.isPlaying) return;
            if (preparationVerification != null)
            {
                if (!preparationVerification.MoveNext()) Complete();
                return;
            }
            var scope = UnityEngine.Object.FindObjectsByType<DungeonRuntimeLifetimeScope>(
                FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(value => value?.Container != null);
            if (scope == null) return;
            var game = UnityEngine.Object.FindFirstObjectByType<GameManager>();
            Require(game != null, "Actual GameplayScene manager is missing.");
            game.isPause = true;
            scope.Container.Resolve<IGameTimeScaleController>().Scale = 0;
            Time.timeScale = 0;
            Verify(scope.Container);
            preparationVerification = VerifyPreparation(scope.Container);
            if (!preparationVerification.MoveNext()) Complete();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            try { WriteNew("narrative-context-lifetime-failure.txt", exception.ToString()); }
            finally { Finish(1); }
        }
    }

    private static void Complete()
    {
        WriteNew("narrative-context-lifetime.json", "{\"status\":\"PASS\",\"actualGameplayContainer\":true,"
            + "\"independentContainers\":3,\"missingAuthoritiesRejected\":5,"
            + "\"disposedRequestPathsRejected\":4,\"frozenSnapshotPreserved\":true,"
            + "\"actualPreparationUi\":true,\"preparedRequestJson\":true,\"rerollCancelRetry\":true,"
            + "\"queueLifecycleContracts\":7}");
        Debug.Log("NARRATIVE_CONTEXT_LIFETIME=PASS; gameplay=1; independent=3; missing-authorities=5; actual-preparation-ui=1; reroll-cancel-retry=1");
        Finish(0);
    }

    private static IEnumerator VerifyPreparation(IObjectResolver gameplay)
    {
        var queueRows = new List<string> { "contract\tstatus" };
        IEnumerator queueVerification = LocalLlmRequestQueueLifecycleFixture.Verify(queueRows.Add);
        using (queueVerification as IDisposable)
            while (queueVerification.MoveNext()) yield return null;
        WriteNew("llm-request-queue-lifecycle.tsv", string.Join("\n", queueRows) + "\n");
        Debug.Log("LLM_REQUEST_QUEUE_LIFECYCLE=PASS; contracts=7; actual-coroutine-cancel-retry; binary-admission-only");

        var previousContext = gameplay.Resolve<NarrativeRequestContextBuilder>();
        var previousSkillContext = gameplay.Resolve<ICharacterSkillNarrativeContext>();
        Require(previousSkillContext is GameplayCharacterSkillNarrativeContext,
            "Gameplay skill generation lost its gameplay authority context.");
        Require(gameplay.Resolve<IDungeonSceneNavigator>().StartNewPreparation(DungeonDifficulty.Normal),
            "Actual navigation rejected preparation.");
        gameplay = null;
        DungeonPreparationLifetimeScope scope;
        while (true)
        {
            scope = UnityEngine.Object.FindObjectsByType<DungeonPreparationLifetimeScope>(
                FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(value => value?.Container != null);
            if (scope != null && SceneManager.GetActiveScene().name == DungeonSceneNavigator.PreparationSceneName
                && FindButton("PreparationOwnerNextButton") != null
                && !scope.Container.Resolve<IDungeonSceneNavigator>().IsTransitioning) break;
            yield return null;
        }
        Reject<ObjectDisposedException>(() => previousContext.ForActor("skill", null, true, true));
        Reject<ObjectDisposedException>(() => previousSkillContext.GetOutcomeEvidence(null));
        Reject<ObjectDisposedException>(() => previousSkillContext.TryResolveExactBinding(null));
        Reject<ObjectDisposedException>(() => previousSkillContext.BuildSkillMaterialWithRequiredFacts(null, null));
        IObjectResolver preparationContainer = scope.Container;
        var context = preparationContainer.Resolve<ICharacterSkillNarrativeContext>();
        Require(context is PreparedCharacterSkillNarrativeContext
                && ReferenceEquals(context, preparationContainer.Resolve<ICharacterSkillNarrativeContext>()),
            "Preparation did not own one prepared skill context.");
        var service = preparationContainer.Resolve<IStartPartyPreparationService>();
        var diagnostics = preparationContainer.Resolve<ICharacterSkillGenerationDiagnostics>();
        Button next = FindButton("PreparationOwnerNextButton");
        Require(next.interactable, "Actual preparation owner selection is not ready.");
        next.onClick.Invoke();
        Require(service.IsPreparing && service.Members.Count > 1, "Actual preparation UI did not begin the party.");
        StartPartyMemberPreparation member = service.Members.First(value => !value.IsOwner && !value.IsReserve);
        CharacterProgression previous = member.Progression;
        CharacterSkillDraft draft = RequirePreparedRequest(context, previous);
        string frozen = JsonUtility.ToJson(draft.requestContext);
        string oldId = previous.Actor.Identity.PersistentId;
        CharacterSkillDraft[] oldDrafts = previous.Drafts.ToArray();
        Require(service.TryPartialReroll(member.Index, StartPartyRerollGroup.Identity, out string rerollReason),
            "Actual candidate replacement failed: " + rerollReason);
        Require(member.Progression != previous && member.Progression.Actor.Identity.PersistentId != oldId
                && oldDrafts.All(value => !value.requestSubmitted),
            "Candidate replacement retained an old owner or live request.");
        RequirePreparedRequest(context, member.Progression);
        Require(JsonUtility.ToJson(draft.requestContext) == frozen, "Replacement changed an already-frozen request.");
        var owner = service.Members.Single(value => value.IsOwner).CharacterData;
        service.Cancel();
        Require(!service.IsPreparing && diagnostics.PendingRequestCount == 0, "Preparation cancellation left generation requests.");
        Require(service.Begin(owner, out string restartReason), "Preparation could not retry after cancellation: " + restartReason);
        member = service.Members.First(value => !value.IsOwner && !value.IsReserve);
        RequirePreparedRequest(context, member.Progression);
        Require(diagnostics.PendingRequestCount > 0, "Retry did not enter the real generator.");
        CharacterProgression retainedCandidate = member.Progression;
        service.Cancel();
        Require(diagnostics.PendingRequestCount == 0, "Retry cleanup left generation requests.");
        Require(preparationContainer.Resolve<IDungeonSceneNavigator>().LoadTitle(), "Preparation could not return to Title.");
        while (SceneManager.GetActiveScene().name != DungeonSceneNavigator.TitleSceneName
               || UnityEngine.Object.FindObjectsByType<DungeonTitleLifetimeScope>(
                   FindObjectsInactive.Include, FindObjectsSortMode.None).All(value => value?.Container == null))
            yield return null;
        Reject<ObjectDisposedException>(() => context.GetOutcomeEvidence(retainedCandidate));
        Require(JsonUtility.ToJson(draft.requestContext) == frozen, "Scene disposal changed the frozen request.");
        WriteNew("preparation-context-boundary.tsv", "case\tresult\nactual-preparation-container-ui\tPASS\n"
            + "actual-prepared-draft-frozen-json\tPASS\nactual-candidate-replacement-cancels-owner\tPASS\n"
            + "actual-preparation-cancel-retry\tPASS\nactual-scene-disposal-rejects-context\tPASS\n");
    }

    private static CharacterSkillDraft RequirePreparedRequest(
        ICharacterSkillNarrativeContext context, CharacterProgression progression)
    {
        CharacterSkillDraft draft = progression.Drafts.First(value => value.kind == CharacterSkillKind.Active);
        Require(draft.requestSubmitted && draft.requestContextVersion == 1 && draft.requestContext != null,
            "Real preparation generator did not freeze its request: " + draft.presentationCorrection);
        NarrativePublicContextMaterial material = draft.RestoreRequestPublicContext();
        Require(material != null && material.SubjectId == progression.Actor.Identity.PersistentId
                && material.PublicFacts.Any(value => value.OriginalFactId == "prepared-biological-age")
                && material.PublicFacts.All(value => value.Domain != "Need")
                && material.PublicFacts.All(value => !value.OriginalFactId.StartsWith("background:", StringComparison.Ordinal)
                    && !value.OriginalFactId.StartsWith("culture:", StringComparison.Ordinal)),
            "Prepared context invented gameplay state or lost its selected profile.");
        CharacterSkillDraft restored = JsonUtility.FromJson<CharacterSkillDraft>(JsonUtility.ToJson(draft));
        Require(restored.RestoreRequestPublicContext().SemanticHash == material.SemanticHash,
            "Prepared request JSON did not preserve its frozen public context.");
        Require(context.GetOutcomeEvidence(progression).Count == 0
                && !context.TryResolveExactBinding(new GameplayOutcomeEvidenceBindingSnapshot()),
            "Preparation accepted gameplay run evidence.");
        WriteNew("prepared-request-" + (++preparedRequestIndex).ToString("D2", CultureInfo.InvariantCulture) + "-" + progression.Actor.Identity.PersistentId.Replace(':', '_') + ".json", JsonUtility.ToJson(draft, true));
        return draft;
    }

    private static Button FindButton(string name) => UnityEngine.Object.FindObjectsByType<Button>(
        FindObjectsInactive.Exclude, FindObjectsSortMode.None).SingleOrDefault(value => value.name == name
            && value.gameObject.scene.name == DungeonSceneNavigator.PreparationSceneName);

    private static void Verify(IObjectResolver gameplay)
    {
        using var subject = new ActorFixture("character:context-subject", "Context subject");
        using var worldA = new ActorFixture("character:context-world", "World A");
        using var lifetimeA = new ActorFixture("character:context-lifetime", "Lifetime A");
        using var worldB = new ActorFixture("character:context-world", "World B");
        using var lifetimeB = new ActorFixture("character:context-lifetime", "Lifetime B");
        foreach (string id in new[] { worldA.Actor.Identity.PersistentId, lifetimeA.Actor.Identity.PersistentId })
            subject.Actor.Progression.NarrativeLedger.facts.Add(new CharacterNarrativeFact
            {
                domain = CharacterNarrativeDomain.Relationship, factId = "relationship:context-contact",
                subjectId = id, outcome = "met", count = 1, milestoneCount = 1, lastDay = 1
            });

        // Real owners and authored definitions in independent VContainer roots.
        // No Start callback is needed before the first request.
        using var first = new AuthorityScope(subject.Actor, "Human", 12, worldA.Actor, lifetimeA.Actor);
        using var second = new AuthorityScope(subject.Actor, "Orc", 34, worldB.Actor, lifetimeB.Actor);
        NarrativePublicContextMaterial a = CharacterSkillPromptBuilder.BuildPublicMaterial(first.Context, subject.Actor.Progression);
        string frozenA = JsonUtility.ToJson(a.CaptureSnapshot());
        NarrativePublicContextMaterial b = CharacterSkillPromptBuilder.BuildPublicMaterial(second.Context, subject.Actor.Progression);
        string frozenB = JsonUtility.ToJson(b.CaptureSnapshot());
        Require(a.SemanticHash != b.SemanticHash, "Independent authority roots produced identical context.");
        RequireAuthorityFacts(a, first, "12.0", "World A", "Lifetime A");
        RequireAuthorityFacts(b, second, "34.0", "World B", "Lifetime B");
        Require(JsonUtility.ToJson(CharacterSkillPromptBuilder.BuildPublicMaterial(first.Context,
            subject.Actor.Progression).CaptureSnapshot()) == frozenA, "Second root replaced the first root's authorities.");
        Require(ReferenceEquals(first.Context, first.Container.Resolve<NarrativeRequestContextBuilder>()),
            "Context was not owned once by its container.");

        Reject<ArgumentNullException>(() => new NarrativeRequestContextBuilder(null, first.Life, first.Catalog, first.World, first.World));
        Reject<ArgumentNullException>(() => new NarrativeRequestContextBuilder(first.Narratives, null, first.Catalog, first.World, first.World));
        Reject<ArgumentNullException>(() => new NarrativeRequestContextBuilder(first.Narratives, first.Life, null, first.World, first.World));
        Reject<ArgumentNullException>(() => new NarrativeRequestContextBuilder(first.Narratives, first.Life, first.Catalog, null, first.World));
        Reject<ArgumentNullException>(() => new NarrativeRequestContextBuilder(first.Narratives, first.Life, first.Catalog, first.World, null));

        first.Dispose(); // Container disposal, not a direct manual service disposal.
        Reject<ObjectDisposedException>(() => first.Context.ForActor(LocalLlmRequestProfiles.CharacterRecord.Id,
            subject.Actor, false, false));
        Reject<ObjectDisposedException>(() => CharacterSkillPromptBuilder.BuildPublicMaterial(first.Context, subject.Actor.Progression));
        Reject<ObjectDisposedException>(() => CharacterAcquiredTraitPromptBuilder.BuildPublicMaterialForLedgerEvidence(
            first.Context, subject.Actor.Progression, Array.Empty<string>()));
        Reject<ObjectDisposedException>(() => CustomerPersonaPromptBuilder.BuildPublicMaterial(first.Context, subject.Actor));
        Require(JsonUtility.ToJson(a.CaptureSnapshot()) == frozenA, "Disposal changed an already-frozen request.");
        Require(JsonUtility.ToJson(CharacterSkillPromptBuilder.BuildPublicMaterial(second.Context,
            subject.Actor.Progression).CaptureSnapshot()) == frozenB, "Disposing one root damaged another root.");
        first.Context.Dispose(); // Idempotent even if a retained caller disposes again.
        using var recreated = new AuthorityScope(subject.Actor, "Human", 12, worldA.Actor, lifetimeA.Actor);
        Require(JsonUtility.ToJson(CharacterSkillPromptBuilder.BuildPublicMaterial(recreated.Context,
            subject.Actor.Progression).CaptureSnapshot()) == frozenA, "New session inherited stale context.");

        // Resolve the production composition and exercise the same public material path.
        var live = gameplay.Resolve<NarrativeRequestContextBuilder>();
        Require(ReferenceEquals(live, gameplay.Resolve<NarrativeRequestContextBuilder>()), "Gameplay context registration is unstable.");
        var actor = gameplay.Resolve<ICharacterWorldQuery>().Characters.FirstOrDefault(value =>
            value?.Identity?.Data != null && value.Progression != null) ?? subject.Actor;
        NarrativePublicContextMaterial liveMaterial = CharacterSkillPromptBuilder.BuildPublicMaterial(live, actor.Progression);
        Require(liveMaterial.SubjectId == actor.Identity.PersistentId, "Gameplay context used a different subject.");
        var expected = new NarrativeRequestContextBuilder(gameplay.Resolve<ICharacterNarrativeQuery>(),
            gameplay.Resolve<ICharacterLifeQuery>(), gameplay.Resolve<ICharacterNarrativeCatalog>(),
            gameplay.Resolve<ICharacterWorldQuery>(), gameplay.Resolve<ICharacterLifetimeQuery>());
        using (expected)
            Require(CharacterSkillPromptBuilder.BuildPublicMaterial(expected, actor.Progression).SemanticHash
                == liveMaterial.SemanticHash, "Gameplay context is not connected to its own five authorities.");
        var persona = CustomerPersonaPromptBuilder.BuildPublicMaterial(live, actor);
        Require(CustomerPersonaPromptBuilder.BuildEnvelope(actor, persona).Material.SemanticHash == persona.SemanticHash,
            "Persona envelope changed its owned public context.");
        WriteNew("narrative-context-gameplay-material.json", JsonUtility.ToJson(liveMaterial.CaptureSnapshot(), true));
        WriteNew("narrative-context-fixture-a.json", frozenA);
        WriteNew("narrative-context-fixture-b.json", frozenB);
        WriteNew("narrative-context-actor-origin.txt", ReferenceEquals(actor, subject.Actor)
            ? "Controlled actor through actual GameplayScene context service."
            : "Existing GameplayScene actor through actual GameplayScene context service.");
    }

    private static void RequireAuthorityFacts(NarrativePublicContextMaterial material, AuthorityScope scope,
        string age, string world, string lifetime)
    {
        string text = string.Join("\n", material.PublicFacts.Select(value => value.Text));
        Require(text.Contains("Chronological age: " + age + " years"), "Life authority crossed containers.");
        Require(text.Contains(scope.Catalog.Require(scope.Narrative.CultureId).DisplayName), "Narrative/catalog authority crossed containers.");
        Require(text.Contains("target: " + world) && text.Contains("target: " + lifetime), "World/lifetime authority crossed containers.");
    }

    private sealed class AuthorityScope : IDisposable
    {
        internal readonly IObjectResolver Container;
        internal readonly NarrativeRequestContextBuilder Context;
        internal readonly CharacterNarrativeRuntime Narratives;
        internal readonly CharacterLifeRuntime Life;
        internal readonly CharacterNarrativeCatalog Catalog;
        internal readonly CharacterNarrativeSnapshot Narrative;
        internal readonly WorldView World;
        private bool disposed;
        internal AuthorityScope(CharacterActor subject, string species, int years, CharacterActor world, CharacterActor lifetime)
        {
            var content = new ResourceGameContentCatalog(new UnityGameContentRootLoader());
            var roots = new DungeonRuntimeAggregateRootStore();
            Catalog = new CharacterNarrativeCatalog(content);
            Narratives = new CharacterNarrativeRuntime(roots, Catalog);
            Life = new CharacterLifeRuntime(roots, new ResourceCharacterSpeciesCatalog(content), new RandomStreamProvider(7431));
            CharacterId id = subject.BuildingCharacterId;
            var speciesId = new CharacterSpeciesId(species);
            Narrative = Narratives.Register(id, speciesId, Array.Empty<string>(), Array.Empty<string>());
            Life.Register(id, speciesId, years * GameCalendarRules.DaysPerYear, years * GameCalendarRules.DaysPerYear, 1);
            World = new WorldView(world, lifetime);
            var builder = new ContainerBuilder();
            builder.RegisterInstance<ICharacterNarrativeQuery>(Narratives);
            builder.RegisterInstance<ICharacterLifeQuery>(Life);
            builder.RegisterInstance<ICharacterNarrativeCatalog>(Catalog);
            builder.RegisterInstance<ICharacterWorldQuery>(World);
            builder.RegisterInstance<ICharacterLifetimeQuery>(World);
            builder.Register<NarrativeRequestContextBuilder>(Lifetime.Singleton);
            Container = builder.Build();
            Context = Container.Resolve<NarrativeRequestContextBuilder>();
        }
        public void Dispose() { if (disposed) return; disposed = true; Container.Dispose(); }
    }

    private sealed class WorldView : ICharacterWorldQuery, ICharacterLifetimeQuery
    {
        internal WorldView(CharacterActor world, CharacterActor lifetime)
        { Characters = new[] { world }; AllCharacters = new[] { lifetime }; }
        internal WorldView(IReadOnlyList<CharacterActor> world, IReadOnlyList<CharacterActor> lifetime)
        { Characters = world; AllCharacters = lifetime; }
        public int CharacterVersion => 1;
        public int LifetimeCharacterVersion => 1;
        public IReadOnlyList<CharacterActor> Characters { get; }
        public IReadOnlyList<CharacterActor> AllCharacters { get; }
    }

    private sealed class ActorFixture : IDisposable
    {
        internal readonly CharacterActor Actor;
        private readonly CharacterSO data;
        internal ActorFixture(string id, string name)
        {
            data = CharacterAiEditorTestDependencies.CreateCharacterFixtureData(CharacterType.NPC, name, "human");
            data.defaultWorkPriorities = WorkPriorityProfile.CreateDefault();
            var gameObject = new GameObject("NarrativeContext_" + name);
            gameObject.SetActive(false);
            gameObject.AddComponent<SpriteRenderer>();
            Actor = gameObject.AddComponent<CharacterActor>();
            gameObject.AddComponent<AbilityMove>();
            gameObject.AddComponent<AbilityWork>();
            Actor.EnsureRuntimeState();
            CharacterAiEditorTestDependencies.Inject(gameObject);
            Actor.RefreshAbilityCache();
            Actor.Identity.SetPersistentId(id);
            Actor.Initialization(data);
        }
        public void Dispose()
        {
            if (Actor != null) UnityEngine.Object.DestroyImmediate(Actor.gameObject);
            if (data != null) UnityEngine.Object.DestroyImmediate(data);
        }
    }

    private static void Reject<T>(Action action) where T : Exception
    { try { action(); } catch (T) { return; } throw new InvalidOperationException("Expected " + typeof(T).Name); }
    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
    private static string EvidencePath(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "-logFile");
        Require(index >= 0 && index + 1 < args.Length && Path.IsPathRooted(args[index + 1]), "Explicit log path required.");
        string directory = Path.GetDirectoryName(Path.GetFullPath(args[index + 1]));
        Require(directory.StartsWith(Path.GetFullPath("Artifacts/QA") + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase), "Evidence must stay inside project QA.");
        return Path.Combine(directory, name);
    }
    private static void WriteNew(string name, string text)
    { using var writer = new StreamWriter(new FileStream(EvidencePath(name), FileMode.CreateNew)); writer.Write(text); }
    private static void Finish(int code)
    {
        (preparationVerification as IDisposable)?.Dispose();
        preparationVerification = null;
        SessionState.SetBool(Pending, false);
        EditorApplication.update -= Pump;
        GameWorldLineageDebugScenarios.Finish(code);
    }
}
#endif
