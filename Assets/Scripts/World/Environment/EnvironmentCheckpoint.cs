using System;
using UnityEngine;

namespace DungeonStory.World.Environment
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    // Modules persist settled gameplay values, not simulation work buffers.
    public interface IEnvironmentCheckpoint
    {
        string CaptureCheckpoint();
        void RestoreCheckpoint(string payload);
    }
    [Serializable] public sealed class EnvironmentCheckpoint
    {
        public string id;
        public string payload;
    }
    internal static class CheckpointValues
    {
        internal static void Require(bool condition, string detail)
        { if (!condition) throw new ArgumentException(detail); }
        internal static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        internal static T Read<T>(string payload) where T : class
        {
            Require(!string.IsNullOrWhiteSpace(payload), "Missing environment checkpoint.");
            T result = JsonUtility.FromJson<T>(payload);
            Require(result != null, "Missing environment checkpoint."); return result;
        }
    }
}
