using System.Numerics;
using Dalamud.Bindings.ImGui;
using static AeroFlight.SettingsTheme;

namespace AeroFlight;

internal sealed partial class FlightPanel
{
    private ushort selectedMount;
    private ushort pendingDelete;
    private string mountSearch = "";
    private string ProfileName(ushort id) => id == 0 ? T("默认预设", "Default") : mounts.Label(id);

    private static string Shorten(string text, float space)
    {
        if (ImGui.CalcTextSize(text).X <= space) return text;
        int count = text.Length;
        while (count > 0 && ImGui.CalcTextSize(text[..count] + "…").X > space)
        {
            count--;
            if (count > 0 && char.IsLowSurrogate(text[count])) count--;
        }
        return text[..count] + "…";
    }

    private void EditorBadge()
    {
        var title = ProfileName(profiles.EditingId);
        bool live = profiles.EditingLive;
        float right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        float space = right - ImGui.GetItemRectMax().X - Sm;
        var label = Shorten((live ? "" : T("编辑 · ", "Edit · ")) + title, space - 1.4f * Em);
        SameLineAt(right - ImGui.CalcTextSize(label).X - ImGui.GetStyle().FramePadding.X * 2);
        if (Button("profiles", label, live ? ButtonKind.Secondary : ButtonKind.Primary))
            Page = Section.Presets;
        Tip(title + "\n" + (profiles.EditingId == 0 ? T("修改将影响所有未设置专属预设的坐骑。\n",
            "Changes apply to all mounts without their own preset.\n") : "") +
            T("点击管理坐骑预设", "Manage mount presets"));
        if (live) return;
        ImGui.Spacing();
        Note(T("正在编辑其他预设。当前生效", "Editing separately. In use") + " · " + ProfileName(profiles.ActiveId));
        if (Button("backToLive", T("返回当前预设", "Back to active preset")))
        {
            profiles.Follow();
            cfg = profiles.Editor;
        }
    }

    private void EditPreset(ushort id)
    {
        if (!profiles.Edit(id))
        {
            if (!profiles.Create(id)) return;
            changed = true;
        }
        pendingDelete = 0;
        Page = Section.Controls;
    }

    private void Presets()
    {
        ushort current = profiles.Mounted;
        var saved = global.MountPresets;
        Card("active", T("当前坐骑", "Current mount"), () =>
        {
            if (current == 0)
                Note(T("未骑乘。上坐骑时自动匹配，没有专属预设时使用默认预设。",
                    "Not mounted. Mounting selects a matching preset or falls back to Default."));
            else
            {
                ImGui.PushStyleColor(ImGuiCol.Text, Lens);
                ImGui.TextUnformatted(Shorten(mounts.Label(current), ImGui.GetContentRegionAvail().X));
                ImGui.PopStyleColor();
                Tip(mounts.Label(current));
                Note(profiles.ActiveId == 0 ? T("正在使用默认预设", "Using Default") :
                    T("专属预设已自动生效", "Mount preset active"));
            }
            string action = current == 0 ? T("编辑默认预设", "Edit default") :
                profiles.ActiveId == 0 ? T("为当前坐骑新建预设", "Create for this mount") : T("编辑当前预设", "Edit active preset");
            ImGui.PushID((int)current);
            if (Button("current", action, ButtonKind.Primary)) EditPreset(current);
            ImGui.PopID();
        });
        Card("select", T("指定坐骑", "Choose a mount"), () =>
        {
            MountPicker();
            if (selectedMount != 0)
            {
                var label = saved.ContainsKey(selectedMount) ? T("编辑预设", "Edit preset") : T("新建并编辑", "Create and edit");
                if (Button("create", label, ButtonKind.Primary)) EditPreset(selectedMount);
            }
            Note(T("新预设复制默认参数。修改自动保存，只在骑乘对应坐骑时生效。",
                "New presets copy Default. Changes save automatically and apply only to the matching mount."));
        });
        Card("saved", T("预设列表", "Saved presets"), () =>
        {
            ushort remove = 0;
            PresetRow(0);
            foreach (ushort id in saved.Keys.Order())
                if (PresetRow(id)) remove = id;
            if (remove != 0)
            {
                changed |= profiles.Remove(remove);
                pendingDelete = 0;
            }
            if (saved.Count == 0)
                Note(T("所有坐骑共用默认预设。", "All mounts share Default."));
        });
    }

    private void MountPicker()
    {
        var hint = T("输入坐骑名称或编号", "Search by name or ID");
        ImGui.SetNextItemWidth(-1);
        if (!ImGui.BeginCombo("##mount", selectedMount == 0 ? hint : mounts.Label(selectedMount),
            ImGuiComboFlags.HeightLarge)) return;
        if (ImGui.IsWindowAppearing())
        {
            mountSearch = "";
            ImGui.SetKeyboardFocusHere();
        }
        ImGui.SetNextItemWidth(-1);
        bool searching = ImGui.InputTextWithHint("##filter", hint, ref mountSearch, 100);
        bool close = false;
        if (ImGui.BeginChild("##matches", new Vector2(0, 10 * Em), false))
        {
            if (searching) ImGui.SetScrollY(0);
            bool found = false;
            foreach (var id in mounts.Search(mountSearch))
            {
                found = true;
                string label = mounts.Label(id);
                if (ImGui.Selectable(label + "###pick" + id, id == selectedMount))
                {
                    selectedMount = id;
                    close = true;
                }
            }
            if (!found) Note(T("没有匹配结果，也可直接输入坐骑编号。", "No matches. You can enter a mount ID."));
        }
        ImGui.EndChild();
        if (close) ImGui.CloseCurrentPopup();
        ImGui.EndCombo();
    }

    private bool PresetRow(ushort id)
    {
        ImGui.PushID((int)id);
        bool active = profiles.ActiveId == id;
        bool remove = false;
        float edge = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        float buttonWidth = 3.7f * Em;
        float editAt = edge - 2 * buttonWidth - Sm;
        string name = ProfileName(id);
        string label = (active ? T("使用中 · ", "Live · ") : "") + name;
        ImGui.PushStyleColor(ImGuiCol.Text, active ? Lens : Paper);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(Shorten(label, editAt - ImGui.GetCursorScreenPos().X - Sm));
        ImGui.PopStyleColor();
        Tip(name);
        SameLineAt(editAt);
        if (Button("edit", T("编辑", "Edit"), width: buttonWidth)) EditPreset(id);
        if (id != 0)
        {
            ImGui.SameLine(0, Sm);
            if (Button("delete", T("删除", "Delete"), ButtonKind.Danger, buttonWidth))
                pendingDelete = pendingDelete == id ? (ushort)0 : id;
            if (pendingDelete == id)
            {
                Note(T($"删除「{name}」后，此坐骑将使用默认预设。", $"Delete {name}? This mount will use Default."));
                remove = Button("yes", T("确认删除", "Delete preset"), ButtonKind.Danger);
                ImGui.SameLine();
                if (Button("no", T("取消", "Cancel"))) pendingDelete = 0;
            }
        }
        ImGui.PopID();
        return remove;
    }
}
