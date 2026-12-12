using DungeonStory.World.Navigation;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Combat/Forced motion")]
    public sealed class ForcedMotionProfileSO : ScriptableObject
    {
        [SerializeField, Min(.01f)] private double gravity = 24, terminalSpeed = 20;
        [SerializeField, Min(0)] private double friction = 8, safeFallHeight = 2;
        [SerializeField, Range(0,1)] private double injuryPerCell = .06, maximumInjury = .6;
        [SerializeField,Min(0)] private double waterCushionHeightPerDepth=2;
        [SerializeField,Range(.01f,1)] private double waterVelocityRetention=.25;
        [SerializeField,Range(.001f,1)] private double iceFrictionMultiplier=.1;
        [Tooltip("X: impulse divided by actual mass (cell/s). Y: velocity change (cell/s). Beyond the final key, the final sampled slope continues.")]
        [SerializeField] private AnimationCurve impulseToVelocity = new(new Keyframe(0,0,1,1),new Keyframe(100,100,1,1));
        public ForcedMotionProfile Compile()
        {
            if(impulseToVelocity==null || impulseToVelocity.length<2)throw new System.ArgumentException(name+": missing impulse velocity curve.");
            var keys=impulseToVelocity.keys;
            if(keys[0].time!=0 || keys[0].value!=0 || !float.IsFinite(keys[keys.Length-1].time) || keys[keys.Length-1].time<=0)
                throw new System.ArgumentException(name+": impulse velocity curve must start at (0,0) and have a positive domain.");
            double maximum=keys[keys.Length-1].time;
            var samples=new double[65];
            for(int i=0;i<samples.Length;i++)samples[i]=impulseToVelocity.Evaluate((float)(maximum*i/(samples.Length-1)));
            return new ForcedMotionProfile(gravity,terminalSpeed,friction,safeFallHeight,injuryPerCell,maximumInjury,maximum,samples,waterCushionHeightPerDepth,waterVelocityRetention,iceFrictionMultiplier);
        }
    }
}
