using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using static AeroFlight.TurnShot;

namespace AeroFlight;

// Only the six-wing rig: n_hara carries n_mount as well as all three
// wing pairs. Do not rotate the rider independently of the attachment.
internal readonly record struct WingPosture(int Seat, Vector3 Torso, float Entry, float Progress)
{
    internal const float Deg = MathF.PI / 180;
    // Uniform scaling preserves the tangent of the half-loop.
    internal static readonly Vector3 Travel = new(.62f);

    internal static float Lean(Vector3 line) =>
        Math.Clamp(MathF.Atan2(line.Z, line.Y), -25 * Deg, 105 * Deg);

    internal float Correction(float live)
    {
        // Enter from the pose actually on screen. During the half loop the
        // rider's torso, rather than the standing bind frame, points along
        // the flight path. Return to the current pose, even if W was released.
        float reference = float.Lerp(Entry, 88 * Deg, Ease(Progress, 0, .29f));
        return (reference - live) * Ease(Progress, 0, .105f) *
            (1 - Ease(Progress, .77f, 1));
    }

    internal Quaternion Adapt(Quaternion animation, Quaternion attachment, Quaternion flip)
    {
        Vector3 line = Vector3.Transform(Torso, animation * attachment);
        if (!(line.Y * line.Y + line.Z * line.Z > .15f)) return flip;
        return flip * Quaternion.CreateFromAxisAngle(Vector3.UnitX, Correction(Lean(line)));
    }

    internal TurnMotion Rebase(TurnMotion planned, float yawError)
    {
        // The game can retain the previous draw yaw while movement is
        // braking. Use the rendered frame for BOTH translation and attitude.
        var align = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yawError);
        var offset = planned.Offset * Travel;
        return planned with { Offset = Vector3.Transform(offset, align),
            Rotation = align * planned.Rotation, Wings = this };
    }
}

internal sealed unsafe class WingTurn
{
    private readonly int seat, waist, neck;
    private readonly nint riderSkeleton;
    private readonly float startLean, startYaw;
    private Vector3 torso;
    private float yaw, peakError, error;
    private int reads;

    private WingTurn(int seat, int waist, int neck, nint riderSkeleton, Vector3 torso, float lean, float yaw)
    {
        this.seat = seat;
        this.waist = waist;
        this.neck = neck;
        this.riderSkeleton = riderSkeleton;
        this.torso = torso;
        startLean = lean;
        startYaw = this.yaw = yaw;
    }

    private static int Index(hkaPose* p, string name)
    {
        if (p == null || p->Skeleton == null || p->Skeleton->Bones.Data == null ||
            p->Skeleton->Bones.Length is <= 0 or > 2048) return -1;
        var bones = p->Skeleton->Bones;
        for (int i = 0; i < bones.Length; i++)
            if (bones[i].Name.String == name) return i;
        return -1;
    }

    private static hkaPose* Rider(Character* actor)
    {
        var model = (CharacterBase*)actor->DrawObject;
        if (model == null || model->GetObjectType() != ObjectType.CharacterBase ||
            model->Skeleton == null || model->Skeleton->PartialSkeletons == null ||
            model->Skeleton->PartialSkeletonCount is 0 or > 32) return null;
        return model->Skeleton->PartialSkeletons[0].GetHavokPose(0);
    }

    // These are in rider model space, so our own mount rotation never feeds
    // back into the next sample. Do not request a pose sync on this thread.
    private static bool Point(hkaPose* p, int bone, out Vector3 point)
    {
        point = default;
        if (bone < 0 || p == null || p->Skeleton == null) return false;
        if (p->ModelInSync != 0 && p->ModelPose.Data != null && bone < p->ModelPose.Length)
        {
            var v = p->ModelPose[bone].Translation;
            point = new(v.X, v.Y, v.Z);
            return true;
        }
        // The animation can be between model-space syncs on the tick where
        // A+D is pressed. Compose only the requested chain from local data.
        var parents = p->Skeleton->ParentIndices;
        if (p->LocalInSync == 0 || p->LocalPose.Data == null || parents.Data == null ||
            parents.Length != p->LocalPose.Length || parents.Length > 2048) return false;
        for (int depth = 0; depth < 32; depth++)
        {
            if (bone < 0 || bone >= parents.Length) return false;
            var tr = p->LocalPose[bone];
            var q = tr.Rotation;
            var s = tr.Scale;
            point = Vector3.Transform(point * new Vector3(s.X,s.Y,s.Z), new Quaternion(q.X,q.Y,q.Z,q.W))
                + new Vector3(tr.Translation.X, tr.Translation.Y, tr.Translation.Z);
            bone = parents[bone];
            if (bone == -1) return true;
        }
        return false;
    }

    private static bool Line(hkaPose* p, int a, int b, out Vector3 line)
    {
        line = default;
        if (!Point(p, a, out var x) || !Point(p, b, out var y)) return false;
        line = y - x;
        if (!(line.LengthSquared() is > .0025f and < 4)) return false;
        line = Vector3.Normalize(line);
        return true;
    }

    private static bool Yaw(Character* actor, out float angle)
    {
        var q = actor->Mount.MountObject->DrawObject->Rotation;
        var z = Vector3.Transform(Vector3.UnitZ, new Quaternion(q.X, q.Y, q.Z, q.W));
        angle = MathF.Atan2(z.X, z.Z);
        return z.X*z.X + z.Z*z.Z is > .2f and < 1.25f;
    }

    internal static WingTurn? Capture(Character* actor, TurnRig rig)
    {
        // Only inspect the freshly resolved primary pose. A mount ID alone
        // cannot distinguish a replacement rig from the stock Cosmoboard.
        var p = (hkaPose*)rig.Pose;
        int seat = Index(p, "n_mount");
        if (seat < 0 || Index(p, "n_upperwing") < 0 || Index(p, "n_lowerwing") < 0 ||
            Index(p, "n_wing") < 0 || p->Skeleton->ParentIndices.Data == null ||
            seat >= p->Skeleton->ParentIndices.Length || p->Skeleton->ParentIndices[seat] != rig.Bone ||
            !Yaw(actor, out float yaw)) return null;
        var rider = Rider(actor);
        int waist = Index(rider,"n_hara"), neck = Index(rider,"j_kubi");
        if (!Line(rider, waist, neck, out var axis)) return null;
        var world = (Quaternion)((CharacterBase*)actor->DrawObject)->Skeleton->Transform.Rotation;
        if (!(world.LengthSquared() is > .8f and < 1.2f)) return null;
        var inv = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -yaw);
        float lean = WingPosture.Lean(Vector3.Transform(axis, inv * world));
        return new(seat, waist, neck, (nint)rider->Skeleton, axis, lean, yaw);
    }

    internal TurnMotion Adjust(Character* actor, TurnMotion planned, TurnShot shot, float t)
    {
        var rider = Rider(actor);
        if (rider != null && (nint)rider->Skeleton == riderSkeleton && Line(rider,waist,neck,out var axis))
        {
            torso = axis;
            reads++;
        }
        if (Yaw(actor, out var current)) yaw = current;
        float diff = Wrap(shot.FacingDelta - Wrap(yaw - startYaw));
        // Full-strength correction is periodic. Start the exit fade on the
        // nearest branch even if the game just caught up by a whole turn.
        if (t <= .72f) error = diff;
        else error += Wrap(diff - error);
        peakError = MathF.Max(peakError, MathF.Abs(diff));
        // Once forward control has returned, allow ordinary steering to
        // take over. Never interpolate through the +/-pi discontinuity.
        float weight = Ease(t,0,.07f) * (1 - Ease(t,.72f,.87f));
        return new WingPosture(seat, torso, startLean, t).Rebase(planned, error * weight);
    }

    internal string Summary => $"entry {startLean / WingPosture.Deg:F1} deg, peak draw difference {peakError / WingPosture.Deg:F1} deg, samples {reads}";
}
