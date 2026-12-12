using System;
using System.Collections.Generic;
using DungeonStory.World.Runtime;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Transient meal instances; no nutrition, inventory or save authority.
    internal sealed class CharacterDigestionView : IDisposable
    {
        private readonly struct Meal
        {
            internal readonly double At;
            internal readonly FoodDigestionVisualSO.Definition Visual;
            internal readonly int Units;
            internal readonly float Seed;
            internal Meal(double at,FoodDigestionVisualSO.Definition visual,int units,float seed)
            { At=at; Visual=visual; Units=units; Seed=seed; }
        }
        private sealed class Contents
        {
            internal readonly List<Meal> Meals=new();
            internal Vector4 Region;
            internal int FirstRow;
        }
        private readonly CharacterAppearanceComposer composer;
        private readonly Dictionary<string,Contents> actors = new(StringComparer.Ordinal);
        private readonly List<string> expired = new();
        private GridWorld world;
        private Color[] pixels=new Color[4*8];
        private bool dirty;
        private double nextExpiry=double.PositiveInfinity, observedTime=double.NegativeInfinity;
        private uint sequence;
        internal Texture2D Texture { get; private set; }
        internal CharacterDigestionView(CharacterAppearanceComposer composer) => this.composer=composer;
        internal void Bind(GridWorld current)
        {
            if(ReferenceEquals(world,current))return;
            if(world!=null)world.Residents.MealConsumed-=OnMeal;
            actors.Clear();dirty=true;nextExpiry=double.PositiveInfinity;observedTime=double.NegativeInfinity;
            world=current;
            if(world!=null)world.Residents.MealConsumed+=OnMeal;
        }
        private void OnMeal(string actor,string item,int units)
        {
            if(!world.Appearance.TryRead(actor,out var look))return;
            var style=composer.Style(look)?.Digestion;
            ObserveMeal(actor,item,units,world.Facilities.SimulatedSeconds,style);
        }
        internal void ObserveMeal(string actor,string item,int units,double now,CharacterDigestionStyleSO.Definition style)
        {
            if(style==null||!style.TryFood(item,out var visual))return;
            if(units<=0)throw new ArgumentOutOfRangeException(nameof(units));
            if(!actors.TryGetValue(actor,out var contents))actors.Add(actor,contents=new Contents());
            contents.Region=style.Region;
            contents.Meals.Add(new Meal(now,visual,units,(++sequence%8192)/8192f));
            nextExpiry=Math.Min(nextExpiry,now+visual.Seconds);dirty=true;
        }
        internal void Prepare()
        {
            if(world==null)return;
            Prepare(world.Facilities.SimulatedSeconds);
        }
        internal void Prepare(double now)
        {
            if(now<observedTime){actors.Clear();dirty=true;nextExpiry=double.PositiveInfinity;}
            observedTime=now;
            if(now>=nextExpiry)
            {
                expired.Clear();nextExpiry=double.PositiveInfinity;
                foreach(var pair in actors)
                {
                    var meals=pair.Value.Meals;
                    for(int i=meals.Count-1;i>=0;i--)
                        if(now>=meals[i].At+meals[i].Visual.Seconds){meals.RemoveAt(i);dirty=true;}
                        else nextExpiry=Math.Min(nextExpiry,meals[i].At+meals[i].Visual.Seconds);
                    if(meals.Count==0)expired.Add(pair.Key);
                }
                foreach(string actor in expired)actors.Remove(actor);
            }
            if(!dirty)return;
            int rows=0;
            foreach(var contents in actors.Values){contents.FirstRow=rows;rows+=contents.Meals.Count;}
            int height=Mathf.NextPowerOfTwo(Math.Max(8,rows));
            if(height>SystemInfo.maxTextureSize)throw new InvalidOperationException("Digestion contents exceed GPU texture height.");
            if(pixels.Length<height*4)Array.Resize(ref pixels,height*4);
            if(!Texture||Texture.height!=pixels.Length/4)
            {
                if(Texture)UnityEngine.Object.Destroy(Texture);
                Texture=new Texture2D(4,pixels.Length/4,TextureFormat.RGBAFloat,false,true)
                { name="Character meal visuals",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave };
            }
            int offset=0;
            foreach(var contents in actors.Values)foreach(var meal in contents.Meals)
            {
                var v=meal.Visual;
                pixels[offset++]=new Color((float)meal.At,v.Seconds,v.Fragments,v.Size*Mathf.Pow(meal.Units,.25f));
                pixels[offset++]=new Color(v.Primary.r,v.Primary.g,v.Primary.b,v.Opacity);
                pixels[offset++]=new Color(v.Secondary.r,v.Secondary.g,v.Secondary.b,v.BodyTint);
                pixels[offset++]=new Color(v.FadePower,v.Drift,v.Sink,meal.Seed);
            }
            Texture.SetPixels(pixels);Texture.Apply(false,false);dirty=false;
        }
        internal Vector2 Read(string actor,out Vector4 region)
        {
            region=default;
            if(!actors.TryGetValue(actor,out var contents))return default;
            region=contents.Region;return new Vector2(contents.FirstRow,contents.Meals.Count);
        }
        public void Dispose()
        {
            Bind(null);
            if(Texture)UnityEngine.Object.Destroy(Texture);
            Texture=null;
        }
    }
}
