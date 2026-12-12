using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AeroFlight;

// ImGui packed colors use ABGR. This palette is scoped to the settings child.
internal readonly struct SettingsTheme : IDisposable
{
    // ABGR. Midnight glass, falcon feathers and the gold flight trail.
    internal const uint Paper = 0xfff0efe1, Muted = 0xffcdbba0, Title = 0xfffffcf1;
    internal const uint Gold = 0xff82d2ff, GoldHover = 0xffa3e5ff, GoldPressed = 0xff4db2ef;
    internal const uint Lens = 0xffceeb58, Surface = 0xff26160b, Navigation = 0xff1c1006;
    internal const uint Edge = 0xff594732, Track = 0xff786446, Field = 0xff49331c;
    internal const uint Hover = 0xff644d28, Selected = 0xff514827;
    internal const uint Danger = 0xffaaa6ff;
    private const uint Glass = 0xcd241206;
    internal const uint SidebarGlass = 0x99180704, CardGlass = 0xa5372310;
    private static readonly (ImGuiCol Slot, uint Color)[] Colors =
    [
        (ImGuiCol.ChildBg, 0u), (ImGuiCol.PopupBg, Navigation), (ImGuiCol.Border, Edge),
        (ImGuiCol.Text, Paper), (ImGuiCol.TextDisabled, Muted), (ImGuiCol.Separator, Edge),
        (ImGuiCol.FrameBg, Field), (ImGuiCol.FrameBgHovered, Hover), (ImGuiCol.FrameBgActive, Selected),
        (ImGuiCol.Header, Selected), (ImGuiCol.HeaderHovered, Hover), (ImGuiCol.HeaderActive, Selected),
        (ImGuiCol.Button, Field), (ImGuiCol.ButtonHovered, Hover), (ImGuiCol.ButtonActive, Selected),
        (ImGuiCol.Tab, Field), (ImGuiCol.TabHovered, Hover), (ImGuiCol.TabActive, Selected),
        (ImGuiCol.CheckMark, Lens), (ImGuiCol.SliderGrab, Lens), (ImGuiCol.SliderGrabActive, Gold),
        (ImGuiCol.ScrollbarBg, Navigation), (ImGuiCol.ScrollbarGrab, Track),
        (ImGuiCol.ScrollbarGrabHovered, Muted), (ImGuiCol.ScrollbarGrabActive, Lens),
        (ImGuiCol.TextSelectedBg, Hover), (ImGuiCol.NavHighlight, Gold)
    ];

    internal static SettingsTheme Push(float em)
    {
        foreach (var (slot, color) in Colors) ImGui.PushStyleColor(slot, color);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(.65f, .52f) * em);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, .42f * em);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, .22f * em);
        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, .16f * em);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(.55f, .36f) * em);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(.45f, .26f) * em);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, .5f * em);
        return default;
    }

    public void Dispose()
    {
        ImGui.PopStyleVar(8);
        ImGui.PopStyleColor(Colors.Length);
    }

    internal static void DrawSurface(bool blur)
    {
        var p = ImGui.GetWindowPos();
        var end = p + ImGui.GetWindowSize();
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(p, end, false);
        var rounding = .5f * ImGui.GetFontSize();
        // One backdrop pass under the whole UI. Detached viewports have no game scene behind them.
        if (blur && ImGui.GetWindowViewport().ID == ImGui.GetMainViewport().ID)
        {
            ImGuiHelpers.AddBlurBehind(draw, p, end, blurStrength: 2.6f, rounding: rounding, noiseOpacity: .065f);
            draw.AddRectFilled(p, end, Glass, rounding);
        }
        else draw.AddRectFilled(p, end, Surface, rounding);
        // Keep the resize corner visible with the native background removed.
        var radius = .8f * ImGui.GetFontSize();
        draw.AddLine(end - new Vector2(radius, 3), end - new Vector2(3, radius), Edge, 2);
        draw.PopClipRect();
    }
}
