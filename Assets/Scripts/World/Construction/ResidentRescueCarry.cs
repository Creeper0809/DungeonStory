using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public sealed class ResidentRescueCarry
    {
        private readonly ConstructionWorker patient;
        private readonly WorldActor body;
        private bool released;
        internal EscortWorker Carrier { get; }
        public bool Carrying { get; private set; }
        public CellCoord CarrierCell => Carrier.Cell;

        internal ResidentRescueCarry(EscortWorker carrier, ConstructionWorker patient, WorldActor body, bool carrying)
        {
            Carrier = carrier;
            this.patient = patient;
            this.body = body;
            Carrying = carrying;
            if(carrying)patient?.Navigation.TransferToExternalMovement();
        }

        public MovementResult Advance(CellCoord destination, ref double seconds)
        {
            if (released) return MovementResult.Interrupted;
            if (!Carrying)
            {
                var pickup = Carrier.MoveTo(body.Cell, ref seconds);
                if (pickup != MovementResult.Arrived) return pickup;
                patient?.Navigation.TransferToExternalMovement();
                Carrying = true;
            }
            return Carrier.MoveTo(destination, ref seconds, patient == null ? null : body);
        }

        // Finish transport while retaining the caregiver's existing assignment at the bedside.
        public EscortWorker FinishTransport()
        {
            if (released || !Carrying || patient == null || body.Cell != Carrier.Cell)
                throw new System.InvalidOperationException("Cannot finish patient transport before arrival.");
            released = true;
            patient.Duty.ReleasePatient(this);
            return Carrier;
        }

        public void Release()
        {
            if (released) return;
            released = true;
            Carrier.Release();
            patient?.Duty.ReleasePatient(this);
        }
    }
}
