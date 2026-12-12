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
    internal sealed class HouseholdSleepWindow : EditorWindow
    {
        private IEnumerator<(GridWorld world, int night, string caption)> nights;
        private ToolbarButton next;
        private ToolbarToggle play;
        private Label title, first, second, message;
        private VisualElement results;

        [MenuItem("DungeonStory/검증/가족 수면")]
        private static void Open()
        {
            var window = GetWindow<HouseholdSleepWindow>();
            window.titleContent = new GUIContent("가족 수면");
            window.minSize = new Vector2(510, 300);
        }

        private void CreateGUI()
        {
            var root = rootVisualElement;
            var controls = new Toolbar();
            controls.Add(next = new ToolbarButton(Advance) { text = "다음 장면" });
            controls.Add(play = new ToolbarToggle { text = "자동 재생" });
            controls.Add(new ToolbarButton(Restart) { text = "처음부터" });
            root.Add(controls);
            root.Add(new Label("한 가구의 취침 전 저장을 다시 불러와 세 조건을 비교합니다."));
            var actors = new GroupBox("현재 장면");
            actors.Add(title = new Label());
            actors.Add(first = new Label());
            actors.Add(second = new Label());
            root.Add(actors);
            var summary = new GroupBox("기상 후 기분과 공동 수면 효과");
            summary.Add(results = new VisualElement());
            root.Add(summary);
            root.Add(message = new Label());
            Restart();
            root.schedule.Execute(() => { if (play.value) Advance(); }).Every(1200);
        }

        private void OnDisable() => nights?.Dispose();

        private void Restart()
        {
            nights?.Dispose();
            nights = HouseholdSleepTests.ThreeNights().GetEnumerator();
            results.Clear();
            title.text = "취침 전";
            first.text = second.text = message.text = "";
            next.SetEnabled(true);
            play.SetValueWithoutNotify(false);
            play.SetEnabled(true);
        }

        private void Advance()
        {
            try
            {
                if (nights.MoveNext())
                {
                    var (world, night, caption) = nights.Current;
                    title.text = $"{night}번째 밤 · {caption}";
                    first.text = Describe(world, ResidentPartnershipTests.First);
                    second.text = Describe(world, ResidentPartnershipTests.Second);
                    if (caption.EndsWith("수면 완료", StringComparison.Ordinal))
                        results.Add(new Label($"{night}번째 밤 · {Mood(world, ResidentPartnershipTests.First)} / {Mood(world, ResidentPartnershipTests.Second)}"));
                    return;
                }
                message.text = "세 밤의 기상 결과와 저장 복원을 확인했습니다.";
            }
            catch (Exception error)
            {
                message.text = error.Message;
                Debug.LogException(error);
            }
            next.SetEnabled(false);
            play.SetValueWithoutNotify(false);
            play.SetEnabled(false);
        }

        private static string Describe(GridWorld world, string id)
        {
            world.Residents.TryRead(id, out var actor);
            world.Construction.Workforce.TryReadWorker(id, out var worker);
            world.Rooms.TryGetRoom(worker.Cell, out var room);
            string state = world.Medicine.TryReadRescue(id, out var patient) && patient.Phase == RescuePhase.InBed
                ? $"{patient.BedId} 입원" : actor.UsingFacility ? $"{actor.TargetId}에서 수면" : "기상";
            return $"{id} · {state} · 방 {room.Id} ({worker.Cell.X}, {worker.Cell.Y}) · {Mood(world, id)}";
        }

        private static string Mood(GridWorld world, string id)
        {
            world.Residents.TryRead(id, out var resident);
            return $"기분 {resident.Mood:P0} (공동 수면 +{resident.SharedRestMoodBonus * 100:0.#}%p)";
        }
    }
}
