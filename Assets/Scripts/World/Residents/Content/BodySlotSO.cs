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
