using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Need Burden")]
    public sealed class NeedBurdenSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private ResidentNeedSO need;
        [Tooltip("Normalized satisfaction, from 0 (deprived) to 1 (fulfilled). Below this value the burden accumulates.")]
        [SerializeField] private double satisfactionBelow = .2;
        [Tooltip("Acute damage in HP per second of deprivation.")]
        [SerializeField] private double acutePerSecond;
        [SerializeField] private double acuteLimit;
        [Tooltip("Acute HP recovered per second once satisfaction reaches the threshold.")]
        [SerializeField] private double recoveryPerSecond;
        [Tooltip("Seconds of continuous deprivation before lasting damage begins.")]
        [SerializeField] private double permanentAfterSeconds;
        [SerializeField] private double permanentPerSecond;
        [SerializeField] private double permanentLimit;
        [Tooltip("Medical treatment can heal the acute component.")]
        [SerializeField] private bool treatAcute;
        [Tooltip("Medical treatment can heal the lasting component.")]
        [SerializeField] private bool treatLasting;

        internal string Id => WorldContentKey.Require(id, name);
        internal ResidentNeedSO Need => need;
        internal BodyBurdenRule Compile(int slot) => new BodyBurdenRule(Id, need.Id, slot, satisfactionBelow,
            acutePerSecond, acuteLimit, recoveryPerSecond, permanentAfterSeconds, permanentPerSecond, permanentLimit,
            treatAcute, treatLasting);
    }
}
