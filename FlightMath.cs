using System.Numerics;

namespace AeroFlight;

internal readonly record struct Tuning(float Radius, float Sensitivity, float DeadZone, float Curve,
    float Horizontal, float Vertical, float Ease, bool Reverse)
{
    internal static readonly Tuning Default = new(0.13f, 1, 0.06f, 1.65f, 700, 460, 0.09f, false);
    internal float Pixels(float width, float height) => MathF.Max(1, MathF.Min(width, height) * Radius);

    internal Vector2 Command(Vector2 stick)
    {
        var length = stick.Length();
        if (!float.IsFinite(length) || length <= DeadZone) return default;
        var strength = MathF.Pow(Math.Clamp((length - DeadZone) / (1 - DeadZone), 0, 1), Curve);
        return stick / length * strength;
    }
}

// A virtual stick requests only native camera drag. No forward, strafe or altitude axis.
internal struct FlightStick
{
    public Vector2 Offset { get; private set; }
    public Vector2 Demand { get; private set; }
    private Vector2 fraction;
    private float observeDelay;
    internal readonly bool IsReturning => observeDelay > 0;
    internal void Center() => this = default;
    internal void Observe()
    {
        Center();
        observeDelay = 0.34f; // Let POV+ finish restoring its left-drag orbit.
    }

    internal (int X, int Y) Advance(Vector2 mouse, float radius, float dt, Tuning tuning)
    {
        if (!float.IsFinite(mouse.LengthSquared()) || !(radius >= 1) || !(dt >= 0 && dt <= 0.12f))
        {
            Center();
            return default;
        }
        if (dt == 0) return default;
        if (observeDelay > 0 && mouse == Vector2.Zero)
        {
            observeDelay = MathF.Max(0, observeDelay - dt);
            return default;
        }
        observeDelay = 0;
        var pos = Offset + mouse * (tuning.Sensitivity / radius);
        return AdvanceAbsolute(pos, dt, tuning);
    }

    // Physical axes already report displacement from the center. Mouse
    // sensitivity and the on-screen radius only apply to relative motion.
    internal (int X, int Y) AdvanceAbsolute(Vector2 pos, float dt, Tuning tuning)
    {
        if (!float.IsFinite(pos.LengthSquared()) || !(dt >= 0 && dt <= .12f))
        {
            Center();
            return default;
        }
        if (dt == 0) return default;
        Offset = pos / MathF.Max(1, pos.Length());
        var goal = tuning.Command(Offset);
        if (goal == Vector2.Zero)
        {
            Demand = fraction = default;
            return default;
        }
        // Integrate the response curve over the frame, including sub-pixel motion.
        var old = Demand;
        var a = tuning.Ease <= 0 ? 1 : 1 - MathF.Exp(-dt / tuning.Ease);
        Demand = Vector2.Lerp(old, goal, a);
        var integral = dt * goal + (old - goal) * (a * tuning.Ease);
        var pixels = integral * new Vector2(tuning.Horizontal, tuning.Vertical * (tuning.Reverse ? -1 : 1)) + fraction;
        var x = (int)MathF.Round(pixels.X);
        var y = (int)MathF.Round(pixels.Y);
        fraction = pixels - new Vector2(x, y);
        return (x, y);
    }
}

internal readonly record struct PilotState(bool Enabled, bool Riding, bool Flying, bool Passenger,
    bool Diving, bool Blocked, bool FirstPerson)
{
    public bool FlyingSolo => Enabled && Riding && Flying && !Passenger && !Diving && !Blocked;
    public bool CanSteer => FlyingSolo && !FirstPerson;
}
