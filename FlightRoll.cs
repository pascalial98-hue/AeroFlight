using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;

namespace AeroFlight;

public sealed unsafe partial class Plugin
{
    private BankSteering bankSteering;
    private ClassicBank classicBank;

    private void StopRoll()
    {
        roll = default;
        recovery = default;
        bankSteering = default;
        classicBank = default;
        rollRenderer?.Stop();
    }

    private void UpdateRoll(bool canSteer, float dt, Character* player)
    {
        var sample = bank.Sample;
        if (rollUnavailable || !canSteer || sample.Controller == 0)
        {
            StopRoll();
            return;
        }
        float? stickX = Config.VirtualStick && input is { Active: true, Looking: false } ? input.Offset.X : null;
        var auto = Config.AutoRoll && !Turning && Ui.AllowsRoll(Config.VirtualStick) &&
            (Config.VirtualStick ? stickX.HasValue : StickInput.Foreground());
        var wasRolling = roll.Active;
        var deadZone = Config.Tuning.DeadZone;
        var native = sample.Angle;
        if (Config.VirtualStick) classicBank = default;
        else sample = classicBank.Advance(sample, player->GameObject.Position, player->GameObject.Rotation, bank.Response, dt);
        var steering = bankSteering.Update(Config.VirtualStick, stickX, deadZone, sample.Request, dt) && !classicBank.Returning;
        var filtered = recovery.Advance(sample, dt, Config.BankReturnSeconds, wasRolling, steering);
        var pose = roll.Advance(filtered, dt, auto, Config.RollSeconds, auto ? stickX : null,
            Config.RollInertia, deadZone, Config.RollEasePercent).WithRecovery(native, filtered.Angle);
        if (wasRolling && !roll.Active)
        {
            rollStatus = rollRenderer?.DidRender == true
                ? "上次动作 · 反打滚转"
                : "未检测到当前坐骑的翻滚输出";
        }
        if (pose.Direction == 0)
        {
            rollRenderer?.Stop();
            return;
        }
        try
        {
            rollRenderer ??= new RollRenderer(interop, scanner, bank.Table);
            rollRenderer.Publish(sample.Controller, pose, !wasRolling && roll.Active);
            if (native != sample.Angle && !roll.Active && pose.Preview && pose.Angle == filtered.Angle)
                bank.ReportClassicBank(sample.Angle);
            if (roll.Active) rollStatus = null;
        }
        catch (Exception ex)
        {
            StopRoll();
            rollUnavailable = true;
            rollStatus = ex is RollBindingException ? ex.Message :
                $"翻滚接入失败（{ex.GetType().Name}）";
            rollStatus += "\n常规侧倾保留，重新加载插件可重试。";
            log.Warning(ex, "AeroFlight roll unavailable. Ordinary bank is unchanged.");
        }
    }
}

internal readonly record struct BankSample(nint Controller, float Angle, float Request, float Limit);

// An instantaneous visual result, independent of the input and movement controllers.
internal readonly record struct RollPose(int Direction, float Angle, bool Preview = false)
{
    // Don't overwrite the animation callback's fresh bank with an earlier
    // framework sample unless there is an actual visual correction.
    internal RollPose WithRecovery(float native, float filtered) =>
        Direction == 0 && native != filtered ? new(1, filtered, true) : this;

    internal float Compose(float native) => Direction == 0 || !float.IsFinite(native) ? native : Angle;
}

// One unwrapped angle and angular velocity, in radians and radians/sec. The
// native pose is an external reference, never an integration buffer.
internal struct RollAxis
{
    internal float Angle, Rate;

    internal void Track(float previous, float current, float dt)
    {
        // Track the normal animation exactly when synchronized. After a maneuver
        // damp the relative position AND velocity in the moving reference frame.
        var v = (current - previous) / dt;
        if (Angle == previous) { Angle = current; Rate = v; return; }
        const float omega = 24;
        var error = Angle - previous;
        var b = Rate - v + omega * error;
        var decay = MathF.Exp(-omega * dt);
        Angle = current + (error + b * dt) * decay;
        Rate = v + (Rate - v - omega * b * dt) * decay;
        if (MathF.Abs(Angle - current) < .00035f && MathF.Abs(Rate - v) < .02f)
        {
            Angle = current;
            Rate = v;
        }
    }

    internal void Drive(float target, float rateLimit, float inertia, float dt,
        float entry = 0, float easePercent = 0)
    {
        // Exact velocity response to a constant rate request. Substeps keep the
        // braking envelope consistent at low FPS. Rate is signed and reversible.
        var steps = Math.Max(1, (int)MathF.Ceiling(dt * 240));
        var h = dt / steps;
        var blend = 1 - MathF.Exp(-h / inertia);
        float span = target - entry;
        float depth = easePercent > 0 && MathF.Abs(span) > .001f ? .75f * Math.Min(easePercent, 100) / 100 : 0;
        for (int i = 0; i < steps; ++i)
        {
            float limit = rateLimit;
            if (depth > 0)
            {
                // Shape rate over the pilot's actual arc, never elapsed time.
                // Lead by the existing velocity lag so the peak is near mid-roll.
                float progress = Math.Clamp((Angle + Rate * inertia - entry) / span, 0, 1);
                float edge = MathF.Cos(MathF.PI * progress);
                limit *= 1 - depth * edge * edge;
            }
            var requested = Math.Clamp((target - Angle) / (4 * inertia), -limit, limit);
            Angle += h * requested + (Rate - requested) * inertia * blend;
            Rate += (requested - Rate) * blend;
        }
    }
}

// Detect only the choice of path. This never advances an animation or holds
// the pilot to a particular direction after the stick crosses center.
internal struct RollRoute
{
    private int lever, side;
    private float dwell, previous, age, still;
    internal bool Crossing { get; private set; }

    internal (int Side, int Lever) Read(BankSample sample, float x, float dt, bool virtualStick)
    {
        // Use the same degrees-to-radians conversion as the bank limit. At
        // exactly 40 degrees multiplying by PI first can differ by one ULP.
        const float deg = MathF.PI / 180;
        var threshold = Math.Clamp(sample.Limit * .8f, 40 * deg, 60 * deg);
        var along = x * lever;
        var travel = previous - along;
        if (!Crossing && dwell >= .07f && previous >= .6f && travel >= 3.8f * dt)
            Crossing = true;
        if (Crossing)
        {
            age += dt;
            still = travel > .01f ? 0 : still + dt;
            previous = along;
            if (age > (virtualStick ? .21f : .32f) || still > .045f || travel < -.08f)
                this = default;
            else if (along <= (virtualStick ? -.16f : -.28f))
            {
                var path = (side, lever);
                this = default;
                return path;
            }
            return default;
        }
        if (MathF.Abs(x) < .6f || MathF.Abs(sample.Angle) < threshold ||
            MathF.Sign(sample.Angle) * sample.Request < threshold * .8f)
        {
            this = default;
            return default;
        }
        if (MathF.Sign(x) != lever || MathF.Sign(sample.Angle) != side) dwell = 0;
        lever = MathF.Sign(x);
        side = MathF.Sign(sample.Angle);
        previous = MathF.Abs(x);
        dwell += dt;
        return default;
    }
}

internal struct RollMotion
{
    private nint owner;
    private RollAxis axis;
    private RollRoute route;
    private int side, initialLever;
    private float previousNative, trim, upright, entryAngle;
    private bool usingStick;
    internal RollPose Pose { get; private set; }
    internal bool Active => side != 0;
    internal float AngularRate => axis.Rate;

    internal RollPose Advance(BankSample sample, float dt, bool allowAuto, float seconds,
        float? stickX = null, float inertia = .045f, float deadZone = .06f, float easePercent = 0)
    {
        if (sample.Controller == 0 || !(dt >= 0 && dt <= .2f) ||
            !float.IsFinite(sample.Angle) || !float.IsFinite(sample.Request) ||
            !(sample.Limit > 0 && sample.Limit <= 1.58f) ||
            (stickX is float lever && !float.IsFinite(lever)))
        {
            this = default;
            return default;
        }
        if (owner != sample.Controller)
        {
            this = default;
            owner = sample.Controller;
            axis.Angle = previousNative = sample.Angle;
        }
        if (dt == 0) return Pose;
        var last = previousNative;
        previousNative = sample.Angle;
        var maxRate = MathF.Tau / (float.IsFinite(seconds) ? Math.Clamp(seconds, .6f, 1.8f) : 1.05f);
        inertia = float.IsFinite(inertia) ? Math.Clamp(inertia, .02f, .09f) : .045f;
        var stick = stickX.HasValue;
        var x = Math.Clamp(stickX ?? (sample.Request / sample.Limit), -1, 1);

        if (!Active)
        {
            if (allowAuto && dt <= .1f)
            {
                if (usingStick != stick) route = default;
                usingStick = stick;
                (side, initialLever) = route.Read(sample, x, dt, stick);
                if (Active) entryAngle = axis.Angle;
            }
            else route = default;
        }
        if (!Active)
        {
            // Carry the existing velocity across a quick sweep. Simply releasing
            // the stick or abandoning the sweep smoothly resumes ordinary banking.
            if (route.Crossing) axis.Drive(axis.Angle, 0, inertia, dt);
            else axis.Track(last, sample.Angle, dt);
            if (!route.Crossing && axis.Angle == sample.Angle) return Pose = default;
            return Pose = new(1, axis.Angle, true);
        }

        // The two possible ends of the same continuous axis are the current
        // upright branch and the adjacent one, one revolution apart. Reversing
        // the lever can switch branches on either side of the inverted point.
        var input = allowAuto && usingStick == stick ? -initialLever * x : 0;
        var dead = stick && float.IsFinite(deadZone) ? Math.Clamp(deadZone, 0, .25f) : .025f;
        var demand = MathF.CopySign(Math.Max(0, MathF.Abs(input) - dead) / (1 - dead), input);
        float branch, target, speed;
        if (demand == 0)
        {
            // Remove commanded torque first. With the stick centered, gradually
            // level toward the nearer upright side, accounting for momentum.
            if (trim == 0) upright = side * (axis.Angle + axis.Rate * inertia) > MathF.PI ? side * MathF.Tau : 0;
            trim += (1 - trim) * (1 - MathF.Exp(-dt / .20f));
            branch = upright;
            target = branch + sample.Angle;
            speed = trim * MathF.Min(maxRate, MathF.PI);
        }
        else
        {
            trim = 0;
            branch = demand > 0 ? side * MathF.Tau : 0;
            // During a reversal the game's bank can still be on the old side.
            // Never chase it beyond the selected upright branch.
            target = branch + (side * sample.Angle * demand < 0 ? sample.Angle : 0);
            speed = maxRate * MathF.Abs(demand);
        }

        // Only shape the original roll. The pilot retains full authority
        // when braking, releasing or pulling back through the roll.
        axis.Drive(target, speed, inertia, dt, entryAngle, demand > 0 ? easePercent : 0);
        // Once the mount is visibly upright, a new steering correction must
        // not be able to select the other end of the previous revolution.
        // In particular, the drive can stop at level while the native bank
        // still leans the wrong way, so it may never reach branch + bank.
        const float deg = MathF.PI / 180;
        var nearest = side * axis.Angle > MathF.PI ? side * MathF.Tau : 0;
        var level = MathF.Abs(axis.Angle - nearest) <= 7 * deg;
        var bankRate = (sample.Angle - last) / dt;
        var atBank = MathF.Abs(axis.Angle - branch - sample.Angle) <= 4 * deg &&
            MathF.Min(MathF.Abs(axis.Rate), MathF.Abs(axis.Rate - bankRate)) <= 18 * deg;
        if (level || atBank)
        {
            // Release the steering state now. Track takes over the remaining
            // motion from this same angle and rate on the next frame.
            axis.Angle -= level ? nearest : branch;
            side = initialLever = 0;
            trim = upright = 0;
            route = default;
            return Pose = new(1, axis.Angle, true);
        }
        return Pose = new(side, axis.Angle);
    }
}

internal sealed class RollBindingException(string message) : Exception(message);

// Validate the original method separately from the live entry. Dalamud can
// keep its dispatch stub installed even after the previous hook was disposed.
internal static class RollBinding
{
    internal const int Rva = 0x184C1C0;
    internal static ReadOnlySpan<byte> Expected =>
        [0x40,0x53,0x48,0x83,0xec,0x20,0x48,0x81,0xc1,0x10,0x01,0,0,
         0x48,0x8b,0xda,0xe8,0x3b,0xc4,0xff,0xff,0xf3,0x0f,0x11,0x43,0x04,0x48,0x83,0xc4,0x20,0x5b,0xc3];

    internal static bool Matches(ReadOnlySpan<byte> original, ReadOnlySpan<byte> live)
    {
        if (!original.SequenceEqual(Expected) || live.Length != Expected.Length) return false;
        if (live.SequenceEqual(Expected)) return true;
        // Only the observed 13-byte shared entry is accepted. The address is
        // owned by Dalamud. Do not resolve it, patch it or restore any bytes.
        return live[0] == 0xff && live[1] == 0x24 && live[2] == 0x25 && live[3..7].ContainsAnyExcept((byte)0) &&
            !live[7..13].ContainsAnyExcept((byte)0x90) && live[13..].SequenceEqual(Expected[13..]);
    }

    internal static bool MatchesFile(string path, ReadOnlySpan<byte> live)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var image = new PEReader(stream);
        var original = image.GetSectionData(Rva).GetContent(0, Expected.Length);
        return Matches(original.AsSpan(), live);
    }

    internal static unsafe void Validate(ISigScanner scanner, nint address)
    {
        if (address != scanner.Module.BaseAddress + Rva || Rva < scanner.TextSectionOffset ||
            Rva + Expected.Length > scanner.TextSectionOffset + scanner.TextSectionSize)
            throw new RollBindingException("翻滚接口位置与当前客户端不符");
        var live = new ReadOnlySpan<byte>((void*)address, Expected.Length);
        if (live.SequenceEqual(Expected)) return;
        var verified = scanner.IsCopy && scanner.SearchBase != 0
            ? Matches(new ReadOnlySpan<byte>((void*)(scanner.SearchBase + Rva), Expected.Length), live)
            : MatchesFile(scanner.Module.FileName, live);
        if (!verified) throw new RollBindingException("翻滚接口校验未通过，请检查客户端版本");
    }
}

// CN 2026.11.25. The animation dispatcher passes the current primary Havok
// pose as its fourth argument. Forward all four arguments unchanged. The
// second float of the per-frame result is the native bank.
internal sealed unsafe class RollRenderer : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void EvaluateBank(nint controller, nint result, nint context, nint rig);
    private readonly Hook<EvaluateBank> hook;
    private sealed record Frame(nint Owner, RollPose Pose, long Deadline);
    private Frame? frame;
    private sealed record FlipFrame(TurnRig Rig, TurnMotion Pose, long Deadline);
    private FlipFrame? flip;
    private int flipHits;
    internal int FlipHits => Volatile.Read(ref flipHits);
    internal void PublishFlip(TurnRig target, TurnMotion pose, long now, bool starting)
    {
        if (starting) Interlocked.Exchange(ref flipHits, 0);
        Volatile.Write(ref flip, new(target, pose, now + TurnBrake.Lease));
    }
    internal void StopFlip() => Volatile.Write(ref flip, null);
    private int hits;

    internal RollRenderer(IGameInteropProvider interop, ISigScanner scanner, nint table)
    {
        if (table == 0) throw new RollBindingException("当前坐骑的翻滚动作不受支持");
        var address = ((nint*)table)[2];
        RollBinding.Validate(scanner, address);
        hook = interop.HookFromAddress<EvaluateBank>(address, Evaluate);
        try { hook.Enable(); }
        catch { hook.Dispose(); throw; }
    }

    internal void Publish(nint owner, RollPose pose, bool starting)
    {
        if (starting) Interlocked.Exchange(ref hits, 0);
        Volatile.Write(ref frame, new Frame(owner, pose, Environment.TickCount64 + 180));
    }
    internal bool DidRender => Volatile.Read(ref hits) > 0;
    internal void Stop() => Volatile.Write(ref frame, null);

    internal static bool Apply(nint current, nint owner, nint result, RollPose pose)
    {
        if (current == 0 || current != owner || result == 0 || pose.Direction == 0) return false;
        var output = (float*)result + 1;
        if (!(MathF.Abs(*output) <= MathF.PI)) return false;
        *output = pose.Compose(*output);
        return true;
    }

    private void Evaluate(nint controller, nint result, nint context, nint rig)
    {
        hook.Original(controller, result, context, rig);
        var turn = Volatile.Read(ref flip);
        if (turn != null && turn.Rig.Controller == controller && result != 0 && Environment.TickCount64 <= turn.Deadline)
        {
            try
            {
                if (turn.Pose.Apply(turn.Rig, rig, (float*)result + 1))
                {
                    Interlocked.Increment(ref flipHits);
                    return;
                }
            }
            catch (Exception) { Volatile.Write(ref flip, null); }
        }
        var f = Volatile.Read(ref frame);
        if (f == null || f.Owner != controller || result == 0 || Environment.TickCount64 > f.Deadline) return;
        if (Apply(controller, f.Owner, result, f.Pose) && !f.Pose.Preview) Interlocked.Increment(ref hits);
    }

    public void Dispose()
    {
        StopFlip();
        Stop();
        hook.Dispose();
    }
}
