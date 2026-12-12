using System;
using UnityEngine;

namespace DungeonStory.World.Environment
{
    //////////////////////////////
    // 불변 채널 정의 영역 — 상태와 UI 인스턴스를 소유하지 않음
    //////////////////////////////
    public enum EnvironmentChannelScope { Cell, Room, Derived, Input }
    public sealed class EnvironmentChannelDefinition
    {
        public string Id { get; }
        public string Name { get; }
        public string Unit { get; }
        public float Minimum { get; }
        public float Maximum { get; }
        public EnvironmentChannelScope Scope { get; }
        public bool DebugAdd { get; }
        public Color32? OverlayColor { get; }
        public float OverlayMinimum { get; }
        public float OverlayMaximum { get; }
        public float OverlayThreshold { get; }
        public EnvironmentChannelDefinition(string id, string name, string unit, float minimum, float maximum,
            EnvironmentChannelScope scope = EnvironmentChannelScope.Cell, bool debugAdd = false, Color32? overlayColor = null,
            float? overlayMinimum = null, float? overlayMaximum = null, float? overlayThreshold = null)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || unit == null
                || !EnvironmentSource.Finite(minimum) || !EnvironmentSource.Finite(maximum) || minimum > maximum
                || !Enum.IsDefined(typeof(EnvironmentChannelScope), scope)
                || debugAdd && (scope == EnvironmentChannelScope.Derived || scope == EnvironmentChannelScope.Input))
                throw new ArgumentException("Invalid environment channel definition.");
            Id = id; Name = name; Unit = unit; Minimum = minimum; Maximum = maximum;
            Scope = scope; DebugAdd = debugAdd; OverlayColor = overlayColor;
            OverlayMinimum = overlayMinimum ?? minimum;
            OverlayMaximum = overlayMaximum ?? maximum;
            OverlayThreshold = overlayThreshold ?? OverlayMinimum + (OverlayMaximum - OverlayMinimum) * .00025f;
            if (!EnvironmentSource.Finite(OverlayMinimum) || !EnvironmentSource.Finite(OverlayMaximum) ||
                !EnvironmentSource.Finite(OverlayThreshold) || overlayColor.HasValue && OverlayMaximum <= OverlayMinimum ||
                OverlayThreshold < OverlayMinimum || OverlayThreshold > OverlayMaximum)
                throw new ArgumentException("Invalid environment overlay scale.");
        }
        internal bool Contains(double value) => value >= Minimum && value <= Maximum;
        internal double Clamp(double value) => Math.Clamp(value, Minimum, Maximum);

        public static readonly EnvironmentChannelDefinition Temperature = new EnvironmentChannelDefinition(
            EnvironmentChannels.Temperature, "Temperature", "C", -50, 80, EnvironmentChannelScope.Room, true);
        internal static readonly EnvironmentChannelDefinition Light = new EnvironmentChannelDefinition(
            EnvironmentChannels.Light, "Light", "", 0, 100, debugAdd: true);
        internal static readonly EnvironmentChannelDefinition AirQuality = new EnvironmentChannelDefinition(
            EnvironmentChannels.AirQuality, "Air quality", "", 0, 100, EnvironmentChannelScope.Derived);
        internal static readonly EnvironmentChannelDefinition Ventilation = new EnvironmentChannelDefinition(
            EnvironmentChannels.Ventilation, "Ventilation", "/s", 0, float.MaxValue, EnvironmentChannelScope.Input);
        // Existing saved gas definitions have only a stable ID and physical coefficients.
        // This is their explicit presentation default, also used by new gases without authored labels.
        internal static EnvironmentChannelDefinition Gas(string id, string name = null, Color32? color = null)
            => new EnvironmentChannelDefinition(id, name ?? id,
                "", 0, 100, debugAdd: true, overlayColor: color ?? new Color32(191, 204, 217, 255), overlayMaximum: 40, overlayThreshold: .01f);
    }
}
