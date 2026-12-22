using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Authoring;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;
using static DungeonStory.World.Presentation.GridStatSheet;
using WorkBasis = DungeonStory.World.Presentation.DemoScenarioSO.WorkBasis;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridResidentStats
    {
        private readonly GridStatSheet sheet;
        private readonly GridWorld world;
        private readonly string actor, construction, producing, product, productionSkill;
        private readonly GridDefinitionSO definition;
        private readonly DemoScenarioSO scenario;
        private readonly Dictionary<string, string> skills = new();
        private readonly Dictionary<string, (WorkBasis basis, int order)> work = new();
        private readonly IReadOnlyList<ResidentAptitude> aptitudes;

        internal GridResidentStats(GridWorldBehaviour host, string actor, GridStatSheet sheet)
        {
            this.sheet = sheet;
            this.actor = actor;
            world = host.World;
            definition = host.Definition;
            construction = definition.Content.ConstructionSpeedId;
            world.TryReadCurrentProduction(actor, out producing, out product, out productionSkill);
            aptitudes = world.Residents.ReadAptitudes(actor);
            var session = host.GetComponent<GridSandboxTools>().DemoSession;
            scenario = session ? session.Scenario : null;
            if (!scenario) return;
            foreach (var (skill, label, _) in scenario.InspectorSkills())
                skills[skill.Id] = string.IsNullOrWhiteSpace(label) ? skill.name : label;
            foreach (var (id, basis) in scenario.WorkStats()) work.Add(id, (basis, work.Count));
        }

        internal void Build()
        {
            var groups = new Dictionary<string, List<KeyValuePair<string, CharacterPerformance>>>();
            foreach (var pair in world.PerformanceFormulas())
            {
                var formula = pair.Value;
                string key = formula.Domain switch
                {
                    PerformanceDomain.Work when formula.Channel == PerformanceChannel.Speed => "work",
                    PerformanceDomain.Work when formula.Channel == PerformanceChannel.AccidentRisk => "risk",
                    PerformanceDomain.Work => "output",
                    PerformanceDomain.Composite => "general",
                    PerformanceDomain.Combat => "combat",
                    PerformanceDomain.Medical => "medical",
                    _ => "life"
                };
                if (!groups.TryGetValue(key, out var group)) groups.Add(key, group = new());
                group.Add(pair);
            }
            void Tab(string key, string title)
            {
                if (groups.TryGetValue(key, out var items)) sheet.Group(key, title, () =>
                {
                    foreach (var pair in items) Add(pair.Key, pair.Value);
                });
            }
            if (groups.TryGetValue("work", out var speeds))
                groups["work"] = speeds.OrderBy(pair => work.TryGetValue(pair.Key, out var entry) ? entry.order : int.MaxValue).ToList();
            Tab("general", "신체 능력");
            Tab("work", "작업 속도");
            Tab("output", "작업 효과");
            Tab("risk", "사고 위험");
            Tab("combat", "전투");
            Tab("medical", "의료");
            Tab("life", "생활과 사회");
        }

        private static string Name(CharacterPerformance formula) => formula.DisplayName
            .Replace(" · 작업 속도", " 속도").Replace(" · ", " ");

        private static string Format(CharacterPerformance formula, double value) =>
            formula.Channel is PerformanceChannel.AccidentRisk or PerformanceChannel.SuccessChance ? Times(value) : Percent(value);

        private void Add(string id, CharacterPerformance formula)
        {
            var basis = work.TryGetValue(id, out var entry) ? entry.basis : WorkBasis.Standard;
            string primary = null, secondary = null, caption = null, source = null;
            bool active = producing == id;
            bool applyGear = basis == WorkBasis.Craft || active && productionSkill == null;
            if (basis is WorkBasis.Weapon or WorkBasis.Hunt)
            {
                bool hunt = basis == WorkBasis.Hunt;
                string combat = world.CombatWorkSkill(actor, hunt, out var item, out var assigned, out var borrowed);
                if (formula.SelectPrimary) primary = combat;
                if (formula.SelectSecondary) secondary = combat;
                caption = assigned ? borrowed ? "빌린 사냥 도구" : "사냥 도구" : item != null ? "착용 무기" : "계산 기준";
                source = item != null ? definition.ItemDisplayName(item) : hunt ? "원거리 사냥" : "맨손";
            }
            else if (active)
            {
                secondary = productionSkill;
                caption = "제작 중";
                source = definition.ItemDisplayName(product);
            }
            else if (basis == WorkBasis.CompoundCraft)
            {
                foreach (string skill in scenario.PreviewSkills(formula.Secondary, world, actor))
                {
                    if (secondary != null) { secondary = null; break; }
                    secondary = skill;
                }
                if (secondary != null) { caption = "보조 기술"; source = SkillName(secondary); }
            }
            if (basis == WorkBasis.Standard && formula.RequiresContext && !active)
            {
                sheet.Stat(id, Name(formula), "조건별", () => Context(id, formula));
                return;
            }
            bool attackSpeed = basis == WorkBasis.Hunt && formula.Channel == PerformanceChannel.Speed;
            double gear = attackSpeed ? world.HuntingAttackFactor(actor) : applyGear ? world.EquipmentWorkFactor(actor) : 1;
            bool known = world.TryReadPerformance(actor, id, primary, secondary, out double value);
            sheet.Stat(id, Name(formula), known ? Format(formula, value * gear) : "불가", () =>
            {
                Explain(id, formula, primary, secondary, caption, source, applyGear || attackSpeed && gear != 1 ? gear : null,
                    attackSpeed ? "공격 속도" : "장비");
            }, active || producing == null && id == construction);
        }

        private void Context(string id, CharacterPerformance formula)
        {
            // These formulas receive proficiency IDs from the action, not from the resident.
            string primary = null, secondary = null;
            bool choices = false;
            void Refresh()
            {
                if (formula.SelectPrimary && primary == null || formula.SelectSecondary && secondary == null) return;
                sheet.ContextChanged(() => Explain(id, formula, primary, secondary));
            }
            void Pick(string selector, string caption, Action<string> set)
            {
                var ids = new List<string>(scenario.PreviewSkills(selector, world, actor));
                if (ids.Count == 0) { sheet.Note("비교할 기술이 지정되지 않았습니다."); return; }
                if (ids.Count == 1) { set(ids[0]); return; }
                if (!choices)
                {
                    sheet.Section(Name(formula) + " 미리보기");
                    sheet.Note("비교할 기술을 선택하세요. 실제 적용 기술은 작업과 장비에 따라 달라집니다.");
                    choices = true;
                }
                sheet.ContextChoice(caption, ids.ConvertAll(SkillName), index =>
                {
                    if (index < 0 || index >= ids.Count) return;
                    set(ids[index]);
                    Refresh();
                });
            }
            if (!scenario) { sheet.Note("기술을 비교할 시나리오가 없습니다."); return; }
            if (formula.SelectPrimary) Pick(formula.Primary, "주 기술", skill => primary = skill);
            if (formula.SelectSecondary) Pick(formula.Secondary, "보조 기술", skill => secondary = skill);
            if (!choices) Refresh();
        }

        private string SkillName(string id) => skills.TryGetValue(id, out string label) ? label : id;

        private void Explain(string id, CharacterPerformance formula, string primary, string secondary,
            string caption = null, string source = null, double? gear = null, string factorName = "장비")
        {
            if (!world.TryExplainPerformance(actor, id, out var report, primary, secondary))
            {
                sheet.Result(Name(formula), "계산 불가");
                sheet.Note("해당 신체 능력 또는 기술을 확인할 수 없습니다.");
                return;
            }
            sheet.Result(Name(formula), report.Blocked ? "수행 불가" : Format(formula, report.Value * (gear ?? 1)));
            if (caption != null) sheet.Row(caption, null, source);
            if (!report.Blocked)
            {
                var active = new HashSet<string>();
                if (report.AptitudeFactor != 1)
                    foreach (var skill in report.Skills)
                        foreach (var aptitude in aptitudes)
                            if (skill.Id == aptitude.SkillId) active.Add(aptitude.SkillId);
                sheet.Factors(("기본값", Percent(report.BaseValue)),
                    (report.Inverted ? "신체 역수" : "신체 능력", Times(report.BodyFactor)),
                    (report.Skills.Count > 0 ? "숙련도" : null, Times(report.SkillFactor)),
                    (report.TraitFactor != 1 ? "특성" : null, Times(report.TraitFactor)),
                    (report.AptitudeFactor != 1 ? "적성" : null, Times(report.AptitudeFactor)),
                    (gear.HasValue ? factorName : null, Times(gear ?? 1)));
                if (report.Skills.Count > 0)
                {
                    sheet.Columns("숙련도", "반영 비율", "배율");
                    foreach (var skill in report.Skills)
                    {
                        var progress = new ProficiencyProgress(skill.Xp);
                        string label = SkillName(skill.Id);
                        bool talented = active.Contains(skill.Id);
                        var row = sheet.Row($"{label}   Lv.{progress.Level}" + (talented ? "   적성" : ""), Percent(skill.Weight), Times(skill.Factor));
                        row.EnableInClassList("stat-talent", talented);
                        row.tooltip = $"경험치 {skill.Xp:0.##}에 따른 배율 {Times(skill.Factor)}";
                    }
                }
            }
            sheet.Columns("신체 능력", "반영 비율", "현재값");
            foreach (var input in report.Inputs)
            {
                string limit = input.Blocked ? $"최소 {Percent(input.Minimum)} 필요" : Percent(input.Weight);
                sheet.Expand(input.Id, input.Label, limit, Percent(input.Value), panel =>
                {
                    if (input.Minimum > 0) sheet.Row("필수 조건", "최소", Percent(input.Minimum), panel);
                    if (double.IsFinite(input.Ceiling)) sheet.Row("수행 상한", "25% + 현재값 × 0.75", Percent(input.Ceiling), panel);
                    if (!world.Bodies.TryExplainCapacity(actor, input.Id, out var detail)) return;
                    bool? factors = null;
                    foreach (var part in detail.Parts)
                    {
                        if (factors != part.IsFactor)
                        {
                            factors = part.IsFactor;
                            sheet.Row(part.IsFactor ? "보조 부위" : "신체 부위", "비중 × 기능", part.IsFactor ? "보조 배율" : "기여도", panel)
                                .AddToClassList("stat-columns");
                        }
                        string cause = part.ImplantLabel ?? (part.HasLocalIllness ? "질환" : part.Damaged ? "손상" : null);
                        string label = cause == null ? part.Label : $"{part.Label} ({cause})";
                        var row = sheet.Row(label, $"{Percent(part.Weight)} × {Percent(part.EffectiveFactor)}", Percent(part.Contribution), panel);
                        row.tooltip = $"{label}의 기본 비중에 현재 기능을 곱한 값입니다.";
                    }
                    foreach (var modifier in detail.Modifiers) sheet.Row(modifier.Label, null, Times(modifier.Multiplier), panel);
                    sheet.Row("최종 수치", null, Percent(detail.Value), panel);
                });
            }
            if (report.Blocked) return;
            var average = sheet.Row("가중 평균", double.IsFinite(report.Ceiling) ? $"수행 상한   {Percent(report.Ceiling)}" : null, Percent(report.BodyAverage));
            average.tooltip = "각 능력에 반영 비율을 곱해 합산하고, 수행 상한을 넘으면 상한을 적용합니다.";
            if (formula.Channel == PerformanceChannel.AccidentRisk || formula.Channel == PerformanceChannel.SuccessChance)
                sheet.Note("확률을 계산할 때 사용하는 상대 배율입니다.");
            if (report.Inverted) sheet.Note("신체 능력은 최소 5%로 제한하고 역수를 곱합니다.");
        }
    }
}
