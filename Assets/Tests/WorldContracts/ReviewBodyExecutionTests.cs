using DungeonStory.World.Residents;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ReviewBodyExecutionTests
    {
        [Test]
        public void AbsentVisitorRejectsCombatWritesAndKeepsItsSavedState()
        {
            var people=new ActorPopulation();
            people.ConfigureBodies(new[]{new BodyPlan("body",new[]{"leg"},new[]{"leg"},new[]{-1},new[]{100d},
                new[]{"walk"},new[]{1d},new[]{new[]{1d}})},"body","walk");
            Assert.That(people.BeginVisit("visitor",()=>default,false),Is.True);
            Assert.That(people.TryApplyCombatStatus("visitor",10,0,0,0,0),Is.True);
            Assert.That(people.SuspendVisit("visitor"),Is.True);
            Assert.That(people.TryApplyCombatStatus("visitor",20,0,0,0,0),Is.False);
            Assert.That(people.TrySpendCombatMana("visitor",0),Is.False);
            Assert.That(people.TryApplyWeaponDamage("visitor",1,new BodyDamage(1,0,BodyDamageKind.Blunt),out _),Is.False);
            Assert.That(people.TryExposeToGas("visitor","smoke",1),Is.False);
            people.AdvancePhysiology(2);
            SavedBody saved=null;people.CaptureAway((_,body)=>saved=body);
            Assert.That(saved.combat.suppression,Is.EqualTo(10));
            Assert.That(people.ReturnFromAway("visitor",()=>default),Is.True);
            Assert.That(people.TryApplyCombatStatus("visitor",5,0,0,0,0),Is.True);
            Assert.That(people.Bodies.TryReadCombatVitals("visitor",out var state),Is.True);
            Assert.That(state.Suppression,Is.EqualTo(15));
        }
    }
}
