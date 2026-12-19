using System.Numerics;

namespace AeroFlight;

// Only the second fresh key-down starts a turn. A held strafe, crossing from
// chat into the world with both keys down, or holding the chord cannot repeat it.
internal struct TurnChord
{
    private int previous, first;
    private long since;

    internal int Read(bool left, bool right, bool eligible, long now)
    {
        int keys = (left ? 1 : 0) | (right ? 2 : 0);
        int before = previous;
        previous = keys;
        if (!eligible || keys == 0) { first = 0; return 0; }
        if (before == 0)
        {
            first = keys == 2 ? -1 : 1;
            since = now;
        }
        if (keys != 3 || before == 3) return 0;
        int side = now - since is >= 0 and <= 150 ? first : 0;
        first = 0;
        return side;
    }
}

// The real heading and the visible orbit have different timing. Only the
// horizontal angle goes back to the game. Pitch, pullback and bank are visual.
internal readonly record struct TurnShot(float Facing, float Camera, float Swing, float Lift,
    float Pullback, float Bank, float Weight)
{
    private const float Deg = MathF.PI / 180;
    internal Vector3 Focus { get; init; }
    internal float FacingDelta { get; init; }
    internal static float Wrap(float radians) => MathF.IEEERemainder(radians, MathF.Tau);

    internal static float Ease(float t, float start, float end)
    {
        // Evaluate in double to keep the last frames monotone at high FPS.
        double u = Math.Clamp(((double)t - start) / ((double)end - start), 0, 1);
        return (float)(u * u * u * (10 + u * (6 * u - 15)));
    }

    internal static float Pulse(float t, float a, float b, float c) =>
        Ease(t, a, b) * (1 - Ease(t, b, c));

    internal static TurnShot At(float heading, float camera, int side, float t, bool flip = false)
    {
        float rotation = side * MathF.PI;
        // In third person DirH points back along the boom. Once reversed, the
        // new trailing camera's azimuth is the original actor facing.
        float travel = rotation - Wrap(camera - heading - MathF.PI);
        if (Math.Abs(travel) > MathF.PI * 1.35f) travel = Wrap(travel);
        float turn = Ease(t, .075f, .714f);
        float cameraTurn = turn;
        float blend = Ease(t, 0, .32f);
        float orbit = Ease(t, .235f, 1);
        float pull = Pulse(t, 0, .39f, 1);
        float lift = Pulse(t, .05f, .545f, .975f);
        float bank = Pulse(t, .10f, .405f, .75f) - .34f * Pulse(t, .645f, .805f, 1);
        if (flip)
        {
            // Hold both the game camera and the render orbit through the run.
            // Finish the underlying azimuth before the usual input handoff.
            const float climb = TurnArc.Entry;
            cameraTurn = Ease(t, climb, .714f);
            orbit = .5f * Ease(t, climb, TurnArc.Exit) + .5f * Ease(t, .50f, 1);
            lift = .70f * Pulse(t, .41f, .762f, 1) - .29f * Pulse(t, climb, .35f, .535f);
            pull = 1.12f * Pulse(t, climb, .53f, 1);
            bank = 1.07f * Pulse(t, climb, .425f, .72f) - .47f * Pulse(t, .56f, .802f, 1);
            // POV+ holds its seat anchor above .001. Keep that lock while
            // the rider leaves the frame center, then ease in recentering.
            blend = .002f * Ease(t, 0, .02f) + .998f * Ease(t, climb, .50f);
        }
        return new(Wrap(heading + rotation * turn), Wrap(camera + travel * cameraTurn),
            travel * (orbit - cameraTurn), (30 * lift - (flip ? 0 : 3 * Pulse(t, 0, .13f, .30f))) * Deg,
            pull, side * 15 * Deg * bank, blend * (1 - Ease(t, .70f, 1)))
            { FacingDelta = rotation * turn };
    }

    internal TurnShot FollowArc(Vector3 travel, float t)
    {
        // Wait for the climb before tracking any of the model displacement.
        float follow = Ease(t, TurnArc.Entry, .50f);
        return this with { Focus = travel * new Vector3(.76f, .68f, .76f) * follow };
    }

    internal bool TryOrbit(Vector3 eye, Vector3 look, Vector3 up, out Vector3 nextEye, out Vector3 nextUp,
        float entryFov = 0)
    {
        nextEye = eye;
        nextUp = up;
        if (Swing == 0 && Lift == 0 && Pullback == 0 && Bank == 0 && Focus == Vector3.Zero) return false;
        var arm = eye - look;
        float length = arm.Length();
        if (!(Weight > 0) || !(length > .2f && length < 100) || !float.IsFinite(up.LengthSquared())) return false;
        var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, Swing);
        var unit = Vector3.Transform(arm / length, yaw);
        var right = Vector3.Cross(Vector3.UnitY, unit);
        if (!(right.LengthSquared() > .00001f)) return false;
        float elevation = MathF.Asin(Math.Clamp(unit.Y, -1, 1));
        float lift = Math.Clamp(Lift, Math.Min(0, -76 * Deg - elevation), Math.Max(0, 76 * Deg - elevation));
        var tilt = Quaternion.CreateFromAxisAngle(Vector3.Normalize(right), -lift);
        unit = Vector3.Transform(unit, tilt);
        var roll = Quaternion.CreateFromAxisAngle(-unit, Bank);
        var vertical = Vector3.Transform(up, roll * tilt * yaw);
        if (!(Vector3.Cross(unit, vertical).LengthSquared() > .00001f)) return false;
        // A preserved wide glide lens already shows much more of the scene.
        // Scale only the extra boom travel, never the player's zoom or FOV.
        float wide = float.IsFinite(entryFov) ? Ease(entryFov, 52 * Deg, 92 * Deg) : 0;
        float extra = Math.Clamp(length * .26f, Focus == Vector3.Zero ? .85f : 1.9f - .95f * wide, 2.5f);
        nextEye = look + unit * (length + extra * Pullback);
        nextUp = vertical;
        return float.IsFinite(nextEye.LengthSquared()) && float.IsFinite(nextUp.LengthSquared());
    }
}
