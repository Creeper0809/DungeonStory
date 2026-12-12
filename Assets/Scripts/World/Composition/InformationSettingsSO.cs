using System;
using System.Collections.Generic;
using DungeonStory.World.Intelligence;
using DungeonStory.World.Runtime;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Information Settings")]
    public sealed class InformationSettingsSO : ScriptableObject
    {
        [SerializeField] private InformationMethodSO[] methods = Array.Empty<InformationMethodSO>();
        [SerializeField] private InformationProfileSO[] profiles = Array.Empty<InformationProfileSO>();
        [SerializeField, Min(0)] private int initialRadius = 1;
        [SerializeField, Min(.1f)] private float sightingMemorySeconds = 30;
        internal double SightingMemorySeconds => sightingMemorySeconds > 0 && float.IsFinite(sightingMemorySeconds)
            ? sightingMemorySeconds : throw new ArgumentException("Invalid party sighting lifetime on " + name);
        [SerializeField] private WorldSiteSO[] startingSites = Array.Empty<WorldSiteSO>();
        internal string[] StartingSites => Array.ConvertAll(startingSites, site => site ? site.Id : throw new ArgumentException("Missing starting map clue."));
        internal void Compile(out InformationMethod[] methodValues, out InformationContactProfile[] profileValues, out int radius)
        {
            if (methods == null || profiles == null || initialRadius < 0) throw new ArgumentException("Invalid information settings: " + name);
            methodValues = new InformationMethod[methods.Length]; profileValues = new InformationContactProfile[profiles.Length];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < methods.Length; i++)
            {
                if (methods[i] == null) throw new ArgumentException("Missing information method on " + name);
                methodValues[i] = methods[i].Compile();
                if (!ids.Add(methodValues[i].Id)) throw new ArgumentException("Repeated information method on " + name);
            }
            ids.Clear();
            for (int i = 0; i < profiles.Length; i++)
            {
                if (profiles[i] == null) throw new ArgumentException("Missing information profile on " + name);
                profileValues[i] = profiles[i].Compile();
                if (!ids.Add(profileValues[i].Channel + ":" + profileValues[i].Key)) throw new ArgumentException("Repeated information contact on " + name);
            }
            radius = initialRadius;
        }
    }
}
