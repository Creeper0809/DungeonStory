using System.Collections.Generic;
using System.Linq;
using System.Text;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridDiningPanel
    {
        private readonly VisualElement settings, buffetPlan;
        private readonly DropdownField menu, cook;
        private readonly Button assignCook, stopRefill;
        private readonly List<string> cookCandidates = new();
        private readonly IntegerField price, wallet, buffetStart, buffetTarget;
        private readonly Label summary, buffetCounts;
        private GridWorld world;
        private string kitchen;
        private long placement;

        private readonly GridWorldBehaviour host;

        internal GridDiningPanel(VisualElement toolbar, GridWorldBehaviour host)
        {
            this.host = host;
            settings = toolbar.Q("dining-settings");
            menu = settings.Q<DropdownField>("dining-menu");
            cook = settings.Q<DropdownField>("dining-cook");
            cook.formatListItemCallback = cook.formatSelectedValueCallback = id => world?.CharacterDisplayName(id);
            menu.formatListItemCallback = menu.formatSelectedValueCallback = MenuLabel;
            assignCook = settings.Q<Button>("facility-dining-cook");
            price = settings.Q<IntegerField>("dining-price");
            price.label = "판매가";
            price.tooltip = "0 G이면 무료 제공";
            wallet = settings.Q<IntegerField>("dining-wallet");
            summary = settings.Q<Label>("dining-status");
            buffetPlan = settings.Q("buffet-plan");
            buffetStart = buffetPlan.Q<IntegerField>("buffet-start");
            buffetTarget = buffetPlan.Q<IntegerField>("buffet-target");
            buffetCounts = buffetPlan.Q<Label>("buffet-counts");
            stopRefill = buffetPlan.Q<Button>("facility-buffet-cancel");
            HudIcons.Apply(settings.Q<Button>("facility-dining-list"), "coin", true, 16);
            HudIcons.Apply(settings.Q<Button>("facility-dining-unlist"), "cancel", true, 16);
            HudIcons.Apply(assignCook, "villager", true, 16);
            HudIcons.Apply(buffetPlan.Q<Button>("facility-buffet-apply"), "stew", true, 16);
            HudIcons.Apply(stopRefill, "pause", true, 16);
            settings.style.display = DisplayStyle.None;
        }

        internal void Hide()
        {
            if (kitchen == null) return;
            menu.UnregisterValueChangedCallback(SelectMenu);
            kitchen = null;
            world = null;
            settings.style.display = DisplayStyle.None;
        }

        internal void Unbind()
        {
            Hide();
            menu.formatListItemCallback = menu.formatSelectedValueCallback = null;
            cook.formatListItemCallback = cook.formatSelectedValueCallback = null;
        }

        internal void Refresh(GridWorld current, in FacilitySnapshot facility)
        {
            if (!facility.Definition.IsRestaurantKitchen) { Hide(); return; }
            var shops = current.Shops;
            var recipes = shops.Menus(facility.Id);
            if (world != current || placement != facility.PlacementRevision || kitchen != facility.Id)
            {
                Hide();
                kitchen = facility.Id;
                world = current;
                placement = facility.PlacementRevision;
                var dishes = new List<string>(recipes.Count);
                foreach (var dish in recipes) dishes.Add(dish.Id);
                GridSandboxTools.SetChoices(menu, dishes);
                foreach (var dish in recipes)
                    if (shops.TryReadBuffetPlan(kitchen, dish.Id, out var plan) && plan.Selected)
                    {
                        menu.SetValueWithoutNotify(dish.Id);
                        break;
                    }
                LoadDish();
                menu.RegisterValueChangedCallback(SelectMenu);
                settings.style.display = DisplayStyle.Flex;
            }
            else RefreshBuffetPlan(false);
            bool staffed = shops.TryReadCook(kitchen, out var resident);
            bool pinned = shops.TryReadFixedStaff(kitchen, out _);
            bool needsCook = facility.Definition.RequiresProductionResident;
            cook.style.display = assignCook.style.display = needsCook ? DisplayStyle.Flex : DisplayStyle.None;
            cookCandidates.Clear();
            if (needsCook && !pinned)
            {
                var workers = world.Construction.Workforce.WorkerSnapshots;
                for (int i = 0; i < workers.Count; i++)
                {
                    string id = workers[i].Id;
                    if (shops.CanAssignCook(kitchen, id)) cookCandidates.Add(id);
                }
            }
            if (!cookCandidates.SequenceEqual(cook.choices))
                GridSandboxTools.SetChoices(cook, new List<string>(cookCandidates));
            cook.SetEnabled(cookCandidates.Count > 0);
            assignCook.SetEnabled(cookCandidates.Count > 0);
            var text = new StringBuilder(facility.Definition.BuffetTarget > 0 ? "뷔페 · " : string.Empty);
            if (needsCook)
                text.Append(staffed ? pinned ? "고정 담당 배정됨" : "담당 자동 배정됨" : "조리 담당 대기");
            else text.Append(facility.Definition.PreparesMeals ? "무인 조리" : "완성 음식 진열");
            foreach (var recipe in recipes)
            {
                if (recipe.Id != menu.value) continue;
                bool offered = shops.TryReadMenuOffer(kitchen, recipe.Id, out int listed);
                text.Append(" · ");
                if (!shops.IsMenuUnlocked(kitchen, recipe.Id)) text.Append("연구 필요");
                else if (!offered) text.Append("제공 중지");
                else if (listed == 0) text.Append("무료 제공");
                else text.Append(listed).Append(" G");
                if (recipe.BuffetTarget > 0)
                    text.Append(" · 판매 가능 ").Append(facility.Inventory.Available(recipe.Item)).Append("개");
            }
            summary.text = text.ToString();
        }

        private string MenuLabel(string id)
        {
            if (world != null && kitchen != null)
                foreach (var recipe in world.Shops.Menus(kitchen))
                    if (recipe.Id == id) return host.Definition.ItemDisplayName(recipe.Item);
            return string.Empty;
        }

        private void SelectMenu(ChangeEvent<string> _) => LoadDish();

        private void LoadDish()
        {
            RefreshBuffetPlan(true);
            if (menu.index < 0) return;
            var recipe = world.Shops.Menus(kitchen)[menu.index];
            bool offered = world.Shops.TryReadMenuOffer(kitchen, recipe.Id, out int listed);
            price.SetValueWithoutNotify(offered ? listed : recipe.Price);
        }

        private void RefreshBuffetPlan(bool loadFields)
        {
            if (menu.value == null || !world.Shops.TryReadBuffetPlan(kitchen, menu.value, out var plan))
            {
                buffetPlan.style.display = DisplayStyle.None;
                return;
            }
            buffetPlan.style.display = DisplayStyle.Flex;
            if (loadFields)
            {
                buffetStart.SetValueWithoutNotify(plan.Start);
                buffetTarget.SetValueWithoutNotify(plan.Target);
            }
            stopRefill.SetEnabled(!plan.Paused);
            string selection = plan.Paused ? "보충 중지" : plan.Selected ? "보충 대상" : "보충 제외";
            bool prepares = world.Facilities.TryGetSnapshot(kitchen, out var station) && station.Definition.PreparesMeals;
            buffetCounts.text = prepares ? $"{selection} · 완성 {plan.Ready}개 · 조리 중 {plan.InProgress}개 · 남음 {plan.Remaining}개"
                : $"{selection} · 진열 {plan.Ready}개 · 보충 {plan.Remaining}개";
        }

        internal string Choose(string action, GridWorld current, string selected, ref string mode)
        {
            if (kitchen == null || kitchen != selected || world != current ||
                !current.Facilities.TryGetSnapshot(kitchen, out var live) || live.PlacementRevision != placement)
                return "완성된 주방을 선택하세요.";
            var shops = world.Shops;
            if ((action == "facility-buffet-apply" || action == "facility-dining-list" || action == "facility-dining-admit") &&
                menu.value != null && !shops.IsMenuUnlocked(kitchen, menu.value))
                return "연구 완료 후 제공할 수 있습니다.";
            switch (action)
            {
                case "facility-buffet-apply":
                    if (menu.value == null || !shops.TrySetBuffetPlan(kitchen, menu.value, buffetStart.value, buffetTarget.value))
                        return "보충 시작 수량과 목표 수량을 확인하세요.";
                    RefreshBuffetPlan(true);
                    return string.Empty;
                case "facility-buffet-cancel":
                    if (!shops.TryCancelBuffetPlan(kitchen)) return "중지할 뷔페 보충 계획이 없습니다.";
                    RefreshBuffetPlan(false);
                    return string.Empty;
                case "facility-dining-cook":
                    return cook.value != null && shops.TryAssignCook(kitchen, cook.value) ? string.Empty
                        : "조리를 맡을 수 있는 주민을 선택하세요.";
                case "facility-dining-unlist":
                    return menu.value != null && shops.TrySetMenuOffer(kitchen, menu.value, false, 0)
                        ? string.Empty : "판매를 중지할 요리를 선택하세요.";
                case "facility-dining-list":
                    if (menu.value == null || price.value < 0) return "요리를 선택하고 0 이상의 가격을 입력하세요.";
                    return shops.TrySetMenuOffer(kitchen, menu.value, true, price.value)
                        ? string.Empty
                        : "현재 이 판매가를 적용할 수 없습니다.";
                case "facility-dining-admit":
                    if (menu.value == null || !shops.TryReadMenuOffer(kitchen, menu.value, out _)) return "선택한 요리를 먼저 판매 등록하세요.";
                    mode = action;
                    return "손님이 들어올 입구를 선택하세요.";
                default: return string.Empty;
            }
        }

        internal string Admit(GridWorld current, CellCoord entry) =>
            world == current && kitchen != null && menu.value != null && current.Shops.TryAdmitDiner(entry, wallet.value, kitchen, menu.value)
                ? "손님 입장" : "입장 불가 · 판매가·예산·조리 담당·식탁·이동 경로를 확인하세요.";
    }
}
