using System;
using DungeonStory.World.Environment;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Environment Channel")]
    public sealed class EnvironmentChannelSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [Tooltip("Enable to register a gas with the world's diffusion system. Leave clear for an existing input channel.")]
        [SerializeField] private bool registerGas;
        [SerializeField] private string displayName;
        [SerializeField, Range(0, 1)] private float diffusion = .25f;
        [SerializeField, Min(0)] private float airQualityPenalty = 1;
        [SerializeField, Min(0)] private float halfLifeSeconds = GasDefinition.DefaultHalfLifeSeconds;
        [SerializeField] private Color overlay = Color.gray;
        public string Id => WorldContentKey.Require(id, name);
        public bool IsGas => registerGas;
        public GasDefinition CreateGas() => registerGas
            ? new GasDefinition(Id, diffusion, airQualityPenalty, displayName, (Color32)overlay, halfLifeSeconds) : null;
    }
}
