using System;
using System.Collections.Generic;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Runtime;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    internal sealed class FamilyPlanningWindow : EditorWindow
    {
        private IEnumerator<(GridWorld world, int scenario, string moment, string subject, double elapsed)> frames;
        private ToolbarButton next, skip;
        private ToolbarToggle play;
        private Label current, first, second, result;
        private VisualElement history;
        private int scenario;

        [MenuItem("DungeonStory/검증/피임 수술과 임신")]
        private static void Open()
        {
            var window = GetWindow<FamilyPlanningWindow>();
            window.titleContent = new GUIContent("피임 수술과 임신");
            window.minSize = new Vector2(520, 350);
        }

        private void CreateGUI()
        {
            var root = rootVisualElement;
            var bar = new Toolbar();
            bar.Add(next = new ToolbarButton(() => Advance(false)) { text = "다음 장면" });
            bar.Add(skip = new ToolbarButton(() => Advance(true)) { text = "다음 비교" });
            bar.Add(play = new ToolbarToggle { text = "자동 재생" });
            bar.Add(new ToolbarButton(ResetTrial) { text = "처음부터" });
            root.Add(bar);
            root.Add(new Label("한 가구의 취침 전 저장으로 비교합니다. 임신 추첨 시드는 1입니다."));
            var actors = new GroupBox("현재 장면");
            actors.Add(current = new Label());
            actors.Add(first = new Label());
            actors.Add(second = new Label());
            root.Add(actors);
            var summary = new GroupBox("비교 결과");
            summary.Add(history = new VisualElement());
            root.Add(summary);
            root.Add(result = new Label());
            ResetTrial();
            root.schedule.Execute(() => { if (play.value) Advance(false); }).Every(700);
        }

        private void OnDisable() => frames?.Dispose();

        private void ResetTrial()
        {
            frames?.Dispose();
            frames = FamilyPlanningTests.Frames().GetEnumerator();
            scenario = 0;
            current.text = "취침 전";
            first.text = second.text = result.text = "";
            history.Clear();
            next.SetEnabled(true);
            skip.SetEnabled(true);
            play.SetValueWithoutNotify(false);
            play.SetEnabled(true);
        }

        private void Advance(bool nextScenario)
        {
            int previous = scenario;
            try
            {
                while (frames.MoveNext())
                {
                    var (world, number, moment, subject, elapsed) = frames.Current;
                    scenario = number;
                    current.text = $"{CaseName(number)} · {Moment(moment)} · {elapsed:F1}초";
                    first.text = Describe(world, ResidentPartnershipTests.First);
                    second.text = Describe(world, ResidentPartnershipTests.Second);
                    bool eligible = world.Bodies.CanConceiveTogether(ResidentPartnershipTests.First, ResidentPartnershipTests.Second);
                    current.text += eligible ? " · 현재 임신 가능" : " · 현재 임신 불가";
                    if (moment == "wake" || moment == "arrived")
                    {
                        string outcome = moment == "arrived" ? $"{subject} 도착 {elapsed:F1}초" :
                            world.Bodies.TryReadPregnancy(subject, out _) ? $"{subject} 임신" : "두 주민 모두 임신 없음";
                        history.Add(new Label($"{CaseName(number)} · {outcome}"));
                    }
                    if (!nextScenario || scenario != previous) return;
                }
                result.text = "세 수면 조건과 동일 경로의 보행 비교를 마쳤습니다.";
            }
            catch (Exception error) { result.text = error.Message; Debug.LogException(error); }
            next.SetEnabled(false);
            skip.SetEnabled(false);
            play.SetValueWithoutNotify(false);
            play.SetEnabled(false);
        }

        private static string Describe(GridWorld world, string id)
        {
            world.Construction.Workforce.TryReadWorker(id, out var resident);
            string contraception = world.Bodies.IsContracepted(id) ? "피임 수술 받음" : "피임 수술 받지 않음";
            string stage = world.Bodies.TryReadPregnancy(id, out var body) ? $"{body.Stage} {body.Progress:P0}" : "임신 없음";
            world.Bodies.TryReadAge(id, out var age);
            double x = resident.Cell.X + ((resident.NextCell?.X ?? resident.Cell.X) - resident.Cell.X) * resident.TravelFraction;
            return $"{id} · {(int)age.Years}세 · {contraception} · {stage} · 위치 ({x:F1}, {resident.Cell.Y})";
        }

        private static string CaseName(int number) => number switch
        {
            1 => "피임 수술 후 취침", 2 => "임신 가능 연령 지남", 3 => "두 주민의 임신 가능 조건 충족",
            4 => "초기 보행", 5 => "후기 보행", _ => throw new ArgumentOutOfRangeException(nameof(number))
        };

        private static string Moment(string moment) => moment switch
        {
            "sleep" => "함께 수면 중", "wake" => "기상", "start" => "출발",
            "moving" => "이동 중", "arrived" => "침대 도착", _ => moment
        };
    }
}
