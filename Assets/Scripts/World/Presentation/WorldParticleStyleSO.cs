using System;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    [CreateAssetMenu(menuName="DungeonStory/World/Appearance/Living Particles")]
    public sealed class WorldParticleStyleSO : ScriptableObject
    {
        [Serializable] internal sealed class Profile
        {
            [SerializeField] private Color color;
            [SerializeField, Min(1)] private int count;
            [SerializeField, Min(.05f)] private float lifetime;
            [SerializeField] private Vector2 sizePixels, horizontalSpeed, upwardSpeed;
            [SerializeField] private float gravity;
            [SerializeField] private Vector2 sizeOverLifetime=new(1,.35f);
            internal Color Color => color;
            internal int Count => count;
            internal float Lifetime => lifetime;
            internal Vector2 Size => sizePixels;
            internal Vector2 Horizontal => horizontalSpeed;
            internal Vector2 Upward => upwardSpeed;
            internal float Gravity => gravity;
            internal Vector2 SizeOverLifetime => sizeOverLifetime;
            internal Profile(Color color,int count,float lifetime,Vector2 size,Vector2 horizontal,Vector2 upward,float gravity,float startSize=1,float endSize=.35f)
            { this.color=color;this.count=count;this.lifetime=lifetime;sizePixels=size;horizontalSpeed=horizontal;upwardSpeed=upward;this.gravity=gravity;sizeOverLifetime=new(startSize,endSize); }
        }
        [SerializeField, Min(16)] private int capacityPerKind=256;
        [SerializeField, Min(1)] private float pixelsPerCell=64;
        [SerializeField, Range(1,12)] private float steamPerSecond=6;
        [SerializeField] private Profile soil=new(new Color(.72f,.60f,.45f,.84f),4,.65f,new(4,7),new(-.45f,.45f),new(.3f,.55f),.7f,.75f,1.5f);
        [SerializeField] private Profile floor=new(new Color(.60f,.56f,.55f,.35f),1,.35f,new(1,2),new(-.12f,.12f),new(.15f,.3f),1.7f);
        [SerializeField] private Profile snow=new(new Color(.70f,.82f,.87f,.8f),4,.65f,new(2,4),new(-.3f,.3f),new(.3f,.55f),1.6f);
        [SerializeField] private Profile splash=new(new Color(.49f,.71f,.77f,.8f),4,.5f,new(1,3),new(-.35f,.35f),new(.35f,.7f),2.8f);
        [SerializeField] private Profile steam=new(new Color(.83f,.81f,.75f,.42f),1,1.25f,new(4,7),new(-.05f,.09f),new(.22f,.4f),0,.7f,1.4f);
        internal int Capacity => Mathf.Max(16,capacityPerKind);
        [SerializeField] private Profile ember=new(new Color(.97f,.84f,.54f,.95f),1,.9f,new(1,2),new(-.09f,.09f),new(.35f,.65f),0,1,.4f);
        [SerializeField] private Profile smoke=new(new Color(.48f,.43f,.40f,.22f),1,1.3f,new(3,5),new(-.06f,.10f),new(.24f,.4f),0,.7f,1.7f);
        internal float PixelSize => 1/Mathf.Max(1,pixelsPerCell);
        internal float SteamInterval => 1/Mathf.Max(1,steamPerSecond);
        internal Profile Read(int kind) => kind switch { 0=>soil,1=>floor,2=>snow,3=>splash,4=>steam,5=>ember,6=>smoke,_=>throw new ArgumentOutOfRangeException(nameof(kind)) };
    }
}
