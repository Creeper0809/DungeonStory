using System;
using System.Collections.Generic;
using DungeonStory.World.Runtime;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Characters/Monster adornment")]
    public sealed class MonsterAdornmentSO : ScriptableObject
    {
        [Serializable]
        public struct Stroke
        {
            [Tooltip("Body-space coordinates in cells, measured from the torso.")] public Vector2 start, end;
            [Min(.001f)] public float width;
            public bool mirror, useBodyColor;
            public Color32 color;
        }

        [SerializeField] private Stroke[] strokes = Array.Empty<Stroke>();

        internal void AppendTo(List<KinShape> parts, Color32 bodyColor)
        {
            if (strokes.Length == 0) throw new ArgumentException("Empty monster adornment: " + name);
            Append(strokes, parts, bodyColor, name);
        }

        internal static void Append(Stroke[] strokes, List<KinShape> parts, Color32 bodyColor, string source)
        {
            for (int i = 0; i < strokes.Length; i++)
            {
                var s = strokes[i];
                if (!float.IsFinite(s.start.x) || !float.IsFinite(s.start.y) || !float.IsFinite(s.end.x) ||
                    !float.IsFinite(s.end.y) || s.start == s.end || !float.IsFinite(s.width) || s.width <= 0)
                    throw new ArgumentException($"Invalid stroke {i + 1} on monster adornment {source}.");
                var color = s.useBodyColor ? bodyColor : s.color;
                parts.Add(new KinShape(s.start, s.end, s.width, color));
                if (s.mirror && (s.start.x != 0 || s.end.x != 0))
                    parts.Add(new KinShape(new Vector2(-s.start.x, s.start.y), new Vector2(-s.end.x, s.end.y), s.width, color));
            }
        }
    }
}
