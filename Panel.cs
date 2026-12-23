using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Textures;
using static AeroFlight.SettingsTheme;

namespace AeroFlight;

// Scroll Lock hides the panel without closing it. Only a visible UI can
// capture the mouse or block steering. The game's own input checks still apply.
internal readonly record struct FlightUi(bool Editing, bool MouseOnUi, bool PanelOpen)
{
    internal static FlightUi ForInput(bool hidden, bool editing, bool mouseOnUi, bool opened) =>
        hidden ? default : new(editing, mouseOnUi, opened);

    internal bool AllowsStick => !Editing;
    internal bool AllowsRoll(bool virtualStick) => !Editing && (virtualStick || !PanelOpen);
}

public sealed unsafe partial class Plugin
{
    private readonly FlightPanel panel = new();
    private ISharedImmediateTexture? mark;
    private void Draw()
    {
        if (gui.GameUiHidden) return;
        var io = ImGui.GetIO();
        editing = io.WantTextInput;
        // Only gate the start of a drag. During flight the centered pointer
        // may pass over this window even though the drag began in the world.
        mouseOnUi = io.WantCaptureMouse || ImGui.IsAnyItemActive() || ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow);
        if (opened)
        {
            panel.PadPreview = Gamepad.EnableGamepadNav ? default : PadReading.Normalize(Gamepad.RightStick);
            var label = fault ?? (input?.Suspended == true ? "已暂停" :
                lastMount == 0 ? "等待起飞" : !State().CanSteer ? "原生操作" :
                !Config.VirtualStick ? "经典飞行" : input?.Active == true ?
                    (input.WaitingForCenter ? "等待回中" : input.Looking ? "自由观察" :
                        input.UsingPad ? "手柄操纵中" : "摇杆操纵中") : "摇杆就绪");
            var result = panel.SettingsWindow(profiles, catalog ?? MountCatalog.Empty, ref opened, label,
                bank.Status, input?.Suspended == true, rollStatus, mark?.GetWrapOrDefault()?.Handle ?? default, true);
            if (result.Changed) Save();
            if (result.Resume) input?.Resume();
            if (opened && panel.AdjustingRadius) FlightPanel.RadiusGuide(profiles.Editor);
        }
        if (failed || lastMount == 0) return;
        if (!Turning && input?.Active == true && !input.Looking)
            FlightPanel.Instruments(Config, input.Offset);
    }
}

internal sealed partial class FlightPanel
{
    private const uint Sky = Lens, White = 0xfffff9ed;
    private static uint Opacity(uint rgb, float strength) => (rgb & 0xffffff) |
        ((uint)Math.Clamp(strength * 255, 0, 255) << 24);

    internal static void RadiusGuide(FlightSettings cfg)
    {
        var view = ImGui.GetMainViewport();
        var draw = ImGui.GetForegroundDrawList(view);
        var center = view.Pos + view.Size * .5f;
        var r = cfg.Tuning.Pixels(view.Size.X, view.Size.Y);
        var scale = ImGuiHelpers.GlobalScale;
        var opacity = cfg.Opacity / 100f;
        var shadow = Opacity(0x00131a26, 0.64f * opacity);
        var white = Opacity(White, opacity);
        var line = Opacity(Sky, opacity * 0.82f);
        draw.AddCircle(center, r, shadow, 112, 3 * scale);
        draw.AddCircle(center, r, Opacity(White, opacity * 0.52f), 112, 1.25f * scale);
        for (var i = 0; i < 24; i++)
        {
            var a = i * MathF.Tau / 24;
            var dir = new Vector2(MathF.Cos(a), MathF.Sin(a));
            var primary = i % 6 == 0;
            var start = center + dir * (r + scale * (primary ? 4 : 0));
            var end = center + dir * (r - scale * (primary ? 7 : 3));
            draw.AddLine(start, end, shadow, 3 * scale);
            draw.AddLine(start, end, primary ? white : line, 1.3f * scale);
        }
    }

    internal static void Instruments(FlightSettings cfg, Vector2 pos)
    {
        var view = ImGui.GetMainViewport();
        var center = view.Pos + view.Size * 0.5f;
        var radius = cfg.Tuning.Pixels(view.Size.X, view.Size.Y);
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetBackgroundDrawList(view);
        Indicator(draw, center, radius, pos, cfg, scale, (float)(ImGui.GetTime() % 3600));
    }

}
