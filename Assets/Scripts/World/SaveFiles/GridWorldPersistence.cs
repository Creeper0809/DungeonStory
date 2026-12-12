using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Runtime;

namespace DungeonStory.World.Persistence
{
    public static class GridWorldPersistence
    {
        public const int CurrentVersion = WorldCheckpoint.CurrentVersion;
        //////////////////////////////
        // 저장 API 영역
        //////////////////////////////
        public static GridWorldSaveData CaptureForSceneReload(GridWorld world)
        {
            if (world == null) throw new ArgumentNullException(nameof(world));
            return world.CaptureCheckpoint(true);
        }

        public static bool TryRestoreForSceneReload(GridWorldSaveData data, GridWorld sceneWorld, out GridWorld restored, out string failure)
        {
            if (sceneWorld == null) throw new ArgumentNullException(nameof(sceneWorld));
            return GridWorld.TryRecreate(data, sceneWorld, null, out restored, out failure);
        }

        public static GridWorldSaveData Capture(GridWorld world)
            => (world ?? throw new ArgumentNullException(nameof(world))).CaptureCheckpoint(false);

        public static bool TryCreateWorld(GridWorldSaveData data, out GridWorld world, out string failure, params EnvironmentModuleFactory[] moduleFactories)
            => GridWorld.TryRecreate(data, null, moduleFactories, out world, out failure);
    }
}
