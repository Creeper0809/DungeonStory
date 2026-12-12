#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;

// Exact public projection differential tests. Kept in the runtime assembly so
// the internal state rules can be exercised without reflection/private access.
public static class CharacterAnatomyProjectionVerifier
{
    private static readonly AnatomyFunction[] Functions = {
        AnatomyFunction.MentalMaintenance, AnatomyFunction.VisualDiscernment,
        AnatomyFunction.AuditorySensing, AnatomyFunction.RespiratoryExchange,
        AnatomyFunction.PowerCirculation, AnatomyFunction.IntakeProcessing,
        AnatomyFunction.PurificationProcessing, AnatomyFunction.VitalityResponse,
        AnatomyFunction.PhysicalPower, AnatomyFunction.PrecisionManipulation,
        AnatomyFunction.PhysicalMobility, AnatomyFunction.Communication,
        AnatomyFunction.ArcaneConduction, AnatomyFunction.ImmuneDefense
    };

    public static string Verify(bool measureBenchmarks = true)
    {
        var catalog = new ResourceAnatomyProfileCatalog(
            Resources.LoadAll<AnatomyProfileSO>("SO/Medical/Anatomy"));
        var rules = new CharacterBodyHealthStateRules(catalog);
        var normalizeLegacy = CharacterAnatomyNormalizationVerifier.CreateLegacyAnatomyNormalizer(catalog);
        int cases = 0;
        foreach (AnatomyProfileDefinition profile in catalog.Profiles)
        {
            for (int variant = 0; variant < 24; variant++)
            {
                CharacterBodyHealthState state = CreateState(rules, profile, variant);
                CharacterBodyHealthState before = rules.CloneState(state);
                AnatomyHealthSnapshot expected = Reference(rules, before, normalizeLegacy);
                AnatomyHealthSnapshot actual = rules.BuildAnatomySnapshot(state);
                AssertSnapshot(expected, actual);
                Require(JsonConvert.SerializeObject(before) == JsonConvert.SerializeObject(state),
                    "Projection changed normalized health state.");

                rules.GetLegacySurfaceCapacity(before, out float c, out float m, out float v);
                c = Mathf.Min(expected.MentalMaintenance, c)
                    * Mathf.Lerp(1f, 0.2f, before.bloodLoss / 100f);
                m = Mathf.Min(expected.PrecisionManipulation, m);
                v = Mathf.Min(expected.PhysicalMobility, v);
                rules.GetPhysicalCapacity(state, out float nc, out float nm, out float nv);
                Exact(c, nc); Exact(m, nm); Exact(v, nv);

                // Owned snapshot mutation must not reach the live state.
                if (actual.Nodes.Count > 0)
                {
                    float health = state.anatomyNodes[0].currentHealth;
                    actual.Nodes[0].currentHealth = -123f;
                    Exact(health, state.anatomyNodes[0].currentHealth);
                    state.anatomyNodes[0].infection = 83f;
                    state.bloodLoss = 37f;
                    AssertSnapshot(Reference(rules, rules.CloneState(state), normalizeLegacy),
                        rules.BuildAnatomySnapshot(state));
                }
                // A detached save/read state is a new root; it must not reuse a
                // projection tied to the previously observed mutable instance.
                var restored = JsonConvert.DeserializeObject<CharacterBodyHealthState>(
                    JsonConvert.SerializeObject(state));
                AssertSnapshot(Reference(rules, rules.CloneState(restored), normalizeLegacy),
                    rules.BuildAnatomySnapshot(restored));
                cases++;
            }
        }

        int rejectedInvalidPhysical = 0;
        for (int invalid = 0; invalid < 2; invalid++)
        {
            var state = CreateState(rules, catalog.GetDefaultHumanoid(), 1);
            foreach (var node in state.anatomyNodes)
            {
                node.missing = false;
                if (invalid == 0) node.installedPartEfficiency = float.NaN;
            }
            if (invalid == 1) state.bloodLoss = float.NaN;
            try { rules.GetPhysicalCapacity(state, out _, out _, out _); }
            catch (ArgumentOutOfRangeException) { rejectedInvalidPhysical++; }
        }
        Require(rejectedInvalidPhysical == 2, "Non-finite physical input was accepted.");
        var downedState = new CharacterBodyHealthState
        { characterId = "body-downed-threshold", anatomyProfileId = catalog.GetDefaultHumanoid().ProfileId };
        rules.EnsureParts(downedState);
        rules.EnsureAnatomy(downedState, catalog.GetDefaultHumanoid());
        float[] headRatios = { 0.2f, 0.34f, 0.35f };
        bool[] expectedDowned = { true, true, false };
        for (int i = 0; i < headRatios.Length; i++)
        {
            foreach (var part in downedState.parts)
                if (part.bodyPart == CombatBodyPart.Head || part.bodyPart == CombatBodyPart.Torso)
                    part.currentHealth = part.maxHealth * headRatios[i];
            rules.UpdateDowned(downedState);
            Require(downedState.downed == expectedDowned[i], "Downed/recovery threshold changed.");
        }
        var text = new StringBuilder("ANATOMY_PROJECTION=PASS\n");
        text.AppendLine("downed_threshold_cases=3");
        text.AppendLine("invalid_physical_inputs_rejected=" + rejectedInvalidPhysical);
        text.AppendLine("exact_cases=" + cases);
        text.AppendLine("comparison=14 capacity float bits; node fields/order; normalized state; scalar; mutation; detached JSON root");
        if (!measureBenchmarks) return text.ToString();
        text.AppendLine("unit=elapsed_ms_per_200_calls; headless Editor microbenchmark; no GC byte claim");
        foreach (AnatomyProfileDefinition profile in catalog.Profiles)
        {
            CharacterBodyHealthState state = CreateState(rules, profile, 7);
            for (int warm = 0; warm < 64; warm++)
            {
                _ = Reference(rules, state, normalizeLegacy);
                _ = rules.BuildAnatomySnapshot(state);
            }
            var oldSamples = new double[9];
            var newSamples = new double[9];
            double oldChecksum = 0d, newChecksum = 0d;
            for (int sample = 0; sample < oldSamples.Length; sample++)
            {
                if ((sample & 1) == 0)
                {
                    oldSamples[sample] = Measure(() => Reference(rules, state, normalizeLegacy), ref oldChecksum);
                    newSamples[sample] = Measure(() => rules.BuildAnatomySnapshot(state), ref newChecksum);
                }
                else
                {
                    newSamples[sample] = Measure(() => rules.BuildAnatomySnapshot(state), ref newChecksum);
                    oldSamples[sample] = Measure(() => Reference(rules, state, normalizeLegacy), ref oldChecksum);
                }
            }
            Require(oldChecksum == newChecksum, "Benchmark checksum mismatch.");
            text.AppendLine(profile.ProfileId + "\treference=" + Format(oldSamples)
                + "\tproduction=" + Format(newSamples)
                + "\tchecksum=" + oldChecksum.ToString("R", CultureInfo.InvariantCulture));
            Vector3 ReferencePhysical()
            {
                AnatomyHealthSnapshot snapshot = Reference(rules, state, normalizeLegacy);
                rules.GetLegacySurfaceCapacity(state, out float c, out float m, out float v);
                return new Vector3(Mathf.Min(snapshot.MentalMaintenance, c)
                    * Mathf.Lerp(1f, 0.2f, state.bloodLoss / 100f),
                    Mathf.Min(snapshot.PrecisionManipulation, m), Mathf.Min(snapshot.PhysicalMobility, v));
            }
            Vector3 Physical()
            {
                rules.GetPhysicalCapacity(state, out float c, out float m, out float v);
                return new Vector3(c, m, v);
            }
            for (int warm = 0; warm < 64; warm++) { _ = ReferencePhysical(); _ = Physical(); }
            oldChecksum = newChecksum = 0d;
            for (int sample = 0; sample < oldSamples.Length; sample++)
            {
                if ((sample & 1) == 0)
                {
                    oldSamples[sample] = MeasurePhysical(ReferencePhysical, ref oldChecksum);
                    newSamples[sample] = MeasurePhysical(Physical, ref newChecksum);
                }
                else
                {
                    newSamples[sample] = MeasurePhysical(Physical, ref newChecksum);
                    oldSamples[sample] = MeasurePhysical(ReferencePhysical, ref oldChecksum);
                }
            }
            Require(oldChecksum == newChecksum, "Scalar benchmark checksum mismatch.");
            text.AppendLine(profile.ProfileId + "-scalar\treference=" + Format(oldSamples)
                + "\tproduction=" + Format(newSamples)
                + "\tchecksum=" + oldChecksum.ToString("R", CultureInfo.InvariantCulture));
        }
        return text.ToString();
    }

    private static CharacterBodyHealthState CreateState(
        CharacterBodyHealthStateRules rules, AnatomyProfileDefinition profile, int variant)
    {
        var state = new CharacterBodyHealthState {
            characterId = "anatomy-projection-fixture", anatomyProfileId = profile.ProfileId,
            bloodLoss = variant * 4f
        };
        rules.EnsureParts(state);
        rules.EnsureAnatomy(state, profile);
        for (int i = 0; i < state.anatomyNodes.Count; i++)
        {
            AnatomyNodeHealthState node = state.anatomyNodes[i];
            node.currentHealth = node.maxHealth * ((i + variant) % 11) / 10f;
            node.infection = (i * 17 + variant) % 101;
            node.rejectionBurden = (i * 11 + variant * 5) % 101;
            node.installedPartEfficiency = 0.25f + (i + variant) % 7 * 0.3f;
            node.moduleBonus = (i + variant) % 5 * 0.07f;
            node.missing = (i + variant) % 13 == 0;
        }
        if (variant % 3 == 0 && state.anatomyNodes.Count > 0)
            state.anatomyNodes.Add(rules.CloneAnatomyNode(state.anatomyNodes[0]));
        if (variant % 4 == 0 && state.anatomyNodes.Count > 1)
            state.anatomyNodes.RemoveAt(state.anatomyNodes.Count - 1);
        state.anatomyNodes.Add(new AnatomyNodeHealthState { nodeId = "foreign-node" });
        return state;
    }

    // Original normalization and scalar traversal, independent of the optimized helpers.
    private static AnatomyHealthSnapshot Reference(
        CharacterBodyHealthStateRules rules, CharacterBodyHealthState state,
        Action<CharacterBodyHealthState, AnatomyProfileDefinition> normalizeLegacy)
    {
        AnatomyProfileDefinition profile = rules.ResolveProfile(state.anatomyProfileId);
        normalizeLegacy(state, profile);
        float Get(AnatomyFunction function) =>
            LegacyFunction(state, profile, function);
        return new AnatomyHealthSnapshot(profile.ProfileId,
            state.anatomyNodes.Select(rules.CloneAnatomyNode).ToArray(),
            Get(Functions[0]), Get(Functions[1]), Get(Functions[2]), Get(Functions[3]),
            Get(Functions[4]) * Mathf.Lerp(1f, 0.2f, state.bloodLoss / 100f),
            Get(Functions[5]), Get(Functions[6]), Get(Functions[7]), Get(Functions[8]),
            Get(Functions[9]), Get(Functions[10]), Get(Functions[11]), Get(Functions[12]), Get(Functions[13]));
    }

    private static float LegacyFunction(CharacterBodyHealthState state,
        AnatomyProfileDefinition profile, AnatomyFunction function)
    {
        float total = 0f, weights = 0f;
        foreach (AnatomyNodeDefinition definition in profile.Nodes)
        {
            if ((definition.ExpandedFunctions & function) == 0) continue;
            string nodeId = definition.NodeId;
            AnatomyNodeHealthState node = state.anatomyNodes.FirstOrDefault(value =>
                value != null && string.Equals(value.nodeId, nodeId?.Trim(), StringComparison.Ordinal));
            float weight = Mathf.Max(0.01f, definition.CapacityWeight);
            total += (node?.FunctionalEfficiency ?? 0f) * weight;
            weights += weight;
        }
        return weights > 0f ? Mathf.Max(0f, total / weights) : 1f;
    }

    private static void AssertSnapshot(AnatomyHealthSnapshot expected, AnatomyHealthSnapshot actual)
    {
        Require(expected.ProfileId == actual.ProfileId, "Profile changed.");
        foreach (CharacterFunctionalCapacityId capacity in Enum.GetValues(typeof(CharacterFunctionalCapacityId)))
            Exact(expected.Get(capacity), actual.Get(capacity));
        Require(JsonConvert.SerializeObject(expected.Nodes) == JsonConvert.SerializeObject(actual.Nodes),
            "Owned nodes changed fields/order.");
    }

    private static double Measure(Func<AnatomyHealthSnapshot> query, ref double checksum)
    {
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < 200; i++)
        {
            AnatomyHealthSnapshot snapshot = query();
            checksum += snapshot.MentalMaintenance + snapshot.PhysicalMobility + snapshot.Nodes.Count;
        }
        watch.Stop();
        return watch.Elapsed.TotalMilliseconds;
    }
    private static string Format(double[] samples) => string.Join(",", samples.Select(
        sample => sample.ToString("F6", CultureInfo.InvariantCulture)));
    private static double MeasurePhysical(Func<Vector3> query, ref double checksum)
    {
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < 200; i++)
        {
            Vector3 value = query();
            checksum += value.x + value.y + value.z;
        }
        watch.Stop();
        return watch.Elapsed.TotalMilliseconds;
    }
    private static void Exact(float expected, float actual) => Require(
        BitConverter.SingleToInt32Bits(expected) == BitConverter.SingleToInt32Bits(actual),
        "Capacity float bits changed: " + expected + " / " + actual);
    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
#endif
