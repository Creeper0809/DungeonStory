#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;

// Public-API differential checks against the six unmodified normalization/search
// methods from Git 2632fede. No authored asset is mutated by these fixtures.
public static class CharacterAnatomyNormalizationVerifier
{
    private const int VariantCount = 24;
    private const int BenchmarkIterations = 200;
    private static readonly CombatBodyPart[] BodyParts = {
        CombatBodyPart.Head, CombatBodyPart.Torso, CombatBodyPart.LeftArm,
        CombatBodyPart.RightArm, CombatBodyPart.LeftLeg, CombatBodyPart.RightLeg
    };

    public static void NormalizeLegacy(
        CharacterBodyHealthState state,
        AnatomyProfileDefinition profile,
        IAnatomyProfileCatalog catalog)
    {
        var legacy = new LegacyRules(catalog);
        legacy.EnsureParts(state);
        legacy.EnsureAnatomy(state, profile);
    }

    // Reuse the baseline rules across projection samples; the original public
    // BuildAnatomySnapshot normalized anatomy only, not the legacy parts.
    public static Action<CharacterBodyHealthState, AnatomyProfileDefinition>
        CreateLegacyAnatomyNormalizer(IAnatomyProfileCatalog catalog)
    {
        var legacy = new LegacyRules(catalog);
        return legacy.EnsureAnatomy;
    }

    public static string Verify()
    {
        var catalog = new ResourceAnatomyProfileCatalog(
            Resources.LoadAll<AnatomyProfileSO>("SO/Medical/Anatomy"));
        Require(catalog.Profiles.Count == 18, "Expected the 18 authored anatomy profiles.");
        var rules = new CharacterBodyHealthStateRules(catalog);
        var legacy = new LegacyRules(catalog);
        int mutations = 0, expectedFailures = 0, lookups = 0, surfaces = 0;
        foreach (AnatomyProfileDefinition profile in catalog.Profiles)
        {
            Require(profile.Nodes.Count > 0, profile.ProfileId + ": no authored nodes.");
            for (int variant = 0; variant < VariantCount; variant++)
            {
                int capturedVariant = variant;
                Func<CharacterBodyHealthState> factory = () => CreateState(profile, capturedVariant);
                string label = profile.ProfileId + "/variant:" + variant;
                CompareMutation(label + "/parts", factory,
                    state => legacy.EnsureParts(state), state => rules.EnsureParts(state),
                    ref mutations, ref expectedFailures);
                CompareMutation(label + "/anatomy", factory,
                    state => legacy.EnsureAnatomy(state, profile),
                    state => rules.EnsureAnatomy(state, profile),
                    ref mutations, ref expectedFailures);
                CompareMutation(label + "/both", factory,
                    state => NormalizeLegacy(state, profile, catalog),
                    state => { rules.EnsureParts(state); rules.EnsureAnatomy(state, profile); },
                    ref mutations, ref expectedFailures);
                CompareMutation(label + "/null-profile", factory,
                    state => legacy.EnsureAnatomy(state, null),
                    state => rules.EnsureAnatomy(state, null),
                    ref mutations, ref expectedFailures);

                // Null rows, duplicates, aliases, unknown IDs, and null roots all
                // reach the public lookup without first repairing the fixture.
                foreach (string key in new[] {
                    (string)null, "", " ", "unknown:node", profile.Nodes[0].NodeId,
                    " " + profile.Nodes[0].NodeId + " ",
                    profile.Nodes[profile.Nodes.Count - 1].NodeId,
                    profile.Nodes[0].NodeId.ToUpperInvariant()
                })
                    CompareLookup(label, factory, key, legacy, rules, ref lookups);
            }
            foreach (AnatomyNodeDefinition node in profile.Nodes)
                CompareLookup(profile.ProfileId + "/all-node-ids",
                    () => CreateState(profile, 0), node.NodeId, legacy, rules, ref lookups);

            foreach (string id in new[] { profile.ProfileId, " " + profile.ProfileId + " " })
                CompareSurfaces(id, legacy, rules, ref surfaces);
        }
        foreach (string id in new[] {
            (string)null, "", " ", "anatomy:unknown", "anatomy:slime",
            "anatomy:quadruped", "ANATOMY:SLIME", " anatomy:slime "
        })
            CompareSurfaces(id, legacy, rules, ref surfaces);

        // EnsurePart is also public. Its null source must keep LINQ's original
        // ArgumentNullException("source"), independently of EnsureParts' repair.
        AnatomyProfileDefinition first = catalog.Profiles[0];
        foreach (int variant in new[] { 0, 6, 8, 9, 10, 12, 18, 23 })
            foreach (CombatBodyPart part in BodyParts)
            {
                int capturedVariant = variant;
                CompareMutation("EnsurePart/" + variant + "/" + part,
                    () => CreateState(first, capturedVariant),
                    state => legacy.EnsurePart(state, part, 37f),
                    state => rules.EnsurePart(state, part, 37f),
                    ref mutations, ref expectedFailures);
            }
        VerifyChangedDefinitions(ref mutations, ref expectedFailures, ref surfaces);

        var text = new StringBuilder("ANATOMY_NORMALIZATION=PASS\n");
        text.AppendLine("oracle=2632fede; six original normalization/search methods");
        text.AppendLine("authored_profiles=" + catalog.Profiles.Count
            + "; variants_per_profile=" + VariantCount
            + "; mutation_cases=" + mutations
            + "; matched_expected_failures=" + expectedFailures
            + "; lookup_cases=" + lookups + "; surface_cases=" + surfaces);
        text.AppendLine("comparison=exception type/argument; partial-state JSON and float bits; order; first match; object/list identity");
        text.AppendLine("cases=aligned/reverse/missing/extra/duplicate/null/empty/health/infection/efficiency/nonfinite/legacy aliases/shared references/public definition-array edits");
        text.AppendLine("measurement=9 alternating samples; 200 calls/sample/profile; equal warmup and aligned mutable states; elapsed ticks and checksum; stopwatch_frequency=" + Stopwatch.Frequency);
        text.AppendLine("allocation_bytes=NOT_MEASURED");
        foreach (AnatomyProfileDefinition profile in catalog.Profiles)
        {
            CharacterBodyHealthState oldState = CreateState(profile, 0);
            CharacterBodyHealthState newState = CreateState(profile, 0);
            legacy.EnsureParts(oldState);
            legacy.EnsureAnatomy(oldState, profile);
            rules.EnsureParts(newState);
            rules.EnsureAnatomy(newState, profile);
            AssertState(oldState, newState, profile.ProfileId + "/benchmark-initial");
            for (int warm = 0; warm < 32; warm++)
            {
                legacy.EnsureParts(oldState);
                legacy.EnsureAnatomy(oldState, profile);
                rules.EnsureParts(newState);
                rules.EnsureAnatomy(newState, profile);
            }
            var oldTicks = new long[9];
            var newTicks = new long[9];
            ulong oldChecksum = 0, newChecksum = 0;
            for (int sample = 0; sample < oldTicks.Length; sample++)
            {
                if ((sample & 1) == 0)
                {
                    oldTicks[sample] = Measure(true, legacy, rules, oldState, profile, ref oldChecksum);
                    newTicks[sample] = Measure(false, legacy, rules, newState, profile, ref newChecksum);
                }
                else
                {
                    newTicks[sample] = Measure(false, legacy, rules, newState, profile, ref newChecksum);
                    oldTicks[sample] = Measure(true, legacy, rules, oldState, profile, ref oldChecksum);
                }
                AssertState(oldState, newState, profile.ProfileId + "/benchmark:" + sample);
                Require(oldChecksum == newChecksum, profile.ProfileId + ": benchmark checksum mismatch.");
            }
            text.AppendLine(profile.ProfileId
                + "\tlegacy_ticks=" + string.Join(",", oldTicks)
                + "\tcurrent_ticks=" + string.Join(",", newTicks)
                + "\tlegacy_median_ms=" + MedianMilliseconds(oldTicks)
                + "\tcurrent_median_ms=" + MedianMilliseconds(newTicks)
                + "\tchecksum=" + oldChecksum.ToString(CultureInfo.InvariantCulture));
        }
        text.AppendLine("scope=headless Editor microbenchmark; no scene-frame or GC improvement claim");
        return text.ToString();
    }

    private static void CompareMutation(
        string label, Func<CharacterBodyHealthState> factory,
        Action<CharacterBodyHealthState> oldAction, Action<CharacterBodyHealthState> newAction,
        ref int count, ref int failures)
    {
        CharacterBodyHealthState expected = factory(), actual = factory();
        AssertState(expected, actual, label + "/fixture");
        var oldIdentity = new IdentityWitness(expected);
        var newIdentity = new IdentityWitness(actual);
        Exception oldError = Capture(() => oldAction(expected));
        Exception newError = Capture(() => newAction(actual));
        AssertException(oldError, newError, label);
        AssertState(expected, actual, label);
        Require(oldIdentity.After(expected) == newIdentity.After(actual),
            label + ": list/row identity changed.");
        if (oldError != null) failures++;
        count++;
    }

    private static void CompareLookup(
        string label, Func<CharacterBodyHealthState> factory, string key,
        LegacyRules legacy, CharacterBodyHealthStateRules rules, ref int count)
    {
        CharacterBodyHealthState expected = factory(), actual = factory();
        string oldBefore = Fingerprint(expected), newBefore = Fingerprint(actual);
        AnatomyNodeHealthState oldNode = null, newNode = null;
        Exception oldError = Capture(() => oldNode = legacy.FindAnatomyNode(expected, key));
        Exception newError = Capture(() => newNode = rules.FindAnatomyNode(actual, key));
        AssertException(oldError, newError, label + "/lookup");
        Require(ReferenceIndex(expected?.anatomyNodes, oldNode)
            == ReferenceIndex(actual?.anatomyNodes, newNode), label + ": lookup first-match mismatch.");
        Require((oldNode == null) == (newNode == null), label + ": lookup null mismatch.");
        Require(oldBefore == Fingerprint(expected) && newBefore == Fingerprint(actual),
            label + ": lookup mutated input.");
        AssertState(expected, actual, label + "/lookup-state");
        count++;
    }

    private static void CompareSurfaces(
        string profileId, LegacyRules legacy, CharacterBodyHealthStateRules rules, ref int count)
    {
        foreach (CombatBodyPart part in BodyParts.Concat(new[] {
            (CombatBodyPart)(-1), (CombatBodyPart)int.MaxValue }))
        {
            string expected = null, actual = null;
            Exception oldError = Capture(() => expected = legacy.GetSurfaceNodeId(profileId, part));
            Exception newError = Capture(() => actual = rules.GetSurfaceNodeId(profileId, part));
            AssertException(oldError, newError, "surface/" + profileId + "/" + part);
            Require(string.Equals(expected, actual, StringComparison.Ordinal),
                "Surface mapping mismatch: " + profileId + "/" + part);
            count++;
        }
    }

    private static void VerifyChangedDefinitions(ref int count, ref int failures, ref int surfaces)
    {
        // Nodes exposes its copied array as IReadOnlyList. Mutate only a new
        // synthetic profile; the dictionary deliberately retains its old keys.
        for (int variant = 0; variant < 5; variant++)
        {
            var profile = new AnatomyProfileDefinition(
                "anatomy:normalization-verifier", "Verifier", "verifier", Array.Empty<string>(),
                new[] { Definition("head", CombatBodyPart.Head), Definition("torso", CombatBodyPart.Torso) });
            var definitions = (AnatomyNodeDefinition[])profile.Nodes;
            switch (variant)
            {
                case 0: definitions[0] = Definition("new:head", CombatBodyPart.Head); break;
                case 1: definitions[0] = definitions[1]; break; // Duplicate definition ID.
                case 2: definitions[1] = null; break; // Earlier rows may already be normalized.
                case 3: definitions[0] = Definition("head", CombatBodyPart.RightArm); break;
                case 4: Array.Reverse(definitions); break;
            }
            var catalog = new FixtureCatalog(profile);
            var legacy = new LegacyRules(catalog);
            var rules = new CharacterBodyHealthStateRules(catalog);
            Func<CharacterBodyHealthState> factory = () =>
            {
                CharacterBodyHealthState state = CreateState(profile, 0);
                foreach (AnatomyNodeHealthState node in state.anatomyNodes)
                    if (node != null)
                    {
                        node.maxHealth = -3f;
                        node.currentHealth = -5f;
                        node.bleedingPerSecond = -2f;
                        node.infection = 151f;
                        node.installedPartEfficiency = -7f;
                    }
                return state;
            };
            CompareMutation("changed-definitions/" + variant, factory,
                state => legacy.EnsureAnatomy(state, profile),
                state => rules.EnsureAnatomy(state, profile), ref count, ref failures);
            CompareMutation("changed-definitions-both/" + variant, factory,
                state => NormalizeLegacy(state, profile, catalog),
                state => { rules.EnsureParts(state); rules.EnsureAnatomy(state, profile); },
                ref count, ref failures);
            CompareSurfaces(profile.ProfileId, legacy, rules, ref surfaces);
        }
        var empty = new AnatomyProfileDefinition(
            "anatomy:normalization-empty", "Empty", "verifier", Array.Empty<string>(),
            Array.Empty<AnatomyNodeDefinition>());
        var emptyCatalog = new FixtureCatalog(empty);
        var emptyLegacy = new LegacyRules(emptyCatalog);
        var emptyRules = new CharacterBodyHealthStateRules(emptyCatalog);
        CompareMutation("empty-definition", () => new CharacterBodyHealthState {
                parts = null, anatomyNodes = new List<AnatomyNodeHealthState> {
                    new AnatomyNodeHealthState { nodeId = "unknown" }, null } },
            state => emptyLegacy.EnsureAnatomy(state, empty),
            state => emptyRules.EnsureAnatomy(state, empty), ref count, ref failures);
    }

    private static AnatomyNodeDefinition Definition(string id, CombatBodyPart part) =>
        new AnatomyNodeDefinition(id, id, "", AnatomyNodeKind.BodyPart,
            AnatomyFunction.None, 21f, 1f, false, true, "", part, true);

    private static CharacterBodyHealthState CreateState(AnatomyProfileDefinition profile, int variant)
    {
        if (variant == 23) return null;
        var state = new CharacterBodyHealthState {
            characterId = "normalization:fixture", anatomyProfileId = "before:profile",
            maxHealth = 127f, currentHealth = 83.25f, injurySeverity = 0.375f,
            bloodLoss = 17f, suppression = 9f, burningDamagePerSecond = 0.5f,
            burningRemainingSeconds = 13f, sedationRatio = 0.25f,
            sedationRemainingSeconds = 11f, manaBlockedRemainingSeconds = 7f,
            maxMana = 101f, currentMana = 32.25f, downed = true, lastDamageReason = null
        };
        for (int index = 0; index < BodyParts.Length; index++)
            state.parts.Add(new CharacterBodyPartHealthState {
                bodyPart = BodyParts[index], maxHealth = 20f + index * 3f,
                currentHealth = 5f + index, bleedingPerSecond = index * 0.125f
            });
        for (int index = 0; index < profile.Nodes.Count; index++)
        {
            AnatomyNodeDefinition definition = profile.Nodes[index];
            state.anatomyNodes.Add(definition == null ? null : new AnatomyNodeHealthState {
                nodeId = definition.NodeId, maxHealth = definition.MaxHealth,
                currentHealth = definition.MaxHealth * 0.8125f,
                bleedingPerSecond = index * 0.0625f, infection = index % 101,
                missing = index % 9 == 8, installedPartId = "fixture:part:" + index,
                installedPartKind = (SurgicalPartKind)(index % 4),
                installedPartEfficiency = 1.125f, rejectionBurden = 3.5f,
                mutationBurden = 2.25f, moduleBonus = -0.25f,
                recoveryPolicy = (PartRecoveryPolicy)(index % 4)
            });
        }
        switch (variant)
        {
            case 1: state.parts.Reverse(); state.anatomyNodes.Reverse(); break;
            case 2:
                state.parts.RemoveAt(2);
                state.anatomyNodes.RemoveAt(state.anatomyNodes.Count / 2); break;
            case 3: state.parts = null; state.anatomyNodes = null; break;
            case 4: state.parts.Clear(); state.anatomyNodes.Clear(); break;
            case 5:
                state.parts.Insert(0, new CharacterBodyPartHealthState {
                    bodyPart = (CombatBodyPart)(-1), maxHealth = 27f, currentHealth = 9f });
                state.anatomyNodes.Insert(0, new AnatomyNodeHealthState { nodeId = "unknown:first" });
                state.anatomyNodes.Add(new AnatomyNodeHealthState { nodeId = "unknown:last" }); break;
            case 6:
                state.parts.Insert(0, new CharacterBodyPartHealthState {
                    bodyPart = BodyParts[0], maxHealth = -7f, currentHealth = -3f, bleedingPerSecond = -2f });
                state.anatomyNodes.Insert(0, new AnatomyNodeHealthState {
                    nodeId = profile.Nodes[0].NodeId, maxHealth = -9f, currentHealth = -3f,
                    infection = -12f, installedPartEfficiency = -4f }); break;
            case 7:
                state.parts.Add(new CharacterBodyPartHealthState {
                    bodyPart = BodyParts[0], maxHealth = -31f, currentHealth = 84f, bleedingPerSecond = -8f });
                state.anatomyNodes.Add(new AnatomyNodeHealthState {
                    nodeId = profile.Nodes[0].NodeId, maxHealth = -11f, currentHealth = -13f,
                    infection = 173f, installedPartEfficiency = -2f }); break;
            case 8: state.parts.Insert(0, null); state.anatomyNodes.Insert(0, null); break;
            case 9:
                state.parts[0].maxHealth = -4f;
                state.parts[0].currentHealth = -7f;
                state.parts[0].bleedingPerSecond = -2f;
                state.anatomyNodes[0].maxHealth = -3f;
                state.anatomyNodes[0].currentHealth = -8f;
                state.anatomyNodes[0].infection = 151f;
                state.anatomyNodes[0].installedPartEfficiency = -5f;
                state.parts.Insert(3, null);
                state.anatomyNodes.Insert(state.anatomyNodes.Count / 2, null); break;
            case 10: state.parts.Add(null); state.anatomyNodes.Add(null); break;
            case 11: state.anatomyNodes.Add(null); break;
            case 12: state.parts = null; break;
            case 13: state.anatomyNodes = null; break;
            case 14:
                foreach (CharacterBodyPartHealthState part in state.parts)
                { part.maxHealth = -4f; part.currentHealth = -7f; part.bleedingPerSecond = -3f; }
                foreach (AnatomyNodeHealthState node in state.anatomyNodes)
                { node.maxHealth = -2f; node.currentHealth = -5f; node.bleedingPerSecond = -6f;
                  node.infection = -9f; node.installedPartEfficiency = -0.5f; }
                break;
            case 15:
                foreach (CharacterBodyPartHealthState part in state.parts)
                { part.currentHealth = part.maxHealth * 4f; }
                foreach (AnatomyNodeHealthState node in state.anatomyNodes)
                { node.currentHealth = node.maxHealth * 3f; node.infection = 147f;
                  node.installedPartEfficiency = 4f; node.rejectionBurden = -11f;
                  node.mutationBurden = 157f; node.moduleBonus = 101f; }
                break;
            case 16:
                float negativeZero = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
                float payloadNaN = BitConverter.Int32BitsToSingle(unchecked((int)0x7fc01234));
                float[] values = { negativeZero, payloadNaN, float.PositiveInfinity, float.NegativeInfinity };
                for (int index = 0; index < state.parts.Count; index++)
                { state.parts[index].maxHealth = values[index % 4];
                  state.parts[index].currentHealth = values[(index + 1) % 4];
                  state.parts[index].bleedingPerSecond = values[(index + 2) % 4]; }
                for (int index = 0; index < state.anatomyNodes.Count; index++)
                { AnatomyNodeHealthState node = state.anatomyNodes[index];
                  node.maxHealth = values[index % 4]; node.currentHealth = values[(index + 1) % 4];
                  node.bleedingPerSecond = values[(index + 2) % 4]; node.infection = values[(index + 3) % 4];
                  node.installedPartEfficiency = values[index % 4]; node.moduleBonus = payloadNaN; }
                state.injurySeverity = negativeZero;
                break;
            case 17:
                for (int index = 0; index < state.parts.Count; index++)
                { state.parts[index].currentHealth = state.parts[index].maxHealth * ((index + 1f) / 8f);
                  state.parts[index].bleedingPerSecond = index + 0.25f; }
                break;
            case 18:
                state.parts.Insert(0, state.parts[0]);
                state.anatomyNodes.Insert(0, state.anatomyNodes[0]); break;
            case 19:
                state.anatomyNodes.Insert(0, new AnatomyNodeHealthState { nodeId = null });
                state.anatomyNodes.Add(new AnatomyNodeHealthState { nodeId = "" }); break;
            case 20: state.anatomyNodes[0].nodeId = " " + state.anatomyNodes[0].nodeId + " "; break;
            case 21:
                foreach (AnatomyNodeHealthState node in state.anatomyNodes)
                { node.currentHealth = 0f; node.missing = true; }
                break;
            case 22:
                state.anatomyNodes = state.anatomyNodes.SelectMany(node => new[] {
                    node, new AnatomyNodeHealthState { nodeId = node.nodeId, maxHealth = -19f,
                        currentHealth = 129f, infection = -43f, installedPartEfficiency = -7f }
                }).ToList(); break;
        }
        return state;
    }

    private static Exception Capture(Action action)
    {
        try { action(); return null; }
        catch (Exception error) { return error; }
    }

    private static void AssertException(Exception expected, Exception actual, string label)
    {
        Require(expected?.GetType() == actual?.GetType(), label + ": exception type mismatch; old="
            + expected?.GetType().Name + ", new=" + actual?.GetType().Name);
        Require((expected as ArgumentException)?.ParamName == (actual as ArgumentException)?.ParamName,
            label + ": exception argument mismatch.");
    }

    private static void AssertState(CharacterBodyHealthState expected, CharacterBodyHealthState actual, string label)
    {
        Require(Fingerprint(expected) == Fingerprint(actual), label + ": state JSON/float bits mismatch.");
    }

    private static string Fingerprint(CharacterBodyHealthState state)
    {
        var text = new StringBuilder(JsonConvert.SerializeObject(state));
        if (state == null) return text.ToString();
        AppendBits(text, state.maxHealth, state.currentHealth, state.injurySeverity, state.bloodLoss,
            state.suppression, state.burningDamagePerSecond, state.burningRemainingSeconds,
            state.sedationRatio, state.sedationRemainingSeconds, state.manaBlockedRemainingSeconds,
            state.maxMana, state.currentMana);
        if (state.parts != null)
            foreach (CharacterBodyPartHealthState part in state.parts)
                if (part != null)
                    AppendBits(text, part.maxHealth, part.currentHealth, part.bleedingPerSecond);
        if (state.anatomyNodes != null)
            foreach (AnatomyNodeHealthState node in state.anatomyNodes)
                if (node != null)
                    AppendBits(text, node.maxHealth, node.currentHealth, node.bleedingPerSecond,
                        node.infection, node.installedPartEfficiency, node.rejectionBurden,
                        node.mutationBurden, node.moduleBonus);
        return text.ToString();
    }

    private static void AppendBits(StringBuilder text, params float[] values)
    {
        foreach (float value in values)
            text.Append('|').Append(BitConverter.SingleToInt32Bits(value));
    }

    private static int ReferenceIndex<T>(IReadOnlyList<T> list, T item) where T : class
    {
        if (item == null || list == null) return -1;
        for (int index = 0; index < list.Count; index++)
            if (ReferenceEquals(list[index], item)) return index;
        return -2;
    }

    private sealed class IdentityWitness
    {
        private readonly List<CharacterBodyPartHealthState> parts;
        private readonly List<AnatomyNodeHealthState> nodes;
        private readonly CharacterBodyPartHealthState[] originalParts;
        private readonly AnatomyNodeHealthState[] originalNodes;
        public IdentityWitness(CharacterBodyHealthState state)
        {
            parts = state?.parts; nodes = state?.anatomyNodes;
            originalParts = parts?.ToArray(); originalNodes = nodes?.ToArray();
        }
        public string After(CharacterBodyHealthState state)
        {
            var text = new StringBuilder();
            text.Append(ReferenceEquals(parts, state?.parts)).Append('/')
                .Append(ReferenceEquals(nodes, state?.anatomyNodes));
            AppendIdentity(text, state?.parts, originalParts);
            AppendIdentity(text, state?.anatomyNodes, originalNodes);
            return text.ToString();
        }
        private static void AppendIdentity<T>(StringBuilder text, IReadOnlyList<T> current,
            IReadOnlyList<T> original) where T : class
        {
            text.Append(';');
            if (current == null) { text.Append("null"); return; }
            for (int index = 0; index < current.Count; index++)
                text.Append(ReferenceIndex(original, current[index])).Append(':')
                    .Append(ReferenceIndex(current, current[index])).Append(',');
        }
    }

    private static long Measure(
        bool useLegacy, LegacyRules legacy, CharacterBodyHealthStateRules rules,
        CharacterBodyHealthState state, AnatomyProfileDefinition profile, ref ulong checksum)
    {
        long start = Stopwatch.GetTimestamp();
        for (int iteration = 0; iteration < BenchmarkIterations; iteration++)
        {
            if (useLegacy) { legacy.EnsureParts(state); legacy.EnsureAnatomy(state, profile); }
            else { rules.EnsureParts(state); rules.EnsureAnatomy(state, profile); }
            unchecked
            {
                checksum = checksum * 1099511628211UL + (uint)state.anatomyNodes.Count;
                checksum += (uint)BitConverter.SingleToInt32Bits(state.anatomyNodes[0].currentHealth);
                checksum += (uint)BitConverter.SingleToInt32Bits(
                    state.anatomyNodes[state.anatomyNodes.Count - 1].installedPartEfficiency);
                checksum += (uint)BitConverter.SingleToInt32Bits(state.parts[0].currentHealth);
            }
        }
        return Stopwatch.GetTimestamp() - start;
    }

    private static string MedianMilliseconds(long[] ticks)
    {
        long[] sorted = (long[])ticks.Clone();
        Array.Sort(sorted);
        return (sorted[sorted.Length / 2] * 1000d / Stopwatch.Frequency)
            .ToString("R", CultureInfo.InvariantCulture);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class FixtureCatalog : IAnatomyProfileCatalog
    {
        private readonly AnatomyProfileDefinition profile;
        public FixtureCatalog(AnatomyProfileDefinition profile)
        { this.profile = profile; Profiles = new[] { profile }; }
        public IReadOnlyList<AnatomyProfileDefinition> Profiles { get; }
        public AnatomyProfileDefinition GetDefaultHumanoid() => profile;
        public AnatomyProfileDefinition GetForSpecies(string speciesId) => throw new KeyNotFoundException(speciesId);
        public bool TryGet(string profileId, out AnatomyProfileDefinition result)
        {
            result = string.Equals(profile.ProfileId, profileId?.Trim(), StringComparison.Ordinal) ? profile : null;
            return result != null;
        }
        public IReadOnlyList<string> Validate() => Array.Empty<string>();
    }

    // Only these six methods are copied from 2632fede. The value-type wrapper
    // adds no per-call oracle object allocation to the projection verifier.
    private readonly struct LegacyRules
    {
        private readonly IAnatomyProfileCatalog anatomyProfiles;
        public LegacyRules(IAnatomyProfileCatalog anatomyProfiles)
        {
            this.anatomyProfiles = anatomyProfiles
                ?? throw new ArgumentNullException(nameof(anatomyProfiles));
        }

        public void EnsureParts(CharacterBodyHealthState state)
        {
            state.parts ??= new List<CharacterBodyPartHealthState>();
            EnsurePart(state, CombatBodyPart.Head, 18f);
            EnsurePart(state, CombatBodyPart.Torso, 45f);
            EnsurePart(state, CombatBodyPart.LeftArm, 22f);
            EnsurePart(state, CombatBodyPart.RightArm, 22f);
            EnsurePart(state, CombatBodyPart.LeftLeg, 26f);
            EnsurePart(state, CombatBodyPart.RightLeg, 26f);
        }

        public void EnsurePart(CharacterBodyHealthState state, CombatBodyPart bodyPart, float maxHealth)
        {
            CharacterBodyPartHealthState part = state.parts.FirstOrDefault(item => item.bodyPart == bodyPart);
            if (part == null)
            {
                state.parts.Add(new CharacterBodyPartHealthState
                {
                    bodyPart = bodyPart,
                    maxHealth = maxHealth,
                    currentHealth = maxHealth
                });
                return;
            }

            part.maxHealth = Mathf.Max(1f, part.maxHealth);
            part.currentHealth = Mathf.Clamp(part.currentHealth, 0f, part.maxHealth);
            part.bleedingPerSecond = Mathf.Max(0f, part.bleedingPerSecond);
        }

        public void EnsureAnatomy(
            CharacterBodyHealthState state,
            AnatomyProfileDefinition profile)
        {
            if (state == null || profile == null)
            {
                return;
            }

            state.anatomyProfileId = profile.ProfileId;
            state.anatomyNodes ??= new List<AnatomyNodeHealthState>();
            foreach (AnatomyNodeDefinition definition in profile.Nodes)
            {
                AnatomyNodeHealthState node = state.anatomyNodes.FirstOrDefault(
                    candidate => string.Equals(
                        candidate.nodeId,
                        definition.NodeId,
                        StringComparison.Ordinal));
                if (node == null)
                {
                    node = new AnatomyNodeHealthState
                    {
                        nodeId = definition.NodeId,
                        maxHealth = definition.MaxHealth,
                        currentHealth = definition.MaxHealth,
                        installedPartKind = SurgicalPartKind.NaturalOrgan,
                        installedPartEfficiency = 1f
                    };
                    state.anatomyNodes.Add(node);
                }

                node.maxHealth = Mathf.Max(1f, node.maxHealth);
                node.currentHealth = Mathf.Clamp(node.currentHealth, 0f, node.maxHealth);
                node.bleedingPerSecond = Mathf.Max(0f, node.bleedingPerSecond);
                node.infection = Mathf.Clamp(node.infection, 0f, 100f);
                node.installedPartEfficiency = Mathf.Max(0f, node.installedPartEfficiency);
            }

            state.anatomyNodes.RemoveAll(node =>
                node == null || !profile.TryGetNode(node.nodeId, out _));
            SyncAnatomySurfaceNodesFromLegacy(state);
        }

        public void SyncAnatomySurfaceNodesFromLegacy(CharacterBodyHealthState state)
        {
            if (state?.anatomyNodes == null || state.anatomyNodes.Count == 0)
            {
                return;
            }

            foreach (CharacterBodyPartHealthState legacy in state.parts)
            {
                string nodeId = GetSurfaceNodeId(state.anatomyProfileId, legacy.bodyPart);
                AnatomyNodeHealthState node = FindAnatomyNode(state, nodeId);
                if (node == null || node.missing)
                {
                    continue;
                }

                node.currentHealth = node.maxHealth * legacy.HealthRatio;
                node.bleedingPerSecond = legacy.bleedingPerSecond;
            }
        }

        public AnatomyNodeHealthState FindAnatomyNode(
            CharacterBodyHealthState state,
            string nodeId)
        {
            return state?.anatomyNodes?.FirstOrDefault(node =>
                node != null && string.Equals(
                    node.nodeId,
                    nodeId?.Trim(),
                    StringComparison.Ordinal));
        }

        public string GetSurfaceNodeId(
            string profileId,
            CombatBodyPart bodyPart)
        {
            if (anatomyProfiles.TryGet(profileId, out AnatomyProfileDefinition profile))
            {
                AnatomyNodeDefinition authored = profile.Nodes.FirstOrDefault(node =>
                    node.MapsToLegacyBodyPart && node.LegacyBodyPart == bodyPart);
                if (authored != null) return authored.NodeId;
            }

            // Preserve unmapped compatibility aliases in existing saved profiles.
            if (string.Equals(profileId, "anatomy:slime", StringComparison.Ordinal))
            {
                return bodyPart == CombatBodyPart.Head ? "core" : "membrane";
            }

            if (string.Equals(profileId, "anatomy:quadruped", StringComparison.Ordinal))
            {
                return bodyPart switch
                {
                    CombatBodyPart.Head => "head",
                    CombatBodyPart.Torso => "torso",
                    CombatBodyPart.LeftLeg => "forelegs",
                    CombatBodyPart.RightLeg => "hindlegs",
                    _ => "torso"
                };
            }

            return bodyPart switch
            {
                CombatBodyPart.Head => "head",
                CombatBodyPart.Torso => "torso",
                CombatBodyPart.LeftArm => "arm:left",
                CombatBodyPart.RightArm => "arm:right",
                CombatBodyPart.LeftLeg => "leg:left",
                CombatBodyPart.RightLeg => "leg:right",
                _ => "torso"
            };
        }
    }
}
#endif
