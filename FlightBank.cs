using System.Diagnostics;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using RenderSkeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;

namespace AeroFlight;

// CN 2026.11.25. Only use these visual animation offsets for the exact client
// they were checked against. No change to the EXD, Effects, or refresh flags.
[StructLayout(LayoutKind.Explicit)]
internal unsafe struct MountModel
{
    [FieldOffset(0xA0)] internal RenderSkeleton* Skeleton;
    [FieldOffset(0x170)] internal MountMotion* Motion;
}

[StructLayout(LayoutKind.Explicit)]
internal unsafe struct MountMotion
{
    [FieldOffset(0x10)] internal RenderSkeleton* Skeleton;
    [FieldOffset(0x448)] internal BankController* Bank;
}

[StructLayout(LayoutKind.Explicit)]
internal struct BankController
{
    [FieldOffset(0)] internal nint Table;
    [FieldOffset(0x110)] internal float GroundRadians;
    [FieldOffset(0x114)] internal float AirRadians;
    [FieldOffset(0x118)] internal float GroundResponse;
    [FieldOffset(0x11C)] internal float AirResponse;
    [FieldOffset(0x148)] internal float TurnStrength;
    [FieldOffset(0x158)] internal int TiltMode;
    [FieldOffset(0x164)] internal float BeforeLimit;
    [FieldOffset(0x1AC)] internal float OutputRadians;
    [FieldOffset(0x2F8)] internal short AirPivot;
    [FieldOffset(0x2FA)] internal ushort AirPivotOptions;

    internal static unsafe nint ClientTable()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            using var exe = process.MainModule;
            if (exe == null || !string.Equals(exe.ModuleName, "ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase)
                || exe.ModuleMemorySize != 0x3812000 || Path.GetDirectoryName(exe.FileName) is not { } dir
                || File.ReadAllText(Path.Combine(dir, "ffxivgame.ver")).Trim() != "2026.11.25.0000.0000")
                return 0;
            var image = exe.BaseAddress;
            var table = (nint*)(image + 0x22DBB90);
            return table[0] == image + 0x1859110 && table[1] == image + 0x184C1A0 &&
                table[2] == image + 0x184C1C0 ? (nint)table : 0;
        }
        catch (Exception) { return 0; }
    }
}

internal readonly record struct Tilt(float Radians, float Response)
{
    internal float Degrees => MathF.Abs(Radians) * (180f / MathF.PI);
    internal bool Valid => Degrees is >= 2.99f and <= 90.01f && Response is > 0 and <= 10;
    // Some mounts reverse the tilt axis. Preserve its sign and base response.
    internal Tilt Adjust(FlightSettings cfg) => new(
        MathF.CopySign(cfg.BankDegrees * (MathF.PI / 180f), Radians), Response * cfg.BankResponse);
}

// The type-0 visual controller converts actual turns to a bank request, clamps
// that request, then smoothes the pose. Scale only the first step. The unclamped
// signal lets us settle without winding up at the cap or forcing a pose at rest.
internal unsafe struct StickBank
{
    private float baseline, last;
    private bool conflict;

    internal void Release(BankController* ctrl)
    {
        if (baseline == 0) return;
        if (ctrl->TurnStrength != last) conflict = true;
        else if (last != baseline) ctrl->TurnStrength = baseline;
        baseline = last = 0;
    }

    internal void Update(BankController* ctrl, float horizontal, float dt)
    {
        if (conflict) return;
        if (baseline != 0 && ctrl->TurnStrength != last)
        {
            Release(ctrl);
            return;
        }
        if (!(horizontal > .25f && horizontal <= 1.001f && dt > 0 && dt <= .12f)
            || ctrl->TiltMode != 0 || !float.IsFinite(ctrl->BeforeLimit))
        {
            Release(ctrl);
            return;
        }
        if (baseline == 0)
        {
            if (ctrl->TurnStrength is not (> 0 and <= 20)) return;
            baseline = last = ctrl->TurnStrength;
        }

        var x = Math.Min(1, horizontal);
        var fraction = (x - .25f) / .75f;
        var ceiling = 1 + 2 * fraction * fraction * (3 - 2 * fraction);
        // Leave a little margin at full throw for frame-to-frame variation.
        // Gain can never reduce the native bank, nor create one without turning.
        var target = x * (.35f + .75f * x);
        var request = MathF.Abs(ctrl->BeforeLimit);
        var error = target - request / MathF.Abs(ctrl->AirRadians);
        var change = MathF.Abs(error) <= .025f ? 0 : Math.Clamp(error, -.5f, .5f) * 16 * Math.Min(dt, .04f);
        var multiplier = request < .001f ? 1 : Math.Clamp(last / baseline + change, 1, ceiling);
        var next = baseline * multiplier;
        if (next == last) return;
        ctrl->TurnStrength = last = next;
    }
}

internal sealed unsafe class FlightBank(nint expectedTable)
{
    private readonly record struct Identity(ushort Id, nint Mount, nint Draw, nint Motion, nint Controller);
    private Identity owner;
    private Tilt original, written;
    private StickBank assist;
    private (bool Stick, bool Assist) peakMode;
    private long reportAt;
    private bool withdrawn, confirmed;
    internal bool Applied => owner != default && !withdrawn;
    internal nint Table => expectedTable;
    internal float Response => written.Response;
    private float? assisted;
    internal BankSample Sample { get; private set; }
    internal float Peak { get; private set; }
    internal float? Output { get; private set; }
    internal string? Reason { get; private set; }
    internal string? Status => !Applied ? Reason : !confirmed ? "正在确认坐骑侧倾参数…" :
        $"原始 {original.Degrees:0.#}°    动作上限 {written.Degrees:0.#}°    响应 {written.Response / original.Response:0.00}×\n" +
        (assisted is float corrected ? $"补偿后 {corrected:0.0}°    本次峰值 {Peak:0.0}°" :
         Output is float value ? $"动作输出 {value:0.0}°    本次峰值 {Peak:0.0}°" : "等待侧倾动作");

    internal void ReportClassicBank(float radians)
    {
        var degrees = MathF.Abs(radians) * (180f / MathF.PI);
        assisted = degrees;
        Peak = MathF.Max(Peak, degrees);
    }

    private static bool Aligned(void* p) =>
        (nuint)p >= 0x10000 && (ulong)p < 0x0000800000000000UL && ((nuint)p & 7) == 0;

    // Resolve every link anew on the framework thread. Saved addresses are
    // identity tokens only. Never walk an old tree after redraw or dismount.
    private BankController* Resolve(Character* player, out Identity id)
    {
        id = default;
        if (expectedTable == 0 || player == null || player->Mount.MountId == 0) return null;
        var mount = player->Mount.MountObject;
        if (!Aligned(mount) || mount == player || mount->ObjectKind != ObjectKind.Mount ||
            mount->Effects.MountTiltSetupState1 is not (2 or 3)) return null;
        var draw = (MountModel*)mount->DrawObject;
        if (!Aligned(draw)) return null;
        var motion = draw->Motion;
        if (!Aligned(motion)) return null;
        var ctrl = motion->Bank;
        if (!Aligned(ctrl) || ctrl->Table != expectedTable) return null;
        id = new(player->Mount.MountId, (nint)mount, (nint)draw, (nint)motion, (nint)ctrl);
        return ctrl;
    }

    // A flight pivot can exist even when the player kept native bank tuning.
    // Compare both skeletons on the framework thread. The animation callback
    // will only dereference the pose it receives directly from the game.
    internal TurnRig TurnTarget(Character* player)
    {
        var ctrl = Resolve(player, out var id);
        if (ctrl == null || player->Mount.MountObject->Effects.MountTiltSetupState1 != 3 ||
            ctrl->TiltMode != 0 || ctrl->AirPivot <= 0 || ctrl->AirPivotOptions != 0) return default;
        var skeleton = ((MountModel*)id.Draw)->Skeleton;
        if (!Aligned(skeleton) || skeleton != ((MountMotion*)id.Motion)->Skeleton ||
            skeleton->PartialSkeletonCount is 0 or > 32 || !Aligned(skeleton->PartialSkeletons)) return default;
        var pose = skeleton->PartialSkeletons[0].GetHavokPose(0);
        if (!Aligned(pose) || ctrl->AirPivot >= pose->ModelPose.Length) return default;
        var scale = player->Mount.MountObject->DrawObject->Scale;
        return new(id.Controller, (nint)pose, ctrl->AirPivot, new(scale.X, scale.Y, scale.Z));
    }

    private void Clear(string? reason = null)
    {
        owner = default;
        assist = default;
        confirmed = withdrawn = false;
        Reason = reason;
        Output = null;
        Peak = 0;
        reportAt = 0;
    }

    private void Restore(BankController* ctrl)
    {
        assist.Release(ctrl);
        // Leave independently changed fields alone, including another mod's changes.
        if (ctrl->AirRadians == written.Radians && original.Radians != written.Radians)
            ctrl->AirRadians = original.Radians;
        if (ctrl->AirResponse == written.Response && original.Response != written.Response)
            ctrl->AirResponse = original.Response;
    }

    internal string? TakeReport(long now)
    {
        if (!Applied || !confirmed || reportAt == 0 || now < reportAt) return null;
        reportAt = 0;
        return $"mount={owner.Id} controller={original.Degrees:0.##}°/{original.Response:0.##} → " +
            $"{written.Degrees:0.##}°/{written.Response:0.##} peak={Peak:0.0}°";
    }

    internal void Update(Character* player, bool enabled, FlightSettings cfg) =>
        Update(player, enabled, cfg, Environment.TickCount64);

    internal void Update(Character* player, bool enabled, FlightSettings cfg, long now,
        float horizontal = 0, float dt = 0)
    {
        Sample = default;
        assisted = null;
        if (!enabled && !Applied) { Clear(); return; }
        var ctrl = Resolve(player, out var id);
        if (id != owner) Clear();
        if (ctrl == null)
        {
            Clear(!enabled ? null : expectedTable == 0 ? "此客户端版本未验证，保留原有侧倾" : "等待可用的坐骑侧倾动作");
            return;
        }
        var active = enabled && player->Mount.MountObject->Effects.MountTiltSetupState1 == 3;
        if (!active)
        {
            if (Applied) Restore(ctrl);
            Clear(enabled ? "等待游戏启用坐骑倾斜" : null);
            return;
        }
        if (withdrawn) return;
        var current = new Tilt(ctrl->AirRadians, ctrl->AirResponse);
        if (!Applied)
        {
            if (!current.Valid)
            {
                Reason = "未识别当前坐骑的侧倾参数，保持原样";
                return;
            }
            Reason = null;
            owner = id;
            original = written = current;
            reportAt = now + 900;
        }
        else if (current != written)
        {
            Restore(ctrl);
            withdrawn = true;
            Reason = "侧倾动作已被其他来源更改，本次飞行暂停调整";
            return;
        }

        var next = original.Adjust(cfg);
        var mode = (cfg.VirtualStick, Assist: cfg.VirtualStick && cfg.StickBankAssist);
        if (mode != peakMode || current != next)
        {
            assist.Release(ctrl);
            peakMode = mode;
            Peak = 0;
            Output = null;
            confirmed = false;
        }
        if (current != next)
        {
            if (current.Radians != next.Radians) ctrl->AirRadians = next.Radians;
            if (current.Response != next.Response) ctrl->AirResponse = next.Response;
            written = next;
            reportAt = now + 900;
        }
        else
        {
            assist.Update(ctrl, mode.Assist ? horizontal : 0, dt);
            // Only display success after observing the live pair on a subsequent tick.
            confirmed = true;
        }
        // Changing a slider must not drop the pose for a frame. Keep tracking
        // the same controller while waiting to confirm the new tuning.
        var magnitude = MathF.Abs(ctrl->OutputRadians) * (180f / MathF.PI);
        Output = confirmed && magnitude <= 180 ? magnitude : null;
        if (Output.HasValue) Peak = MathF.Max(Peak, magnitude);
        if (ctrl->TiltMode == 0 && magnitude <= 95 && float.IsFinite(ctrl->BeforeLimit))
            Sample = new(id.Controller, ctrl->OutputRadians,
                ctrl->BeforeLimit * MathF.CopySign(1, ctrl->AirRadians), MathF.Abs(ctrl->AirRadians));
    }
}

// Track intent before the stick's dead zone and pixel quantization. A sweep
// through center can produce multiple zero drag frames while still moving.
internal struct BankSteering
{
    private float lastX, centerGrace;

    internal bool Update(bool virtualStick, float? stickX, float deadZone, float request, float dt)
    {
        if (!virtualStick || stickX is not float x || !float.IsFinite(x) || !(dt >= 0 && dt <= .2f))
        {
            this = default;
            return !virtualStick && MathF.Abs(request) > .0001f;
        }

        bool outside = MathF.Abs(x) > deadZone;
        // Only carry an existing turn. A neutral press or vertical movement
        // alone cannot trigger it. Releasing the button clears it immediately.
        if (outside || (centerGrace > 0 && x != lastX))
            centerGrace = .05f;
        else
            centerGrace = MathF.Max(0, centerGrace - dt);
        lastX = x;
        return centerGrace > 0;
    }
}

// Follow the live animation during an uninterrupted turn. On release, damp
// the return; if steering resumes mid-return, rejoin the moving pose smoothly.
internal struct BankReturn
{
    private nint owner;
    private float angle, rate;
    private bool settling;

    internal BankSample Advance(BankSample sample, float dt, float seconds, bool bypass, bool steering)
    {
        var target = sample.Angle;
        if (owner != sample.Controller || bypass || !(seconds > 0 && seconds <= 2) ||
            !(dt > 0 && dt <= .2f) || !float.IsFinite(target) || !float.IsFinite(angle) ||
            (!settling && (steering || (target * angle >= 0 && MathF.Abs(target) >= MathF.Abs(angle)))))
        {
            owner = sample.Controller;
            angle = target;
            rate = 0;
            settling = false;
            return sample;
        }
        var error = angle - target;
        // The angle crossing zero must never change the response speed.
        var omega = 5.834f / (steering ? MathF.Min(.23f, seconds) : seconds);
        // If the pilot changes their mind mid-transition, discard only the
        // velocity pointing away from the new target, never the current pose.
        if (rate * error > 0) rate = 0;
        var b = rate + omega * error;
        var decay = MathF.Exp(-omega * dt);
        var next = target + (error + b * dt) * decay;
        rate = (rate - omega * b * dt) * decay;
        settling = (next - target) * error > 0 && MathF.Abs(next - target) >= .00002f;
        if (!settling)
        {
            next = target;
            rate = 0;
        }
        angle = next;
        return sample with { Angle = next };
    }
}
