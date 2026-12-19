using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;
using DungeonStory.World.Environment;

namespace DungeonStory.World.Persistence
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    [Serializable] public sealed class SavedEnvironmentSource
    {
        public SavedCell cell;
        public string channel;
        public string producerId;
        public float value;
        public int radius;
    }
    [Serializable] public sealed class SavedOutdoorGas
    {
        public string channel;
        public float concentration;

        public static SavedOutdoorGas[] Capture(EnvironmentStepInputs inputs)
        {
            var saved = new SavedOutdoorGas[inputs.OutdoorGases.Count];
            for (int i = 0; i < saved.Length; i++)
            {
                var gas = inputs.OutdoorGases[i];
                saved[i] = new SavedOutdoorGas { channel = gas.Channel, concentration = gas.Concentration };
            }
            return saved;
        }

        public static OutdoorGas[] Restore(SavedOutdoorGas[] saved)
        {
            if (saved == null) return Array.Empty<OutdoorGas>();
            var result = new OutdoorGas[saved.Length];
            for (int i = 0; i < result.Length; i++)
            {
                var gas = saved[i] ?? throw new ArgumentException("Missing outdoor gas record.");
                result[i] = new OutdoorGas(gas.channel, gas.concentration);
            }
            return result;
        }
    }
    [Serializable] public sealed class SavedMover
    {
        public bool hasCell, hasGoal;
        public SavedCell cell, goal;
        public SavedTraversalPolicy policy;
    }
    [Serializable] public sealed class GridSandboxSaveData
    {
        public int version;
        public GridWorldSaveData world;
        public float cellWidth, cellHeight, speed, outdoorTemperature, outdoorLight;
        public SavedEnvironmentSource[] sources;
        public SavedOutdoorGas[] outdoorGases;
        public SavedMover mover;
        public bool hasSelection;
        public SavedCell selection;
        public string gasChannel;
        // Older checkpoints have no preference marker. An explicit empty pin list stays empty.
        public bool hasStockDisplay;
        public string[] stockPins, expandedStockGroups;
    }
    public static class GridSandboxSaveFile
    {
        public const int CurrentVersion = 2;
        private static bool Supports(int version) => version >= 1 && version <= CurrentVersion;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private const int MaxDecodedBytes = 64 * 1024 * 1024;
        private const string SizeLimitError = "Grid save exceeds the 64 MiB decoded format limit.";
        public static void Write(string path, GridSandboxSaveData data)
        {
            if (data == null || data.world == null || !Supports(data.version)) throw new ArgumentException("Invalid sandbox save.");
            WriteJson(path, JsonUtility.ToJson(data));
        }
        internal static void WriteJson(string path, string json, Action<string> verify = null, string backup = null, bool replace = true)
        {
            path = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    using (var zip = new GZipStream(file, System.IO.Compression.CompressionLevel.Fastest, true))
                    using (var writer = new StreamWriter(zip, Utf8))
                    {
                        // UTF-8 needs at most three bytes per UTF-16 code unit.
                        if (json.Length > MaxDecodedBytes / 3 && Utf8.GetByteCount(json) > MaxDecodedBytes)
                            throw new InvalidDataException(SizeLimitError);
                        writer.Write(json);
                    }
                    file.Flush(true);
                }
                verify?.Invoke(temporary);
                if (replace && File.Exists(path)) File.Replace(temporary, path, backup);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        public static GridSandboxSaveData Read(string path) => Decode(ReadJson(path));

        internal static GridSandboxSaveData Decode(string json)
        {
            var data = JsonUtility.FromJson<GridSandboxSaveData>(json);
            if (data == null || data.world == null || !Supports(data.version)) throw new InvalidDataException("Unsupported or missing sandbox save version.");
            return data;
        }

        internal static string ReadJson(string path)
        {
            using (var file = File.OpenRead(path))
            using (var zip = new GZipStream(file, CompressionMode.Decompress))
            using (var memory = new MemoryStream())
            {
                var buffer = new byte[8192]; int count;
                while ((count = zip.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (memory.Length + count > MaxDecodedBytes) throw new InvalidDataException(SizeLimitError);
                    memory.Write(buffer, 0, count);
                }
                // Unity Mono can return the full JSON when the final gzip bytes were never written.
                if (file.Length < 18) throw new InvalidDataException("Incomplete gzip member.");
                file.Position = file.Length - sizeof(uint);
                using var trailer = new BinaryReader(file, Utf8, true);
                if (trailer.ReadUInt32() != memory.Length) throw new InvalidDataException("Grid save has an incomplete gzip trailer.");
                return Utf8.GetString(memory.GetBuffer(), 0, (int)memory.Length);
            }
        }
    }
}
