using System;
using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AeroFlight;

internal sealed partial class FlightPanel
{
    internal enum ButtonKind { Secondary, Primary, Danger }
    private const string Undo = "undo", Question = "question";
    private static float Em => ImGui.GetFontSize();
    private static float Xs => Em * .25f;
    private static float Sm => Em * .5f;
    private static float Md => Em * .75f;
    private static float Lg => Em * 1.25f;
    private static void Tip(string text)
    {
        if (!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) return;
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 24 * Em);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }
    private static void Note(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, SettingsTheme.Muted);
        ImGui.PushTextWrapPos(); ImGui.TextUnformatted(text); ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }
    private static void Label(string key)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextWrapped(key);
    }
    private static void Help(string key)
    {
        ImGui.SameLine(0, Xs);
        Icon(Question, ImGui.GetCursorScreenPos() + new Vector2(0, ImGui.GetStyle().FramePadding.Y), SettingsTheme.Muted);
        ImGui.Dummy(new Vector2(Em, ImGui.GetFrameHeight()));
        Tip(key);
    }
    private static bool IconButton(string id, string glyph, string tooltip)
    {
        var size = ImGui.GetFrameHeight();
        var p = ImGui.GetCursorScreenPos();
        var hit = ImGui.Button("###" + id, new Vector2(size));
        Icon(glyph, p + new Vector2((size - Em) / 2), SettingsTheme.Paper);
        Tip(tooltip);
        return hit;
    }
    private static bool Button(string id, string caption, ButtonKind kind = ButtonKind.Secondary, float width = 0)
    {
        bool primary = kind == ButtonKind.Primary;
        ImGui.PushStyleColor(ImGuiCol.Button, primary ? SettingsTheme.Gold : SettingsTheme.Field);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, primary ? SettingsTheme.GoldHover : SettingsTheme.Hover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, primary ? SettingsTheme.GoldPressed : SettingsTheme.Selected);
        ImGui.PushStyleColor(ImGuiCol.Text, primary ? SettingsTheme.Navigation : kind == ButtonKind.Danger ? SettingsTheme.Danger : SettingsTheme.Paper);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, primary ? 0 : 1f);
        var result = ImGui.Button(caption + "###" + id, new Vector2(width, 0));
        ImGui.PopStyleVar();
        ImGui.PopStyleColor(4);
        return result;
    }
    private static bool Pill(string id, bool value, string key)
    {
        var height = ImGui.GetFrameHeight();
        var width = Em * 2.05f;
        var p = ImGui.GetCursorScreenPos() + new Vector2(0, (height - Em) / 2);
        ImGui.PushStyleColor(ImGuiCol.Button, 0u);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, 0u);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, 0u);
        var click = ImGui.Button(id, new Vector2(width, height));
        ImGui.PopStyleColor(3);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(p, p + new Vector2(width, Em), ImGui.GetColorU32(value ? SettingsTheme.Lens : SettingsTheme.Track), Em / 2);
        draw.AddCircleFilled(p + new Vector2(value ? width - Em / 2 : Em / 2, Em / 2), Em * .35f,
            ImGui.GetColorU32(value ? SettingsTheme.Surface : SettingsTheme.Muted), 20);
        if (key.Length > 0) Tip(key);
        return click;
    }
    private static void SameLineAt(float screenX)
    {
        ImGui.SameLine(0, 0);
        var cursor = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(new Vector2(screenX, cursor.Y));
    }

    private void Card(string id, string title, Action body, Action? reset = null,
        string? help = null, bool? enabled = null, Action? flip = null)
    {
        ImGui.PushID(id);
        var draw = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        draw.ChannelsSplit(2);
        draw.ChannelsSetCurrent(1);
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(Md, 0));
        if (ImGui.BeginTable("##card", 1, ImGuiTableFlags.PadOuterX | ImGuiTableFlags.NoSavedSettings))
        {
            ImGui.TableNextRow(); ImGui.TableSetColumnIndex(0);
            ImGui.Dummy(new Vector2(0, Xs));
            var edge = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
            ImGui.PushStyleColor(ImGuiCol.Text, SettingsTheme.Title);
            Label(title);
            ImGui.PopStyleColor();
            if (help != null) Help(help);
            float trailing = (reset != null ? ImGui.GetFrameHeight() + Sm : 0) + (flip != null ? Em * 2.05f : 0);
            if (trailing > 0) SameLineAt(edge - trailing);
            if (reset != null)
            {
                if (IconButton("groupReset", Undo, T("重置本组", "Reset group"))) { reset(); changed = true; }
                if (flip != null) ImGui.SameLine(0, Sm);
            }
            if (flip != null && Pill("##enabled", enabled == true, title)) { flip(); changed = true; }
            body();
            ImGui.Dummy(new Vector2(0, Xs));
            ImGui.EndTable();
        }
        ImGui.PopStyleVar();
        var end = new Vector2(p.X + width, ImGui.GetCursorScreenPos().Y - ImGui.GetStyle().ItemSpacing.Y);
        draw.ChannelsSetCurrent(0);
        draw.AddRectFilled(p, end, SettingsTheme.CardGlass, Em * .42f);
        draw.AddRect(p, end, SettingsTheme.Edge, Em * .42f);
        draw.ChannelsMerge();
        ImGui.PopID();
        ImGui.Dummy(new Vector2(0, Math.Max(0, Lg - 2 * ImGui.GetStyle().ItemSpacing.Y)));
    }

    private bool Number(string id, ref float value, float min, float max, float reset, string format, float width, float? dragSpeed = null)
    {
        ImGui.PushID(id);
        float height = ImGui.GetFrameHeight(), gap = Xs;
        var digits = Math.Min(Math.Max(ImGui.CalcTextSize(Format(max, format)).X + Sm, 3.25f * Em), width * .52f);
        var track = Math.Max(Em * 1.2f, width - digits - height - gap * 2);
        var p = ImGui.GetCursorScreenPos();
        ImGui.SetNextItemWidth(track);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, 0u);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, 0u);
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, 0u);
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, 0u);
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, 0u);
        ImGui.PushStyleColor(ImGuiCol.Text, 0u);
        var changed = ImGui.SliderFloat("##value", ref value, min, max, format, ImGuiSliderFlags.AlwaysClamp | ImGuiSliderFlags.NoInput);
        if (id == "radius" && ImGui.IsItemActive()) AdjustingRadius = true;
        ImGui.PopStyleColor(6);

        var draw = ImGui.GetWindowDrawList();
        var left = p + new Vector2(2, height * .5f);
        var right = left + new Vector2(track - 4, 0);
        var t = max > min ? Math.Clamp((value - min) / (max - min), 0, 1) : 0;
        var knob = Vector2.Lerp(left, right, t);
        draw.AddLine(left, right, ImGui.GetColorU32(SettingsTheme.Track), .22f * Em);
        draw.AddLine(left, knob, ImGui.GetColorU32(SettingsTheme.Lens), .22f * Em);
        draw.AddRectFilled(knob - new Vector2(.13f, .40f) * Em, knob + new Vector2(.13f, .40f) * Em,
            ImGui.GetColorU32(SettingsTheme.Paper), .11f * Em);
        ImGui.SameLine(0, gap);
        ImGui.SetNextItemWidth(digits);
        changed |= ImGui.DragFloat("##readout", ref value, dragSpeed ?? (max - min) / 500f, min, max, format, ImGuiSliderFlags.AlwaysClamp);
        if (id == "radius" && (ImGui.IsItemActive() || changed)) AdjustingRadius = true;
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            Tip(T("拖动调整，双击或 Ctrl+点击输入数值。", "Drag, double-click or Ctrl+click to enter a value."));
        ImGui.SameLine(0, gap);
        if (MathF.Abs(value - reset) > .0001f)
        {
            if (IconButton("重置", Undo, T("恢复默认", "Reset") + " · " + Format(reset, format))) { value = reset; changed = true; }
        }
        else ImGui.Dummy(new Vector2(height));
        if (changed) value = float.IsFinite(value) ? Math.Clamp(value, min, max) : reset;
        ImGui.PopID();
        return changed;
    }
    private static string Format(float value, string format)
    {
        int precision = format.Contains(".3") ? 3 : format.Contains(".2") ? 2 : format.Contains(".1") ? 1 : 0;
        return value.ToString("F" + precision, CultureInfo.CurrentCulture) + format[(format.IndexOf('f') + 1)..].Replace("%%", "%");
    }
}
