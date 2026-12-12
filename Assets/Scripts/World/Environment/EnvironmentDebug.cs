#if UNITY_EDITOR || DEVELOPMENT_BUILD
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Environment
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    //////////////////////////////
    // 디버그 API 영역
    //////////////////////////////
    public interface IEnvironmentDebug
    {
        bool TryAddDebugValue(string channel, CellCoord cell, float amount, out float applied, out string failure);
    }
}
#endif
