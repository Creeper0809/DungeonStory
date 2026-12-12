using System;
using System.Collections.Generic;
using System.Text;
using DungeonStory.World.Intelligence;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridInformationPanel
    {
        private readonly GridWorldBehaviour host;
        private readonly Foldout panel = new() { name = "campaign-information", text = "정보 수집 · 보고서", value = false };
        private readonly DropdownField method = new("수집 방법"), offer = new("정보원과 주제");
        private readonly Label terms = Text(""), outcome = Text(""), reports = Text("");
        private readonly VisualElement requests = new();
        private readonly Button request;
        private readonly List<InformationMethod> methods = new();
        private readonly List<InformationOffer> offers = new();
        private IInformationOffice office;
        private string shownRequests;

        internal GridInformationPanel(GridWorldBehaviour host, VisualElement parent)
        {
            this.host = host;
            terms.name = "information-terms"; outcome.name = "information-result"; reports.name = "information-reports";
            requests.name = "information-requests";
            panel.AddToClassList("information-panel");
            var sheet = Resources.Load<StyleSheet>("GridInformationPanel");
            if (sheet != null) panel.styleSheets.Add(sheet);
            var row = new VisualElement(); row.AddToClassList("information-options");
            method.name = "information-method"; offer.name = "information-offer";
            row.Add(method); row.Add(offer);
            request = new Button(Request) { name = "information-request", text = "정보 수집 요청" };
            request.AddToClassList("campaign-primary"); row.Add(request);
            var body = new ScrollView(ScrollViewMode.Vertical) { name = "information-scroll" };
            body.style.maxHeight = 500;
            body.Add(row); body.Add(terms); body.Add(outcome);
            body.Add(Text("진행 중인 탐문")); body.Add(requests);
            body.Add(Text("최근 보고와 예상")); body.Add(reports); panel.Add(body);
            parent.Add(panel);
            method.RegisterValueChangedCallback(MethodChanged);
            offer.RegisterValueChangedCallback(OfferChanged);
            panel.RegisterValueChangedCallback(FoldChanged);
        }

        private static Label Text(string value)
        {
            var label = new Label(value) { enableRichText = false };
            label.AddToClassList("information-text"); return label;
        }

        internal void Refresh(bool visible)
        {
            var current = host.World.Information;
            panel.EnableInClassList("information-hidden", !visible || !current.Knowledge.IsEnabled);
            if (office != current)
            {
                office = current; methods.Clear(); shownRequests = null; outcome.text = "";
                var labels = new List<string>();
                foreach (var item in office.Methods) { methods.Add(item); labels.Add(item.Label); }
                method.choices = labels;
                method.SetValueWithoutNotify(labels.Count > 0 ? labels[0] : "");
                offers.Clear(); offer.SetValueWithoutNotify("");
            }
            if (!visible || !panel.value || !office.Knowledge.IsEnabled) return;
            RefreshOffers(); RefreshRequests(); RefreshReports();
        }

        private void FoldChanged(ChangeEvent<bool> evt) => Refresh(true);
        private void MethodChanged(ChangeEvent<string> evt) { offers.Clear(); offer.SetValueWithoutNotify(""); RefreshOffers(); }
        private void OfferChanged(ChangeEvent<string> evt) => UpdateTerms();
        private InformationMethod ChosenMethod => method.index >= 0 && method.index < methods.Count ? methods[method.index] : null;

        private void RefreshOffers()
        {
            if (office == null) return;
            var selected = ChosenMethod;
            var available = selected == null ? Array.Empty<InformationOffer>() : office.Offers(selected.Id);
            string previousSource = offer.index >= 0 && offer.index < offers.Count ? offers[offer.index].SourceId : null;
            string previousSubject = offer.index >= 0 && offer.index < offers.Count ? offers[offer.index].Subject : null;
            var labels = new List<string>(); offers.Clear(); int selectedIndex = -1;
            foreach (var item in available)
            {
                if (item.SourceId == previousSource && item.Subject == previousSubject) selectedIndex = offers.Count;
                offers.Add(item); labels.Add(item.SourceLabel + " · " + item.SubjectLabel);
            }
            offer.choices = labels;
            if (selectedIndex < 0 && labels.Count > 0) selectedIndex = 0;
            offer.SetValueWithoutNotify(selectedIndex < 0 ? "" : labels[selectedIndex]);
            UpdateTerms();
        }

        private void UpdateTerms()
        {
            var chosen = ChosenMethod;
            request.SetEnabled(chosen != null && offers.Count > 0);
            terms.text = chosen == null ? "사용할 수 있는 수집 방법이 없습니다." :
                $"비용 {chosen.Price} · 대면 작업 {chosen.RequiredWork:0.#}초 · 보고 유효 기간 {chosen.Lifetime:0.#}초" +
                (offers.Count == 0 ? "\n현재 응할 수 있는 정보원이 없습니다." : "");
        }

        private void Request()
        {
            var chosen = ChosenMethod; int index = offer.index;
            if (chosen == null || index < 0 || index >= offers.Count) return;
            var source = offers[index];
            bool ok = office.TryRequest(chosen.Id, source.SourceId, source.Subject, out var reason);
            outcome.text = ok ? chosen.RequiredWork > 0 ? "탐문을 접수했습니다. 정보 담당 주민이 정보원을 찾아갑니다." : "정보를 받았습니다." : reason;
            Refresh(true);
        }

        private void Cancel(long id)
        {
            bool ok = office.TryCancel(id, out var reason);
            outcome.text = ok ? "탐문을 취소했습니다." : reason; Refresh(true);
        }

        private void RefreshRequests()
        {
            var current = office.Requests; var signature = new StringBuilder();
            foreach (var item in current) signature.Append(item.Id).Append(item.Label).Append(item.Worker).Append(item.Problem).AppendFormat("{0:P0}", item.Progress);
            string text = signature.ToString(); if (text == shownRequests) return;
            shownRequests = text; requests.Clear();
            if (current.Count == 0) requests.Add(Text("진행 중인 탐문이 없습니다."));
            foreach (var item in current)
            {
                var row = new VisualElement(); row.AddToClassList("information-options");
                row.Add(Text($"{item.Label} · {item.Progress:P0} · " + (string.IsNullOrEmpty(item.Worker) ? "담당자 대기" : item.Worker) +
                    (string.IsNullOrEmpty(item.Problem) ? "" : " · " + item.Problem)));
                long id = item.Id; row.Add(new Button(() => Cancel(id)) { text = "취소" }); requests.Add(row);
            }
        }

        private void RefreshReports()
        {
            var archive = office.Knowledge; var lines = new StringBuilder();
            var forecasts = new HashSet<string>(StringComparer.Ordinal);
            var rows = archive.Reports;
            for (int i = rows.Count - 1; i >= Math.Max(0, rows.Count - 6); i--)
            {
                var report = rows[i];
                lines.Append(report.SourceLabel)
                    .AppendFormat(" · 관측 {0:0.#}초 전 · 수신 {1:0.#}초 전", archive.Now - report.ObservedAt, archive.Now - report.ReceivedAt)
                    .Append(report.ExpiresAt == double.MaxValue ? " · 기한 없음" : report.ExpiresAt <= archive.Now ? " · 오래된 정보" : $" · 유효 {report.ExpiresAt - archive.Now:0.#}초").AppendLine();
                if (forecasts.Add(report.Subject) && archive.TryReadForecast(report.Subject, out var forecast))
                    lines.AppendFormat("예상 도착 {0:0.#}~{1:0.#}초 후 · 독립 출처 {2}곳", Math.Max(0, forecast.EarliestArrival - archive.Now),
                        Math.Max(0, forecast.LatestArrival - archive.Now), forecast.IndependentSources)
                        .Append(forecast.Conflicting ? " · 보고 불일치" : "")
                        .Append(forecast.IsStale ? " · 유효한 최신 보고 없음" : "").AppendLine();
            }
            reports.text = rows.Count == 0 ? "받은 보고가 없습니다. 정보 수집으로 지도와 예상 상황을 확인하세요." : lines.ToString().TrimEnd();
        }

        internal void Unbind()
        {
            request.clicked -= Request;
            method.UnregisterValueChangedCallback(MethodChanged); offer.UnregisterValueChangedCallback(OfferChanged);
            panel.UnregisterValueChangedCallback(FoldChanged); panel.RemoveFromHierarchy();
        }
    }
}
