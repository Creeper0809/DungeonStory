#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

/// <summary>Pure quality probability regression and interleaved EditMode microbenchmark.</summary>
public static class CraftQualityProbabilityOptimizationVerification
{
    private const int Outcomes = 9261;
    private const int TierCount = (int)CraftsmanshipQualityTier.Mythic + 1;
    private const int BenchmarkRounds = 8;
    private const int BenchmarkPasses = 4;

    public static void RunForBatch()
    {
        Require(Application.isBatchMode && !Application.isPlaying,
            "Quality verification requires isolated edit batch execution.");
        Debug.Log(Verify());
    }

    // The integration runner owns evidence files and Editor/process lifetime.
    public static string Verify()
    {
        Require(!Application.isPlaying, "Quality verification requires EditMode.");
        UnityEngine.Random.State randomBefore = UnityEngine.Random.state;
        try
        {
            DeterministicCraftQualityResolver resolver = new();
            Input[] cases = BuildCases();
            foreach (Input input in cases)
                CompareEveryTier(resolver, input);
            ValidateThresholdsAndClamp(resolver);
            ValidateRejectedInputs(resolver);
            ValidateStoredRoll(resolver);

            StringBuilder report = new();
            report.AppendLine("scope=F13 pure public Estimate/Resolve/Roll; controlled EditMode microbenchmark, not gameplay frame performance");
            report.AppendLine("oracle=9261 valid triples through unchanged Resolve; all target tiers including Mythic");
            report.AppendLine("differentialCases=" + cases.Length + "; probabilityComparisons=" + cases.Length * TierCount);
            report.AppendLine("contracts=threshold-adjacent floats; all61 sums; finite extremes; signed-zero/subnormal; draw clamps; invalid inputs; stored roll/RNG");
            AppendBenchmark(report, resolver);
            Require(randomBefore.Equals(UnityEngine.Random.state),
                "Quality estimation or verification advanced UnityEngine.Random state.");
            report.AppendLine("result=PASS");
            return report.ToString();
        }
        finally
        {
            UnityEngine.Random.state = randomBefore;
        }
    }

    private static void CompareEveryTier(DeterministicCraftQualityResolver resolver, Input input)
    {
        int[] counts = new int[TierCount];
        CraftQualityRollSaveData sample = new();
        for (int a = -10; a <= 10; a++)
        for (int b = -10; b <= 10; b++)
        for (int c = -10; c <= 10; c++)
        {
            sample.randomA = a;
            sample.randomB = b;
            sample.randomC = c;
            counts[(int)resolver.Resolve(sample, input.Skill, input.Facility,
                input.Tool, input.Complexity).Tier]++;
        }

        int successes = Outcomes;
        for (int tier = 0; tier < TierCount; tier++)
        {
            double expected = successes / (double)Outcomes;
            double actual = resolver.EstimateSuccessProbability((CraftsmanshipQualityTier)tier,
                input.Skill, input.Facility, input.Tool, input.Complexity);
            if (BitConverter.DoubleToInt64Bits(expected) != BitConverter.DoubleToInt64Bits(actual))
                throw new InvalidOperationException("F13 probability mismatch: " + input.Describe()
                    + "; tier=" + tier + "; numerator=" + successes
                    + "; expected=" + expected.ToString("R", CultureInfo.InvariantCulture)
                    + "; actual=" + actual.ToString("R", CultureInfo.InvariantCulture));
            successes -= counts[tier];
        }
        Require(successes == 0, "Oracle distribution did not preserve every valid outcome.");
    }

    private static Input[] BuildCases()
    {
        List<Input> cases = new(BenchmarkInputs());
        float[] thresholds = { 20f, 35f, 55f, 70f, 83f, 95f };
        foreach (float threshold in thresholds)
        for (int total = -30; total <= 30; total++)
        {
            float tool = threshold - total;
            // 50 + (-50) is exactly zero; preserve Resolve's original operation order.
            cases.Add(new Input("boundary-below", 50f, -50f, Adjacent(tool, false), 0f));
            cases.Add(new Input("boundary-at", 50f, -50f, tool, 0f));
            cases.Add(new Input("boundary-above", 50f, -50f, Adjacent(tool, true), 0f));
        }

        float negativeZero = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
        float[] extremes =
        {
            0f, negativeZero, float.Epsilon, -float.Epsilon,
            float.MaxValue, float.MinValue, 16777216f, -16777216f
        };
        foreach (float value in extremes)
        {
            cases.Add(new Input("skill-extreme", value, 0f, 0f, 0f));
            cases.Add(new Input("facility-extreme", 50f, value, 0f, 0f));
            cases.Add(new Input("tool-extreme", 50f, 0f, value, 0f));
            cases.Add(new Input("complexity-extreme", 50f, 0f, 0f, value));
        }
        cases.Add(new Input("finite-positive-overflow", float.MaxValue,
            float.MaxValue, -float.MaxValue, float.MaxValue));
        cases.Add(new Input("finite-negative-overflow", 0f,
            -float.MaxValue, -float.MaxValue, float.MaxValue));
        cases.Add(new Input("large-cancellation", 50f, 16777216f, -16777216f, 0f));

        // Local reproducible fixture bits, independent of all game/Unity RNG streams.
        uint state = 0xF130611U;
        for (int index = 0; index < 64; index++)
            cases.Add(new Input("finite-bit-pattern", NextFinite(ref state), NextFinite(ref state),
                NextFinite(ref state), NextFinite(ref state)));
        return cases.ToArray();
    }

    private static void ValidateThresholdsAndClamp(DeterministicCraftQualityResolver resolver)
    {
        float[] thresholds = { 20f, 35f, 55f, 70f, 83f, 95f };
        CraftQualityRollSaveData zero = new();
        for (int index = 0; index < thresholds.Length; index++)
        {
            float boundary = thresholds[index];
            Require(resolver.Resolve(zero, 50f, -50f, Adjacent(boundary, false), 0f).Tier
                    == (CraftsmanshipQualityTier)index,
                "Quality below-threshold tier changed.");
            Require(resolver.Resolve(zero, 50f, -50f, boundary, 0f).Tier
                    == (CraftsmanshipQualityTier)(index + 1),
                "Quality exact-threshold tier changed.");
            Require(resolver.Resolve(zero, 50f, -50f, Adjacent(boundary, true), 0f).Tier
                    == (CraftsmanshipQualityTier)(index + 1),
                "Quality above-threshold tier changed.");
        }

        int[] rawValues = { int.MinValue, -11, -10, -1, 0, 1, 10, 11, int.MaxValue };
        foreach (int a in rawValues)
        foreach (int b in rawValues)
        foreach (int c in rawValues)
        {
            CraftQualityRollSaveData raw = new() { attemptIndex = -3, randomA = a, randomB = b, randomC = c };
            CraftQualityRollSaveData clamped = raw.Clone();
            int expectedTotal = Mathf.Clamp(a, -10, 10) + Mathf.Clamp(b, -10, 10) + Mathf.Clamp(c, -10, 10);
            Require(raw.RandomTotal == expectedTotal && clamped.RandomTotal == expectedTotal
                    && clamped.attemptIndex == 0 && raw.attemptIndex == -3,
                "Stored draw clamp or source isolation changed.");
            CraftQualityResolution actual = resolver.Resolve(raw, 57.25f, 3.5f, -1.25f, 8f);
            CraftQualityResolution expected = resolver.Resolve(clamped, 57.25f, 3.5f, -1.25f, 8f);
            Require(actual.Tier == expected.Tier
                    && BitConverter.SingleToInt32Bits(actual.Score) == BitConverter.SingleToInt32Bits(expected.Score),
                "Resolve no longer agrees with its clamped saved roll.");
        }
        CraftQualityResolution nullRoll = resolver.Resolve(null, 50f, 0f, 0f, 0f);
        Require(nullRoll.Score == 50f && nullRoll.Tier == CraftsmanshipQualityTier.Normal,
            "Null-roll zero-total contract changed.");
    }

    private static void ValidateRejectedInputs(DeterministicCraftQualityResolver resolver)
    {
        foreach (int tier in new[] { -1, TierCount, int.MaxValue })
            ExpectRejected(() => resolver.EstimateSuccessProbability((CraftsmanshipQualityTier)tier, 50f, 0f, 0f, 0f));
        foreach (float value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            ExpectRejected(() => resolver.EstimateSuccessProbability(CraftsmanshipQualityTier.Good, value, 0f, 0f, 0f));
            ExpectRejected(() => resolver.EstimateSuccessProbability(CraftsmanshipQualityTier.Good, 50f, value, 0f, 0f));
            ExpectRejected(() => resolver.EstimateSuccessProbability(CraftsmanshipQualityTier.Good, 50f, 0f, value, 0f));
            ExpectRejected(() => resolver.EstimateSuccessProbability(CraftsmanshipQualityTier.Good, 50f, 0f, 0f, value));
        }
    }

    private static void ExpectRejected(Func<double> action)
    {
        try { action(); }
        catch (ArgumentOutOfRangeException exception)
        {
            Require(exception.ParamName == "minimumQuality", "Estimate rejection parameter changed.");
            return;
        }
        throw new InvalidOperationException("Estimate accepted an invalid tier or nonfinite input.");
    }

    private static void ValidateStoredRoll(DeterministicCraftQualityResolver resolver)
    {
        CraftQualityRollSaveData saved = resolver.Roll(0xC0FFEEUL, "pipeline:save", "equipment:test", 17);
        string json = JsonUtility.ToJson(saved);
        CraftQualityRollSaveData restored = JsonUtility.FromJson<CraftQualityRollSaveData>(json);
        foreach (Input input in BenchmarkInputs())
            resolver.EstimateSuccessProbability(CraftsmanshipQualityTier.Good,
                input.Skill, input.Facility, input.Tool, input.Complexity);
        CraftQualityRollSaveData again = resolver.Roll(0xC0FFEEUL, "pipeline:save", "equipment:test", 17);
        Require(json == JsonUtility.ToJson(saved) && json == JsonUtility.ToJson(restored)
                && json == JsonUtility.ToJson(again),
            "Probability estimation mutated a stored attempt or changed deterministic rolls.");
    }

    private static void AppendBenchmark(StringBuilder report, DeterministicCraftQualityResolver resolver)
    {
        Input[] inputs = BenchmarkInputs();
        // Warm both methods, static distribution initialization, timer and allocation counters.
        for (int warmup = 0; warmup < 2; warmup++)
        {
            Measure(resolver, inputs, false, 1);
            Measure(resolver, inputs, true, 1);
        }
        long[] oracleTicks = new long[BenchmarkRounds];
        long[] optimizedTicks = new long[BenchmarkRounds];
        report.AppendLine("benchmark=8 alternating rounds; identical corpus/tier/pass call order; no speed threshold");
        report.AppendLine("threadAllocationBytes=NOT_MEASURED; audit calibration failed for this Unity counter; use frame/raw GC metadata");
        report.AppendLine("callsPerMethodPerRound=" + inputs.Length * TierCount * BenchmarkPasses
            + "; stopwatchFrequency=" + Stopwatch.Frequency);
        for (int round = 0; round < BenchmarkRounds; round++)
        {
            Measurement oracle;
            Measurement optimized;
            if ((round & 1) == 0)
            {
                oracle = Measure(resolver, inputs, false, BenchmarkPasses);
                optimized = Measure(resolver, inputs, true, BenchmarkPasses);
            }
            else
            {
                optimized = Measure(resolver, inputs, true, BenchmarkPasses);
                oracle = Measure(resolver, inputs, false, BenchmarkPasses);
            }
            Require(BitConverter.DoubleToInt64Bits(oracle.Checksum) == BitConverter.DoubleToInt64Bits(optimized.Checksum),
                "Interleaved benchmark observed different probability checksums.");
            oracleTicks[round] = oracle.Ticks;
            optimizedTicks[round] = optimized.Ticks;
            report.AppendLine("round=" + round + "; first=" + ((round & 1) == 0 ? "oracle" : "optimized")
                + "; oracleTicks=" + oracle.Ticks + "; optimizedTicks=" + optimized.Ticks
                + "; checksum=" + oracle.Checksum.ToString("R", CultureInfo.InvariantCulture));
        }
        double oldMedian = Median(oracleTicks);
        double newMedian = Median(optimizedTicks);
        report.AppendLine("medianOracleMs=" + (oldMedian * 1000d / Stopwatch.Frequency).ToString("R", CultureInfo.InvariantCulture)
            + "; medianOptimizedMs=" + (newMedian * 1000d / Stopwatch.Frequency).ToString("R", CultureInfo.InvariantCulture));
    }

    private static Measurement Measure(DeterministicCraftQualityResolver resolver, Input[] inputs,
        bool optimized, int passes)
    {
        long start = Stopwatch.GetTimestamp();
        double checksum = 0d;
        for (int pass = 0; pass < passes; pass++)
        foreach (Input input in inputs)
        for (int tier = 0; tier < TierCount; tier++)
            checksum += optimized
                ? resolver.EstimateSuccessProbability((CraftsmanshipQualityTier)tier,
                    input.Skill, input.Facility, input.Tool, input.Complexity)
                : EnumerateProbability(resolver, (CraftsmanshipQualityTier)tier, input);
        long ticks = Stopwatch.GetTimestamp() - start;
        return new Measurement(ticks, checksum);
    }

    // The pre-optimization public Estimate body, including its validation and one sample DTO.
    private static double EnumerateProbability(DeterministicCraftQualityResolver resolver,
        CraftsmanshipQualityTier minimumQuality, Input input)
    {
        if (!Enum.IsDefined(typeof(CraftsmanshipQualityTier), minimumQuality)
            || !Finite(input.Skill) || !Finite(input.Facility)
            || !Finite(input.Tool) || !Finite(input.Complexity))
            throw new ArgumentOutOfRangeException(nameof(minimumQuality));
        CraftQualityRollSaveData sample = new();
        int successes = 0;
        for (int a = -10; a <= 10; a++)
        for (int b = -10; b <= 10; b++)
        for (int c = -10; c <= 10; c++)
        {
            sample.randomA = a;
            sample.randomB = b;
            sample.randomC = c;
            if (resolver.Resolve(sample, input.Skill, input.Facility, input.Tool, input.Complexity).Tier >= minimumQuality)
                successes++;
        }
        return successes / 9261d;
    }

    private static Input[] BenchmarkInputs() => new[]
    {
        new Input("low", 0f, 0f, 0f, 8f),
        new Input("ordinary", 30f, 0f, 0f, 8f),
        new Input("threshold", 50f, 5f, 0f, 0f),
        new Input("high", 70f, 8f, 3f, 12f),
        new Input("maximum-skill", 100f, 10f, 0f, 25f),
        new Input("negative-clamp", -40f, -5f, 2f, -8f),
        new Input("fractional", 63.125f, 2.75f, -1.5f, 7.125f),
        new Input("cancellation", 50f, 16777216f, -16777216f, 0f)
    };

    private static float Adjacent(float value, bool up)
    {
        if (value == 0f)
            return BitConverter.Int32BitsToSingle(up ? 1 : unchecked((int)0x80000001));
        int bits = BitConverter.SingleToInt32Bits(value);
        return BitConverter.Int32BitsToSingle(bits + ((value > 0f) == up ? 1 : -1));
    }

    private static float NextFinite(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        uint bits = state;
        if ((bits & 0x7F800000U) == 0x7F800000U)
            bits ^= 0x00800000U;
        return BitConverter.Int32BitsToSingle(unchecked((int)bits));
    }

    private static double Median(long[] values)
    {
        long[] sorted = (long[])values.Clone();
        Array.Sort(sorted);
        return (sorted[sorted.Length / 2 - 1] + (double)sorted[sorted.Length / 2]) / 2d;
    }

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private readonly struct Input
    {
        public Input(string label, float skill, float facility, float tool, float complexity)
        {
            Label = label;
            Skill = skill;
            Facility = facility;
            Tool = tool;
            Complexity = complexity;
        }
        public string Label { get; }
        public float Skill { get; }
        public float Facility { get; }
        public float Tool { get; }
        public float Complexity { get; }
        public string Describe() => Label + "; skill=" + Skill.ToString("R", CultureInfo.InvariantCulture)
            + "; facility=" + Facility.ToString("R", CultureInfo.InvariantCulture)
            + "; tool=" + Tool.ToString("R", CultureInfo.InvariantCulture)
            + "; complexity=" + Complexity.ToString("R", CultureInfo.InvariantCulture);
    }

    private readonly struct Measurement
    {
        public Measurement(long ticks, double checksum)
        { Ticks = ticks; Checksum = checksum; }
        public long Ticks { get; }
        public double Checksum { get; }
    }
}
#endif
