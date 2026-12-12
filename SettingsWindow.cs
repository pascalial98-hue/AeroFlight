using System.Numerics;
using Dalamud.Bindings.ImGui;
using static AeroFlight.SettingsTheme;

namespace AeroFlight;

internal sealed partial class FlightPanel
{
    internal enum Section { Controls, Stick, Bank, Roll }
    internal Section Page { get; set; }
    private Settings cfg = null!;
    private static readonly Settings Defaults = new();
    private static readonly string Version = typeof(Plugin).Assembly.GetName().Version!.ToString(3);
    private bool changed, resume;
    internal bool AdjustingRadius { get; private set; }
    private string T(string zh, string en) => cfg.English ? en : zh;
    private string PageName(Section page) => page switch
    {
        Section.Controls => T("操纵方式", "Controls"),
        Section.Stick => T("虚拟摇杆", "Virtual stick"),
        Section.Bank => T("坐骑侧倾", "Banking"),
        _ => T("滚转", "Roll")
    };

    internal (bool Changed, bool Resume) SettingsWindow(Settings settings, ref bool open,
        string state, string? bank, bool suspended, string? rollStatus, ImTextureID icon, bool game)
    {
        cfg = settings;
        changed = resume = false;
        AdjustingRadius = false;
        float em = Em;
        var viewport = ImGui.GetMainViewport().Size;
        var max = Vector2.Max(new(20 * em, 15 * em), viewport - new Vector2(em));
        ImGui.SetNextWindowSizeConstraints(Vector2.Min(new(27 * em, 21 * em), max), max);
        if (game) ImGui.SetNextWindowSize(Vector2.Min(max, new Vector2(47.5f, 43.5f) * em), ImGuiCond.FirstUseEver);
        using var theme = SettingsTheme.Push(em);
        var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoCollapse |
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        if (cfg.Pinned) flags |= ImGuiWindowFlags.NoMove;
        bool visible = ImGui.Begin("AeroFlight###AeroFlight", ref open, flags);
        try
        {
            if (!visible) return default;
            DrawSurface(game);
            Header(ref open, state, suspended, icon);
            ImGui.Separator();
            bool narrow = ImGui.GetContentRegionAvail().X < 36 * em;
            ImGui.PushStyleColor(ImGuiCol.ChildBg, SidebarGlass);
            if (ImGui.BeginChild("##nav", new Vector2((narrow ? 2.7f : 9.6f) * em, 0), false))
            {
                for (var page = Section.Controls; page <= Section.Roll; page++)
                {
                    if (page == Section.Controls || page == Section.Bank)
                    {
                        ImGui.Spacing();
                        if (narrow) { if (page == Section.Bank) ImGui.Separator(); }
                        else
                        {
                            ImGui.SetWindowFontScale(.9f);
                            ImGui.Indent(.55f * Em);
                            Note(page == Section.Controls ? T("飞行操纵", "FLIGHT") : T("本机姿态", "MOTION"));
                            ImGui.Unindent(.55f * Em);
                            ImGui.SetWindowFontScale(1);
                        }
                    }
                    Navigate(page, narrow);
                }
                if (ImGui.GetContentRegionAvail().Y > 5 * em)
                {
                    ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ImGui.GetContentRegionAvail().Y - 2.4f * em);
                    ImGui.Separator();
                    if (ImGui.Button((cfg.English ? (narrow ? "中" : "简体中文") : "EN") + "###language", new(-1, 0)))
                    { cfg.English = !cfg.English; changed = true; }
                    Tip(cfg.English ? "简体中文" : "English");
                }
            }
            ImGui.EndChild();
            ImGui.PopStyleColor();
            ImGui.SameLine();
            var width = MathF.Min(41 * em, ImGui.GetContentRegionAvail().X);
            var current = Page;
            if (ImGui.BeginChild("##content" + current, new Vector2(width, 0), false))
            {
                ImGui.SetWindowFontScale(1.15f);
                ImGui.TextUnformatted(PageName(current));
                ImGui.SetWindowFontScale(1);
                ImGui.Spacing();
                if (state.StartsWith("飞控已暂停")) Note(Local(state));
                switch (current)
                {
                    case Section.Controls: Controls(); break;
                    case Section.Stick: Stick(); break;
                    case Section.Bank: Bank(bank); break;
                    case Section.Roll: Roll(rollStatus); break;
                }
            }
            ImGui.EndChild();
        }
        finally { ImGui.End(); }
        return (changed, resume);
    }

    private void Header(ref bool open, string state, bool suspended, ImTextureID icon)
    {
        var p = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        float w = ImGui.GetContentRegionAvail().X, h = ImGui.GetFrameHeight();
        string status = suspended ? T("恢复摇杆", "Resume") : state.StartsWith("飞控已暂停") ? T("已暂停", "Paused") : Local(state);
        float badge = ImGui.CalcTextSize(status).X + Em * 1.55f;
        float width = w - 2 * h - 3 * ImGui.GetStyle().ItemSpacing.X - badge;
        ImGui.InvisibleButton("##grip", new(width, h));
        if (!cfg.Pinned && ImGui.IsItemActivated() && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            ImGuiP.StartMouseMovingWindow(ImGuiP.GetCurrentWindow());
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) ImGui.OpenPopup("##menu");
        if (icon.Handle != 0) draw.AddImageRounded(icon, p, p + new Vector2(h), Vector2.Zero, Vector2.One, 0xffffffff, .32f * Em);
        else Icon("bank", p + new Vector2(Xs), Lens);
        float x = h + Sm;
        draw.AddText(p + new Vector2(x, (h - Em) / 2), Title, "AeroFlight");
        x += ImGui.CalcTextSize("AeroFlight").X + Sm;
        if (width - x > 4 * Em) draw.AddText(p + new Vector2(x, (h - Em) / 2), Muted, Version);
        ImGui.SameLine();
        var b = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##status", new(badge, h));
        if (suspended && ImGui.IsItemClicked()) resume = true;
        draw.AddRectFilled(b, b + new Vector2(badge, h), suspended ? Gold : Field, h / 2);
        draw.AddCircleFilled(b + new Vector2(.56f * Em, h / 2), .16f * Em, suspended ? Navigation : Lens);
        draw.AddText(b + new Vector2(.97f * Em, (h - Em) / 2), suspended ? Navigation : Paper, status);
        ImGui.SameLine();
        if (IconButton("menu", "menu", T("窗口选项", "Window options"))) ImGui.OpenPopup("##menu");
        if (ImGui.BeginPopup("##menu"))
        {
            if (ImGui.MenuItem(T("锁定窗口位置", "Lock window position"), "", cfg.Pinned))
            { cfg.Pinned = !cfg.Pinned; changed = true; }
            if (ImGui.MenuItem(cfg.English ? "简体中文" : "English"))
            { cfg.English = !cfg.English; changed = true; }
            if (ImGui.MenuItem(T("打开使用说明", "Open guide")))
                Dalamud.Utility.Util.OpenLink("https://github.com/pascalial98-hue/AeroFlight#readme");
            ImGui.Separator();
            if (ImGui.BeginMenu(T("恢复默认设置", "Restore defaults")))
            {
                Note(T("重置所有飞控参数", "Reset all flight settings"));
                if (Button("confirm", T("确认重置", "Confirm reset"), ButtonKind.Danger))
                { cfg.RestoreDefaults(); changed = true; ImGui.CloseCurrentPopup(); }
                ImGui.EndMenu();
            }
            ImGui.EndPopup();
        }
        ImGui.SameLine();
        if (IconButton("close", "close", T("关闭设置", "Close settings"))) open = false;
    }

    private void Navigate(Section item, bool narrow)
    {
        var p = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 2.13f * Em);
        if (ImGui.InvisibleButton("nav" + item, size)) Page = item;
        bool selected = Page == item;
        var draw = ImGui.GetWindowDrawList();
        if (selected || ImGui.IsItemHovered()) draw.AddRectFilled(p, p + size, selected ? Selected : Hover, .22f * Em);
        if (selected) draw.AddRectFilled(p, p + new Vector2(3, size.Y), Gold);
        var at = p + new Vector2(narrow ? (size.X - Em) / 2 : .62f * Em, (size.Y - Em) / 2);
        Icon(item switch { Section.Controls => "sliders", Section.Stick => "stick", Section.Bank => "bank", _ => "roll" },
            at, selected ? Gold : Muted);
        if (!narrow) draw.AddText(at + new Vector2(1.5f * Em, 0), selected ? Title : Paper, PageName(item));
        else Tip(PageName(item));
    }

    // Draw the same navigation marks in-game and with offline font atlases.
    private static void Icon(string name, Vector2 at, uint color)
    {
        var d = ImGui.GetWindowDrawList();
        float e = Em, w = MathF.Max(1.35f, e * .105f);
        var c = at + new Vector2(e / 2);
        Vector2 P(float x, float y) => at + new Vector2(x, y) * e;
        void Line(float x, float y, float u, float v) => d.AddLine(P(x, y), P(u, v), color, w);
        switch (name)
        {
            case "menu":
                for (int i = 0; i < 3; i++) d.AddCircleFilled(P(.5f, .16f + .34f * i), w, color);
                break;
            case "close": Line(.17f, .17f, .83f, .83f); Line(.17f, .83f, .83f, .17f); break;
            case "sliders":
                for (int i = 0; i < 3; i++)
                {
                    float y = .17f + i * .33f;
                    Line(.03f, y, .97f, y);
                    d.AddCircleFilled(P(i == 1 ? .68f : .32f, y), w * 1.33f, color);
                }
                break;
            case "stick":
                d.AddCircle(c, e * .45f, color, 28, w);
                Line(.5f, .5f, .78f, .21f);
                d.AddCircleFilled(c, w, color);
                break;
            case "bank":
                d.AddTriangleFilled(P(.01f, .8f), P(.49f, .31f), P(.61f, .52f), color);
                d.AddTriangleFilled(P(.5f, .31f), P(1, .16f), P(.61f, .52f), color);
                Line(.52f, .43f, .7f, .76f);
                break;
            case Question:
                d.AddCircle(c, e * .44f, color, 22, w * .8f);
                d.AddText(ImGui.GetFont(), e * .88f, P(.31f, .04f), color, "?");
                break;
            default:
                d.PathArcTo(c, .39f * e, -2.3f, 3.1f, 26); d.PathStroke(color, ImDrawFlags.None, w);
                d.AddTriangleFilled(P(.01f, .04f), P(.39f, .32f), P(.01f, .4f), color);
                if (name == "roll") d.AddCircleFilled(c, w, color);
                break;
        }
    }
}
