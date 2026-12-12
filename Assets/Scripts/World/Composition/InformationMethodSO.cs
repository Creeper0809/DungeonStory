using DungeonStory.World.Intelligence;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Information Method")]
    public sealed class InformationMethodSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField] private InformationChannel channel;
        [SerializeField, Min(0)] private double requiredWork;
        [SerializeField, Min(0)] private int price;
        [SerializeField, Min(0)] private int revealRadius;
        [SerializeField, Min(0)] private double forecastError;
        [SerializeField, Min(0)] private double lifetime = 120;
        [SerializeField, Min(0)] private double minimumFavor;
        internal InformationMethod Compile() => new(WorldContentKey.Require(id, name), label, channel,
            requiredWork, price, revealRadius, forecastError, lifetime, minimumFavor);
    }
}
