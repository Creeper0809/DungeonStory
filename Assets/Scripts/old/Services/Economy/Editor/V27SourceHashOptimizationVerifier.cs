#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

public static class V27SourceHashOptimizationVerifier
{
    private static readonly UTF8Encoding Strict = new(false, true);
    private static int comparisons;
    private static int matchedFailures;

    public static string Verify()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        CultureInfo originalUiCulture = CultureInfo.CurrentUICulture;
        comparisons = 0; matchedFailures = 0;
        try
        {
            VerifyCorpus();
            V27CurrentSourceEvidenceSnapshot snapshot = V27CurrentSourceEvidenceDigest.Capture();
            return JsonUtility.ToJson(new Report { result = "PASS", comparisons = comparisons,
                matchedFailures = matchedFailures, sourceDigest = snapshot.Digest,
                pathDigest = snapshot.PathListDigest, sourceCount = snapshot.InputCount,
                allocationMeasured = false,
                scope = "Strict UTF8/BOM/newline/chunk boundaries and framework exception positions; original input and cross-file reset. Full source digest is independently checked by the batch caller." }, true);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    [Serializable]
    private sealed class Report
    {
        public string result;
        public int comparisons, matchedFailures, sourceCount;
        public string sourceDigest, pathDigest, scope;
        public bool allocationMeasured;
    }

    private static string Hex(byte[] value)
        => BitConverter.ToString(value).Replace("-", string.Empty).ToLowerInvariant();
    private static string RawHash(byte[] value)
    {
        using SHA256 hash = SHA256.Create();
        return Hex(hash.ComputeHash(value));
    }
    private static bool Equal(Outcome left, Outcome right)
        => left.Digest == right.Digest && left.Failure == right.Failure
            && left.Message == right.Message && left.Index == right.Index && left.Bytes == right.Bytes;
    private static string Describe(Outcome value)
        => value.Digest + "|" + value.Failure + "|" + value.Message + "|" + value.Index + "|" + value.Bytes;

    private sealed class Outcome
    {
        public string Digest { get; set; }
        public string Failure { get; set; }
        public string Message { get; set; }
        public int Index { get; set; }
        public string Bytes { get; set; }
    }

    private static Outcome Observe(Func<string> action)
    {
        try { return new Outcome { Digest = action() }; }
        catch (Exception error)
        {
            var decoding = error as DecoderFallbackException;
            return new Outcome { Failure = error.GetType().FullName, Message = error.Message,
                Index = decoding?.Index ?? -1, Bytes = decoding == null ? null : Hex(decoding.BytesUnknown) };
        }
    }

    private static Outcome Expected(byte[] raw) => Observe(() =>
    {
        int start = raw.Length >= 3 && raw[0] == 0xef && raw[1] == 0xbb && raw[2] == 0xbf ? 3 : 0;
        string source = Strict.GetString(raw, start, raw.Length - start).Replace("\r\n", "\n").Replace('\r', '\n');
        using SHA256 hash = SHA256.Create();
        return Hex(hash.ComputeHash(Strict.GetBytes(source)));
    });

    private sealed class ShortReadStream : MemoryStream
    {
        private readonly int maximum;
        internal ShortReadStream(byte[] bytes, int maximum) : base(bytes, false) => this.maximum = maximum;
        public override int Read(byte[] buffer, int offset, int count)
            => base.Read(buffer, offset, Math.Min(count, maximum));
    }

    private static void Compare(byte[] raw, int block, int shortRead)
    {
        Outcome expected = Expected(raw);
        string original = RawHash(raw);
        Outcome actual = Observe(() =>
        {
            using var stream = new ShortReadStream(raw, shortRead);
            using SHA256 hash = SHA256.Create();
            new SourceHashStreamAppender(block).Append(hash, stream);
            hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return Hex(hash.Hash);
        });
        if (!Equal(expected, actual))
            throw new InvalidOperationException("Mismatch block=" + block + " shortRead=" + shortRead
                + " input=" + Hex(raw.Take(64).ToArray()) + " expected=" + Describe(expected)
                + " actual=" + Describe(actual));
        if (original != RawHash(raw)) throw new InvalidOperationException("Input mutated");
        comparisons++; if (expected.Failure != null) matchedFailures++;
    }

    private static void VerifyCorpus()
    {
        int[] blocks = { 1, 2, 3, 4, 7, 15, 16, 17, 31, 63, 127, 255, 4095, 4096, 4097, 16384 };
        var corpus = new List<byte[]>();
        foreach (string value in new[] { "", "abc", "a\r\nb\rc\n", "\r", "\n", "\r\r\n", "\ufeffA", "한글😀e\u0301\0\r\n尾" })
        {
            byte[] bytes = Strict.GetBytes(value);
            corpus.Add(bytes); corpus.Add(new byte[] { 0xef, 0xbb, 0xbf }.Concat(bytes).ToArray());
        }
        byte[][] invalid = { new byte[] { 0x80 }, new byte[] { 0xff }, new byte[] { 0xc2 },
            new byte[] { 0xef, 0xbb }, new byte[] { 0xc0, 0xaf }, new byte[] { 0xed, 0xa0, 0x80 },
            new byte[] { 0xf0, 0x9f, 0x98 }, new byte[] { 0xf4, 0x90, 0x80, 0x80 },
            new byte[] { 0xff, 0xfe, 0x41, 0x00 }, new byte[] { 0xef, 0xbb, 0xbf, 0xff } };
        foreach (byte[] bad in invalid)
            foreach (int prefix in new[] { 0, 1, 2, 3, 7, 16, 31, 127 })
                corpus.Add(Enumerable.Repeat((byte)'a', prefix).Concat(bad).ToArray());
        System.Random random = new(7123);
        for (int sample = 0; sample < 96; sample++)
        {
            var text = new StringBuilder();
            for (int index = 0; index < 60; index++)
            {
                int choice = random.Next(8);
                text.Append(choice == 0 ? "\r" : choice == 1 ? "\n" : choice == 2 ? "\r\n"
                    : char.ConvertFromUtf32(choice == 3 ? random.Next(0x10000, 0x10ffff)
                        : random.Next(0x20, 0xd7ff)));
            }
            corpus.Add(Strict.GetBytes(text.ToString()));
        }
        for (int sample = 0; sample < 64; sample++)
        {
            byte[] raw = new byte[random.Next(1, 128)]; random.NextBytes(raw); corpus.Add(raw);
        }
        foreach (string culture in new[] { "en-US", "ko-KR", "tr-TR", "fr-FR" })
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            foreach (byte[] raw in corpus)
                foreach (int block in blocks)
                    Compare(raw, block, block % 3 + 1);
        }
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        foreach (int boundary in new[] { 4096, 16384 })
            foreach (int delta in new[] { -3, -1, 0, 1, 3 })
                foreach (byte[] tail in new[] {
                    Strict.GetBytes("😀" + new string('z', boundary) + "\r\n한글"),
                    new byte[] { 0xf0, 0x9f, 0x98 }, Strict.GetBytes("\r\n尾\r") })
                {
                    byte[] raw = Enumerable.Repeat((byte)'x', boundary + delta).Concat(tail).ToArray();
                    foreach (int block in new[] { 4096, 16384 })
                    {
                        Compare(raw, block, int.MaxValue);
                        Compare(new byte[] { 0xef, 0xbb, 0xbf }.Concat(raw).ToArray(), block, int.MaxValue);
                    }
                }
        // A failed/CR-ended previous file cannot contaminate the next source.
        var reused = new SourceHashStreamAppender(1);
        foreach (byte[] raw in new[] { Strict.GetBytes("tail\r"), new byte[] { 0xc2 }, Strict.GetBytes("\n한글😀") })
        {
            Outcome expected = Expected(raw);
            Outcome actual = Observe(() => {
                using var stream = new ShortReadStream(raw, 1); using SHA256 hash = SHA256.Create();
                reused.Append(hash, stream); hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0); return Hex(hash.Hash); });
            if (!Equal(expected, actual)) throw new Exception("Reuse mismatch");
            comparisons++; if (expected.Failure != null) matchedFailures++;
        }
    }

}
#endif
