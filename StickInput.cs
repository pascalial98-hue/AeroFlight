using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using NativeFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace AeroFlight;

// Adapted from POV+ Enhanced's local cursor and mouse-drag handling (see NOTICE.md).
// Input goes through the game's existing mouse sensitivity, pitch stops and flight mode.
internal sealed unsafe class StickInput : IDisposable
{
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    internal static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
    internal static bool Foreground()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        return pid == Environment.ProcessId;
    }

    private const MouseButtonFlags Buttons = MouseButtonFlags.LBUTTON | MouseButtonFlags.RBUTTON;
    private readonly Hook<AtkModule.Delegates.HandleInput> handle;
    private readonly Hook<Camera.Delegates.GetCameraInputSource> source;
    private readonly Plugin plugin;
    private FlightStick stick;
    private GamepadFlight pad;
    private LookShoulder binding;
    private int savedX, savedY, x, y, dx, dy;
    private bool wasVisible, observing, steering, disposed;
    private AtkStage* cursor;
    private uint? sampleFrame;
    private long lastSample;
    private Drag saved, applied;
    private InputManager* changed;
    internal bool UsingPad => pad.Active;
    internal bool Active => cursor != null || UsingPad;
    internal bool Looking => UsingPad ? pad.Looking : observing || stick.IsReturning;
    internal bool WaitingForCenter => UsingPad && pad.Looking && !pad.Observing;
    internal float BankDemand => UsingPad ? pad.BankDemand :
        cursor != null && steering && !Looking ? MathF.Abs(stick.Demand.X) : 0;
    internal Vector2 Offset => UsingPad ? pad.Offset : stick.Offset;
    internal bool Suspended { get; private set; }

    internal StickInput(Plugin plugin, IGameInteropProvider interop)
    {
        this.plugin = plugin;
        if (InputManager.Instance() == null || AtkModule.MemberFunctionPointers.HandleInput == null ||
            Camera.MemberFunctionPointers.GetCameraInputSource == null ||
            MouseDevice.MemberFunctionPointers.ScheduleCursorMove == null ||
            AtkCursor.MemberFunctionPointers.SetVisible == null || AtkModule.MemberFunctionPointers.IsTextInputActive == null)
            throw new InvalidOperationException("游戏鼠标接口尚未就绪");
        handle = interop.HookFromAddress<AtkModule.Delegates.HandleInput>(
            (nint)AtkModule.MemberFunctionPointers.HandleInput, HandleInput);
        try
        {
            source = interop.HookFromAddress<Camera.Delegates.GetCameraInputSource>(
                (nint)Camera.MemberFunctionPointers.GetCameraInputSource, CameraSource);
            source.Enable();
            handle.Enable();
        }
        catch { source?.Dispose(); handle.Dispose(); throw; }
    }

    internal void Resume() => Suspended = false;
    internal void CenterForTurn()
    {
        RestoreDrag();
        steering = observing = false;
        stick.Center();
        pad.CenterForTurn();
        sampleFrame = null;
        dx = dy = 0;
    }
    internal void Watchdog()
    {
        if ((Active || pad.Armed) && (!Available() || Environment.TickCount64 - lastSample > 200)) Release();
    }

    private bool Available()
    {
        if (disposed || Suspended || Down(0x12)) return false;
        // A captured mouse always needs a physical RMB, even when pad
        // support is enabled. Hand-off happens after restoring the cursor.
        if (!Down(0x02) && (cursor != null || !plugin.Config.GamepadStick || Down(0x01) ||
            plugin.Gamepad.GamepadInputAddress == 0)) return false;
        return Foreground() && plugin.WantsStick();
    }

    // Require a fresh in-world press. A drag started on a slider, in chat,
    // before takeoff or before switching focus must not become flight input.
    internal static bool CanStart(MouseButtonFlags pressed, MouseButtonFlags held, bool overUi) =>
        !overUi && (pressed & MouseButtonFlags.RBUTTON) != 0 &&
        ((held | pressed) & MouseButtonFlags.LBUTTON) == 0;
    private bool Ready(AtkModule* module, UIInputData* input, bool padMouse)
    {
        if (Active && Foreground() && Down(0x1b))
        {
            Suspended = true;
            return false;
        }
        if (padMouse || input == null || !input->CursorInputs.IsGameWindowFocused || module == null ||
            module->IsTextInputActive() || !Available()) return false;
        return !Down(0x1b);
    }

    private byte HandleInput(AtkModule* module, UIInputData* input, bool padMouse)
    {
        try
        {
            RestoreDrag();
            if (!Ready(module, input, padMouse)) Release();
            else if (cursor != null || Down(0x02))
            {
                if (pad.Armed) Release();
                if (!Sample(input)) Release();
            }
            else if (!SamplePad(input)) Release();
        }
        catch (Exception e) { Fail(e); }

        var result = handle.Original(module, input, padMouse);
        try
        {
            // Chat, a cutscene or the perspective key can take over in the original call.
            if (Active || pad.Armed)
            {
                if (!Ready(module, input, padMouse) ||
                    (cursor != null ? cursor != AtkStage.Instance() : PadUiActive())) Release();
                else
                {
                    ApplyDrag();
                    if (cursor != null) cursor->AtkCursor.SetVisible(false);
                }
            }
        }
        catch (Exception e) { Fail(e); }
        return result;
    }

    private bool PadUiActive()
    {
        if (plugin.Gamepad.EnableGamepadNav) return true;
        var stage = AtkStage.Instance();
        return stage == null || stage->RaptureAtkUnitManager == null ||
            stage->RaptureAtkUnitManager->FocusedAddon != null;
    }

    private bool SamplePad(UIInputData* input)
    {
        var cfg = plugin.Config;
        if (!cfg.GamepadStick || PadUiActive() || InputManager.Instance() == null ||
            ((input->CursorInputs.MouseButtonHeldFlags | input->CursorInputs.MouseButtonPressedFlags) & Buttons) != 0 ||
            PadReading.Reserved(input->GamepadInputs) || PadReading.Reserved(input->GamepadInputs2)) return false;
        var devices = InputDeviceManager.Instance();
        var device = devices == null ? null : devices->PadDevice;
        var frame = NativeFramework.Instance();
        if (device == null || !device->Settings.PadAvailable || frame == null) return false;

        if (binding != cfg.GamepadLook)
        {
            Release();
            binding = cfg.GamepadLook;
        }
        lastSample = Environment.TickCount64;
        if (sampleFrame != frame->FrameCounter)
        {
            sampleFrame = frame->FrameCounter;
            var reading = PadReading.Read(*input, plugin.Gamepad.RightStick, binding);
            (dx, dy) = pad.Advance(reading, frame->FrameDeltaTime, cfg.Tuning, plugin.HoldingHeading);
            steering = pad.Dragging;
            observing = pad.Observing;
            x = input->CursorInputs.PositionX;
            y = input->CursorInputs.PositionY;
        }
        if (!pad.Armed) return false;
        PadReading.Consume(ref *input, binding);
        ApplyDrag();
        return true;
    }

    private bool Sample(UIInputData* input)
    {
        var stage = AtkStage.Instance();
        var frame = NativeFramework.Instance();
        if (stage == null || frame == null || stage->ScreenSize.Width < 32 || stage->ScreenSize.Height < 32 ||
            InputManager.Instance() == null || (Active && stage != cursor)) return false;
        ref var physical = ref input->CursorInputs;
        var held = (physical.MouseButtonHeldFlags | physical.MouseButtonPressedFlags) & Buttons;
        var width = (int)stage->ScreenSize.Width;
        var height = (int)stage->ScreenSize.Height;
        var first = !Active;
        if (first)
        {
            if (!CanStart(physical.MouseButtonPressedFlags, held, plugin.Ui.MouseOnUi)) return false;
            savedX = Math.Clamp(physical.PositionX, 0, width - 1);
            savedY = Math.Clamp(physical.PositionY, 0, height - 1);
            wasVisible = stage->AtkCursor.IsVisible;
            cursor = stage;
        }
        x = width / 2;
        y = height / 2;
        lastSample = Environment.TickCount64;
        if (sampleFrame != frame->FrameCounter)
        {
            sampleFrame = frame->FrameCounter;
            var settings = plugin.Config.Tuning;
            var delta = first ? Vector2.Zero : new Vector2(physical.DeltaX, physical.DeltaY);
            observing = (held & MouseButtonFlags.LBUTTON) != 0;
            if (plugin.HoldingHeading && !observing)
            {
                stick.Center();
                dx = dy = 0;
            }
            else if (observing)
            {
                stick.Observe();
                dx = physical.DeltaX;
                dy = physical.DeltaY;
            }
            else
            {
                (dx, dy) = stick.Advance(delta, settings.Pixels(width, height), frame->FrameDeltaTime, settings);
            }
            steering = observing || stick.Demand != Vector2.Zero;
        }
        Filter(ref physical, x, y, dx, dy);
        Filter(ref input->UIFilteredCursorInputs, x, y, dx, dy);
        ApplyDrag();
        MouseDevice.ScheduleCursorMove(x, y);
        stage->AtkCursor.SetVisible(false);
        return true;
    }

    internal static void Filter(ref CursorInputData data, int x, int y, int dx, int dy)
    {
        data.MouseButtonHeldFlags &= ~Buttons;
        data.MouseButtonPressedFlags &= ~Buttons;
        data.MouseButtonReleasedFlags &= ~Buttons;
        data.MouseButtonHeldThrottledFlags &= ~Buttons;
        data.PositionX = x;
        data.PositionY = y;
        data.DeltaX = dx;
        data.DeltaY = dy;
    }

    private CameraInputSource CameraSource()
    {
        var original = source.Original();
        if (!Active) return original;
        try
        {
            if (!Available()) Release();
            else if (steering && ApplyDrag()) return CameraInputSource.MouseDrag;
        }
        catch (Exception e) { Fail(e); }
        return original;
    }

    private readonly record struct Drag(int Buttons, int X, int Y, int StartX, int StartY, float Distance, bool Active)
    {
        internal static Drag Read(InputManager* p) => new(p->MouseButtonHoldStateRaw, p->MouseDragDeltaX,
            p->MouseDragDeltaY, p->MouseDragStartX, p->MouseDragStartY, p->MouseDragDistance, p->MouseDragActive);

        internal void Write(InputManager* p)
        {
            p->MouseButtonHoldStateRaw = Buttons;
            p->MouseDragDeltaX = X;
            p->MouseDragDeltaY = Y;
            p->MouseDragStartX = StartX;
            p->MouseDragStartY = StartY;
            p->MouseDragDistance = Distance;
            p->MouseDragActive = Active;
        }
    }

    private bool ApplyDrag()
    {
        RestoreDrag();
        var p = InputManager.Instance();
        if (!steering || p == null) return false;
        saved = Drag.Read(p);
        // One button at most. The game's L+R shortcut must never engage forward movement.
        var button = observing ? InputManager.MouseButtonHoldState.Left : InputManager.MouseButtonHoldState.Right;
        applied = new((int)button, -dx, -dy, x, y, 11, true);
        changed = p;
        applied.Write(p);
        return true;
    }

    private void RestoreDrag()
    {
        if (changed != null && changed == InputManager.Instance() && Drag.Read(changed) == applied)
            saved.Write(changed);
        changed = null;
    }

    internal void Release()
    {
        RestoreDrag();
        steering = observing = false;
        sampleFrame = null;
        dx = dy = 0;
        stick.Center();
        pad = default;
        if (cursor == null) return;
        var stage = AtkStage.Instance();
        var previous = cursor;
        cursor = null;
        if (stage == null || previous != stage) return;
        if (wasVisible) stage->AtkCursor.SetVisible(true);
        if (Foreground())
            MouseDevice.ScheduleCursorMove(Math.Clamp(savedX, 0, Math.Max(0, stage->ScreenSize.Width - 1)),
                Math.Clamp(savedY, 0, Math.Max(0, stage->ScreenSize.Height - 1)));
    }

    private void Fail(Exception error)
    {
        Suspended = true;
        Release();
        plugin.InputFailure(error);
    }

    public void Dispose()
    {
        disposed = true;
        Release();
        handle.Dispose();
        source.Dispose();
    }
}
