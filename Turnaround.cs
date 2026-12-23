using System.Diagnostics;
using System.Numerics;
using Dalamud.Plugin.Ipc;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using NativeCamera = FFXIVClientStructs.FFXIV.Client.Game.Camera;

namespace AeroFlight;

// Snapshot at key-down. Never attach a new camera partway through a flip.
internal readonly record struct TurnView(bool Cinematic)
{
    internal bool AllowsLook(bool left, bool looking, bool overUi) =>
        (!left && !looking) || (!Cinematic && !overUi);

    // Existing subscribers treat out-of-range weights as no orbit. Updated
    // POV+ can also ignore the moving rider attachment during observation.
    internal float Signal(float weight) => Cinematic ? Math.Max(weight, .0001f) : -1f;
}

// The native brake acknowledges the input, not the end of the glide.
// Let residual motion finish before sampling the centre of the visual arc.
internal struct TurnSettle
{
    private Vector3? previous;
    private double last;
    internal bool Stopped { get; private set; }
    internal bool Sample(Vector3 position, double now)
    {
        if (Stopped) return true;
        if (previous is Vector3 start && now > last)
        {
            float limit = (float)(now - last) * .00065f;
            Stopped = Vector3.DistanceSquared(position, start) <= limit * limit;
        }
        previous = position;
        last = now;
        return Stopped;
    }
}

internal struct TurnClock
{
    private double pressed, started, last;
    private float milliseconds;
    internal bool Active { get; private set; }
    internal float Progress { get; private set; }
    internal bool Coasting { get; private set; }
    internal float HandoffAngle { get; private set; }
    internal float CoastSeconds { get; private set; }

    internal void Begin(double now, float seconds)
    {
        this = default;
        if (!(seconds >= .85f && seconds <= 2)) return;
        Active = true;
        pressed = last = now;
        started = -1;
        milliseconds = seconds * 1000;
    }

    internal bool Step(double now, bool held, bool stationary = true)
    {
        if (!Active || !double.IsFinite(now) || now < last || now - last > TurnBrake.Lease ||
            (!Coasting && !held && (started >= 0 || now - pressed > TurnBrake.Lease)) ||
            (started < 0 && now - pressed > 480))
        {
            this = default;
            return false;
        }
        last = now;
        if (!Coasting && (!held || !stationary)) return false;
        if (started < 0) started = now;
        Progress = (float)Math.Clamp((now - started) / milliseconds, 0, 1);
        return true;
    }

    // The shot still has a descent and a camera settle to play after yaw
    // has finished. Give translation back once the actual heading agrees.
    internal bool ReleaseAtHeading(float observedDegrees)
    {
        if (!Active || Coasting || Progress < .73f || !(observedDegrees is >= 172 and <= 180.01f)) return false;
        Coasting = true;
        HandoffAngle = observedDegrees;
        CoastSeconds = (1 - Progress) * milliseconds / 1000;
        return true;
    }
}

public sealed unsafe partial class Plugin
{
    private TurnChord turnKeys;
    private TurnClock turnTime;
    private TurnView turnStyle;
    private TurnSettle settle;
    private TurnRig flipTarget;
    private WingTurn? wingTurn;
    private TurnBrake? brake;
    private TurnCamera? orbit;
    private bool turnUnavailable;
    private nint turnOwner, turnView;
    private int turnSide;
    private float entryFacing, entryCamera;
    private long turnDeadline;
    private float turnWeight;
    private bool linkedDuringTurn;
    private Vector3? pauseOrigin;
    private float pauseTravel;
    private float departure;
    private ICallGateProvider<float>? turnProvider;
    internal bool Turning => turnTime.Active;
    internal bool HoldingHeading => Turning && !turnTime.Coasting;

    private void ResetChord()
    {
        turnKeys = default;
        turnKeys.Read(StickInput.Down('A'), StickInput.Down('D'), false, Environment.TickCount64);
    }

    private bool KeyboardFree(TurnView view)
    {
        var module = RaptureAtkModule.Instance();
        return module != null && AtkModule.MemberFunctionPointers.IsTextInputActive != null &&
            !module->IsTextInputActive() && StickInput.Foreground() && !StickInput.Down(0x1b) &&
            !StickInput.Down(0x12) && !StickInput.Down(0x11) && !StickInput.Down(0x10) &&
            view.AllowsLook(StickInput.Down(1), input is { Looking: true, WaitingForCenter: false }, Ui.MouseOnUi);
    }

    // Optional composition weight only. AeroFlight owns the clock, heading
    // and orbit in both cases, so losing a subscriber cannot strand the turn.
    private void LinkTurn()
    {
        try
        {
            var provider = pi.GetIpcProvider<float>("AeroFlight.Turnaround.V1");
            provider.RegisterFunc(() =>
            {
                if (Environment.TickCount64 > turnDeadline) return 0f;
                if (turnWeight != 0) linkedDuringTurn = true;
                return turnWeight;
            });
            turnProvider = provider;
        }
        catch (Exception ex) { log.Warning(ex, "Optional shoulder framing link unavailable."); }
    }

    private void UpdateTurn(Character* player, bool canSteer)
    {
        try
        {
            if (!Config.ExperimentalQuickTurn || turnUnavailable || !canSteer)
            {
                if (Turning) StopTurn();
                ResetChord();
                return;
            }
            long now = Environment.TickCount64;
            bool a = StickInput.Down('A'), d = StickInput.Down('D');
            if (!Turning) turnStyle = new(Config.TurnCameraEnabled);
            bool allowed = (a || d || Turning) && !Ui.Editing && input is not { Suspended: true }
                && !roll.Active && KeyboardFree(turnStyle);
            int side = turnKeys.Read(a, d, allowed && !Turning, now);
            if (!Turning && side == 0) return;
            var manager = CameraManager.Instance();
            NativeCamera* camera = manager == null ? null : manager->Camera;
            if (!allowed || camera == null || (nint)player->MoveController.OwnerObject != (nint)player ||
                !float.IsFinite(player->GameObject.Rotation) || !float.IsFinite(camera->DirH))
            {
                StopTurn();
                return;
            }
            var scene = &camera->SceneCamera;
            double animationTime = Stopwatch.GetElapsedTime(0).TotalMilliseconds;
            if (!Turning)
            {
                if (GameObject.MemberFunctionPointers.SetRotation == null)
                    throw new InvalidOperationException("Native turn function unavailable.");
                brake ??= new TurnBrake(interop, scanner);
                if (turnStyle.Cinematic)
                {
                    orbit ??= new TurnCamera(interop, scene);
                    if (!orbit.Supports(scene))
                    {
                        log.Warning("Turn skipped. The current camera does not support the orbit.");
                        return;
                    }
                }
                turnOwner = (nint)player;
                turnView = (nint)camera;
                turnSide = side;
                entryFacing = player->GameObject.Rotation;
                entryCamera = camera->DirH;
                PrepareFlip(player);
                animationTime = Stopwatch.GetElapsedTime(0).TotalMilliseconds;
                now = Environment.TickCount64;
                turnTime.Begin(animationTime, Config.TurnSeconds);
                input?.CenterForTurn();
                StopRoll();
            }
            if ((nint)player != turnOwner || (nint)camera != turnView ||
                (turnStyle.Cinematic && !orbit!.Supports(scene)))
            {
                StopTurn();
                return;
            }
            if (!turnTime.Coasting) brake!.Pause((nint)(&player->MoveController), now);
            // Notify the lens before the first stationary frame and keep
            // the channel alive through the very last frame of the descent.
            turnWeight = turnStyle.Signal(turnWeight);
            turnDeadline = now + TurnBrake.Lease;
            Vector3 current = player->GameObject.Position;
            bool ready = brake!.Ready(now);
            if (!turnTime.Step(animationTime, ready, settle.Sample(current, animationTime)))
            {
                if (!Turning)
                {
                    log.Warning(ready ? "Turn cancelled. Still gliding after brake." :
                        "Turn cancelled. The local flight pause was not confirmed.");
                    StopTurn();
                }
                return;
            }
            // The brake can only withhold input. If the mount is still moving,
            // abandon the manoeuvre instead of correcting its position.
            pauseOrigin ??= current;
            float distance = Vector3.Distance(pauseOrigin.Value, current);
            if (turnTime.Coasting) departure = distance;
            else pauseTravel = Math.Max(pauseTravel, distance);
            if (!(pauseTravel < 1.25f) || !float.IsFinite(distance))
            {
                log.Warning("Turn cancelled. Mount did not remain stationary.");
                StopTurn();
                return;
            }
            float degrees = MathF.Abs(TurnShot.Wrap(player->GameObject.Rotation - entryFacing)) * (180 / MathF.PI);
            var frame = ComposeTurn(player, now, turnTime.Progress);
            if (!turnTime.Coasting)
            {
                player->GameObject.SetRotation(frame.Facing);
                if (turnStyle.Cinematic) camera->DirH = frame.Camera;
                if (turnTime.ReleaseAtHeading(degrees)) brake.Stop();
            }
            if (turnStyle.Cinematic) orbit!.Publish(scene, frame, now);
            turnWeight = turnStyle.Signal(frame.Weight);
            if (turnTime.Progress >= 1)
            {
                if (wingTurn != null) log.Information("Wing turn: {Summary}", wingTurn.Summary);
                log.Information("Turn: {Degrees:F1} deg, drift {Drift:F2} m, orbit {Frames} frames, shoulder {Linked}, flip {Poses} poses, release {Seconds:F2} s early, departure {Travel:F2} m.",
                    turnTime.Coasting ? turnTime.HandoffAngle : degrees, pauseTravel,
                    turnStyle.Cinematic ? orbit!.Frames : 0, linkedDuringTurn,
                    flipTarget.Valid ? rollRenderer!.FlipHits : 0, turnTime.CoastSeconds, departure);
                StopTurn();
            }
        }
        catch (Exception ex)
        {
            StopTurn();
            turnUnavailable = true;
            log.Warning(ex, "AeroFlight turnaround unavailable. Other flight controls remain enabled.");
        }
    }

    private void PrepareFlip(Character* player)
    {
        if (!Config.TurnFlip || rollUnavailable) return;
        try
        {
            var target = bank.TurnTarget(player);
            if (!target.Valid) return;
            rollRenderer ??= new RollRenderer(interop, scanner, bank.Table);
            flipTarget = target;
            wingTurn = WingTurn.Capture(player, target);
        }
        catch (Exception ex) { log.Warning(ex, "Flight pose unavailable. Using orbit only."); }
    }

    private TurnShot ComposeTurn(Character* player, long now, float progress)
    {
        if (flipTarget.Valid)
        {
            var rig = bank.TurnTarget(player);
            // Never enter an animation halfway through, or apply it to a
            // replacement skeleton. Keep the original orbit as the fallback.
            if (!rig.Valid || rig.Controller != flipTarget.Controller || rig.Pose != flipTarget.Pose ||
                rig.Bone != flipTarget.Bone || (progress > .09f && rollRenderer!.FlipHits == 0))
            {
                rollRenderer?.StopFlip();
                flipTarget = default;
            }
        }
        if (!flipTarget.Valid) return TurnShot.At(entryFacing, entryCamera, turnSide, progress);
        var shot = TurnShot.At(entryFacing, entryCamera, turnSide, progress, true);
        var pose = TurnMotion.At(progress, turnSide, shot.FacingDelta);
        var travel = pose.WorldOffset(shot.Facing);
        if (wingTurn != null)
        {
            pose = wingTurn.Adjust(player, pose, shot, progress);
            travel *= WingPosture.Travel;
        }
        rollRenderer!.PublishFlip(flipTarget, pose, now, progress == 0);
        return shot.FollowArc(travel, progress);
    }

    private void StopTurn()
    {
        rollRenderer?.StopFlip();
        wingTurn = null;
        flipTarget = default;
        settle = default;
        brake?.Stop();
        orbit?.Stop();
        turnTime = default;
        turnWeight = 0;
        turnDeadline = 0;
        turnOwner = turnView = 0;
        pauseOrigin = null;
        pauseTravel = departure = 0;
        linkedDuringTurn = false;
    }

    private void DisposeTurn()
    {
        try { turnProvider?.UnregisterFunc(); }
        catch (Exception ex) { log.Warning(ex, "Turnaround IPC cleanup failed."); }
        orbit?.Dispose();
        brake?.Dispose();
    }
}
