using System;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    [CreateAssetMenu(menuName="DungeonStory/World/Appearance/Character Wetness")]
    public sealed class CharacterWetnessSO : ScriptableObject
    {
        [Tooltip("Skin, fabric, hair: simulation seconds to become soaked in full rain.")]
        [SerializeField] private Vector3 soakingSeconds = new(5, 12, 9);
        [Tooltip("Skin, fabric, hair: simulation seconds to dry under shelter.")]
        [SerializeField] private Vector3 dryingSeconds = new(12, 30, 22);
        [SerializeField] private Color skinTint = new(.98f,.99f,1,1);
        [SerializeField] private Color fabricTint = new(.94f,.96f,.98f,1);
        [SerializeField] private Color hairTint = new(.94f,.96f,.98f,1);
        [Tooltip("Moving source-pixel water beads: skin, fabric, hair.")]
        [SerializeField] private Vector3 highlights = new(.6f,.4f,.55f);
        [SerializeField,Min(.1f)] private float dripInterval = 1.1f;
        [SerializeField,Range(0,.95f)] private float dripThreshold = .35f;
        [SerializeField] private Color dripColor = new(.66f,.83f,.87f,.9f);
        [SerializeField,Range(0,1)] private float whiteBrightness = .65f;
        [SerializeField,Range(0,1)] private float whiteSaturation = .22f;
        internal Vector3 Soaking => soakingSeconds;
        internal Vector3 Drying => dryingSeconds;
        // At most one R8 step of visual lag, capped at 1/30 game second.
        internal float RefreshSeconds => Mathf.Min(1f/30,Mathf.Min(
            Mathf.Min(Mathf.Min(soakingSeconds.x,soakingSeconds.y),soakingSeconds.z),
            Mathf.Min(Mathf.Min(dryingSeconds.x,dryingSeconds.y),dryingSeconds.z))/255);
        internal Vector3 Highlights => highlights;
        internal float DripInterval => dripInterval;
        internal float DripThreshold => dripThreshold;
        internal Color DripColor => dripColor;
        internal Color Tint(int kind) => kind==1?skinTint:kind==2?fabricTint:hairTint;
        internal float WhiteFactor(Color32 color)
        {
            float lo=Math.Min(color.r,Math.Min(color.g,color.b))/255f;
            float hi=Math.Max(color.r,Math.Max(color.g,color.b))/255f;
            return Mathf.InverseLerp(whiteBrightness,1,lo) * (1-Mathf.InverseLerp(whiteSaturation,1,hi-lo));
        }
        internal void Validate()
        {
            if(!float.IsFinite(dripInterval)||dripInterval<.1f||!float.IsFinite(dripThreshold)||dripThreshold<0||dripThreshold>.95f)
                throw new ArgumentException("Invalid water drop response on "+name);
            for(int i=0;i<3;i++)
                if(!float.IsFinite(soakingSeconds[i])||soakingSeconds[i]<=0||!float.IsFinite(dryingSeconds[i])||dryingSeconds[i]<=0||
                    !float.IsFinite(highlights[i])||highlights[i]<0||highlights[i]>1)
                    throw new ArgumentException("Invalid wetness response on "+name);
            foreach(Color tint in new[]{skinTint,fabricTint,hairTint,dripColor})
                for(int i=0;i<4;i++) if(!float.IsFinite(tint[i])||tint[i]<0||tint[i]>1) throw new ArgumentException("Invalid wet tint on "+name);
            if(!float.IsFinite(whiteBrightness)||whiteBrightness<0||whiteBrightness>=1||!float.IsFinite(whiteSaturation)||whiteSaturation<0||whiteSaturation>=1)
                throw new ArgumentException("Invalid white fabric threshold on "+name);
        }
    }
}
