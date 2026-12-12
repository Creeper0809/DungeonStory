using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Sandbox Settings")]
    public sealed class SandboxSettingsSO : ScriptableObject
    {
        [Serializable] private struct SourcePreset
        {
            public string tool;
            public string channel;
            public float rate;
        }
        [SerializeField] private string saveDirectory;
        [SerializeField] private string saveFileName;
        [SerializeField] private SourcePreset[] sourcePresets = Array.Empty<SourcePreset>();
        internal string SavePath => ResolveSavePath(saveDirectory, saveFileName);

        internal static string ResolveSavePath(string directory, string fileName)
        {
            if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(fileName) ||
                Path.IsPathRooted(directory) || Path.IsPathRooted(fileName) ||
                fileName != Path.GetFileName(fileName) || fileName.IndexOfAny(new[] { '/', '\\' }) >= 0 ||
                fileName == "." || fileName == "..")
                throw new InvalidOperationException("Save slot requires a relative directory and file name.");
            string root = Path.GetFullPath(Application.persistentDataPath) + Path.DirectorySeparatorChar;
            string folder = Path.GetFullPath(Path.Combine(root, directory));
            string path = Path.GetFullPath(Path.Combine(folder, fileName));
            if (!folder.StartsWith(root, StringComparison.OrdinalIgnoreCase) ||
                !path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Save slot must remain below persistentDataPath.");
            return path;
        }

        internal void Validate(Func<string, bool> hasTool, Func<string, bool> hasChannel)
        {
            _ = SavePath;
            if (sourcePresets == null || sourcePresets.Length == 0)
                throw new InvalidOperationException("Sandbox settings require source presets: " + name);
            var tools = new HashSet<string>(StringComparer.Ordinal);
            foreach (var preset in sourcePresets)
                if (string.IsNullOrWhiteSpace(preset.tool) || string.IsNullOrWhiteSpace(preset.channel) ||
                    !float.IsFinite(preset.rate) || !tools.Add(preset.tool) ||
                    !hasTool(preset.tool) || !hasChannel(preset.channel))
                    throw new InvalidOperationException("Missing, duplicate or invalid sandbox source preset: " + name);
        }

        internal bool TryGetPreset(string tool, out (string channel, float rate) value)
        {
            foreach (var preset in sourcePresets)
                if (preset.tool == tool) { value = (preset.channel, preset.rate); return true; }
            value = default;
            return false;
        }
    }
}
