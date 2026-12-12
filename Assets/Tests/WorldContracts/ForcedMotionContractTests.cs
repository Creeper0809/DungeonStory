using System;
using System.Linq;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ForcedMotionContractTests
    {
        [Test]
        public void ImpulseCurveCopiesItsValuesAndMapsActualMassIntoVelocityUnits()
        {
            var samples=new[]{0d,.5d,2d};
            var profile=new ForcedMotionProfile(10,30,4,1,.1,.3,2,samples);
            samples[1]=100;
            Assert.That(profile.VelocityChange(1),Is.EqualTo(.5));
            Assert.That(profile.VelocityChange(3),Is.EqualTo(3.5),"The authored final sampled slope continues above the domain.");
            var light=new ForcedMotionState();var loaded=new ForcedMotionState();
            Assert.That(light.TryApplyImpulse(1,0,20,10,0,5,0,profile),Is.True);
            Assert.That(loaded.TryApplyImpulse(1,0,20,20,0,5,0,profile),Is.True);
            Assert.That(light.Capture().velocityX,Is.EqualTo(2));
            Assert.That(loaded.Capture().velocityX,Is.EqualTo(.5));
            Assert.Throws<ArgumentException>(()=>new ForcedMotionProfile(10,30,4,1,.1,.3,2,new[]{0d,2d,1d}));
        }
        [Test]
        public void AuthoredImpulseCurveCompilesToIndependentRuntimeSamples()
        {
            var asset=UnityEngine.ScriptableObject.CreateInstance<DungeonStory.World.Content.ForcedMotionProfileSO>();
            try
            {
                var serialized=new UnityEditor.SerializedObject(asset);
                serialized.FindProperty("impulseToVelocity").animationCurveValue=UnityEngine.AnimationCurve.Linear(0,0,10,20);
                serialized.ApplyModifiedPropertiesWithoutUndo();
                var compiled=asset.Compile();
                serialized.FindProperty("impulseToVelocity").animationCurveValue=UnityEngine.AnimationCurve.Linear(0,0,10,5);
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(compiled.VelocityChange(2),Is.EqualTo(4).Within(1e-5));
                Assert.That(asset.Compile().VelocityChange(2),Is.EqualTo(1).Within(1e-5));
            }
            finally{UnityEngine.Object.DestroyImmediate(asset);}
        }
        [Test]
        public void PhysicalMassCountsWornClaimsAndBagContentsOnceAndExcludesInboundPromises()
        {
            int Mass(string item)=>item=="coat"?5000:item=="ore"?2000:0;
            var inventory=new DungeonStory.World.Inventory.StockInventory(20,requiresIdentity:item=>item=="coat");
            var receiver=new DungeonStory.World.Inventory.StockInventory(20,requiresIdentity:item=>item=="coat");
            var identities=new DungeonStory.World.Inventory.ItemInstances(item=>item=="coat");
            identities.RegisterContainer("character",inventory);identities.RegisterContainer("receiver",receiver);
            Assert.That(inventory.TryAdd("ore",3),Is.True);
            Assert.That(identities.TryCreate("character","coat",out var coat),Is.True);
            Assert.That(identities.TryReserve(coat,"worn",null,out var worn),Is.True);
            Assert.That(identities.TryReadContainerMassGrams("character",Mass,out long mass),Is.True);
            Assert.That(mass,Is.EqualTo(11000));
            Assert.That(inventory.ReadMassGrams(Mass),Is.EqualTo(mass));
            Assert.That(worn.Release(),Is.True);
            Assert.That(identities.TryReserve(coat,"haul","receiver",out var hauling),Is.True);
            Assert.That(receiver.ReadMassGrams(Mass),Is.Zero);
            Assert.That(inventory.ReadMassGrams(Mass),Is.EqualTo(11000));
            Assert.That(hauling.TransferTo("receiver"),Is.True);
            Assert.That(inventory.ReadMassGrams(Mass),Is.EqualTo(6000));
            Assert.That(receiver.ReadMassGrams(Mass),Is.EqualTo(5000));
            Assert.Throws<ArgumentException>(()=>inventory.ReadMassGrams(_=>0));
        }

        [Test]
        public void EmptySerializedInactiveMotionRestoresAtLogicalPositionAndRejectsHiddenMotion()
        {
            var motion = new ForcedMotionState();
            motion.Restore(new SavedForcedMotion(), new CellCoord(7, 3));
            Assert.That(motion.Active, Is.False);
            Assert.Throws<System.ArgumentException>(() => motion.Restore(new SavedForcedMotion { velocityX = 2 }, new CellCoord(7, 3)));
        }
        [Test]
        public void LedgeImpulseKeepsTheCurrentFootAnchorAcrossImmediateSaveAndLandsOnTheUpperFloor()
        {
            var step=new TraversalStep(new CellCoord(0,0),new CellCoord(1,1));
            double fraction=step.PositionFraction(.75),x=fraction,y=fraction+step.PositionLift(.75);
            Assert.That(y,Is.GreaterThan(1));
            var cell=step.From;var state=new ForcedMotionState();
            Assert.That(state.TryApplyImpulse(0,1,.01,1,0,x,y,Physics,next=>cell=next),Is.True);
            Assert.That(cell,Is.EqualTo(new CellCoord(1,1)));
            Assert.That(state.View.X,Is.EqualTo(x));Assert.That(state.View.Y,Is.EqualTo(y));
            var restored=new ForcedMotionState();Assert.DoesNotThrow(()=>restored.Restore(state.Capture(),cell));
            var navigation=Map(new BoundaryEdit(new BoundaryCoord(1,1,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor)));
            Finish(restored,navigation,ref cell,_=>{});
            Assert.That(cell,Is.EqualTo(new CellCoord(1,1)),"The handoff must not fall through the upper ledge's real floor.");
        }
        [Test]
        public void FractionalFootHeightChecksTheAdditionalHeadCellAndBoundary()
        {
            var navigation=Map(new BoundaryEdit(new BoundaryCoord(2,3,BoundaryAxis.Vertical),new CellBoundary(BoundaryKind.Wall)));
            Assert.That(navigation.CanSweepForcedHorizontal(1,2,1,Body),Is.True);
            Assert.That(navigation.CanSweepForcedHorizontal(1,2,1.6,Body),Is.False);
        }
        [TestCase(false)] [TestCase(true)]
        public void ActualDeepWaterCushionsOneLandingAndMidWaterRestoreDoesNotRepeatDamage(bool canSwim)
        {
            var cells=Enumerable.Repeat(new CellData(TerrainKind.Ground,CellArea.Interior),24).ToArray();
            var world=new WorldGridSimulation(3,8,cells,Array.Empty<BoundaryEdit>(),Array.Empty<PlacementRequest>(),ContractFacilityContent.CompileGases());
            var water=new DungeonStory.World.Liquids.LiquidSimulation(world.Grid,new DungeonStory.World.Liquids.LiquidDefinition("water",1000,10),
                new[]{new DungeonStory.World.Liquids.LiquidCellVolume(new CellCoord(1,0),"water",1000),
                    new DungeonStory.World.Liquids.LiquidCellVolume(new CellCoord(1,1),"water",1000),
                    new DungeonStory.World.Liquids.LiquidCellVolume(new CellCoord(1,2),"water",1000)});
            world.Navigation.BindMedium(water);
            var policy=new TraversalPolicy(canSwim:canSwim);var state=new ForcedMotionState();var cell=new CellCoord(1,5);
            int landings=0;double injury=-1;
            for(int i=0;i<1000 && landings==0;i++)state.Advance(world.Navigation,policy,Physics,cell,.01,next=>cell=next,value=>{landings++;injury=value;});
            Assert.That(landings,Is.EqualTo(1));Assert.That(injury,Is.Zero);
            var saved=state.Capture();Assert.That(saved,Is.Not.Null);Assert.That(saved.waterLandingApplied,Is.True);
            var restored=new ForcedMotionState();restored.Restore(saved,cell);
            int repeated=0;
            for(int i=0;i<2000 && restored.Active;i++)restored.Advance(world.Navigation,policy,Physics,cell,.01,next=>cell=next,_=>repeated++);
            Assert.That(restored.Active,Is.False);Assert.That(repeated,Is.Zero);
            Assert.That(cell.Y,Is.EqualTo(canSwim?2:0));
            Assert.That(water.TotalUnits,Is.EqualTo(3000),"Landing must read the existing liquid, not consume or synthesize it.");
            Assert.That(Physics.LandingInjury(4.7,.3),Is.GreaterThan(injury),"Authored cushioning uses actual contiguous depth.");
        }
        private static readonly TraversalPolicy Body=new(standingHeightCells:2);
        private static readonly ForcedMotionProfile Physics=new(10,30,4,1,.1,.3);
        private static NavigationService Map(params BoundaryEdit[] edges) =>
            WorldGridSimulation.CreateGeometryQueries(12,8,
                Enumerable.Repeat(new CellData(TerrainKind.Ground,CellArea.Interior),96).ToArray(),
                edges,Array.Empty<TraversalLink>()).Navigation;
        private static void Finish(ForcedMotionState state,NavigationService navigation,ref CellCoord cell,Action<double> landed)
        {
            var position=cell;
            for(int i=0;i<2000;i++)
            {
                state.Advance(navigation,Body,Physics,position,.01,next=>position=next,landed);
                if(!state.Active){cell=position;return;}
            }
            Assert.Fail("Forced motion failed to settle.");
        }
        [Test]
        public void UnsupportedBodyFallsAcrossEveryLayerAndDamagesOnlyOnce()
        {
            var state=new ForcedMotionState();var navigation=Map();var cell=new CellCoord(4,5);
            int landings=0;double injury=0;
            Finish(state,navigation,ref cell,value=>{landings++;injury=value;});
            Assert.That(cell,Is.EqualTo(new CellCoord(4,0)));
            Assert.That(landings,Is.EqualTo(1));Assert.That(injury,Is.EqualTo(.3).Within(1e-8));
            Assert.That(state.Advance(navigation,Body,Physics,cell,1,_=>Assert.Fail("Stationary body moved."),_=>Assert.Fail("Landing repeated.")),Is.False);
        }
        [TestCase(-1)] [TestCase(1)]
        public void DirectionalImpulseMovesContinuouslyAndSettlesOnTheSameSide(int direction)
        {
            var state=new ForcedMotionState();var navigation=Map();var cell=new CellCoord(5,0);
            Assert.That(state.TryApplyImpulse(direction,0,4,1,0,5,0),Is.True);
            state.Advance(navigation,Body,Physics,cell,.01,next=>cell=next,_=>Assert.Fail("Ground impulse counted as fall."));
            Assert.That(Math.Abs(state.View.X-5),Is.GreaterThan(0).And.LessThan(.1));
            Finish(state,navigation,ref cell,_=>Assert.Fail("Ground impulse counted as fall."));
            Assert.That(Math.Sign(cell.X-5),Is.EqualTo(direction));
        }
        [Test]
        public void WallAndHeadClearanceStopImpulseWithoutCrossingSolidBoundaries()
        {
            var navigation=Map(new BoundaryEdit(new BoundaryCoord(6,0,BoundaryAxis.Vertical),new CellBoundary(BoundaryKind.Wall)),
                new BoundaryEdit(new BoundaryCoord(5,2,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Roof)));
            var state=new ForcedMotionState();var cell=new CellCoord(5,0);
            Assert.That(state.TryApplyImpulse(1,1,12,1,0,5,0),Is.True);
            double maximumX=5,maximumY=0;
            for(int i=0;i<200 && (i==0 || state.Active);i++)
            {
                state.Advance(navigation,Body,Physics,cell,.01,next=>cell=next,_=>{});
                maximumX=Math.Max(maximumX,state.View.X);maximumY=Math.Max(maximumY,state.View.Y);
            }
            Assert.That(cell,Is.EqualTo(new CellCoord(5,0)));
            Assert.That(maximumX,Is.LessThan(5.5));Assert.That(maximumY,Is.EqualTo(0));
        }
        [Test]
        public void FullControlResistanceRejectsImpulseWhileGravityStillRuns()
        {
            var state=new ForcedMotionState();var cell=new CellCoord(5,3);
            Assert.That(state.TryApplyImpulse(1,0,10,1,1,5,3),Is.False);
            int landings=0;Finish(state,Map(),ref cell,_=>landings++);
            Assert.That(cell.Y,Is.EqualTo(0));Assert.That(landings,Is.EqualTo(1));
        }
        [Test]
        public void MidFallRestorePreservesHeightAndProducesOneRemainingLanding()
        {
            var navigation=Map();var state=new ForcedMotionState();var cell=new CellCoord(5,4);
            state.Advance(navigation,Body,Physics,cell,.35,next=>cell=next,_=>Assert.Fail("Premature landing."));
            var saved=state.Capture();Assert.That(saved,Is.Not.Null);
            var restored=new ForcedMotionState();restored.Restore(saved,cell);
            var originalCell=cell;double originalInjury=0,restoredInjury=0;int count=0;
            Finish(state,navigation,ref originalCell,value=>originalInjury=value);
            Finish(restored,navigation,ref cell,value=>{count++;restoredInjury=value;});
            Assert.That(cell,Is.EqualTo(originalCell));Assert.That(count,Is.EqualTo(1));
            Assert.That(restoredInjury,Is.EqualTo(originalInjury).Within(1e-8));
            saved.fallHeight=double.NaN;
            Assert.Throws<ArgumentException>(()=>new ForcedMotionState().Restore(saved,cell));
        }
    }
}
