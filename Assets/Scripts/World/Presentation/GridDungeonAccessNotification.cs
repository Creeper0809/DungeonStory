using System;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridDungeonAccessNotification : IDisposable
    {
        private readonly GridWorldBehaviour host;
        private readonly ScrollView list;
        private readonly VisualElement letter;
        private GridWorld shownWorld;
        private bool visible;
        internal GridDungeonAccessNotification(GridWorldBehaviour host,ScrollView list)
        {
            this.host=host;this.list=list;
            letter=new VisualElement{name="dungeon-access-warning"};letter.AddToClassList("event-letter");
            letter.style.flexDirection=FlexDirection.Row;letter.style.alignItems=Align.Center;
            var icon=HudIcons.Image("blocked",20);icon.AddToClassList("event-letter-icon");letter.Add(icon);
            var copy=new VisualElement();copy.AddToClassList("event-letter-copy");
            copy.Add(new Label("외부 통로 단절"));copy.Add(new Label("신규 손님 대기"));letter.Add(copy);
        }
        internal bool Refresh()
        {
            var world=host.World;
            bool restored=!ReferenceEquals(shownWorld,world);
            if(restored){shownWorld=world;visible=false;letter.RemoveFromHierarchy();}
            bool blocked=world.DungeonAccess.IsBlocked;
            bool added=blocked && !visible;visible=blocked;
            if(!blocked){letter.RemoveFromHierarchy();return false;}
            if(letter.parent==null)list.Add(letter);
            list.style.display=DisplayStyle.Flex;return added && !restored;
        }
        public void Dispose()=>letter.RemoveFromHierarchy();
    }
}
