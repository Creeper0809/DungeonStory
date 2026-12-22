using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public sealed partial class ResidentSystem
    {
        private bool CanWitnessEncounter(ResidentAgent observer, CellCoord scene)
        {
            var from = observer.Worker.Cell;
            return CanWitnessPosition(from, scene, routine.Romance.WitnessRadius, out _) &&
                CanObserveSurroundings(observer.Id) && AwakeForWitness?.Invoke(observer.Id) == true &&
                InSameRoom?.Invoke(from, scene) == true;
        }

        private bool CanSpeakPrivately(ResidentAgent a, ResidentAgent b)
        {
            var scene = a.Worker.Cell;
            if (scene != b.Worker.Cell) return false;
            foreach (var observer in order)
                if (observer != a && observer != b && CanWitnessEncounter(observer, scene)) return false;
            return true;
        }

        private void ObserveSharedBed(ResidentAgent a, ResidentAgent b, CellCoord bed)
        {
            RememberEncounter(a.Id, a.Id, b.Id);
            RememberEncounter(b.Id, a.Id, b.Id);
            foreach (var observer in order)
                if (observer != a && observer != b && CanWitnessEncounter(observer, bed))
                    RememberEncounter(observer.Id, a.Id, b.Id);
        }

        private void ObserveVisiblePregnancy(ResidentAgent first, ResidentAgent second)
        {
            ObserveVisiblePregnancy(first.Id);
            ObserveVisiblePregnancy(second.Id);
        }

        private void ObserveVisiblePregnancy(string carrier)
        {
            if (ReadPregnancy?.Invoke(carrier) is not PregnancySnapshot current ||
                current.Phase < 2 || !agents.TryGetValue(carrier, out var resident)) return;
            var scene = resident.Worker.Cell;
            foreach (var observer in order)
                if (observer != resident && CanWitnessEncounter(observer, scene))
                    NoticePregnancy(observer.Id, carrier);
        }
    }
}
