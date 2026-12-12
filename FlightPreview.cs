using System.Numerics;
using Dalamud.Bindings.ImGui;
using static AeroFlight.SettingsTheme;

namespace AeroFlight;

internal sealed partial class FlightPanel
{
    private void Preview()
    {
        float e = Em;
        var p = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 8.3f * e);
        var center = p + new Vector2(4.4f, 4.15f) * e;
        var r = 3.3f * e;
        var draw = ImGui.GetWindowDrawList();
        ImGui.InvisibleButton("##dial", size);
        var raw = ImGui.IsItemActive() ? (ImGui.GetMousePos() - center) / r : new Vector2(.76f, -.49f);
        var pos = raw / Math.Max(1, raw.Length());
        draw.AddRectFilled(p, p + size, SidebarGlass, .4f * e);
        Indicator(draw, center, r, pos, cfg, e / 19, (float)(ImGui.GetTime() % 3600));
        var at = p + new Vector2(9, 1.25f) * e;
        draw.AddText(at, Title, T("拖动试操纵", "Drag to try"));
        var command = cfg.Tuning.Command(pos);
        Readout(at + new Vector2(0, 2 * e), T("偏移", "Offset"), pos.Length(), Gold);
        Readout(at + new Vector2(0, 4 * e), T("转向", "Turn"), command.Length(), Lens);
        if (size.X > 27 * e)
        {
            float left = p.X + size.X - 8.6f * e;
            var origin = new Vector2(left, p.Y + 6.65f * e);
            var span = new Vector2(7.25f, -5.2f) * e;
            for (int i = 0; i <= 4; i++)
            {
                var tick = origin + span * (i / 4f);
                draw.AddLine(new(tick.X, origin.Y), new(tick.X, origin.Y + span.Y), Edge);
                draw.AddLine(new(origin.X, tick.Y), new(origin.X + span.X, tick.Y), Edge);
            }
            var prev = origin;
            for (int j = 1; j <= 60; j++)
            {
                float x = j / 60f;
                var point = origin + span * new Vector2(x, cfg.Tuning.Command(new(x, 0)).X);
                draw.AddLine(prev, point, Lens, 1.7f); prev = point;
            }
            draw.AddCircleFilled(origin + span * new Vector2(pos.Length(), command.Length()), .24f * e, Gold);
        }
        Tip(T("左键拖动试算。右侧曲线表示摇杆偏移与转向输出的关系。", "Drag with the left button to preview steering response without affecting your mount."));
    }

    private static void Readout(Vector2 at, string title, float value, uint color)
    {
        var d = ImGui.GetWindowDrawList();
        d.AddText(at, Muted, title);
        d.AddText(at + new Vector2(4 * Em, 0), color, $"{100 * value:0}%");
    }

    private void Wings(bool rolling)
    {
        var d = ImGui.GetWindowDrawList();
        float e = Em;
        var p = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 9 * e);
        ImGui.InvisibleButton("##motion", size);
        bool demo = ImGui.IsItemHovered();
        d.AddRectFilled(p, p + size, SidebarGlass, .4f * e);
        float r = 3.65f * e;
        var center = p + new Vector2(5f, 4.5f) * e;
        float t = (float)(ImGui.GetTime() % 3600);
        float angle = rolling ? demo ? t * MathF.Tau / cfg.RollSeconds : -.58f
            : cfg.BankDegrees * MathF.PI / 180 * (demo ? MathF.Sin(t * 2) : 1);
        d.AddCircle(center, r, Edge, 72, 1.4f);
        for (int i = 0; i < 36; i++)
        {
            float a = i * MathF.Tau / 36;
            var dir = new Vector2(MathF.Cos(a), MathF.Sin(a));
            d.AddLine(center + dir * r, center + dir * (r - (i % 3 == 0 ? .43f : .2f) * e), i % 3 == 0 ? Muted : Track, 1.35f);
        }
        d.AddLine(center - new Vector2(r + .6f * e, 0), center + new Vector2(r + .6f * e, 0), Track, 1.4f);
        for (int j = -1; j <= 1; j += 2)
            d.AddLine(center + new Vector2(-.9f * e, j * e), center + new Vector2(.9f * e, j * e), Edge);
        float span = rolling ? MathF.PI * 1.64f : cfg.BankDegrees * MathF.PI / 180;
        d.PathArcTo(center, r + .08f * e, -MathF.PI / 2 - (rolling ? .22f : span), -MathF.PI / 2 + span, 80);
        d.PathStroke(Gold, ImDrawFlags.None, 2.4f);
        var axis = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        var up = new Vector2(axis.Y, -axis.X);
        Vector2 Point(float x, float y) => center + e * (axis * x + up * y);
        foreach (int side in new[] { -1, 1 })
        {
            d.AddTriangleFilled(Point(0, .21f), Point(side * 2.85f, .79f), Point(side * .82f, -.04f), Lens);
            d.AddTriangleFilled(Point(0, .21f), Point(side * .82f, -.04f), Point(0, -.44f), Paper);
        }
        d.AddTriangleFilled(Point(0, .82f), Point(-.3f, -.36f), Point(.3f, -.36f), Title);
        d.AddCircleFilled(center, .16f * e, Gold, 16);
        var x = p + new Vector2(10.5f, 1.7f) * e;
        d.AddText(x, Muted, rolling ? T("满杆滚速", "Roll rate") : T("侧倾上限", "Bank limit"));
        d.AddText(ImGui.GetFont(), 1.45f * e, x + new Vector2(0, 1.65f * e), Gold,
            rolling ? $"{360 / cfg.RollSeconds:0}°/s" : $"{cfg.BankDegrees:0}°");
        d.AddText(x + new Vector2(0, 4.05f * e), Paper, T("悬停预览", "Hover to try"));
    }
}
