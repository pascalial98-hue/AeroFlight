using System.Numerics;

namespace AeroFlight;

// Manual forward turns can lose the mount's bank even while its signed turn
// request is intact. Estimate the missing part for the local animation only.
// No key assumptions: compare the horizontal course with the rider's facing.
internal struct ClassicBank
{
    private const float Deg = MathF.PI / 180;
    private nint owner;
    private Vector2 start;
    private float startYaw, elapsed, divergence, estimate, weight;
    private float lastTarget;
    private bool turning;
    internal bool Returning { get; private set; }

    private static float Ramp(float value, float low, float high)
    {
        var t = Math.Clamp((value - low) / (high - low), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static float Wrap(float angle) => MathF.IEEERemainder(angle, MathF.Tau);

    internal BankSample Advance(BankSample sample, Vector3 position, float yaw, float response, float dt)
    {
        var point = new Vector2(position.X, position.Z);
        if (sample.Controller == 0 || !(dt > 0 && dt <= .12f) || !(response > 0 && response <= 20) ||
            !(sample.Limit > 0 && sample.Limit <= 1.58f) || !float.IsFinite(sample.Request) ||
            !float.IsFinite(sample.Angle) || !float.IsFinite(point.LengthSquared()) || !float.IsFinite(yaw))
        {
            this = default;
            return sample;
        }
        if (sample.Controller != owner || Vector2.DistanceSquared(point, start) > 64)
        {
            this = new() { owner = sample.Controller, start = point, startYaw = yaw, estimate = sample.Angle };
            return sample;
        }

        // Average over several frames. Compare the chord with the midpoint
        // heading so a tight, aligned autorun arc doesn't look like sideslip.
        elapsed += dt;
        if (elapsed >= .065f)
        {
            var travel = point - start;
            float turn = Wrap(yaw - startYaw);
            divergence = 0;
            turning = travel.LengthSquared() > elapsed * elapsed && MathF.Abs(turn) > .25f * elapsed;
            if (turning)
            {
                float course = MathF.Atan2(travel.X, travel.Y);
                float slip = Wrap(course - startYaw - turn * .5f) * MathF.Sign(turn);
                divergence = Ramp(slip, 6*Deg, 14*Deg) * (1 - Ramp(slip, 75*Deg, 90*Deg));
            }
            start = point;
            startYaw = yaw;
            elapsed = 0;
        }

        float target = Math.Clamp(sample.Request, -sample.Limit, sample.Limit);
        // Releasing a fast turn leaves a decaying request for several frames.
        // Let the regular return damper handle those frames, but give control
        // back immediately on a reversal or a renewed turn.
        if (target * lastTarget < 0 || MathF.Abs(target) > MathF.Abs(lastTarget) + Deg ||
            MathF.Abs(lastTarget) < .0001f)
            Returning = false;
        else if (weight > .25f && (!turning || MathF.Abs(target) < MathF.Abs(estimate) * .78f))
            Returning = true;
        lastTarget = target;
        float rate = target * estimate < 0 || MathF.Abs(target) < MathF.Abs(estimate) * .75f
            ? MathF.Max(9, response) : response;
        estimate += (target - estimate) * (1 - MathF.Exp(-rate * dt));
        estimate = Math.Clamp(estimate, -sample.Limit, sample.Limit);

        // Never add a second bank on top of the native one. Only blend in
        // when the original response is measurably short of the same request.
        float missing = MathF.Sign(target) * (estimate - sample.Angle);
        // On a handoff to autorun the course may align before the native
        // animation has caught up. Keep the existing share until it does.
        var share = turning ? MathF.Max(divergence, weight) : 0;
        float need = target * estimate > 0
            ? share * Ramp(MathF.Abs(sample.Request), 12*Deg, 30*Deg) * Ramp(missing, 2*Deg, 8*Deg)
            : 0;
        weight += (need - weight) * (1 - MathF.Exp(-dt / (need > weight ? .09f : .18f)));
        if (weight < .0001f && need == 0) { weight = 0; return sample; }
        var angle = float.Lerp(sample.Angle, estimate, weight);
        return sample with { Angle = Math.Clamp(angle, -sample.Limit, sample.Limit) };
    }
}
