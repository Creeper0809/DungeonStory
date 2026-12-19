using System;
using System.Collections.Generic;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // UI owns selection only. All offer eligibility and execution belong to the world owners.
    internal sealed class GridCharacterOrders : IDisposable
    {
        private readonly GridWorldBehaviour host;
        private readonly VisualElement root;
        private readonly GridCharacterOrderMenu menu;
        private readonly GridFacilityView figures;
        private readonly Label status;
        private readonly GridCameraNavigation cameraNavigation;
        private readonly List<CharacterOrderOffer> offers = new();
        private GridWorld world;

        private long orderRevision=-1;
        private int selectedIndex=-1;
        internal string SelectedActor { get; private set; }
        internal GridCharacterOrders(GridWorldBehaviour host,VisualElement root,Label status)
        {
            this.host=host;this.root=root;this.status=status;figures=host.GetComponent<GridFacilityView>();
            menu=new GridCharacterOrderMenu(root,Issue,Cancel,ToggleDraft);
            cameraNavigation = new GridCameraNavigation(host.WorldCamera, host.Selection, root);
        }
        internal bool SelectAt(CellCoord cell)
        {
            menu.Hide();
            var workers=host.World.Construction.Workforce.WorkerSnapshots;
            var click=host.Selection.LastClickWorld.HasValue
                ? (Vector2)host.Coordinates.CellToWorld.inverse.MultiplyPoint3x4(host.Selection.LastClickWorld.Value)
                : new Vector2(cell.X+.5f,cell.Y+.5f);
            int closest=-1;float distance=float.PositiveInfinity;
            for(int i=0;i<workers.Count;i++)
            {
                var actor=workers[i];
                if(!host.World.Residents.TryRead(actor.Id,out _))continue;
                var point=figures.GetDisplayedWorkerPosition(actor,i);
                if(Mathf.Abs(point.x-click.x)>.35f || Mathf.Abs(point.y-click.y)>.4f)continue;
                float candidate=(point-click).sqrMagnitude;
                if(candidate<distance){closest=i;distance=candidate;}
            }
            if(closest>=0)
            {
                SelectWorker(workers[closest].Id, closest); return true;
            }
            Clear();return false;
        }
        internal bool SelectResident(string id)
        {
            var workers = host.World.Construction.Workforce.WorkerSnapshots;
            for (int i = 0; i < workers.Count; i++)
                if (workers[i].Id == id && host.World.Residents.TryRead(id, out _))
                { SelectWorker(id, i); return true; }
            return false;
        }
        private void SelectWorker(string id, int index)
        {
            if (SelectedActor != id) cameraNavigation.StopFollowing();
            menu.Hide(); SelectedActor=id; selectedIndex=index; world=host.World; orderRevision=-1;
            menu.SetSelection(id,world.CharacterDisplayName(id)); menu.UpdateOrder(ReadOrder(),world.CharacterOrderQuery.IsDrafted(id));
            status.text=string.Empty;
        }
        internal void OpenAt(CellCoord cell,Vector2 screen)
        {
            if(SelectedActor==null || world!=host.World)
            {status.text="먼저 주민을 좌클릭으로 선택하세요.";return;}
            host.World.CollectCharacterOrdersAt(SelectedActor,cell,offers);
            var point=RuntimePanelUtils.ScreenToPanel(root.panel,new Vector2(screen.x,host.Selection.PointerScreenHeight-screen.y));
            menu.Show(point,offers,ReadOrder(),world.CharacterOrderQuery.IsDrafted(SelectedActor));
        }
        internal bool IsMenuOpen => menu.IsOpen;
        internal void CloseMenu() => menu.Hide();
        internal bool BlocksPointer(Vector2 screen)
        {
            if(root.panel==null)return false;
            return menu.Contains(RuntimePanelUtils.ScreenToPanel(root.panel,new Vector2(screen.x,host.Selection.PointerScreenHeight-screen.y)));
        }
        private DirectedOrderView? ReadOrder()=>SelectedActor!=null && host.World.CharacterOrderQuery.TryRead(SelectedActor,out var order)?order:null;
        private void Issue(OrderTarget target)
        {
            if(SelectedActor==null || world!=host.World)return;
            bool ok=host.World.CharacterOrderCommands.TryIssue(SelectedActor,target,out var reason);
            status.text=ok?string.Empty:reason;
            orderRevision=-1;Refresh();
        }
        private void ToggleDraft()
        {
            if(SelectedActor==null || world!=host.World)return;
            bool drafted=!world.CharacterOrderQuery.IsDrafted(SelectedActor);
            bool ok=world.CharacterOrderCommands.TrySetDrafted(SelectedActor,drafted,out var reason);
            status.text=ok?string.Empty:reason;
            orderRevision=-1;Refresh();
        }
        private void Cancel()
        {
            if(SelectedActor==null || world!=host.World)return;
            status.text=host.World.CharacterOrderCommands.TryCancel(SelectedActor,out var reason)?string.Empty:reason;
            orderRevision=-1;Refresh();
        }
        internal void Refresh()
        {
            if(world!=host.World || !host.HomePresentationVisible){Clear();world=host.World;return;}
            if(SelectedActor==null)return;
            if(!world.Construction.Workforce.TryReadWorker(SelectedActor,out var actor) || !world.Residents.TryRead(SelectedActor,out _)){Clear();return;}
            if(orderRevision!=world.CharacterOrderQuery.Revision)
            {orderRevision=world.CharacterOrderQuery.Revision;menu.UpdateOrder(ReadOrder(),world.CharacterOrderQuery.IsDrafted(SelectedActor));}
        }
        internal void StopFollowing() => cameraNavigation.StopFollowing();
        internal void FollowSelected() { if (SelectedActor != null) cameraNavigation.Follow(); }
        internal void UpdateCamera()
        {
            Vector3? target = null;
            if (world == host.World && host.HomePresentationVisible && SelectedActor != null &&
                world.Construction.Workforce.TryReadWorker(SelectedActor,out var actor))
            {
                var people = world.Construction.Workforce.WorkerSnapshots;
                if (selectedIndex < 0 || selectedIndex >= people.Count || people[selectedIndex].Id != SelectedActor)
                { selectedIndex = 0; while (selectedIndex < people.Count && people[selectedIndex].Id != SelectedActor) selectedIndex++; }
                var pose = figures.GetDisplayedWorkerPosition(actor,selectedIndex);
                target = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(pose.x,pose.y,0));
            }
            cameraNavigation.Update(target,host.HomePresentationVisible);
        }

        internal void Clear()
        {SelectedActor=null;selectedIndex=-1;menu.SetSelection(null,null);cameraNavigation.StopFollowing();orderRevision=-1;}
        public void Dispose(){Clear();menu.Dispose();cameraNavigation.Dispose();}
    }
}
