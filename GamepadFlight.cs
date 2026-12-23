using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using PadButtons = FFXIVClientStructs.FFXIV.Client.System.Input.GamepadButtonsFlags;

namespace AeroFlight;

public enum LookShoulder { None, Left, Right }

internal readonly record struct PadReading(Vector2 Axis, bool Look)
{
    internal static bool Reserved(in GamepadInputData data) =>
        ((data.Buttons | data.ButtonsPressed) & (PadButtons.L2 | PadButtons.R2 | PadButtons.Start | PadButtons.Select)) != 0;

    internal static PadButtons Button(LookShoulder shoulder) => shoulder switch
    {
        LookShoulder.Left => PadButtons.L1,
        LookShoulder.Right => PadButtons.R1,
        _ => PadButtons.None
    };

    internal static Vector2 Normalize(Vector2 axes)
    {
        // The game's calibrated axes are ±99, positive Y up. Drag Y is down.
        var pos = new Vector2(axes.X, -axes.Y) / 99f;
        return pos / MathF.Max(1, pos.Length());
    }

    internal static PadReading Read(in UIInputData input, Vector2 polled, LookShoulder shoulder)
    {
        ref readonly var a = ref input.GamepadInputs;
        ref readonly var b = ref input.GamepadInputs2;
        var axes = new Vector2(a.RightStickX, a.RightStickY);
        // A second input snapshot can still contain the previous sample.
        // Prefer it only if it matches the device poll for this frame.
        if (axes != polled && new Vector2(b.RightStickX, b.RightStickY) == polled)
            axes = polled;
        return new(Normalize(axes), ((a.Buttons | a.ButtonsPressed) & Button(shoulder)) != 0);
    }

    // Filter only the game's current UI input samples. Never write to a
    // device, the movement stick, or the physical mouse for pad steering.
    internal static void Consume(ref UIInputData input, LookShoulder shoulder)
    {
        Filter(ref input.GamepadInputs, shoulder);
        Filter(ref input.GamepadInputs2, shoulder);
        if (shoulder == LookShoulder.Left) input.CurrentGamepadModifier &= ~GamepadModifierFlag.L1;
        if (shoulder == LookShoulder.Right) input.CurrentGamepadModifier &= ~GamepadModifierFlag.R1;
    }

    private static void Filter(ref GamepadInputData data, LookShoulder shoulder)
    {
        data.RightStickX = data.RightStickY = 0;
        data.RightStickLeft = data.RightStickRight = data.RightStickUp = data.RightStickDown = 0;
        var button = Button(shoulder);
        if (button == PadButtons.None) return;
        data.Buttons &= ~button;
        data.ButtonsPressed &= ~button;
        data.ButtonsReleased &= ~button;
        data.ButtonsRepeat &= ~button;
        if (shoulder == LookShoulder.Left) data.L1 = 0;
        else data.R1 = 0;
    }
}

internal struct GamepadFlight
{
    private FlightStick stick;
    private bool armed, waiting;
    private float centerGrace;
    internal bool Observing { get; private set; }
    internal readonly bool Looking => Observing || waiting;
    internal readonly bool Active => Looking || centerGrace > 0;
    internal readonly bool Dragging => Observing || stick.Demand != Vector2.Zero;
    internal readonly Vector2 Offset => Looking ? Vector2.Zero : stick.Offset;
    internal readonly float BankDemand => Looking ? 0 : MathF.Abs(stick.Demand.X);
    internal readonly bool Armed => armed;
    internal void CenterForTurn()
    {
        // Keep filtering the right stick during the keyboard maneuver,
        // including a stick that was deflected before A+D.
        if (!armed) return;
        this = default;
        armed = waiting = true;
    }

    internal (int X, int Y) Advance(PadReading input, float dt, Tuning tuning, bool holdHeading)
    {
        if (!(dt > 0 && dt <= .12f) || !float.IsFinite(input.Axis.LengthSquared()))
        {
            this = default;
            return default;
        }
        bool centered = input.Axis.LengthSquared() <= tuning.DeadZone * tuning.DeadZone;
        // A held stick or bumper on takeoff, focus return or a device change
        // must first be released. While disarmed the game keeps its input.
        if (!armed)
        {
            armed = centered && !input.Look;
            return default;
        }
        if (holdHeading)
        {
            stick.Center();
            Observing = false;
            waiting = !centered || input.Look;
            centerGrace = 0;
            return default;
        }
        if (Observing != input.Look)
        {
            stick.Center();
            Observing = input.Look;
            waiting = !Observing && !centered;
            centerGrace = 0;
        }
        if (waiting)
        {
            if (centered) waiting = false;
            return default;
        }
        // Keep neutral samples during a quick reversal so the roll detector
        // sees the actual crossing. No angular input or bank assist at rest.
        centerGrace = centered ? MathF.Max(0, centerGrace - dt) : .15f;
        return stick.AdvanceAbsolute(centered ? Vector2.Zero : input.Axis, dt, tuning);
    }
}
