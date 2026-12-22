using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Body Slot")]
    public sealed class BodySlotSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private BodyPartSO part;
        [SerializeField] private BodySlotSO parent;
        [SerializeField] private BodyAttachmentKindSO[] attachments = System.Array.Empty<BodyAttachmentKindSO>();
        [SerializeField, Min(0), Tooltip("Age at which this body region develops usable equipment mounts.")] private float minimumAttachmentAge;

        [SerializeField, Tooltip("장비 탭의 권장 열과 행입니다. 음수이면 연결된 장착 종류를 기준으로 자동 배치합니다.")]
        private Vector2Int equipmentCell = new(-1, -1);
        [SerializeField, Tooltip("빈칸에 흐리게 표시할 장비 예시입니다.")] private WorldItemSO equipmentExample;
        internal bool HasEquipmentPosition => equipmentCell.x >= 0 && equipmentCell.y >= 0;
        internal (string, Vector2Int, string) EquipmentPosition =>
            (Id, equipmentCell, equipmentExample ? equipmentExample.Id : null);

        public string Id => WorldContentKey.Require(id, name);
        internal string Label => displayName;
        internal BodyPartSO Part => part;
        internal BodySlotSO Parent => parent;
        internal DungeonStory.World.Residents.BodyAttachmentBinding[] CompileAttachments()
        {
            if (attachments == null) throw new System.ArgumentException("Missing body attachment list on " + name);
            return System.Array.ConvertAll(attachments, kind => kind ? new DungeonStory.World.Residents.BodyAttachmentBinding(Id, kind.Id, minimumAttachmentAge)
                : throw new System.ArgumentException("Missing body attachment kind on " + name));
        }
    }
}
