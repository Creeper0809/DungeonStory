using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [Serializable]
    public sealed class SurfaceDetailAppearance
    {
        [SerializeField, Min(1)] private float dryMinutes = 180;
        [SerializeField, Min(1)] private float waterlineMinutes = 720;
        [SerializeField, Min(1)] private float pathRecoveryMinutes = 14400;
        [SerializeField, Range(.001f,.2f)] private float wearPerStep = .025f;
        [SerializeField, Min(1)] private float snowPrintMinutes = 90, mudPrintMinutes = 40, bloodPrintMinutes = 20;
        [SerializeField] private Color snowPrint = new(.40f,.51f,.59f,.6f);
        [SerializeField] private Color mudPrint = new(.24f,.20f,.18f,.45f);
        [SerializeField] private Color bloodPrint = new(.37f,.08f,.09f,.7f);
        public float DryMinutes => Mathf.Max(1,dryMinutes);
        public float WaterlineMinutes => Mathf.Max(1,waterlineMinutes);
        public float PathRecoveryMinutes => Mathf.Max(1,pathRecoveryMinutes);
        public float WearPerStep => wearPerStep;
        public float SnowPrintMinutes => Mathf.Max(1,snowPrintMinutes);
        public float MudPrintMinutes => Mathf.Max(1,mudPrintMinutes);
        public float BloodPrintMinutes => Mathf.Max(1,bloodPrintMinutes);
        public Color SnowPrint => snowPrint;
        public Color MudPrint => mudPrint;
        public Color BloodPrint => bloodPrint;
    }
}
