using System;
using System.Collections.Generic;
using DungeonStory.World.Exploration;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // Persistent discovery state stays in Exploration; this view creates no popup or camera action.
    internal sealed class GridExplorationNotifications : IDisposable
    {
        private readonly GridWorldBehaviour host;
        private readonly ScrollView list;
        private readonly List<DiscoverySnapshot> discoveries=new();
        private readonly Dictionary<long,VisualElement> rows=new();
        private readonly HashSet<long> present=new();
        private readonly List<long> removed=new();
        private GridWorld world;
        private long shownRevision=-1;
        internal GridExplorationNotifications(GridWorldBehaviour host,ScrollView list) { this.host=host;this.list=list; }
        internal void Refresh()
        {
            if(world!=host.World)
            {
                foreach(var row in rows.Values) row.RemoveFromHierarchy(); rows.Clear();world=host.World;shownRevision=-1;
            }
            long revision=world?.Exploration?.DiscoveryRevision ?? -1;
            if(shownRevision==revision)
            {
                if(rows.Count>0) list.style.display=DisplayStyle.Flex;
                return;
            }
            shownRevision=revision;
            present.Clear(); discoveries.Clear();
            world?.Exploration?.CopyDiscoveries(discoveries);
            for(int i=0;i<discoveries.Count;i++)
            {
                var discovery=discoveries[i]; if(discovery.IsDismissed || !discovery.NotificationSent) continue;
                long id=discovery.Id; present.Add(id);
                if(!rows.TryGetValue(id,out var row))
                {
                    row=new VisualElement {name="exploration-discovery-"+id}; row.style.flexDirection=FlexDirection.Row; row.style.flexShrink=0;
                    var read=new Button(() => { if(world==host.World) world.Exploration.TryMarkDiscoveryRead(id); }) {name="discovery-read"};
                    read.style.flexGrow=1;read.style.minWidth=0;read.AddToClassList("event-letter");
                    var icon=HudIcons.Image(discovery.Kind==DiscoveryKind.Liquid ? "water" : "cave",18);
                    icon.style.marginRight=5;read.Add(icon);
                    var copy=new VisualElement();copy.AddToClassList("event-letter-copy");
                    copy.Add(new Label {name="discovery-title",pickingMode=PickingMode.Ignore});
                    copy.Add(new Label {name="discovery-observed",pickingMode=PickingMode.Ignore});read.Add(copy);
                    var dismiss=new Button(() => { if(world==host.World && world.Exploration.TryDismissDiscovery(id)) Refresh(); })
                        {text="×",tooltip="닫기",name="discovery-dismiss"};
                    dismiss.style.width=25;dismiss.style.flexShrink=0; row.Add(read);row.Add(dismiss);list.Add(row);rows.Add(id,row);
                }
                // The other notification view may clear the shared list when the world changes.
                if(row.parent==null) list.Add(row);
                row.Q<Label>("discovery-title").text=discovery.Kind==DiscoveryKind.Liquid ? "액체 발견" : "공동 발견";
                row.Q<Label>("discovery-observed").text="관측 "+discovery.ObservedCellCount+"칸";
                row.Q<Button>("discovery-read").EnableInClassList("event-letter-new",!discovery.IsRead);
            }
            removed.Clear();foreach(var entry in rows) if(!present.Contains(entry.Key)) removed.Add(entry.Key);
            foreach(long id in removed) {rows[id].RemoveFromHierarchy();rows.Remove(id);}
            if(rows.Count>0) list.style.display=DisplayStyle.Flex;
        }
        public void Dispose() {foreach(var row in rows.Values)row.RemoveFromHierarchy();rows.Clear();}
    }
}
