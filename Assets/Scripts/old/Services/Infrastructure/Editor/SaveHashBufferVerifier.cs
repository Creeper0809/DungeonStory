#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

internal static class SaveHashBufferVerifier
{
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

    internal static JObject VerifyActual()
    {
        string path = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SAVE_HASH_INPUT");
        string root = Path.GetFullPath("Artifacts/QA") + Path.DirectorySeparatorChar;
        if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path)
            || !Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Save hash comparison requires an existing absolute QA snapshot path.");
        var snapshot = JsonUtility.FromJson<DungeonGameSaveData>(File.ReadAllText(path));
        var current = DungeonSaveManifest.Capture(snapshot.sections);
        Require(current.snapshotSha256 == snapshot.manifest.snapshotSha256,
            "Buffered hashing changed the stored full104section snapshot seal.");
        var largest = snapshot.sections.OrderByDescending(value => value.payloadJson.Length).First();
        string expected = snapshot.manifest.sections.Single(value => value.sectionId == largest.sectionId).payloadSha256;
        int boundaries = 0;
        foreach (string payload in new[] { null, string.Empty, "{\"text\":\"" + new string('a', 4093) + "한글😀\\n\\\"\"}" })
        {
            var envelope = new DungeonSaveSectionEnvelope { sectionId = "qa:hash:boundary", payloadJson = payload,
                sectionVersion = 7, restorePhase = DungeonSaveRestorePhase.Characters, optional = true };
            Require(CurrentHash(envelope) == LegacyHash(envelope), "Buffered UTF8/metadata boundary differs.");
            boundaries++;
        }
        var invalid = new DungeonSaveSectionEnvelope { sectionId = "qa:hash:invalid", payloadJson = "\ud800" };
        Require(RejectsInvalidUtf16(() => CurrentHash(invalid)) && RejectsInvalidUtf16(() => LegacyHash(invalid)),
            "Buffered hashing changed invalid UTF16 rejection.");
        boundaries++;
        Require(LegacyHash(largest) == expected && CurrentHash(largest) == expected, "Actual largest payload hash differs.");
        var pairs = new List<object>();
        var oldTimes = new List<double>(); var newTimes = new List<double>();
        for (int pair = 0; pair < 3; pair++)
        {
            double oldMs, newMs;
            if ((pair & 1) == 0) { oldMs = Measure(false); newMs = Measure(true); }
            else { newMs = Measure(true); oldMs = Measure(false); }
            oldTimes.Add(oldMs); newTimes.Add(newMs); pairs.Add(new { pair, oldMs, newMs });
        }
        string integrityCases = DungeonSavePayloadIntegrityDebugScenarios.RunAll();
        return JObject.FromObject(new { passed = true, input = path, sections = snapshot.sections.Count,
            storedManifestIdentical = true, boundaries, largestSection = largest.sectionId,
            payloadCharacters = largest.payloadJson.Length, pairs,
            oldMedianMs = oldTimes.OrderBy(value => value).ElementAt(1),
            newMedianMs = newTimes.OrderBy(value => value).ElementAt(1), integrityCases,
            allocationMeasured = false,
            scope = "Prior actual300cohort autosave envelope: full stored manifest exact match; null/empty/UTF8 boundary and invalid UTF16; existing10integrity groups. Three alternating largest-section hashes against the original unbuffered framing kernel; no whole-save/FPS claim." });

        double Measure(bool buffered)
        {
            long started = Stopwatch.GetTimestamp();
            string hash = buffered ? CurrentHash(largest) : LegacyHash(largest);
            double ms = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
            Require(hash == expected, "Timed actual payload hash differs.");
            return ms;
        }
    }

    private static string CurrentHash(DungeonSaveSectionEnvelope value) =>
        DungeonSaveManifest.Capture(new[] { value }).sections[0].payloadSha256;

    private static string LegacyHash(DungeonSaveSectionEnvelope value)
    {
        using SHA256 sha = SHA256.Create();
        using CryptoStream stream = new(Stream.Null, sha, CryptoStreamMode.Write, leaveOpen: true);
        using BinaryWriter writer = new(stream, StrictUtf8, leaveOpen: true);
        writer.Write("dungeon-save-section@1");
        writer.Write(value.sectionId ?? string.Empty);
        writer.Write(value.sectionVersion); writer.Write((int)value.restorePhase); writer.Write(value.optional);
        writer.Write(value.payloadJson != null); writer.Write(value.payloadJson ?? string.Empty);
        writer.Flush(); stream.FlushFinalBlock();
        var result = new StringBuilder(64);
        foreach (byte item in sha.Hash) result.Append(item.ToString("x2", CultureInfo.InvariantCulture));
        return result.ToString();
    }

    private static bool RejectsInvalidUtf16(Func<string> action)
    { try { action(); return false; } catch (EncoderFallbackException) { return true; } }

    private static void Require(bool condition, string detail)
    { if (!condition) throw new InvalidOperationException(detail); }
}
#endif
