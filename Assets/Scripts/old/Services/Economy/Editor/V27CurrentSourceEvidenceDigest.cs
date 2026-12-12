#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using DungeonStory.Balance;
using UnityEngine;

/// <summary>
/// Deterministic freshness authority for long-running PlayMode evidence.
/// The digest covers every C# source file so a report cannot silently survive
/// a gameplay, save, verifier, or test-contract edit.
/// </summary>
public static class V27CurrentSourceEvidenceDigest
{
    public const string GameplayScenePath = "Assets/Scenes/GameplayScene.unity";
    // Reviewed gameplay scene. Rebinding this pin requires fresh execution evidence;
    // each long-running producer also checks its captured identity at completion.
    public const string OfficialGameplaySceneSha256 =
        "a0fc27f149e57bbf6deba481e170c75f707b9c187baf4bf535a11d43df47c73e";

    public static string ComputeAllScriptsDigest()
        => Capture().Digest;

    public static V27CurrentSourceEvidenceSnapshot Capture()
    {
        string root = ProjectRoot();
        SourceInput[] inputs = EnumerateInputs(root);
        if (inputs.Length == 0)
            throw new InvalidOperationException(
                "Current-source evidence input set is empty.");

        using SHA256 sha = SHA256.Create();
        using SHA256 pathSha = SHA256.Create();
        var writer = new SourceHashStreamAppender();
        byte[] separator = { 0x0a };
        foreach (SourceInput input in inputs)
        {
            sha.TransformBlock(input.Utf8Path, 0, input.Utf8Path.Length, null, 0);
            sha.TransformBlock(separator, 0, 1, null, 0);
            using (FileStream stream = File.OpenRead(input.Absolute))
                writer.Append(sha, stream);
            sha.TransformBlock(separator, 0, 1, null, 0);
            pathSha.TransformBlock(input.Utf8Path, 0, input.Utf8Path.Length, null, 0);
            pathSha.TransformBlock(separator, 0, 1, null, 0);
        }
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        pathSha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return new V27CurrentSourceEvidenceSnapshot(
            Hex(sha.Hash),
            inputs.Length,
            Hex(pathSha.Hash));
    }

    public static string ComputeGameplaySceneDigest()
    {
        string absolute = Path.Combine(
            ProjectRoot(),
            GameplayScenePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(absolute))
            throw new InvalidOperationException(
                "Gameplay scene evidence authority is missing: "
                + GameplayScenePath);
        using SHA256 sha = SHA256.Create();
        using FileStream stream = File.OpenRead(absolute);
        return Hex(sha.ComputeHash(stream));
    }

    public static string ComputeSourceFileDigest(string projectRelativePath)
    {
        string canonical = BalanceCanonicalText.ProjectRelativePath(projectRelativePath);
        if (Path.GetExtension(canonical) != ".cs")
            throw new ArgumentException("Expected a C# source authority.", nameof(projectRelativePath));
        string absolute = Path.Combine(ProjectRoot(), canonical.Replace('/', Path.DirectorySeparatorChar));
        using SHA256 sha = SHA256.Create();
        return Hex(sha.ComputeHash(StrictUtf8.GetBytes(ReadCanonicalSourceText(absolute))));
    }

    private static string ReadCanonicalSourceText(string absolute)
    {
        byte[] raw = File.ReadAllBytes(absolute);
        int offset = HasUtf8Bom(raw) ? 3 : 0;
        return StrictUtf8.GetString(raw, offset, raw.Length - offset)
            .Replace("\r\n", "\n")
            .Replace('\r', '\n');
    }

    private static string ProjectRoot() =>
        Directory.GetParent(Application.dataPath)?.FullName
        ?? throw new InvalidOperationException("Project root is unavailable.");

    private static readonly UTF8Encoding StrictUtf8 =
        new(false, true);

    private static SourceInput[] EnumerateInputs(string root)
    {
        var inputs = new List<SourceInput>();
        var canonical = new HashSet<string>(StringComparer.Ordinal);
        foreach (string relativeRoot in new[] { "Assets", "Packages" })
        {
            string absoluteRoot = Path.Combine(root, relativeRoot);
            if (!Directory.Exists(absoluteRoot))
                throw new InvalidOperationException(
                    "Current-source evidence root is missing: " + relativeRoot);

            foreach (string absolute in EnumerateFilesWithoutReparsePoints(
                         absoluteRoot, root))
            {
                string relative = CanonicalPath(
                    Path.GetRelativePath(root, absolute));
                if (!IsIncluded(relative))
                    continue;
                if (!canonical.Add(relative))
                    throw new InvalidOperationException(
                        "Duplicate canonical current-source path: " + relative);
                inputs.Add(new SourceInput(absolute, relative));
            }
        }

        inputs.Sort(SourceInput.CompareByUtf8Path);
        return inputs.ToArray();
    }

    private static IEnumerable<string> EnumerateFilesWithoutReparsePoints(
        string absoluteRoot,
        string root)
    {
        var pending = new Stack<string>();
        pending.Push(absoluteRoot);
        while (pending.Count != 0)
        {
            string current = pending.Pop();
            foreach (string directory in Directory.EnumerateDirectories(current))
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException(
                        "Reparse directory is forbidden in current-source evidence: "
                        + CanonicalPath(Path.GetRelativePath(root, directory)));
                pending.Push(directory);
            }

            foreach (string file in Directory.EnumerateFiles(current))
            {
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException(
                        "Reparse file is forbidden in current-source evidence: "
                        + CanonicalPath(Path.GetRelativePath(root, file)));
                yield return file;
            }
        }
    }

    private static bool IsIncluded(string relative)
    {
        string extension = Path.GetExtension(relative);
        bool supportedIgnoringCase =
            string.Equals(extension, ".cs", StringComparison.OrdinalIgnoreCase)
            || string.Equals(extension, ".asmdef", StringComparison.OrdinalIgnoreCase)
            || string.Equals(extension, ".asmref", StringComparison.OrdinalIgnoreCase)
            || string.Equals(extension, ".rsp", StringComparison.OrdinalIgnoreCase);
        bool supportedCanonical = extension == ".cs"
            || extension == ".asmdef"
            || extension == ".asmref"
            || extension == ".rsp";
        if (supportedIgnoringCase && !supportedCanonical)
            throw new InvalidOperationException(
                "Non-canonical current-source extension: " + relative);

        return supportedCanonical
            || relative == "Packages/manifest.json"
            || relative == "Packages/packages-lock.json";
    }

    private static bool HasUtf8Bom(byte[] bytes) =>
        bytes.Length >= 3
        && bytes[0] == 0xef
        && bytes[1] == 0xbb
        && bytes[2] == 0xbf;

    private static string CanonicalPath(string value) =>
        (value ?? string.Empty)
        .Replace('\\', '/')
        .Normalize(NormalizationForm.FormC);

    private static string Hex(byte[] bytes)
    {
        const string alphabet = "0123456789abcdef";
        char[] result = new char[bytes.Length * 2];
        for (int index = 0; index < bytes.Length; index++)
        {
            result[index * 2] = alphabet[bytes[index] >> 4];
            result[index * 2 + 1] = alphabet[bytes[index] & 0x0f];
        }
        return new string(result);
    }

    private sealed class SourceInput
    {
        public SourceInput(string absolute, string relative)
        {
            Absolute = absolute;
            Relative = relative;
            Utf8Path = StrictUtf8.GetBytes(relative);
        }

        public string Absolute { get; }
        public string Relative { get; }
        public byte[] Utf8Path { get; }

        public static int CompareByUtf8Path(SourceInput left, SourceInput right)
        {
            int shared = Math.Min(left.Utf8Path.Length, right.Utf8Path.Length);
            for (int index = 0; index < shared; index++)
            {
                int comparison = left.Utf8Path[index].CompareTo(right.Utf8Path[index]);
                if (comparison != 0)
                    return comparison;
            }

            return left.Utf8Path.Length.CompareTo(right.Utf8Path.Length);
        }
    }
}

internal sealed class SourceHashStreamAppender
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly byte[] bytes;
    private readonly char[] validationChars;
    private readonly int readSize;
    private readonly Decoder decoder;

    internal SourceHashStreamAppender(int bufferSize = 16384)
    {
        if (bufferSize <= 0) throw new ArgumentOutOfRangeException(nameof(bufferSize));
        readSize = bufferSize;
        bytes = new byte[Math.Max(3, bufferSize)];
        validationChars = new char[bytes.Length + 1];
        decoder = StrictUtf8.GetDecoder();
    }

    internal void Append(HashAlgorithm hash, Stream stream)
    {
        if (hash == null) throw new ArgumentNullException(nameof(hash));
        if (stream == null) throw new ArgumentNullException(nameof(stream));
        if (!stream.CanSeek) throw new ArgumentException("Source hashing requires a seekable stream.", nameof(stream));
        long sourceStart = stream.Position;
        try
        {
            AppendSource(hash, stream);
        }
        catch (DecoderFallbackException)
        {
            // Mono's GetString and incremental GetChars report different error
            // positions. Invalid input alone is reread with the original API;
            // it still fails, with the framework's original diagnostic.
            stream.Position = sourceStart;
            byte[] raw = new byte[checked((int)(stream.Length - sourceStart))];
            int length = 0;
            while (length < raw.Length)
            {
                int count = stream.Read(raw, length, raw.Length - length);
                if (count == 0) break;
                length += count;
            }
            int start = length >= 3 && raw[0] == 0xef && raw[1] == 0xbb && raw[2] == 0xbf ? 3 : 0;
            StrictUtf8.GetString(raw, start, length - start);
            throw; // A changed source must never turn a decoding failure into success.
        }
    }

    private void AppendSource(HashAlgorithm hash, Stream stream)
    {
        decoder.Reset();
        bool previousCarriageReturn = false;
        int prefixCount = 0;
        while (prefixCount < 3)
        {
            int count = stream.Read(bytes, prefixCount, bytes.Length - prefixCount);
            if (count == 0) break;
            prefixCount += count;
        }
        bool hasBom = prefixCount >= 3 && bytes[0] == 0xef
            && bytes[1] == 0xbb && bytes[2] == 0xbf;
        if (hasBom)
        {
            Buffer.BlockCopy(bytes, 3, bytes, 0, prefixCount - 3);
            prefixCount -= 3;
        }
        if (prefixCount != 0)
        {
            AppendBlock(hash, prefixCount, ref previousCarriageReturn);
        }
        int read;
        while ((read = stream.Read(bytes, 0, readSize)) != 0)
        {
            AppendBlock(hash, read, ref previousCarriageReturn);
        }
        decoder.GetChars(Array.Empty<byte>(), 0, 0, validationChars, 0, true);
    }

    private void AppendBlock(HashAlgorithm hash, int count,
        ref bool previousCarriageReturn)
    {
        decoder.GetChars(bytes, 0, count, validationChars, 0, false);
        int start = previousCarriageReturn && bytes[0] == 0x0a ? 1 : 0;
        previousCarriageReturn = false;
        if (start == count) return;
        int carriageReturn = Array.IndexOf(bytes, (byte)0x0d, start, count - start);
        if (carriageReturn < 0)
        {
            hash.TransformBlock(bytes, start, count - start, null, 0);
            return;
        }
        int written = start;
        int cursor = start;
        while (carriageReturn >= 0)
        {
            int unchanged = carriageReturn - cursor;
            if (unchanged != 0 && written != cursor)
                Buffer.BlockCopy(bytes, cursor, bytes, written, unchanged);
            written += unchanged;
            bytes[written++] = 0x0a;
            cursor = carriageReturn + 1;
            previousCarriageReturn = cursor == count;
            if (cursor < count && bytes[cursor] == 0x0a) cursor++;
            carriageReturn = cursor == count ? -1
                : Array.IndexOf(bytes, (byte)0x0d, cursor, count - cursor);
        }
        int tail = count - cursor;
        if (tail != 0 && written != cursor)
            Buffer.BlockCopy(bytes, cursor, bytes, written, tail);
        written += tail;
        hash.TransformBlock(bytes, start, written - start, null, 0);
    }

}

public readonly struct V27CurrentSourceEvidenceSnapshot
{
    public V27CurrentSourceEvidenceSnapshot(
        string digest,
        int inputCount,
        string pathListDigest)
    {
        Digest = digest ?? throw new ArgumentNullException(nameof(digest));
        InputCount = inputCount > 0
            ? inputCount
            : throw new ArgumentOutOfRangeException(nameof(inputCount));
        PathListDigest = pathListDigest
            ?? throw new ArgumentNullException(nameof(pathListDigest));
    }

    public string Digest { get; }
    public int InputCount { get; }
    public string PathListDigest { get; }
}
#endif
