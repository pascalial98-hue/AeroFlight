using System.Numerics;
using Dalamud.Bindings.ImGui;
using static AeroFlight.SettingsTheme;

namespace AeroFlight;

// Supply alternating full-stick inputs to the regular controller. Never sample
// or mutate the pilot's live state while previewing another mount.
internal struct RollPreview
{
    private RollMotion motion;
    private int lever;
    private float bank, hold;
    internal readonly float Rate => MathF.Abs(motion.AngularRate);

    internal float Advance(FlightSettings cfg, float dt)
    {
        float limit = cfg.BankDegrees * (MathF.PI / 180);
        if (lever == 0 || bank != limit)
        {
            this = default;
            bank = limit;
            lever = 1;
            var start = new BankSample(1, bank, bank, bank);
            for (int i=0; i<8; i++)
                motion.Advance(start, 1f/60, true, cfg.RollSeconds, lever, cfg.RollInertia);
            lever = -1;
        }
        dt = Math.Clamp(dt, .001f, .05f);
        var sample = new BankSample(1, lever * bank, lever * bank, bank);
        var pose = motion.Advance(sample, dt, true, cfg.RollSeconds, lever, cfg.RollInertia,
            cfg.Tuning.DeadZone, cfg.RollEasePercent);
        if (!motion.Active && !pose.Preview)
        {
            hold += dt;
            if (hold >= .32f) { lever = -lever; hold = 0; }
        }
        return pose.Compose(sample.Angle);
    }
}

internal sealed partial class FlightPanel
{
    private RollPreview rollDemo;
    private int lastDemoFrame;
    internal Vector2 PadPreview { private get; set; }
    private double padPreviewUntil;
    private void Preview()
    {
        float e = Em;
        var p = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 8.3f * e);
        var center = p + new Vector2(4.4f, 4.15f) * e;
        var r = 3.3f * e;
        var draw = ImGui.GetWindowDrawList();
        ImGui.InvisibleButton("##dial", size);
        var now = ImGui.GetTime();
        if (PadPreview.LengthSquared() > .0001f) padPreviewUntil = now + 1;
        bool showPad = cfg.VirtualStick && cfg.GamepadStick && padPreviewUntil > now && !ImGui.IsItemActive();
        var raw = ImGui.IsItemActive() ? (ImGui.GetMousePos() - center) / r :
            showPad ? PadPreview : new Vector2(.76f, -.49f);
        var pos = raw / Math.Max(1, raw.Length());
        draw.AddRectFilled(p, p + size, SidebarGlass, .4f * e);
        Indicator(draw, center, r, pos, cfg, e / 19, (float)(ImGui.GetTime() % 3600));
        var at = p + new Vector2(9, 1.25f) * e;
        draw.AddText(at, Title, showPad ? T("右摇杆输入", "Right stick") : T("拖动试操纵", "Drag to try"));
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
        float bank = cfg.BankDegrees * (MathF.PI / 180);
        float angle = bank;
        bool playing = rolling && demo && cfg.BankDegrees >= 40;
        if (playing)
        {
            int frame = ImGui.GetFrameCount();
            if (frame != lastDemoFrame + 1) rollDemo = default;
            lastDemoFrame = frame;
            angle = rollDemo.Advance(cfg, ImGui.GetIO().DeltaTime);
        }
        else if (!rolling && demo) angle *= MathF.Sin(t * 2);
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
        float start = rolling ? bank : -bank;
        float end = rolling ? MathF.Tau - bank : bank;
        d.PathArcTo(center, r + .08f * e, start - MathF.PI / 2, end - MathF.PI / 2, 80);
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
        d.AddText(x, Muted, playing ? T("当前滚速", "Current rate") :
            rolling ? T("满杆滚速", "Max roll rate") : T("侧倾上限", "Bank limit"));
        float rate = playing ? rollDemo.Rate * (180 / MathF.PI) : 360 / cfg.RollSeconds;
        d.AddText(ImGui.GetFont(), 1.45f * e, x + new Vector2(0, 1.65f * e), Gold,
            rolling ? $"{rate:0}°/s" : $"{cfg.BankDegrees:0}°");
        d.AddText(x + new Vector2(0, 4.05f * e), Paper, playing
            ? T($"缓动 {cfg.RollEasePercent:0}%", $"Easing {cfg.RollEasePercent:0}%")
            : rolling && cfg.BankDegrees < 40 ? T("至少需要 40°", "Needs 40°") : T("悬停预览", "Hover to try"));
    }
}
