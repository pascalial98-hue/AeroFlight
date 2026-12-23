using System.Numerics;
using Dalamud.Bindings.ImGui;
using static AeroFlight.SettingsTheme;

namespace AeroFlight;

internal sealed partial class FlightPanel
{
    private void Toggle(string id, string caption, ref bool value, string? tip = null)
    {
        float edge = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        Label(caption);
        bool toggle = ImGui.IsItemClicked();
        if (tip != null) Help(tip);
        SameLineAt(edge - 2.05f * Em);
        if (Pill("##" + id, value, caption) || toggle)
        { value = !value; changed = true; }
    }

    private bool Slide(string id, string caption, ref float value, float min, float max, float reset, string format, string? tip = null)
    {
        float x = ImGui.GetCursorScreenPos().X, space = ImGui.GetContentRegionAvail().X;
        float left = MathF.Min(12 * Em, MathF.Max(8.5f * Em, space * .39f));
        bool stacked = space - left < 10.8f * Em;
        Label(caption);
        if (tip != null) Tip(tip);
        if (!stacked) SameLineAt(x + left);
        bool edit = Number(id, ref value, min, max, reset, format, stacked ? space : space - left);
        changed |= edit;
        return edit;
    }

    private void Jump(string id, string label, Section target)
    {
        if (Button(id, label)) Page = target;
    }

    private void Controls()
    {
        Card("mode", T("飞行模式", "Flight mode"), () =>
        {
            float half = (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) / 2;
            if (Button("classic", T("经典", "Classic"), cfg.VirtualStick ? ButtonKind.Secondary : ButtonKind.Primary, half))
            { cfg.VirtualStick = false; changed = true; }
            ImGui.SameLine();
            if (Button("stick", PageName(Section.Stick), cfg.VirtualStick ? ButtonKind.Primary : ButtonKind.Secondary, half))
            { cfg.VirtualStick = true; resume = profiles.EditingLive; changed = true; }
            Note(cfg.VirtualStick ? cfg.GamepadStick
                ? T("推右摇杆或按住右键移动鼠标。偏离中心越远，转向越快。", "Steer with the right stick or hold the right mouse button and drag. Push farther to turn faster.")
                : T("按住右键移动鼠标，偏离中心越远，转向越快。松开回中。", "Hold right mouse and move away from center to turn faster. Release to center.")
                : T("保留游戏原有的鼠标、键盘和手柄操作。", "Keep the game's mouse, keyboard and controller inputs."));
            if (cfg.VirtualStick) Jump("tune", T("调校摇杆", "Tune stick"), Section.Stick);
        });
        Card("motion", T("坐骑姿态", "Mount motion"), () =>
        {
            Toggle("enabled", T("侧倾与滚转", "Banking and roll"), ref cfg.EnhanceBank);
            if (cfg.EnhanceBank)
            {
                Toggle("auto", T("大倾角反打滚转", "Roll on reversal"), ref cfg.AutoRoll);
                Jump("bank", T("调整侧倾", "Tune bank"), Section.Bank);
                ImGui.SameLine();
                Jump("roll", T("调整滚转", "Tune roll"), Section.Roll);
            }
            Note(T("需在游戏设置里启用坐骑倾斜。姿态调整仅在本机可见。", "Enable mount tilting in game. Motion changes are local to you."));
        }, help: T("经典与虚拟摇杆共用。只调整飞行动作，不改变坐骑速度。", "Both modes share these settings. Bank and roll affect only the local animation."));
        Card("pivot", T("原地掉头 · A+D（实验）", "A+D turn (experimental)"), () =>
        {
            if (!cfg.ExperimentalQuickTurn) return;
            Note(T("掉头会短暂停止前进。不同坐骑的空翻姿态可能有差异，请先在空旷处尝试。",
                "Forward movement pauses briefly. Flip poses vary by mount. Try it in open air first."));
            Toggle("flip", T("空翻掉头", "Half-loop and roll"), ref cfg.TurnFlip,
                T("坐骑抬头翻过顶点，半滚改平后回落。仅本机可见，需在游戏中启用坐骑倾斜。",
                  "Pull up, roll upright and descend. Local visuals only. Enable mount tilting in game."));
            Toggle("turn-camera", T("掉头运镜", "Turnaround camera"), ref cfg.TurnCameraEnabled,
                T("关闭后保留动作，不自动绕行、倾斜或拉远。下次掉头生效。",
                  "Switch off to keep the motion without the orbit, camera tilt or pullback. Applies on the next turn."));
            Slide("duration", T("掉头时长", "Duration"), ref cfg.TurnSeconds, .85f, 2, Defaults.TurnSeconds, "%.2f s");
            Note(cfg.TurnCameraEnabled
                ? T("飞行时同时按 A 和 D。保持前进即可在掉头后继续飞，按 Esc 可中断。","Press A and D together in flight. Keep moving forward to resume after the turn. Esc cancels.")
                : T("悬停时拉远镜头，按住左键转到侧面，再按 A + D 观察动作。", "Hover and zoom out. Hold the left mouse button for a side view, then press A + D."));
        }, help: T("默认关闭。开启后，飞行时快速同时按下 A 和 D 可原地掉头，按 Esc 中断。",
            "Off by default. Press A and D together in flight to turn around. Press Esc to cancel."),
            enabled: cfg.ExperimentalQuickTurn, flip: () => cfg.ExperimentalQuickTurn = !cfg.ExperimentalQuickTurn);
        Card("quick", T("快速上手", "Quick start"), () =>
        {
            Note(T("自己驾驶飞行坐骑，在第三人称或越肩视角下使用。", "Pilot your own flying mount in third-person or shoulder view."));
            Hotkey("W", T("使用游戏原有前进键，也可自动前进", "Move forward with your usual key or autorun"));
            if (cfg.VirtualStick)
            {
                if (cfg.GamepadStick)
                {
                    Hotkey(T("右摇杆", "RS"), T("转向和俯仰，左摇杆照常移动", "Steer and pitch. Move with the left stick as usual."));
                    if (cfg.GamepadLook != LookShoulder.None)
                        Hotkey(cfg.GamepadLook == LookShoulder.Left ? "LB / L1" : "RB / R1",
                            T("按住并推右摇杆自由观察", "Hold and use the right stick to look around"));
                }
                Hotkey(T("右键", "RMB"), T("在面板外按住操纵，松开调参", "Hold outside this window to steer"));
                Hotkey(T("左键", "LMB"), T("自由观察", "Free look"));
                Hotkey("Alt / Esc", T("临时释放鼠标 / 暂停摇杆", "Free cursor / pause stick"));
            }
            else
            {
                Hotkey(T("右键", "RMB"), T("拖动转向，左键自由观察", "Drag to turn, left mouse to look around"));
                Hotkey("/afly", T("打开设置，调整后自动保存", "Open settings. Changes save automatically."));
            }
        });
    }

    private static void Hotkey(string key, string caption)
    {
        var p = ImGui.GetCursorScreenPos();
        var h = ImGui.GetFrameHeight();
        float w = 5 * Em;
        var d = ImGui.GetWindowDrawList();
        d.AddRectFilled(p, p + new Vector2(w, h), Field, .22f * Em);
        d.AddText(p + new Vector2((w - ImGui.CalcTextSize(key).X) / 2, (h - Em) / 2), Gold, key);
        ImGui.Dummy(new(w, h));
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        Note(caption);
    }

    private void Stick()
    {
        Card("stick", T("虚拟摇杆", "Virtual stick"), () =>
        {
            if (!cfg.VirtualStick) Note(T("开启后切换为虚拟摇杆。关闭时使用经典操纵。", "Turn this on to steer with the virtual stick. Turn it off for Classic."));
            Preview();
        }, help: T("鼠标与手柄共用转向设置。按 Esc 暂停后可从顶栏恢复。", "Mouse and gamepad share steering settings. Press Esc to pause and use the header to resume."),
            enabled: cfg.VirtualStick, flip: () => { cfg.VirtualStick = !cfg.VirtualStick; resume = cfg.VirtualStick && profiles.EditingLive; });
        Card("gamepad", T("手柄右摇杆", "Gamepad right stick"), () =>
        {
            if (!cfg.GamepadStick) return;
            if (!cfg.VirtualStick) Note(T("开启上方的虚拟摇杆后生效。", "Enable Virtual stick above to use this."));
            Label(T("按住自由观察", "Hold for free look"));
            float width = (ImGui.GetContentRegionAvail().X - 2 * ImGui.GetStyle().ItemSpacing.X) / 3;
            void Choice(LookShoulder key, string id, string title)
            {
                if (!Button(id, title, cfg.GamepadLook == key ? ButtonKind.Primary : ButtonKind.Secondary, width)) return;
                cfg.GamepadLook = key;
                changed = true;
            }
            Choice(LookShoulder.Left, "left", "LB / L1");
            ImGui.SameLine();
            Choice(LookShoulder.Right, "right", "RB / R1");
            ImGui.SameLine();
            Choice(LookShoulder.None, "off", T("关闭", "Off"));
            Note(cfg.GamepadLook == LookShoulder.None
                ? T("两个肩键保留原功能。右摇杆回中时停止转向。", "Both bumpers keep their normal actions. Center the right stick to stop steering.")
                : T("飞控期间所选肩键改为自由观察。松开肩键并让右摇杆回中后恢复转向。",
                    "In flight, the selected bumper switches to free look. Release it and center the right stick to resume steering."));
        }, help: T("左摇杆照常移动。右摇杆直接控制转向和俯仰，不受控制半径和鼠标灵敏度影响。",
            "Move with the left stick as usual. The right stick controls turns and pitch independently of mouse sensitivity and radius."),
            enabled: cfg.GamepadStick, flip: () => cfg.GamepadStick = !cfg.GamepadStick);
        Card("response", T("摇杆手感", "Stick response"), () =>
        {
            Slide("radius", T("控制半径", "Radius"), ref cfg.Radius, 6, 24, Defaults.Radius, "%.0f%%", T("按屏幕短边计算，仅调节时显示半径环。", "A percentage of the shorter screen edge. The ring appears only while editing this value."));
            Slide("gain", T("鼠标灵敏度", "Mouse sensitivity"), ref cfg.Gain, .3f, 3, Defaults.Gain, "%.2f x");
            Slide("dead", T("中心死区", "Dead zone"), ref cfg.DeadZone, 2, 25, Defaults.DeadZone, "%.0f%%");
            Slide("curve", T("响应曲线", "Response curve"), ref cfg.Exponent, 1, 3, Defaults.Exponent, "%.2f", T("数值越大，小幅推杆越细腻。", "Higher values soften small inputs."));
            Slide("ease", T("转向缓入", "Ease in"), ref cfg.Ease, 0, .4f, Defaults.Ease, "%.2f s");
        }, () => (cfg.Radius, cfg.Gain, cfg.DeadZone, cfg.Exponent, cfg.Ease) =
            (Defaults.Radius, Defaults.Gain, Defaults.DeadZone, Defaults.Exponent, Defaults.Ease));
        Card("aim", T("转向与显示", "Steering and display"), () =>
        {
            Slide("yaw", T("水平转向", "Horizontal"), ref cfg.YawRate, 100, 1800, Defaults.YawRate, "%.0f px/s");
            Slide("pitch", T("上下转向", "Vertical"), ref cfg.PitchRate, 100, 1500, Defaults.PitchRate, "%.0f px/s");
            Toggle("reverse", T("反转上下", "Invert vertical"), ref cfg.Reverse);
            Slide("opacity", T("引导线不透明度", "Guide opacity"), ref cfg.Opacity, 25, 100, Defaults.Opacity, "%.0f%%");
            Toggle("center", T("显示中心点", "Center dot"), ref cfg.ShowCenter);
        }, () => (cfg.YawRate, cfg.PitchRate, cfg.Reverse, cfg.Opacity, cfg.ShowCenter) =
            (Defaults.YawRate, Defaults.PitchRate, Defaults.Reverse, Defaults.Opacity, Defaults.ShowCenter),
            T("转向速度按满杆时的鼠标位移计算，也受游戏灵敏度影响。", "Full-stick speed is in mouse pixels per second. Game sensitivity still applies."));
    }

    private void Bank(string? bank)
    {
        Card("air", T("侧倾与滚转", "Banking and roll"), () =>
        {
            if (!cfg.EnhanceBank) Note(T("开启本机姿态调整，经典和虚拟摇杆共用。", "Enable local mount motion for both flight modes."));
            else if (profiles.EditingLive) Note(Local(bank ?? "等待可用的坐骑侧倾动作"));
        }, enabled: cfg.EnhanceBank, flip: () => cfg.EnhanceBank = !cfg.EnhanceBank);
        Card("tuning", T("侧倾手感", "Bank response"), () =>
        {
            Wings(false);
            Slide("degrees", T("侧倾上限", "Bank limit"), ref cfg.BankDegrees, 5, 90, Defaults.BankDegrees, "%.0f°");
            Slide("response", T("侧倾响应", "Response"), ref cfg.BankResponse, .5f, 2, Defaults.BankResponse, "%.2f x");
            Slide("return", T("回正时间", "Return time"), ref cfg.BankReturnSeconds, 0, 1.6f, Defaults.BankReturnSeconds, "%.2f s",
                T("调到 0 使用原生回正速度。", "Set to 0 for the native return speed."));
        }, () => (cfg.BankDegrees, cfg.BankResponse, cfg.BankReturnSeconds) =
            (Defaults.BankDegrees, Defaults.BankResponse, Defaults.BankReturnSeconds),
            T("需在游戏中开启坐骑倾斜。上限只限制最大角度，实际倾角随转向变化。", "Enable mount tilting in game. Your turn determines the angle up to this limit."));
        Card("assist", T("转弯辅助", "Turn assist"), () =>
        {
            if (cfg.VirtualStick)
            {
                Toggle("assist", T("大幅推杆时增强侧倾", "Boost wide turns"), ref cfg.StickBankAssist);
                Note(T("轻推和自由观察时不增强。", "Small inputs and free look are unaffected."));
            }
            else Note(T("经典模式下，手动前进并持续转弯时会自动补偿不足的侧倾。", "In Classic mode, sustained manual turns get extra bank when the native animation falls short."));
        });
    }

    private void Roll(string? status)
    {
        Card("automatic", T("大倾角反打滚转", "Roll on reversal"), () =>
        {
            if (!cfg.EnhanceBank)
            {
                Note(T("先开启坐骑侧倾与滚转。", "Enable mount motion first."));
                if (Button("enable", T("开启侧倾与滚转", "Enable banking and roll"), ButtonKind.Primary))
                { cfg.EnhanceBank = true; changed = true; }
            }
            else
                Toggle("auto", T("自动滚转", "Automatic roll"), ref cfg.AutoRoll);
            float threshold = Math.Clamp(cfg.BankDegrees * .8f, 40, 60);
            if (cfg.BankDegrees < threshold)
            {
                Note(T("侧倾上限低于触发角度，至少需要 40°。", "The bank limit is too low. Set it to at least 40°."));
                Jump("bank", T("调整侧倾", "Tune bank"), Section.Bank);
            }
            else Note(T($"保持至少 {threshold:0.#}° 侧倾，再快速反向转弯。持续推杆控制滚速，反推可刹车。",
                $"Hold a bank of at least {threshold:0.#}°, then reverse sharply. Keep steering to roll or push back to brake."));
        });
        Card("roll", T("滚转手感", "Roll response"), () =>
        {
            Wings(true);
            var speed = 360 / cfg.RollSeconds;
            if (Slide("speed", T("满杆滚速", "Max roll rate"), ref speed, 200, 600, 360 / Defaults.RollSeconds, "%.0f °/s"))
                cfg.RollSeconds = 360 / speed;
            Slide("easing", T("滚转缓动", "Roll easing"), ref cfg.RollEasePercent, 0, 100,
                Defaults.RollEasePercent, "%.0f%%", T("持续推杆时慢起、加速、慢收。数值越高，首尾越慢。0% 恢复原有节奏。",
                "Start gently, build speed through the middle and ease out. Higher values slow both ends. Set to 0% for the original feel."));
            var ms = cfg.RollInertia * 1000;
            if (Slide("inertia", T("滚转惯性", "Inertia"), ref ms, 20, 90, Defaults.RollInertia * 1000, "%.0f ms",
                T("决定滚速对推杆、收杆和反打的响应快慢。", "Controls how quickly roll speed responds to steering, release and reversal.")))
                cfg.RollInertia = ms * .001f;
        }, () => (cfg.RollSeconds, cfg.RollInertia, cfg.RollEasePercent) =
            (Defaults.RollSeconds, Defaults.RollInertia, Defaults.RollEasePercent),
            T("缓动控制整段节奏，惯性控制对操作的响应。悬停预览满杆滚转。",
                "Easing shapes the arc. Inertia controls response to input. Hover over the wings to preview a full reversal."));
        Card("timing", T("操作提示", "Technique"), () =>
        {
            if (!cfg.VirtualStick)
                Note(T("经典模式请先关掉设置窗口，再快速反向转弯。", "Close settings before reversing a turn in Classic mode."));
            else if (cfg.GamepadStick)
                Note(T("快速反推右摇杆，或按住鼠标右键快速反向拖动。松开后坐骑会向较近的一侧回正。",
                    "Reverse the right stick sharply or hold the right mouse button and drag the other way. Release to settle upright."));
            else
                Note(T("按住右键快速反打。松开后坐骑会向较近的一侧回正。", "Hold right mouse through the reversal. Release to settle toward upright."));
            if (status != null) Note(Local(status));
        });
    }

    private string Local(string text)
    {
        if (!global.English) return text;
        foreach (var (zh, en) in Messages)
            if (text.Contains(zh)) text = text.Replace(zh, en);
        return text;
    }

    private static readonly (string, string)[] Messages =
    [
        ("飞控已暂停，请查看卫月日志并重新加载","AeroFlight paused. Check the Dalamud log and reload."),
        ("已暂停","Paused"), ("等待起飞","Grounded"), ("原生操作","Native"), ("经典飞行","Classic"),
        ("自由观察","Free look"), ("摇杆操纵中","Steering"), ("摇杆就绪","Stick ready"),
        ("手柄操纵中","Gamepad"), ("等待回中","Center stick"),
        ("正在确认坐骑侧倾参数…","Checking mount response…"),
        ("等待游戏启用坐骑倾斜","Enable mount tilting in game."), ("等待可用的坐骑侧倾动作","Waiting for a supported flying mount."),
        ("此客户端版本未验证，保留原有侧倾","Unknown client build. Native banking is unchanged."),
        ("未识别当前坐骑的侧倾参数，保持原样","Unsupported mount. Using native banking."),
        ("侧倾动作已被其他来源更改，本次飞行暂停调整","Another mod changed banking. Adjustments paused for this flight."),
        ("等待侧倾动作","Waiting for bank data"), ("动作上限","Limit"), ("补偿后","Assisted"),
        ("本次峰值","Peak"), ("原始","Original"), ("动作输出","Native bank"), ("响应","Response"),
        ("上次动作 · 反打滚转","Last roll · Reversal"),
        ("未检测到当前坐骑的翻滚输出","Roll output was not detected on this mount."),
        ("翻滚接口位置与当前客户端不符","Unsupported roll interface for this client."),
        ("翻滚接口校验未通过，请检查客户端版本","Roll check failed. Verify your client version."),
        ("当前坐骑的翻滚动作不受支持","Roll is unavailable on this mount."),
        ("翻滚接入失败","Could not enable roll"), ("常规侧倾保留，重新加载插件可重试。","Banking remains available. Reload the plugin to retry."),
    ];
}
