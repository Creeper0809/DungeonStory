using DungeonStory.World.Navigation;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Ledge Motion")]
    public sealed class LedgeMotionSO : ScriptableObject
    {
        [SerializeField,Range(.25f,4)] private float durationMultiplier=1;
        [SerializeField,Min(0)] private float height=.85f;
        [SerializeField] private AnimationCurve heightCurve=new(new Keyframe(0,0,4,4),new Keyframe(.5f,1,0,0),new Keyframe(1,0,-4,-4));
        public LedgeMotionDefinition Compile()
        {
            if(heightCurve==null || heightCurve.length<2 || !float.IsFinite(height) || height<0)
                throw new System.ArgumentException(name+": missing or invalid ledge height curve.");
            var samples=new float[65];
            for(int i=0;i<samples.Length;i++)samples[i]=heightCurve.Evaluate(i/64f)*height;
            return new LedgeMotionDefinition(durationMultiplier,samples);
        }
    }
}
