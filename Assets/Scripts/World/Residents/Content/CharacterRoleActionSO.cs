using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Characters/Role action")]
    public sealed class CharacterRoleActionSO : CharacterRoleBehaviorSO
    {
        [SerializeField] private string actionKey = CharacterActionKeys.Duty;
        public override CharacterRoleBehavior Compile() => new CharacterRoleAction(actionKey);
    }
}
