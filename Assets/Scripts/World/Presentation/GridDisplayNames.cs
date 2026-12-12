using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Presentation
{
    // Presentation only: command values stay stable IDs; labels describe the current world.
    internal static class GridDisplayNames
    {
        internal static string Character(GridWorld world, string id) =>
            string.IsNullOrEmpty(id) ? "선택 안 함" : world?.CharacterDisplayName(id) ?? "이름 없음";

        internal static string Place(GridWorldBehaviour host, string id)
        {
            if (string.IsNullOrEmpty(id)) return "선택 안 함";
            var world = host.World;
            if (world.Facilities.TryGetSnapshot(id, out var place))
            {
                host.Definition.Content.TryReadFacilityLabel(place.Definition.Id, out string label, out _);
                return $"{label ?? "시설"} {place.Cell}";
            }
            foreach (var supply in world.Construction.SupplySnapshots)
                if (supply.Id == id) return $"창고 {supply.Cell}";
            return "사라진 시설";
        }

        internal static string Failure(GridFailure failure) => failure switch
        {
            GridFailure.None => string.Empty,
            GridFailure.OutOfBounds => "지도 안에 지정하세요.",
            GridFailure.Occupied => "이미 사용 중인 공간입니다.",
            GridFailure.Unsupported => "받쳐 줄 바닥이 필요합니다.",
            GridFailure.WouldRemoveSupport => "위에 놓인 시설을 먼저 옮기세요.",
            GridFailure.NotFound => "대상을 다시 선택하세요.",
            GridFailure.NotBuildable => "이곳에는 건설할 수 없습니다.",
            GridFailure.FacilityInUse => "시설을 사용 중입니다.",
            GridFailure.DuplicateId => "이미 등록된 대상입니다.",
            _ => "대상과 위치를 확인하세요."
        };
    }
}
