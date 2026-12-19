using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using static AeroFlight.TurnShot;

namespace AeroFlight;

internal readonly record struct TurnRig(nint Controller, nint Pose, int Bone, Vector3 Scale)
{
    internal bool Valid => Controller != 0 && Pose != 0 && Bone is > 0 and < 4096 &&
        Scale.X is >= .2f and <= 6 && Scale.Y is >= .2f and <= 6 && Scale.Z is >= .2f and <= 6;
}

// A single track in the original forward/up plane. Only the local pose and
// render camera sample this. Neither braking nor travel uses its coordinates.
internal readonly record struct TurnArc(float Forward, float Height, float Pitch)
{
    internal const float Entry = .20f, Exit = .60f;
    private const float Speed = 9.5f, Rise = 1.90f;
    private const float LaunchSpeed = 14.5f, Ramp = .04f, Blend = .06f;
    internal const float Lead = LaunchSpeed * (Entry - Ramp * .5f) + (Speed - LaunchSpeed) * Blend * .5f;
    // The horizontal arc peaks at u = v = .5. Bound the pose by that
    // excursion and the climb, allowing for float rotation roundoff.
    internal const float MaxForward = Lead + Speed * (Exit - Entry) * .3125f;
    internal const float OffsetLimitSquared = MaxForward * MaxForward + Rise * Rise + .001f;

    private static float IntegratedRamp(float t, float duration)
    {
        float s = Math.Clamp(t / duration, 0, 1);
        return duration * s*s*s*(1 - .5f*s) + Math.Max(t - duration, 0);
    }

    internal static TurnArc At(float t)
    {
        if (t <= 0) return default;
        if (t >= 1) return new(0, 0, MathF.PI);
        if (t < Entry)
        {
            // Accelerate the visual run, then ease back to the original
            // tangent speed before pitching up. The climb keeps its timing.
            float run = LaunchSpeed * IntegratedRamp(t, Ramp)
                + (Speed - LaunchSpeed) * IntegratedRamp(t - (Entry - Blend), Blend);
            return new(run, 0, 0);
        }
        if (t < Exit)
        {
            // Matching horizontal tangents (+Speed, -Speed) and zero
            // acceleration at both ends. Velocity stays nonzero at vertical.
            float u = (t - Entry) / (Exit - Entry), v = 1 - u;
            const float span = Speed * (Exit - Entry);
            float forward = Lead + span * u*v*(1 + u*v);
            float height = Rise * Ease(t, Entry, Exit);
            float dz = span * (1 - 2*u) * (1 + 2*u*v);
            float dy = 30 * Rise * u*u*v*v;
            return new(forward, height, MathF.Atan2(dy, dz));
        }
        // Quintic return from (Lead, -Speed) to (0, 0), with zero
        // acceleration at both ends regardless of the length of the run.
        float h = (t - Exit) / (1 - Exit);
        float left = 1 - h;
        float back = left*left*left * (Lead * (1 + 3*h + 6*h*h) - Speed * (1 - Exit) * h * (1 + 3*h));
        float down = Rise * (1 - Ease(t, Exit, 1));
        return new(back, down, MathF.PI + .34f * Pulse(t, Exit, .80f, 1));
    }
}

// The apex is a half loop. A second, overlapping half roll makes the final
// orientation the same as a 180-degree yaw, with no Euler switch at vertical.
// Only the animation pivot and the camera see this displacement.
internal readonly record struct TurnMotion(Vector3 Offset, Quaternion Rotation, float BankMix)
{
    internal WingPosture Wings { get; init; }
    internal static TurnMotion At(float t, int side, float nativeYaw)
    {
        if (t <= 0 || t >= 1) return new(Vector3.Zero, Quaternion.Identity, 1);
        // Finish pitching over before most of the axial roll. Both move at
        // the crest, but there is now a readable inverted silhouette.
        var arc = TurnArc.At(t);
        float roll = side * MathF.PI * Ease(t, .548f, .94f);
        var local = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -nativeYaw);
        var flip = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -arc.Pitch)
                 * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, roll);
        // Undo the real turn exactly once. Otherwise the model would yaw
        // sideways as it pitches over, then land facing the wrong direction.
        return new(Vector3.Transform(new Vector3(0, arc.Height, arc.Forward), local),
            Quaternion.Normalize(local * flip), 1 - Ease(t, 0, .18f) * (1 - Ease(t, .815f, 1)));
    }

    internal Vector3 WorldOffset(float facing) =>
        Vector3.Transform(Offset, Quaternion.CreateFromAxisAngle(Vector3.UnitY, facing));

    // The stock animation applies bank *after* the flight pivot callback.
    // Preserve the entry lean, blend it out at the top, hand back on exit.
    internal Quaternion Compose(Quaternion animated, float bank)
    {
        var z = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, bank);
        return Quaternion.Normalize(Quaternion.Conjugate(z) * Rotation * z * animated);
    }

    internal unsafe bool Apply(TurnRig target, nint actual, float* bank)
    {
        if (!target.Valid || actual != target.Pose || bank == null || !(MathF.Abs(*bank) <= MathF.PI) ||
            !(Offset.LengthSquared() < TurnArc.OffsetLimitSquared) || !(Rotation.LengthSquared() is > .99f and < 1.01f) ||
            !(BankMix is >= 0 and <= 1)) return false;
        var pose = (hkaPose*)actual;
        int i = target.Bone;
        if (pose->Skeleton == null || pose->ModelPose.Data == null || pose->LocalPose.Data == null ||
            pose->BoneFlags.Data == null || i >= pose->ModelPose.Length || i >= pose->LocalPose.Length ||
            i >= pose->BoneFlags.Length || pose->ModelPose.Length > 4096 ||
            hkaPose.MemberFunctionPointers.AccessBoneModelSpace == null) return false;
        var pivot = pose->AccessBoneModelSpace(i, hkaPose.PropagateOrNot.Propagate);
        if (pivot == null) return false;
        ref var q = ref pivot->Rotation;
        ref var p = ref pivot->Translation;
        var source = new Quaternion(q.X, q.Y, q.Z, q.W);
        var position = new Vector3(p.X, p.Y, p.Z) + Offset / target.Scale;
        if (source.LengthSquared() is not (> .8f and < 1.2f) || !float.IsFinite(position.LengthSquared()))
            return false;
        var lean = *bank * BankMix;
        var correction = this;
        if (Wings.Seat > 0 && Wings.Seat < pose->LocalPose.Length)
        {
            // n_mount is a direct child of the fresh flight pivot. Read its
            // local transform before propagating the current correction.
            var seat = pose->LocalPose[Wings.Seat].Rotation;
            var attachment = new Quaternion(seat.X, seat.Y, seat.Z, seat.W);
            if (attachment.LengthSquared() is > .8f and < 1.2f)
                correction = this with { Rotation = Wings.Adapt(source, attachment, Rotation) };
        }
        var result = correction.Compose(source, lean);
        (q.X, q.Y, q.Z, q.W) = (result.X, result.Y, result.Z, result.W);
        (p.X, p.Y, p.Z) = (position.X, position.Y, position.Z);
        *bank = lean;
        return true;
    }
}
