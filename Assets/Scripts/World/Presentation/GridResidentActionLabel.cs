using DungeonStory.World.Construction;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;

namespace DungeonStory.World.Presentation
{
    // A work reservation can outlive a meal or a trip for supplies. Show what is happening now.
    internal sealed class GridResidentActionLabel
    {
        private readonly GridWorldBehaviour host;
        private readonly GridWorkOrderGroups groups;
        private GridWorld World => host.World;

        internal GridResidentActionLabel(GridWorldBehaviour host, GridWorkOrderGroups groups)
        {
            this.host = host;
            this.groups = groups;
        }

        internal string Read(in ConstructionWorkerSnapshot worker)
        {
            var id = worker.Id;
            if (worker.IsCarried) return "이송되는 중";
            if (World.Bodies.TryReadVitals(id, out var vitals))
            {
                if (!vitals.IsConscious) return "의식 없음";
                if (vitals.IsDowned) return "쓰러짐";
            }
            if (worker.Paused) return "작업 일시 중지";
            if (worker.Escorting) return "포로 호송 중";
            bool moving = worker.NextCell.HasValue;
            bool known = World.Residents.TryRead(id, out var resident);
            if (known && resident.Evacuating)
                return resident.Action switch
                {
                    "Sheltering" => "대피소에서 대기 중",
                    "Finding refuge" => "대피 장소 찾는 중",
                    "No reachable refuge" => "대피 경로 없음",
                    _ => "안전한 곳으로 대피 중"
                };
            if (worker.TakingFieldMeal) return "현장에서 휴대 식량 섭취 중";
            if (worker.PreparingSupplies) return moving ? "외출 물자 챙기러 이동 중" : "외출 물자 챙기는 중";
            if (worker.Stage != ConstructionWorkerStage.Idle) return Work(worker, moving);
            if (World.CharacterOrderQuery.IsDrafted(id))
            {
                if (World.CharacterOrderQuery.TryRead(id, out var order) &&
                    order.State == CharacterOrders.DirectedOrderState.Active)
                    return moving ? "지시한 곳으로 이동 중" : "전투 명령 수행 중";
                return moving ? "전술 이동 중" : "징집 명령 대기 중";
            }
            if (known) return Routine(worker, resident, moving);
            return moving ? "이동 중" : "대기 중";
        }

        private string Work(in ConstructionWorkerSnapshot worker, bool moving)
        {
            if (worker.Stage == ConstructionWorkerStage.Harvesting) return Harvest(worker, moving);
            if (worker.Stage == ConstructionWorkerStage.Building)
            {
                var name = Site(worker.SiteId, out var kind);
                var task = kind switch
                {
                    ConstructionProjectKind.Repair => "수리",
                    ConstructionProjectKind.Rebuild => "재건",
                    ConstructionProjectKind.Demolish => "철거",
                    _ => "시공"
                };
                return AtWork(name, task, moving);
            }
            string item = string.IsNullOrEmpty(worker.Item) ? "자재" : host.Definition.ItemDisplayName(worker.Item);
            switch (worker.Stage)
            {
                case ConstructionWorkerStage.InstallingAccess:
                    if (worker.SourceId != null) return AtWork(item, "수거", moving);
                    return AtWork(item, "설치", moving);
                case ConstructionWorkerStage.GroundPickup:
                    return moving ? $"{item} 주우러 이동 중" : $"{item} 줍는 중";
                case ConstructionWorkerStage.GroundDeposit:
                    return $"{Facility(worker.SourceId) ?? "창고"}에 {item} 운반 중";
                case ConstructionWorkerStage.ToSupply:
                case ConstructionWorkerStage.ToRestockSupply:
                    return AtWork(item, "수거", moving);
                case ConstructionWorkerStage.ToSite:
                    return $"{Site(worker.SiteId, out _)}에 {item} 운반 중";
                case ConstructionWorkerStage.ToRestockDestination:
                    return $"{Facility(worker.SiteId) ?? "보급처"}에 {item} 보충 중";
                case ConstructionWorkerStage.ToRecovery:
                    return AtWork(item, "회수", moving);
                case ConstructionWorkerStage.Returning:
                    return worker.SourceId == null ? $"{item} 반납처 찾는 중" : $"{item} 반납 중";
                default:
                    return "작업 상태 확인 불가";
            }
        }

        private static string AtWork(string target, string task, bool moving) =>
            moving ? $"{target} {task}하러 이동 중" : $"{target} {task} 중";

        private string Harvest(in ConstructionWorkerSnapshot worker, bool moving)
        {
            var ground = World.Construction.Ground;
            var cell = worker.GroundPickupCell;
            if (ground.TryReadWildlifeAt(cell, out var prey) && prey.Wildlife.Hunter == worker.Id)
            {
                string animal = host.Definition.Content.HarvestDisplayName(prey.DefinitionId);
                return prey.Wildlife.Phase switch
                {
                    HuntPhase.Approach when prey.Wildlife.Mood == WildlifeMood.Dead => $"{animal} 도축하러 이동 중",
                    HuntPhase.Approach => $"{animal} 추적 중",
                    HuntPhase.Aim => $"{animal} 조준 중",
                    HuntPhase.Flight => prey.Swims ? $"{animal}에 작살 던지는 중" : $"{animal}에 활 쏘는 중",
                    HuntPhase.Reel => $"{animal} 작살 회수 중",
                    HuntPhase.Dress => $"{animal} 도축 중",
                    _ when prey.Wildlife.Mood == WildlifeMood.Dead => $"{animal} 도축 대기",
                    _ => $"{animal} 사냥 중"
                };
            }
            if (!ground.TryReadNode(cell, out var node) || node.Wildlife.Id != 0) return "채취 대상 확인 중";
            string tool = node.ExcavatesTerrain ? "excavate" : groups.Resolve(node.DefinitionId, node.OrderGroup, false).Tool;
            return AtWork(host.Definition.Content.HarvestDisplayName(node.DefinitionId), GridWorkOrderGroups.Command(tool).Label, moving);
        }

        private string Facility(string id)
        {
            if (string.IsNullOrEmpty(id) || !World.Facilities.TryGetSnapshot(id, out var node)) return null;
            return host.Definition.Content.TryReadFacilityLabel(node.Definition.Id, out var name, out _) ? name : null;
        }

        private string Site(string id, out ConstructionProjectKind kind)
        {
            var sites = World.Construction.SiteSnapshots;
            for (int i = 0; i < sites.Count; i++)
            {
                var site = sites[i];
                if (site.Id != id) continue;
                kind = site.Kind;
                if (site.Definition is BoundaryConstructionDefinition boundary) return boundary.DisplayName;
                if (host.Definition.Content.TryReadFacilityLabel(site.Definition.Id, out var label, out _)) return label;
                return "건설 현장";
            }
            kind = ConstructionProjectKind.Build;
            return Facility(id) ?? "건설 현장";
        }

        private string Routine(in ConstructionWorkerSnapshot worker, in ResidentSnapshot resident, bool moving)
        {
            var id = worker.Id;
            var target = resident.TargetId;
            var activity = resident.ActivityLabel;
            switch (resident.Action)
            {
                case "Walking to station": return $"{Facility(target) ?? "작업 장소"}까지 이동 중";
                case "Researching":
                    foreach (var topic in World.Research.Projects)
                        if (World.Research.TryRead(topic.Id, out var state) && state.ResearcherId == id)
                            return state.IsActive ? $"{topic.Label} 연구 중" : $"{topic.Label} 연구 준비 중";
                    return "연구 준비 중";
                case "Producing":
                    if (target != null && World.Facilities.TryReadProductionBank(target, out _, out var angler) && angler == id)
                        return "낚시 중";
                    if (target != null && World.Facilities.TryReadProduction(target, out var order) && !string.IsNullOrEmpty(order.Product))
                    {
                        string product = host.Definition.ItemDisplayName(order.Product);
                        if (order.IsItemService) return product + (order.IsDismantling ? " 분해 중" : " 수선 중");
                        return product + " 제작 중";
                    }
                    return "생산 준비 중";
                case "Tending crops": return $"{Facility(target) ?? "작물"} 관리 중";
                case "Extinguishing": return "화재 진압 중";
                case "Gathering information": return "정보 수집 중";
                case "At service station":
                    if (World.Shops.TryReadCookDuty(id, out bool serving)) return serving ? "음식 배달 중" : "조리 중";
                    if (World.Shops.TryReadAssignedCheckout(id, out _)) return "계산대 근무 중";
                    return "손님 응대 중";
                case "Going to facility": return $"{Facility(target) ?? "시설"}까지 이동 중";
                case "Using facility": return $"{Facility(target) ?? activity ?? "시설"} 이용 중";
                case "Waiting for discharge space": return "배출 공간 대기 중";
                case "Going to water bank": return "물 마시러 물가로 이동 중";
                case "Going to food pickup": return "음식 가지러 이동 중";
                case "Going to drink pickup": return "식수 가지러 이동 중";
                case "Going to table":
                case "Going to restaurant table": return "식탁으로 이동 중";
                case "Waiting for meal": return "음식 기다리는 중";
                case "Eating at restaurant": return "식당에서 식사 중";
                case "Eating simple meal": return "간편식 먹는 중";
                case "Eating": return "식사 중";
                case "Drinking": return "물 마시는 중";
                case "GroundRest": return "바닥에서 쉬는 중";
                case "OutdoorDefecation": return "야외에서 용변 보는 중";
                case "RoughWash": return "몸 씻는 중";
                case "Going to emergency care": return "기본 욕구 해결하러 이동 중";
                case "Going to water": return "물놀이하러 이동 중";
                case "Leaving water": return "물 밖으로 나오는 중";
                case "Water play": return "물놀이 중";
                case "Meeting": return "놀이 상대 만나러 이동 중";
                case "Waiting for partner": return "놀이 상대 기다리는 중";
                case "Running": return "술래를 피해 달리는 중";
                case "Chasing": return "술래잡기 중";
                case "Speaking": return "이야기하는 중";
                case "Listening": return "이야기 듣는 중";
                case "지하 조사": return moving ? "조사 지점으로 이동 중" : "지하 조사 중";
                case "장비 운반": return "장비 운반 중";
                case "장비 정리": return "장비 정리 중";
                case "Delivering cargo": return "화물 운반 중";
                case "Working":
                case "Idle": break;
                default:
                    if (!string.IsNullOrEmpty(resident.Action) && !resident.Action.StartsWith("Waiting for ", System.StringComparison.Ordinal))
                        return resident.Action;
                    break;
            }
            if (World.TryReadSwimming(id, worker.Cell, out _, out _)) return "수영 이동 중";
            if (moving) return "이동 중";
            if (!string.IsNullOrEmpty(resident.SelfCareStatus)) return resident.SelfCareStatus;
            return string.IsNullOrEmpty(activity) ? "대기 중" : activity;
        }
    }
}
