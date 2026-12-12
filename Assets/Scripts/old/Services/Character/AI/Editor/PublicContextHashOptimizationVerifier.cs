#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using static NarrativePublicContextFactory;

public static class PublicContextHashOptimizationVerifier
{
    internal const string BeforeName = "Audit.PublicContextHash.Before";
    internal const string AfterName = "Audit.PublicContextHash.After";
    internal const string PrimitiveBeforeName = "Audit.PublicUtf8Hash.Before";
    internal const string PrimitiveAfterName = "Audit.PublicUtf8Hash.After";
    private static readonly ProfilerMarker PrimitiveBefore = new(ProfilerCategory.Scripts, PrimitiveBeforeName);
    private static readonly ProfilerMarker PrimitiveAfter = new(ProfilerCategory.Scripts, PrimitiveAfterName);
    private static readonly ProfilerMarker Before = new(ProfilerCategory.Scripts, BeforeName);
    private static readonly ProfilerMarker After = new(ProfilerCategory.Scripts, AfterName);
    private delegate string Hash(string profile, string subject, NarrativePublicSubjectKind kind,
        IEnumerable<NarrativePublicEntity> entities, IEnumerable<NarrativePublicFact> facts,
        IEnumerable<NarrativePublicEvent> events, IEnumerable<string> background,
        IEnumerable<string> relationships, IEnumerable<string> memories, IEnumerable<string> prior,
        NarrativePublicContextSelection selection, NarrativeRequestContext context);

    private static Hash Current() => (Hash)typeof(NarrativePublicContextFactory)
        .GetMethod("ComputeSemanticHash", BindingFlags.Static | BindingFlags.NonPublic)
        .CreateDelegate(typeof(Hash));

    private static string FromMaterial(Hash hash, NarrativePublicContextMaterial material, string profile,
        NarrativePublicSubjectKind? kind = null) => hash(profile, material.SubjectId, kind ?? material.SubjectKind,
        material.Entities, material.PublicFacts, material.Events, material.BackgroundFactIds,
        material.RelationshipFactIds, material.MemoryFactIds, material.PriorHistoryFactIds,
        material.Selection, material.RequestContext);

    // BEGIN portable sink contract
    private static string OriginalComputeSha256Utf8(string value)
    {
        using System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create();
        byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(value ?? string.Empty));
        StringBuilder builder = new StringBuilder(hash.Length * 2);
        for (int index = 0; index < hash.Length; index++)
        {
            builder.Append(hash[index].ToString("x2", CultureInfo.InvariantCulture));
        }
        return "sha256:" + builder;
    }

    internal static string VerifySinkOnly()
    {
        int compared = 0;
        var coveredBytes = new HashSet<byte>();
        var values = new List<string>
        {
            null, "", "plain ASCII", "한글과 e\u0301", "😀𐐀", "\r\n\0\t\uFEFF",
            "\uD800", "\uDC00", "x\uD800y", "x\uDC00y", "\uD800\uD800\uDC00",
            new string('x', 511) + "😀", new string('가', 512) + "\uD800",
            new string('x', 4095) + "😀\uDC00"
        };
        var random = new System.Random(1900);
        for (int i = 0; i < 96; i++)
        {
            var characters = new char[random.Next(0, 1025)];
            for (int index = 0; index < characters.Length; index++) characters[index] = (char)random.Next(65536);
            values.Add(new string(characters));
        }
        void Compare(string value, int width)
        {
            string expected = OriginalComputeSha256Utf8(value);
            Require(NarrativeInferenceHash.ComputeSha256Utf8(value) == expected,
                "Public UTF8 hash differs from the exact original function.");
            for (int offset = 7; offset < expected.Length; offset += 2)
                coveredBytes.Add(byte.Parse(expected.Substring(offset, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            using var writer = new NarrativeInferenceHash.Utf8Writer();
            string text = value ?? string.Empty;
            for (int offset = 0; offset < text.Length;)
            {
                int count = Math.Min(width, text.Length - offset);
                writer.Append((string)null).Append(string.Empty);
                if (count == 1 && (offset & 1) == 0) writer.Append(text[offset]);
                else writer.Append(text.Substring(offset, count));
                offset += count;
            }
            Require(writer.Finish() == expected, "UTF8 sink differs at append width " + width);
            compared++;
        }
        CultureInfo oldCulture = CultureInfo.CurrentCulture;
        try
        {
            foreach (string culture in new[] { "", "en-US", "tr-TR", "ar-SA" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                foreach (string value in values)
                    foreach (int width in new[] { 1, 2, 7, 31, 512, 2049 }) Compare(value, width);
            }
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            foreach (int length in new[] { 32768, 262144, 1048576 })
                foreach (int width in new[] { 31, 512, 8192 })
                    Compare(new string('가', length) + "😀\uD800", width);
            for (int index = 0; index < 256; index++)
                Compare("hex-coverage:" + index.ToString(CultureInfo.InvariantCulture), 31);
            Require(coveredBytes.Count == 256, "Original digest corpus must cover every byte value.");
        }
        finally { CultureInfo.CurrentCulture = oldCulture; }
        return "UTF8_HASH_SINK=PASS\ncomparisons=" + compared
            + "\npublic_hash_comparisons=" + compared + "\nhex_byte_values=" + coveredBytes.Count
            + "\ncorpus=null/empty/ASCII/Unicode/randomUTF16/malformed-surrogates/control/BOM/1MiChar/chunk1..8192/cultures4" + VerifyNumericSink();
    }

    private static string VerifyNumericSink()
    {
        var values = new List<int> { int.MinValue, int.MinValue + 1, -1, 0, 1, int.MaxValue - 1, int.MaxValue };
        for (int power = 1; power <= 1000000000; power *= 10)
        {
            values.Add(power - 1); values.Add(power); values.Add(power + 1);
            values.Add(-power + 1); values.Add(-power); values.Add(-power - 1);
            if (power == 1000000000) break;
        }
        var random = new System.Random(2500);
        for (int index = 0; index < 512; index++)
        { int value = random.Next(); values.Add((index & 1) == 0 ? value : -value); }
        int compared = 0;
        CultureInfo oldCulture = CultureInfo.CurrentCulture;
        try
        {
            foreach (string culture in new[] { "", "en-US", "tr-TR", "ar-SA" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                foreach (int value in values)
                    foreach (string prefix in new[] { "", new string('x', 2047) + "\uD800" })
                    {
                        const string suffix = "\uDC00😀";
                        string numeric = value.ToString(CultureInfo.InvariantCulture);
                        Require(NarrativeInferenceHash.Utf8Writer.InvariantInt32Length(value) == numeric.Length,
                            "Invariant decimal length changed.");
                        using var writer = new NarrativeInferenceHash.Utf8Writer();
                        Require(writer.Append(prefix).AppendInvariantInt32(value).Append(suffix).Finish()
                            == OriginalComputeSha256Utf8(prefix + numeric + suffix),
                            "Numeric sink differs at signed decimal/chunk/culture boundary.");
                        compared++;
                    }
            }
        }
        finally { CultureInfo.CurrentCulture = oldCulture; }
        return "\nNUMERIC_HASH_SINK=PASS\nnumeric_comparisons=" + compared;
    }

    private static void Require(bool value, string message)
    { if (!value) throw new InvalidOperationException(message); }
    // END portable sink contract

    private static IEnumerable<NarrativePublicContextMaterialSnapshot> StoredSnapshots()
    {
        const string source = "Artifacts/QA/R80Latency-20261028-r1/soak-r17/unity-evidence/persistent-data/Saves/r80-extended-soak-final.json";
        JObject save = JObject.Parse(File.ReadAllText(source));
        JArray actors = (JArray)JObject.Parse((string)save["sections"]
            .Single(value => (string)value["sectionId"] == "characters.world")["payloadJson"])["actors"];
        foreach (JObject value in actors.Descendants().OfType<JObject>())
            if (value["schemaVersion"] != null && value["profileId"] != null
                && value["subjectKind"] != null && value["publicFacts"] is JArray
                && !string.IsNullOrEmpty((string)value["semanticHash"]))
                yield return value.ToObject<NarrativePublicContextMaterialSnapshot>();
    }

    public static string Verify()
    {
        string sink = VerifySinkOnly();
        int numericMaterials = VerifyNumericMaterials();
        Hash current = Current();
        int restored = 0, rejected = 0, emitterCases = 0;
        NarrativePublicContextMaterial representative = null;
        foreach (var snapshot in StoredSnapshots())
        {
            string frozen = UnityEngine.JsonUtility.ToJson(snapshot);
            NarrativePublicContextMaterial material = NarrativePublicContextFactory.Restore(snapshot);
            Require(material.SemanticHash == snapshot.semanticHash
                && FromMaterial(OriginalComputeSemanticHash, material, material.ProfileId) == material.SemanticHash
                && FromMaterial(current, material, material.ProfileId) == material.SemanticHash,
                "Stored context/emitter digest changed.");
            Require(UnityEngine.JsonUtility.ToJson(snapshot) == frozen, "Restore mutated the stored snapshot.");
            representative ??= material;
            restored++;
            foreach (bool tamperHash in new[] { true, false })
            {
                var tampered = snapshot.Clone();
                if (tamperHash) tampered.semanticHash = "sha256:" + new string('0', 64);
                else tampered.availableFactCount++;
                bool failed = false;
                try { NarrativePublicContextFactory.Restore(tampered); }
                catch (InvalidOperationException) { failed = true; }
                Require(failed, "Tampered context hash/selection count was accepted.");
                rejected++;
            }
        }
        Require(restored > 0 && representative != null, "No original public context snapshots were verified.");
        CultureInfo oldCulture = CultureInfo.CurrentCulture;
        try
        {
            foreach (string culture in new[] { "", "en-US", "tr-TR", "ar-SA" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                foreach (string profile in new[] { null, "", "MacroGoal", "한글😀\uD800", "\0\r\n\uDC00", new string('가', 32769) })
                {
                    Require(FromMaterial(current, representative, profile)
                        == FromMaterial(OriginalComputeSemanticHash, representative, profile),
                        "Semantic framing/order differs under culture/Unicode boundary.");
                    emitterCases++;
                }
            }
        }
        finally { CultureInfo.CurrentCulture = oldCulture; }
        string Error(Hash hash)
        {
            try { return FromMaterial(hash, representative, representative.ProfileId, (NarrativePublicSubjectKind)int.MaxValue); }
            catch (Exception error)
            { return error.GetType().FullName + "|" + (error as ArgumentException)?.ParamName + "|" + error.Message; }
        }
        Require(Error(current) == Error(OriginalComputeSemanticHash)
            && Error(current).StartsWith(typeof(ArgumentOutOfRangeException).FullName, StringComparison.Ordinal),
            "Semantic emitter changed unsupported-kind rejection.");
        Require(FromMaterial(current, representative, representative.ProfileId) == representative.SemanticHash,
            "Rejected hash operation affected the next query.");
        return "PUBLIC_CONTEXT_HASH=PASS\n" + sink + "\nstored_contexts=" + restored
            + "\ntamper_rejections=" + rejected + "\nframing_cases=" + emitterCases
            + "\nnumeric_public_materials=" + numericMaterials
            + "\noriginal_emitter=exact pre-change body; stored hash/snapshot ownership/invalid-kind recovery=PASS"
            + "\n" + MeasureCpu(representative, current);
    }

    private static int VerifyNumericMaterials()
    {
        int compared = 0;
        CultureInfo oldCulture = CultureInfo.CurrentCulture;
        try
        {
            foreach (string culture in new[] { "", "en-US", "tr-TR", "ar-SA" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                foreach (int priority in new[] { int.MinValue, int.MinValue + 1, -1, 0, 1, int.MaxValue - 1, int.MaxValue })
                    foreach (int? metadata in new int?[] { null, 0, int.MaxValue })
                    {
                        int count = Math.Max(1, metadata.GetValueOrDefault());
                        var material = NarrativePublicContextFactory.Build("Persona", "numeric-subject",
                            NarrativePublicSubjectKind.Character, "human", false, false,
                            new[] { new NarrativePublicEntityInput("numeric-subject", NarrativePublicEntityKind.Character, "숫자😀") },
                            new[] {
                                new NarrativePublicFactInput("numeric", "plain", "numeric-subject", "길이와 숫자", priority,
                                    lastDay: metadata, count: metadata, milestoneCount: metadata),
                                new NarrativePublicFactInput("numeric", "event", "numeric-subject", "사건 숫자", priority,
                                    publicSubjectId: "numeric-subject", outcome: "complete", lastDay: metadata, count: count,
                                    milestoneCount: metadata, eventData: new NarrativePublicEventInput("evidence", "numeric-subject",
                                        "numeric-subject", "numeric-event", "complete", metadata, count, metadata))
                            }, "numeric-policy");
                        Require(material.SemanticHash == FromMaterial(OriginalComputeSemanticHash, material, material.ProfileId)
                            && material.SemanticHash == FromMaterial(PreNumericComputeSemanticHash, material, material.ProfileId),
                            "Public Build changed numeric framing or nullable metadata.");
                        var snapshot = material.CaptureSnapshot();
                        string frozen = UnityEngine.JsonUtility.ToJson(snapshot);
                        Require(NarrativePublicContextFactory.Restore(snapshot).SemanticHash == material.SemanticHash
                            && UnityEngine.JsonUtility.ToJson(snapshot) == frozen,
                            "Numeric public material restore changed identity or snapshot ownership.");
                        compared++;
                    }
            }
        }
        finally { CultureInfo.CurrentCulture = oldCulture; }
        return compared;
    }

    private static string MeasureCpu(NarrativePublicContextMaterial material, Hash current)
    {
        const int calls = 128, warmupPairs = 8, measuredPairs = 16;
        int expected = calls * (material.SemanticHash.Length + material.SemanticHash[0]
            + material.SemanticHash[material.SemanticHash.Length - 1]);
        int Run(Hash hash)
        {
            int checksum = 0;
            for (int index = 0; index < calls; index++)
            {
                string result = FromMaterial(hash, material, material.ProfileId);
                checksum += result.Length + result[0] + result[result.Length - 1];
            }
            return checksum;
        }
        for (int index = 0; index < warmupPairs; index++)
        {
            Require(Run(PreNumericComputeSemanticHash) == expected, "Original hash warmup changed identity.");
            Require(Run(current) == expected, "Current hash warmup changed identity.");
        }
        var result = new StringBuilder("CPU_BASELINE=exact pre-B25 streaming emitter; current SHA formatter\nCPU_SCOPE=first original stored immutable context; Unity Mono Editor; shared desktop load; no affinity/frequency controls\n");
        result.Append("CPU_MACHINE=").Append(UnityEngine.SystemInfo.processorType).Append('|')
            .Append(UnityEngine.SystemInfo.operatingSystem).Append('|')
            .Append(UnityEngine.Application.unityVersion).Append('\n');
        result.Append("CPU_CONTEXT=").Append(material.SemanticHash).Append('\n');
        result.Append("CPU_CALLS=").Append(calls).Append(";warmup_pairs=").Append(warmupPairs)
            .Append(";measured_pairs=").Append(measuredPairs).Append('\n');
        result.Append("cpu_pair,variant,total_ms,gen0,gen1,gen2\n");
        for (int index = 0; index < measuredPairs; index++)
            for (int turn = 0; turn < 2; turn++)
            {
                bool after = (turn == 0) == ((index & 1) == 0);
                int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                int checksum = Run(after ? current : PreNumericComputeSemanticHash);
                long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - start;
                Require(checksum == expected, "CPU hash benchmark checksum changed.");
                result.Append(index).Append(',').Append(after ? "after" : "before").Append(',')
                    .Append((elapsed * 1000.0 / System.Diagnostics.Stopwatch.Frequency).ToString("R", CultureInfo.InvariantCulture))
                    .Append(',').Append(GC.CollectionCount(0) - gen0)
                    .Append(',').Append(GC.CollectionCount(1) - gen1)
                    .Append(',').Append(GC.CollectionCount(2) - gen2).Append('\n');
            }
        return result.ToString();
    }

    public static Action CreateRawProbe(NarrativePublicContextMaterial material)
    {
        Require(material != null && material.SemanticHash == FromMaterial(PreNumericComputeSemanticHash, material, material.ProfileId),
            "Paired hash probe requires the original immutable public material.");
        Hash current = Current();
        string tuple = material.PublicFacts.First().CanonicalSourceTuple;
        string expectedTupleHash = OriginalComputeSha256Utf8(tuple);
        bool reverse = false;
        return () =>
        {
            string before = null, after = null;
            for (int turn = 0; turn < 2; turn++)
                if ((turn == 0) == reverse)
                { using (After.Auto()) after = FromMaterial(current, material, material.ProfileId); }
                else
                { using (Before.Auto()) before = FromMaterial(PreNumericComputeSemanticHash, material, material.ProfileId); }
            reverse = !reverse;
            Require(before == after && after == material.SemanticHash, "Paired semantic hash changed its identity.");
            string primitiveBefore = null, primitiveAfter = null;
            for (int turn = 0; turn < 2; turn++)
                if ((turn == 0) == reverse)
                { using (PrimitiveAfter.Auto()) primitiveAfter = NarrativeInferenceHash.ComputeSha256Utf8(tuple); }
                else
                { using (PrimitiveBefore.Auto()) primitiveBefore = OriginalComputeSha256Utf8(tuple); }
            Require(primitiveBefore == primitiveAfter && primitiveAfter == expectedTupleHash,
                "Paired public UTF8 hash changed its identity.");
        };
    }

    // Exact pre-B25 streaming emitter; only helper names and the profiling scope differ.
    private static string PreNumericComputeSemanticHash(
        string profile,
        string subject,
        NarrativePublicSubjectKind subjectKind,
        IEnumerable<NarrativePublicEntity> entities,
        IEnumerable<NarrativePublicFact> facts,
        IEnumerable<NarrativePublicEvent> events,
        IEnumerable<string> background,
        IEnumerable<string> relationships,
        IEnumerable<string> memories,
        IEnumerable<string> priorHistory,
        NarrativePublicContextSelection selection,
        NarrativeRequestContext requestContext)
    {
        using NarrativeInferenceHash.Utf8Writer builder = new();
        PreNumericAppendScalar(builder, "schemaVersion", SchemaVersion);
        PreNumericAppendLengthPrefixed(builder, "profileId", profile);
        PreNumericAppendLengthPrefixed(builder, "subjectId", subject);
        PreNumericAppendLengthPrefixed(builder, "subjectKind", SubjectKindToken(subjectKind));
        PreNumericAppendLengthPrefixed(builder, "cultureStyleId", requestContext.CultureStyleId);
        PreNumericAppendScalar(builder, "requireCharacterFact", requestContext.RequireCharacterFact ? 1 : 0);
        PreNumericAppendScalar(builder, "requireMotif", requestContext.RequireMotif ? 1 : 0);
        PreNumericAppendCollection(builder, "entities", entities, (target, value) =>
        {
            PreNumericAppendLengthPrefixed(target, "entityId", value.EntityId);
            PreNumericAppendLengthPrefixed(target, "kind", value.KindToken);
            PreNumericAppendLengthPrefixed(target, "displayName", value.DisplayName);
        });
        PreNumericAppendCollection(builder, "facts", facts, (target, value) =>
        {
            PreNumericAppendLengthPrefixed(target, "factId", value.FactId);
            PreNumericAppendLengthPrefixed(target, "domain", value.Domain);
            PreNumericAppendLengthPrefixed(target, "originalFactId", value.OriginalFactId);
            PreNumericAppendLengthPrefixed(target, "sourceSubjectId", value.SourceSubjectId);
            PreNumericAppendLengthPrefixed(target, "subjectId", value.SubjectId);
            PreNumericAppendLengthPrefixed(target, "text", value.Text);
            PreNumericAppendScalar(target, "priority", value.Priority);
            PreNumericAppendScalar(target, "category", (int)value.Category);
            PreNumericAppendLengthPrefixed(target, "outcome", value.Outcome);
            PreNumericAppendNullable(target, "lastDay", value.LastDay);
            PreNumericAppendNullable(target, "count", value.Count);
            PreNumericAppendNullable(target, "milestoneCount", value.MilestoneCount);
            PreNumericAppendLengthPrefixed(target, "totalValueDecimal", value.TotalValueDecimal);
        });
        PreNumericAppendCollection(builder, "events", events, (target, value) =>
        {
            PreNumericAppendLengthPrefixed(target, "factId", value.FactId);
            PreNumericAppendLengthPrefixed(target, "evidenceId", value.EvidenceId);
            PreNumericAppendLengthPrefixed(target, "actorId", value.ActorId);
            PreNumericAppendLengthPrefixed(target, "targetId", value.TargetId);
            PreNumericAppendLengthPrefixed(target, "eventType", value.EventType);
            PreNumericAppendLengthPrefixed(target, "outcome", value.Outcome);
            PreNumericAppendNullable(target, "day", value.Day);
            PreNumericAppendScalar(target, "count", value.Count);
            PreNumericAppendNullable(target, "generation", value.Generation);
        });
        PreNumericAppendStrings(builder, "backgroundFactIds", background);
        PreNumericAppendStrings(builder, "relationshipFactIds", relationships);
        PreNumericAppendStrings(builder, "memoryFactIds", memories);
        PreNumericAppendStrings(builder, "priorHistoryFactIds", priorHistory);
        PreNumericAppendLengthPrefixed(builder, "selectionPolicyId", selection.PolicyId);
        PreNumericAppendScalar(builder, "availableFactCount", selection.AvailableFactCount);
        PreNumericAppendScalar(builder, "omittedFactCount", selection.OmittedFactCount);
        PreNumericAppendCollection(builder, "motifs", requestContext.Motifs, (target, value) =>
        {
            PreNumericAppendLengthPrefixed(target, "stableId", value.StableId);
            PreNumericAppendLengthPrefixed(target, "label", value.Label);
            PreNumericAppendScalar(target, "priority", value.Priority);
        });
        return builder.Finish();
    }

    private static void PreNumericAppendCollection<T>(
        NarrativeInferenceHash.Utf8Writer builder,
        string name,
        IEnumerable<T> source,
        Action<NarrativeInferenceHash.Utf8Writer, T> append)
    {
        T[] values = (source ?? Array.Empty<T>()).ToArray();
        PreNumericAppendScalar(builder, name + ".count", values.Length);
        foreach (T value in values) append(builder, value);
    }

    private static void PreNumericAppendStrings(
        NarrativeInferenceHash.Utf8Writer builder,
        string name,
        IEnumerable<string> values) =>
        PreNumericAppendCollection(builder, name, values, (target, value) =>
            PreNumericAppendLengthPrefixed(target, "value", value));

    private static void PreNumericAppendScalar(NarrativeInferenceHash.Utf8Writer builder, string name, int value) =>
        PreNumericAppendLengthPrefixed(builder, name, value.ToString(CultureInfo.InvariantCulture));

    private static void PreNumericAppendNullable(NarrativeInferenceHash.Utf8Writer builder, string name, int? value)
    {
        PreNumericAppendScalar(builder, name + ".hasValue", value.HasValue ? 1 : 0);
        if (value.HasValue) PreNumericAppendScalar(builder, name, value.Value);
    }

    private static void PreNumericAppendLengthPrefixed(
        NarrativeInferenceHash.Utf8Writer builder,
        string field,
        string value)
    {
        string normalized = value ?? string.Empty;
        builder.Append(field).Append('#')
            .Append(Encoding.UTF8.GetByteCount(normalized).ToString(CultureInfo.InvariantCulture))
            .Append(':').Append(normalized).Append(';');
    }

    // The exact pre-B19 emitter and its private StringBuilder helpers follow.
    private static string OriginalComputeSemanticHash(
        string profile,
        string subject,
        NarrativePublicSubjectKind subjectKind,
        IEnumerable<NarrativePublicEntity> entities,
        IEnumerable<NarrativePublicFact> facts,
        IEnumerable<NarrativePublicEvent> events,
        IEnumerable<string> background,
        IEnumerable<string> relationships,
        IEnumerable<string> memories,
        IEnumerable<string> priorHistory,
        NarrativePublicContextSelection selection,
        NarrativeRequestContext requestContext)
    {
        StringBuilder builder = new(8192);
        AppendScalar(builder, "schemaVersion", SchemaVersion);
        AppendLengthPrefixed(builder, "profileId", profile);
        AppendLengthPrefixed(builder, "subjectId", subject);
        AppendLengthPrefixed(builder, "subjectKind", SubjectKindToken(subjectKind));
        AppendLengthPrefixed(builder, "cultureStyleId", requestContext.CultureStyleId);
        AppendScalar(builder, "requireCharacterFact", requestContext.RequireCharacterFact ? 1 : 0);
        AppendScalar(builder, "requireMotif", requestContext.RequireMotif ? 1 : 0);
        AppendCollection(builder, "entities", entities, (target, value) =>
        {
            AppendLengthPrefixed(target, "entityId", value.EntityId);
            AppendLengthPrefixed(target, "kind", value.KindToken);
            AppendLengthPrefixed(target, "displayName", value.DisplayName);
        });
        AppendCollection(builder, "facts", facts, (target, value) =>
        {
            AppendLengthPrefixed(target, "factId", value.FactId);
            AppendLengthPrefixed(target, "domain", value.Domain);
            AppendLengthPrefixed(target, "originalFactId", value.OriginalFactId);
            AppendLengthPrefixed(target, "sourceSubjectId", value.SourceSubjectId);
            AppendLengthPrefixed(target, "subjectId", value.SubjectId);
            AppendLengthPrefixed(target, "text", value.Text);
            AppendScalar(target, "priority", value.Priority);
            AppendScalar(target, "category", (int)value.Category);
            AppendLengthPrefixed(target, "outcome", value.Outcome);
            AppendNullable(target, "lastDay", value.LastDay);
            AppendNullable(target, "count", value.Count);
            AppendNullable(target, "milestoneCount", value.MilestoneCount);
            AppendLengthPrefixed(target, "totalValueDecimal", value.TotalValueDecimal);
        });
        AppendCollection(builder, "events", events, (target, value) =>
        {
            AppendLengthPrefixed(target, "factId", value.FactId);
            AppendLengthPrefixed(target, "evidenceId", value.EvidenceId);
            AppendLengthPrefixed(target, "actorId", value.ActorId);
            AppendLengthPrefixed(target, "targetId", value.TargetId);
            AppendLengthPrefixed(target, "eventType", value.EventType);
            AppendLengthPrefixed(target, "outcome", value.Outcome);
            AppendNullable(target, "day", value.Day);
            AppendScalar(target, "count", value.Count);
            AppendNullable(target, "generation", value.Generation);
        });
        AppendStrings(builder, "backgroundFactIds", background);
        AppendStrings(builder, "relationshipFactIds", relationships);
        AppendStrings(builder, "memoryFactIds", memories);
        AppendStrings(builder, "priorHistoryFactIds", priorHistory);
        AppendLengthPrefixed(builder, "selectionPolicyId", selection.PolicyId);
        AppendScalar(builder, "availableFactCount", selection.AvailableFactCount);
        AppendScalar(builder, "omittedFactCount", selection.OmittedFactCount);
        AppendCollection(builder, "motifs", requestContext.Motifs, (target, value) =>
        {
            AppendLengthPrefixed(target, "stableId", value.StableId);
            AppendLengthPrefixed(target, "label", value.Label);
            AppendScalar(target, "priority", value.Priority);
        });
        return OriginalComputeSha256Utf8(builder.ToString());
    }

    private static void AppendCollection<T>(
        StringBuilder builder,
        string name,
        IEnumerable<T> source,
        Action<StringBuilder, T> append)
    {
        T[] values = (source ?? Array.Empty<T>()).ToArray();
        AppendScalar(builder, name + ".count", values.Length);
        foreach (T value in values) append(builder, value);
    }

    private static void AppendStrings(
        StringBuilder builder,
        string name,
        IEnumerable<string> values) =>
        AppendCollection(builder, name, values, (target, value) =>
            AppendLengthPrefixed(target, "value", value));

    private static void AppendScalar(StringBuilder builder, string name, int value) =>
        AppendLengthPrefixed(builder, name, value.ToString(CultureInfo.InvariantCulture));

    private static void AppendNullable(StringBuilder builder, string name, int? value)
    {
        AppendScalar(builder, name + ".hasValue", value.HasValue ? 1 : 0);
        if (value.HasValue) AppendScalar(builder, name, value.Value);
    }
}
#endif
