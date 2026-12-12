using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Body Aging")]
    public sealed class BodyAgingSO : ScriptableObject
    {
        [Serializable] private struct Modifier
        {
            public BodyCapacitySO capacity;
            [Range(0, 1)] public double factor;
        }

        [Serializable] private struct Stage
        {
            [Min(0)] public double fromYears;
            public string label;
            [Tooltip("이 나이에 혼자 할 수 없는 행동. 비워 두면 모든 행동을 허용합니다.")]
            public ResidentAutonomy restrictedActions;
            public Modifier[] modifiers;
        }

        [SerializeField, Min(0)] private double startingYears = 18;
        [SerializeField, Min(.01f)] private double secondsPerYear = 21600;
        [SerializeField] private Stage[] stages = Array.Empty<Stage>();

        internal BodyAgingRule Compile(Dictionary<BodyCapacitySO, int> capacities)
        {
            if (stages == null) throw new ArgumentException("Missing age stages on " + name);
            var ages = new double[stages.Length];
            var labels = new string[stages.Length];
            var factors = new double[stages.Length][];
            var autonomy = new ResidentAutonomy[stages.Length];
            for (int i = 0; i < stages.Length; i++)
            {
                var stage = stages[i];
                ages[i] = stage.fromYears;
                labels[i] = stage.label;
                // Unity's flags field may serialize Everything as -1.
                if ((int)stage.restrictedActions != -1 && (stage.restrictedActions & ~ResidentAutonomy.All) != 0)
                    throw new ArgumentException($"Unknown restricted actions on {name}/{stage.label}.");
                autonomy[i] = ResidentAutonomy.All & ~stage.restrictedActions;
                factors[i] = new double[capacities.Count];
                Array.Fill(factors[i], 1d);
                var used = new HashSet<int>();
                if (stage.modifiers == null) throw new ArgumentException("Missing capacity modifier list on " + name);
                foreach (var modifier in stage.modifiers)
                {
                    if (!modifier.capacity || !capacities.TryGetValue(modifier.capacity, out int column) || !used.Add(column))
                        throw new ArgumentException($"Foreign or repeated capacity on {name}/{stage.label}.");
                    factors[i][column] = modifier.factor;
                }
            }
            return new BodyAgingRule(startingYears, secondsPerYear, ages, labels, factors, autonomy);
        }
    }
}
