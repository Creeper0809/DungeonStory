using System;
using System.Collections.Generic;
namespace DungeonStory.World.Spatial
{
    public enum DoorAdmissionMode { Everyone, Residents, SelectedResidents, Nobody }
    public sealed class DoorAdmission : IEquatable<DoorAdmission>
    {
        public static DoorAdmission Everyone { get; } = new(DoorAdmissionMode.Everyone);
        public DoorAdmissionMode Mode { get; }
        public IReadOnlyList<string> ResidentIds { get; }
        private readonly string[] ids;
        public DoorAdmission(DoorAdmissionMode mode, IReadOnlyList<string> residentIds = null)
        {
            if (!Enum.IsDefined(typeof(DoorAdmissionMode), mode)) throw new ArgumentOutOfRangeException(nameof(mode));
            if (mode != DoorAdmissionMode.SelectedResidents && residentIds?.Count > 0)
                throw new ArgumentException("Only selected-resident admission accepts a list.");
            Mode = mode;
            ids = new string[residentIds?.Count ?? 0];
            for (int i = 0; i < ids.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(residentIds[i])) throw new ArgumentException("Missing resident ID.");
                ids[i] = residentIds[i];
            }
            Array.Sort(ids, StringComparer.Ordinal);
            for (int i = 1; i < ids.Length; i++)
                if (ids[i] == ids[i-1]) throw new ArgumentException("Duplicate resident ID.");
            ResidentIds = Array.AsReadOnly(ids);
        }
        public bool Allows(string residentId) => Mode == DoorAdmissionMode.Everyone ||
            !string.IsNullOrEmpty(residentId) && (Mode == DoorAdmissionMode.Residents ||
            Mode == DoorAdmissionMode.SelectedResidents && Array.BinarySearch(ids, residentId, StringComparer.Ordinal) >= 0);
        public bool Equals(DoorAdmission other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other == null || Mode != other.Mode || ids.Length != other.ids.Length) return false;
            for (int i = 0; i < ids.Length; i++) if (ids[i] != other.ids[i]) return false;
            return true;
        }
        public override bool Equals(object obj) => obj is DoorAdmission other && Equals(other);
        public override int GetHashCode() { int hash = (int)Mode; foreach (var id in ids) hash = unchecked(hash*397 ^ StringComparer.Ordinal.GetHashCode(id)); return hash; }
    }
}
