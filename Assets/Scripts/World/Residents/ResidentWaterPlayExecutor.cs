using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    internal sealed class WaterPlaySession
    {
        internal readonly CellCoord Water, Exit;
        internal double Played;
        internal bool Returning;
        internal WaterPlaySession(CellCoord water, CellCoord exit) { Water=water; Exit=exit; }
    }
    internal sealed class ResidentWaterPlayExecutor : ResidentExecutor
    {
        private readonly string temperature;
        private readonly IReadOnlyList<string> allowedLiquids;
        private readonly float minimumTemperature, maximumTemperature;
        private readonly int radius, needSlot;
        private readonly double seconds, relief;
        internal ResidentWaterPlayExecutor(string temperature, float minimumTemperature, float maximumTemperature,
            int radius, double seconds, int needSlot, double relief, string[] allowedLiquids)
        {
            if(string.IsNullOrWhiteSpace(temperature) || !float.IsFinite(minimumTemperature) || !float.IsFinite(maximumTemperature) ||
                minimumTemperature>maximumTemperature || radius<1 || !double.IsFinite(seconds) || seconds<=0 || needSlot<0 || !(relief>0 && relief<=1))
                throw new ArgumentException("Invalid water play definition.");
            this.temperature=temperature;this.minimumTemperature=minimumTemperature;this.maximumTemperature=maximumTemperature;
            if (allowedLiquids == null) throw new ArgumentNullException(nameof(allowedLiquids));
            this.allowedLiquids = Array.AsReadOnly((string[])allowedLiquids.Clone());
            this.radius=radius;this.seconds=seconds;this.needSlot=needSlot;this.relief=relief;
        }
        internal override ResidentAutonomy RequiredAutonomy => ResidentAutonomy.Move | ResidentAutonomy.Play;
        internal override ResidentScheduleSlot ScheduleCategory => ResidentScheduleSlot.Leisure;
        internal override bool IsAvailable(ResidentSystem system, ResidentAgent actor) =>
            allowedLiquids.Count > 0 && system.Swimming != null && actor.Needs.DeficitFraction(needSlot)>.1 && SafeTemperature(system,actor.Worker.Cell);
        private bool SafeTemperature(ResidentSystem system,CellCoord cell) => system.PlayTemperature(temperature,cell,minimumTemperature,maximumTemperature);
        internal override bool Start(ResidentSystem system,ResidentAgent actor)
        {
            if(!system.FreeTimeFor(actor) || !actor.Worker.CanMoveForActivity || actor.Worker.HasCargo ||
                !IsAvailable(system,actor) || !system.Swimming.TryFindPlayWater(actor.Id,actor.Worker.Cell,radius,allowedLiquids,out var water,out var exit) ||
                !SafeTemperature(system,water))return false;
            actor.WaterPlay=new WaterPlaySession(water,exit);
            actor.Phase="Going to water"; return true;
        }
        internal override bool Step(ResidentSystem system,ResidentAgent actor,double dt)
        {
            var session=actor.WaterPlay;
            if(session==null || !actor.Worker.CanMoveForActivity)return false;
            if(!system.FreeTimeFor(actor) || !SafeTemperature(system,session.Water) ||
                !system.Swimming.CanPlayAt(actor.Id,session.Water,allowedLiquids))session.Returning=true;
            var target=session.Returning?session.Exit:session.Water;
            bool alreadyThere=actor.Worker.Cell==target && actor.Worker.TravelFraction==0;
            var result=system.Workers.TryMoveForActivity(actor.Id,target,dt);
            actor.Phase=session.Returning?"Leaving water":"Going to water";
            if(result==MovementResult.Moving)return true;
            if(result!=MovementResult.Arrived)return false;
            if(session.Returning)
            {
                return false;
            }
            actor.Phase="Water play";
            if(!alreadyThere)return true;
            double active=Math.Min(dt,seconds-session.Played);
            // Only time spent playing restores fun. Travel and reload never replay a reward.
            actor.Needs.Relieve(needSlot,relief*active/seconds);
            session.Played+=active;
            if(session.Played>=seconds || actor.Needs.DeficitFraction(needSlot)<.01)session.Returning=true;
            return true;
        }
        internal override void Stop(ResidentSystem system,ResidentAgent actor)
        {
            system.Workers.StopActivityMovement(actor.Id);actor.WaterPlay=null;
            actor.Phase=actor.Worker.Paused?"Paused":"Idle";
        }
    }
}
