using System;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Construction/Boundary Physics")]
    public sealed class BoundaryPhysicsSO : ScriptableObject
    {
        [Serializable] private struct Transmission
        {
            [SerializeField] private bool separatesRooms, transmitsAir, transmitsLiquid;
            [SerializeField, Min(0)] private double heatConductance;
            [SerializeField, Range(0, 1)] private float lightTransmission;

            internal Transmission(bool rooms, bool air, bool liquid, double heat, float light)
            { separatesRooms = rooms; transmitsAir = air; transmitsLiquid = liquid; heatConductance = heat; lightTransmission = light; }

            internal BoundaryTransmission Compile() => new(separatesRooms, transmitsAir, transmitsLiquid,
                heatConductance, lightTransmission);
        }

        [SerializeField] private Transmission closed = new(true, false, false, .01, 0);
        [SerializeField] private Transmission open = new(true, false, false, .01, 0);
        [SerializeField, Min(0)] private int doorOpeningHeight = 2;

        public BoundaryProfile Compile(string id, BoundaryKind kind, bool connectsServices = false, BoundaryAxis? axis = null) =>
            new(WorldContentKey.Require(id, name), kind, kind == BoundaryKind.ClosedDoor ? doorOpeningHeight : 0,
                closed.Compile(), open.Compile(), connectsServices, axis);
    }
}
