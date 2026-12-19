using System.Numerics;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using SceneCamera = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Camera;

namespace AeroFlight;

// One render-only orbit works with the stock camera and with a shoulder
// camera. Its pitch/bank never become input to the native flight controller.
internal sealed unsafe class TurnCamera : IDisposable
{
    private readonly Hook<SceneCamera.Delegates.UpdateRender> hook;
    private readonly nint entry;
    private nint owner;
    private TurnShot shot;
    private float entryFov;
    private long until;
    internal bool Faulted { get; private set; }
    internal int Frames { get; private set; }

    internal TurnCamera(IGameInteropProvider interop, SceneCamera* scene)
    {
        entry = (nint)scene->VirtualTable->UpdateRender;
        if (entry == 0 || BGCollisionModule.MemberFunctionPointers.RaycastMaterialFilter == null)
            throw new InvalidOperationException("Camera or collision checks unavailable.");
        hook = interop.HookFromAddress<SceneCamera.Delegates.UpdateRender>(entry, Render);
        try { hook.Enable(); }
        catch { hook.Dispose(); throw; }
    }

    internal bool Supports(SceneCamera* scene) =>
        !Faulted && scene != null && (nint)scene->VirtualTable->UpdateRender == entry && (scene->Flags & 1) != 0;

    internal void Publish(SceneCamera* scene, TurnShot value, long now)
    {
        if (owner == 0)
        {
            Frames = 0;
            entryFov = scene->RenderCamera == null ? 0 : scene->RenderCamera->FoV;
        }
        owner = (nint)scene;
        shot = value;
        until = now + TurnBrake.Lease;
    }

    internal void Stop() => owner = 0;

    private void Render(SceneCamera* scene)
    {
        if (owner == 0 || owner != (nint)scene || Faulted || Environment.TickCount64 > until ||
            (scene->Flags & 1) == 0)
        {
            hook.Original(scene);
            return;
        }
        var oldEye = scene->Position;
        var oldUp = scene->Vector_1;
        var oldLook = scene->LookAtVector;
        var appliedLook = oldLook;
        var appliedEye = oldEye;
        var appliedUp = oldUp;
        bool changed = false;
        try
        {
            Vector3 look = oldLook;
            if (shot.TryOrbit(oldEye, look, oldUp, out var eye, out var up, entryFov))
            {
                var delta = eye - look;
                float distance = delta.Length();
                var dir = delta / distance;
                // Follow part of the climb. The remainder moves the rider in
                // frame. Check BOTH the shifted target and its camera arm.
                var shift = shot.Focus;
                var reach = shift.Length();
                if (reach > .001f && BGCollisionModule.RaycastMaterialFilter(look, shift / reach, out var block, reach + .12f))
                {
                    var free = Vector3.Dot((Vector3)block.Point - look, shift / reach) - .12f;
                    shift *= Math.Clamp(free / reach, 0, 1);
                }
                var target = look + shift;
                eye += shift;
                if (BGCollisionModule.RaycastMaterialFilter(target, dir, out var hit, distance + .12f))
                {
                    float space = Vector3.Dot((Vector3)hit.Point - target, dir) - .12f;
                    if (space > .25f) eye = target + dir * Math.Min(space, distance);
                    else { eye = oldEye; up = oldUp; target = look; }
                }
                appliedLook = target;
                appliedEye = eye;
                appliedUp = up;
                scene->LookAtVector = appliedLook;
                scene->Position = appliedEye;
                scene->Vector_1 = appliedUp;
                changed = true;
                Frames++;
            }
        }
        catch (Exception) { Faulted = true; }
        try { hook.Original(scene); }
        finally
        {
            if (changed && scene->Position.Equals(appliedEye)) scene->Position = oldEye;
            if (changed && scene->LookAtVector.Equals(appliedLook)) scene->LookAtVector = oldLook;
            if (changed && scene->Vector_1.Equals(appliedUp)) scene->Vector_1 = oldUp;
        }
    }

    public void Dispose()
    {
        Stop();
        hook.Dispose();
    }
}
