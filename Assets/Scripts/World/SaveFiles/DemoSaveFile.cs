using System;
using System.IO;
using UnityEngine;

namespace DungeonStory.World.Persistence
{
    // Only the new slot is writable. A frozen first day travels with its current checkpoint.
    public sealed class DemoSaveFile
    {
        [Serializable]
        private sealed class Package
        {
            public int version;
            public string initial, current;
            public bool hasInitial;
        }

        public string Original { get; }
        public string Current { get; }
        public string Backup => Current + ".bak";

        public DemoSaveFile(string original)
        {
            Original = Path.GetFullPath(original);
            Current = Original + ".run";
        }

        public static string Freeze(GridSandboxSaveData data)
        {
            if (data?.world == null || data.version != GridSandboxSaveFile.CurrentVersion)
                throw new InvalidDataException("저장할 던전 정보가 올바르지 않습니다.");
            return JsonUtility.ToJson(data);
        }

        public static GridSandboxSaveData Thaw(string initial) => GridSandboxSaveFile.Decode(initial);

        public GridSandboxSaveData Read(string path, out string initial)
        {
            initial = null;
            if (path == Original) return GridSandboxSaveFile.Read(path);
            if (path != Current && path != Backup) throw new ArgumentException("알 수 없는 데모 저장 위치입니다.");
            return Unpack(path, out initial);
        }

        private static GridSandboxSaveData Unpack(string path, out string initial)
        {
            var package = JsonUtility.FromJson<Package>(GridSandboxSaveFile.ReadJson(path));
            if (package == null || package.version != 1 || string.IsNullOrEmpty(package.current) ||
                package.hasInitial != !string.IsNullOrEmpty(package.initial))
                throw new InvalidDataException("데모 저장 형식이나 시작 기록을 확인할 수 없습니다.");
            initial = package.hasInitial ? package.initial : null;
            return GridSandboxSaveFile.Decode(package.current);
        }

        public void Save(GridSandboxSaveData data, string initial, bool replace, Action<GridSandboxSaveData, string> validate)
        {
            if (validate == null) throw new ArgumentNullException(nameof(validate));
            if (replace)
            {
                // A damaged source must never displace a good backup.
                var previous = Unpack(Current, out string oldStart);
                validate(previous, oldStart);
            }
            Write(data, initial, replace, Backup, validate);
        }

        // Explicit recovery keeps even an unreadable slot intact, without rotating it onto a valid backup.
        public string SavePreservingUnreadable(GridSandboxSaveData data, string initial, Action<GridSandboxSaveData, string> validate)
        {
            if (validate == null) throw new ArgumentNullException(nameof(validate));
            if (!File.Exists(Current)) throw new FileNotFoundException("보관할 데모 저장을 찾을 수 없습니다.");
            var archive = Current + "." + Guid.NewGuid().ToString("N") + ".preserved";
            Write(data, initial, true, archive, validate);
            return archive;
        }

        private void Write(GridSandboxSaveData data, string initial, bool replace, string backup, Action<GridSandboxSaveData, string> validate)
        {
            var package = new Package { version = 1, current = Freeze(data), initial = initial, hasInitial = initial != null };
            GridSandboxSaveFile.WriteJson(Current, JsonUtility.ToJson(package), temporary =>
            {
                var written = Unpack(temporary, out string start);
                validate(written, start);
            }, backup, replace);
        }
    }
}
