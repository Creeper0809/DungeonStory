using System;
using System.Collections.Generic;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Environment;
using DungeonStory.World.Relationships;
using DungeonStory.World.Runtime;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    internal sealed partial class ResidentPartnershipWindow : EditorWindow
    {
        private const string First = ResidentPartnershipTests.First, Second = ResidentPartnershipTests.Second;
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        private GridWorld world;
        private ToolbarToggle run;
        private ToolbarButton next;
        private PopupField<int> speed;
        private Label clock, first, second, status;
        private VisualElement history;
        private bool seeking;
        private long steps, stopAtStep;
        private string previousPhase;

        [MenuItem("DungeonStory/검증/주민 관계")]
        private static void Open()
        {
            var window = GetWindow<ResidentPartnershipWindow>();
            window.titleContent = new GUIContent("주민 관계");
            window.minSize = new Vector2(420, 240);
        }

        private void CreateGUI()
        {
            var root = rootVisualElement;
            var bar = new Toolbar();
            run = new ToolbarToggle { text = "자동 진행" };
            run.RegisterValueChangedCallback(_ => seeking = false);
            bar.Add(run);
            next = new ToolbarButton(SeekNext) { text = "다음 변화" };
            bar.Add(next);
            bar.Add(new ToolbarButton(ResetWorld) { text = "처음부터" });
            root.Add(bar);
            speed = new PopupField<int>("자동 진행 배속", new List<int> { 1, 10, 60 }, defaultValue: 10);
            root.Add(speed);
            clock = new Label();
            root.Add(clock);
            var residents = new GroupBox("주민별 관계");
            residents.Add(first = new Label());
            residents.Add(second = new Label());
            root.Add(residents);
            var changes = new GroupBox("관계 변화");
            history = new VisualElement();
            changes.Add(history);
            root.Add(changes);
            root.Add(status = new Label());
            ResetWorld();
            root.schedule.Execute(Advance).Every(100);
        }

        private void ResetWorld()
        {
            run.SetValueWithoutNotify(false);
            seeking = false;
            world = null;
            steps = 0;
            status.text = "";
            history.Clear();
            try
            {
                world = ResidentPartnershipTests.CreatePairWorld();
                previousPhase = Phase();
                Record(previousPhase);
                Refresh();
            }
            catch (Exception error) { ShowFailure(error); }
        }

        private void SeekNext()
        {
            run.SetValueWithoutNotify(false);
            seeking = true;
            stopAtStep = steps + 1800;
            status.text = "다음 관계 변화까지 진행 중";
            Refresh();
        }

        private void Advance()
        {
            if (world == null || !seeking && !run.value) return;
            try
            {
                int batchSize = seeking ? 60 : speed.value;
                for (int i = 0; i < batchSize; i++)
                {
                    world.Tick(.1, Air);
                    steps++;
                    string phase = Phase();
                    if (phase != previousPhase)
                    {
                        previousPhase = phase;
                        Record(phase);
                        status.text = "";
                        if (IsHousehold()) run.SetValueWithoutNotify(false);
                        bool stop = seeking || !run.value;
                        seeking = false;
                        if (stop) break;
                    }
                    else if (seeking && steps >= stopAtStep)
                    {
                        seeking = false;
                        status.text = "게임 시간 180초 동안 관계 단계가 바뀌지 않았습니다.";
                        break;
                    }
                }
                Refresh();
            }
            catch (Exception error) { ShowFailure(error); }
        }

        private void Refresh()
        {
            clock.text = $"별도 테스트 월드 · {steps * .1:0.0}초 · {(world.Residents.IsFreeTime ? "자유 시간" : "근무 시간")}";
            first.text = ResidentLine(First, Second);
            second.text = ResidentLine(Second, First);
            bool complete = IsHousehold();
            next.SetEnabled(!seeking && !complete);
            run.SetEnabled(!complete);
        }

        private string ResidentLine(string id, string other)
        {
            bool paired = world.Residents.TryReadPartnership(id, out string partner, out var stage);
            int affinity = world.Residents.AffinityBetween(id, other);
            string phase = Name(stage, affinity);
            string line = paired ? $"{id} · {partner}와 {phase} · 호감도 {affinity}" : $"{id} · {phase} · {other}에 대한 호감도 {affinity}";
            return world.Residents.TryReadHousehold(id, out var household)
                ? $"{line} · 가구원 {string.Join(", ", world.Residents.GetHouseholdMembers(household))}" : line;
        }

        private void Record(string phase) => history.Add(new Label(
            $"{steps * .1:0.0}초   {phase}   ·   호감도 {world.Residents.AffinityBetween(First, Second)}"));

        private string Phase()
        {
            if (IsHousehold()) return "가정";
            world.Residents.TryReadPartnership(First, out _, out var stage);
            return Name(stage, world.Residents.AffinityBetween(First, Second));
        }

        private bool IsHousehold() => world.Residents.TryReadHousehold(First, out var home) &&
            world.Residents.TryReadHousehold(Second, out var otherHome) && home == otherHome;

        private static string Name(PartnershipStage stage, int affinity) => stage switch
        {
            PartnershipStage.Dating => "연애",
            PartnershipStage.Married => "결혼",
            PartnershipStage.None => affinity > 0 ? "호감" : "중립",
            _ => stage.ToString()
        };

        private void ShowFailure(Exception error)
        {
            seeking = false;
            run.SetValueWithoutNotify(false);
            run.SetEnabled(false);
            next.SetEnabled(false);
            status.text = error.Message;
            Debug.LogException(error);
        }
    }
}
