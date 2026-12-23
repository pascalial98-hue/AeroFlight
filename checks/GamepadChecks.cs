using AeroFlight;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Buttons = FFXIVClientStructs.FFXIV.Client.System.Input.GamepadButtonsFlags;

internal static class GamepadChecks
{
    internal static void Run(Action<bool, string> check)
    {
        if (Environment.GetEnvironmentVariable("AF_PAD_SETTINGS") is { } oldConfig)
        {
            var before = JObject.Parse(File.ReadAllText(oldConfig));
            var upgraded = new FlightProfiles(before.ToObject<Settings>()!);
            var after = JObject.Parse(JsonConvert.SerializeObject(upgraded.Store));
            foreach (var entry in before.Descendants().OfType<JProperty>())
            {
                if (entry.Name == "$type" || entry.Value is not JValue) continue;
                check(JToken.DeepEquals(after.SelectToken(entry.Path), entry.Value), "Preserve old value " + entry.Path);
            }
            foreach (var id in upgraded.Store.MountPresets.Keys.Prepend((ushort)0))
            {
                upgraded.Track(id);
                check(upgraded.Active.GamepadStick && upgraded.Active.GamepadLook == LookShoulder.Left,
                    "Existing profiles receive a controller binding");
            }
            Console.WriteLine($"Gamepad: verified existing default and {upgraded.Store.MountPresets.Count} mount profiles");
        }
        var saved = JsonConvert.DeserializeObject<Settings>(
            """{"VirtualStick":true,"MountPresets":{"31":{"VirtualStick":true},"56":{"GamepadLook":67}}}""")!;
        var profiles = new FlightProfiles(saved);
        check(profiles.Active.GamepadStick && profiles.Active.GamepadLook == LookShoulder.Left,
            "Old virtual stick config loads with LB free look");
        profiles.Track(31);
        check(profiles.Active.GamepadStick && profiles.Active.GamepadLook == LookShoulder.Left, "Old mount loads pad defaults");
        profiles.Active.GamepadLook = LookShoulder.Right;
        profiles.Track(56);
        check(profiles.Active.GamepadLook == LookShoulder.Left && !profiles.Active.VirtualStick,
            "Invalid bumper repaired without changing classic mode");
        profiles.Active.GamepadStick = false;
        profiles = new FlightProfiles(JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(saved))!);
        profiles.Track(31);
        check(profiles.Active.GamepadLook == LookShoulder.Right && profiles.Active.GamepadStick, "Per-mount bumper persists");
        profiles.Track(56);
        check(!profiles.Active.GamepadStick && profiles.Store.GamepadStick, "Per-mount pad opt-out persists");

        UIInputData input = default;
        input.GamepadInputs.RightStickX = -99;
        input.GamepadInputs2.RightStickY = 99;
        check(PadReading.Read(input, new(-99, 0), LookShoulder.None).Axis == -Vector2.UnitX, "Left axis");
        check(PadReading.Read(input, new(0, 99), LookShoulder.None).Axis == -Vector2.UnitY, "Y up and fresh snapshot");
        check(PadReading.Read(input, default, LookShoulder.None).Axis == -Vector2.UnitX, "A mismatched second sample is ignored");
        input.GamepadInputs = default;
        check(PadReading.Read(input, default, LookShoulder.None).Axis == default, "Old secondary sample cannot steer");
        check(Vector2.Distance(PadReading.Normalize(new(99,-99)), Vector2.Normalize(Vector2.One)) < 1e-6f,
            "Diagonals remain on the control circle");
        foreach (var key in new[] { Buttons.R2, Buttons.L2, Buttons.Select, Buttons.Start })
            check(PadReading.Reserved(new() { ButtonsPressed = key }) && PadReading.Reserved(new() { Buttons = key }),
                "Pass through crossbar and menu buttons");

        foreach (var look in Enum.GetValues<LookShoulder>())
        {
            const Buttons keys = Buttons.L1 | Buttons.R1 | Buttons.L3 | Buttons.R3 | Buttons.DPadLeft | Buttons.South;
            var selected = PadReading.Button(look);
            input.GamepadInputs = input.GamepadInputs2 = new()
            {
                Buttons = keys, ButtonsPressed = keys, ButtonsRepeat = keys, ButtonsReleased = keys,
                RightStickX = 45, RightStickY = -75, RightStickUp = .5f, RightStickLeft = .4f, RightStickRight = 1, RightStickDown = .6f,
                LeftStickX = -78, LeftStickY = 99, LeftStickLeft = .8f, LeftStickUp = 1,
                L1 = 1, R1 = 1, L3 = 1, R3 = 1, Cross = 1, L2 = .25f, R2 = .3f
            };
            input.CurrentGamepadModifier = GamepadModifierFlag.L1 | GamepadModifierFlag.R1 | GamepadModifierFlag.R2;
            input.CursorInputs.DeltaX = 22;
            input.UIFilteredCursorInputs.PositionY = 235;
            check(PadReading.Read(input, new(45,-75), look).Look == (look != LookShoulder.None), "Look button selection");
            PadReading.Consume(ref input, look);
            var kept = keys & ~selected;
            foreach (var a in new[] { input.GamepadInputs, input.GamepadInputs2 })
            {
                check(a.RightStickX == 0 && a.RightStickY == 0 && a.RightStickUp == 0 && a.RightStickDown == 0 &&
                      a.RightStickLeft == 0 && a.RightStickRight == 0, "No double stick rotation");
                check(a.LeftStickX == -78 && a.LeftStickY == 99 && a.LeftStickLeft == .8f && a.LeftStickUp == 1 &&
                      a.L3 == 1 && a.R3 == 1 && a.Cross == 1 && a.L2 == .25f && a.R2 == .3f,
                      "Preserve movement and unrelated buttons");
                check(a.Buttons == kept && a.ButtonsPressed == kept && a.ButtonsRepeat == kept && a.ButtonsReleased == kept &&
                      a.L1 == (look == LookShoulder.Left ? 0 : 1) && a.R1 == (look == LookShoulder.Right ? 0 : 1),
                    "Filter exactly the selected shoulder and its events");
            }
            check(input.CursorInputs.DeltaX == 22 && input.UIFilteredCursorInputs.PositionY == 235 &&
                input.CurrentGamepadModifier.HasFlag(GamepadModifierFlag.L1) == (look != LookShoulder.Left) &&
                input.CurrentGamepadModifier.HasFlag(GamepadModifierFlag.R1) == (look != LookShoulder.Right) &&
                input.CurrentGamepadModifier.HasFlag(GamepadModifierFlag.R2), "Mouse and remaining modifiers stay untouched");
        }

        foreach (var fps in new[] { 30, 60, 144, 240 })
        foreach (var invert in new[] { true, false })
        foreach (var ease in new[] { 0f, .09f, .4f })
        foreach (var axis in new[] { Vector2.UnitX, -Vector2.UnitY, new Vector2(-.3f, .4f), new Vector2(.08f, 0) })
        {
            var dt = 1f / fps;
            var t = Tuning.Default with { Ease = ease, Reverse = invert };
            GamepadFlight pad = default;
            pad.Advance(default, dt, t, false);
            var other = pad;
            Vector2 total = default;
            for (int i = 0; i < 2 * fps; i++)
            {
                var step = pad.Advance(new(axis, false), dt, t, false);
                var alt = other.Advance(new(axis, false), dt, t with { Sensitivity = 3f, Radius = .22f }, false);
                total += new Vector2(step.X, step.Y);
                check(step == alt && pad.Offset == axis && pad.Active && pad.Dragging && !pad.Looking,
                    "Absolute deflection stays fixed, unaffected by mouse radius or gain");
            }
            var expected = t.Command(axis) * new Vector2(t.Horizontal, invert ? -t.Vertical : t.Vertical) *
                (2f - (ease == 0 ? 0 : ease * (1 - MathF.Exp(-2f / ease))));
            check(Vector2.Distance(expected, total) < .72f, "Gamepad rate independent of frame rate");
            check(pad.Advance(new(new(.01f,-.04f), false), dt, t, false) == default &&
                  pad.BankDemand == 0 && pad.Offset == Vector2.Zero && !pad.Dragging, "Stop within the circular dead zone");
            for (int i = 0; i < fps; i++) pad.Advance(default, dt, t, false);
            check(!pad.Active && pad.Armed, "Return to standby after a reversal window");
        }

        var tune = Tuning.Default with { Ease = 0 };
        const float frame = 1f / 60;
        GamepadFlight control = default;
        var push = new PadReading(Vector2.UnitX, false);
        var view = new PadReading(-Vector2.UnitX, true);
        check(control.Advance(push, frame, tune, false) == default && !control.Armed, "No takeover with held stick");
        control.Advance(new(default, true), frame, tune, false);
        check(!control.Armed, "Held shoulder blocks takeover");
        control.Advance(default, frame, tune, false);
        check(control.Advance(push, frame, tune, false).X > 0 && control.BankDemand == 1, "Full stick bank assist");
        check(control.Advance(view, frame, tune, false).X < 0 && control.Observing && control.Looking &&
              control.BankDemand == 0 && control.Offset == default, "Orbit without bank or roll");
        check(control.Advance(push, frame, tune, false) == default && control.Looking && !control.Dragging,
              "Releasing bumper while deflected does not steer");
        control.Advance(default, frame, tune, false);
        check(!control.Looking && control.Advance(push, frame, tune, false).X > 0, "Steer again after centering");
        control.CenterForTurn();
        check(control.Armed && !control.Observing && control.BankDemand == 0 && !control.Dragging,
            "A+D keeps the stick captured and clears existing bank demand");
        check(control.Advance(push, frame, tune, true) == default && !control.Dragging && !control.Observing &&
              control.Advance(push, frame, tune, false) == default, "Do not fight A+D or snap on exit");
        control.Advance(default, frame, tune, false);
        control.Advance(push, frame, tune, false);
        check(control.Advance(push, .3f, tune, false) == default && !control.Armed && !control.Active,
            "Stalls require fresh neutral");
        foreach (int sign in new[] { -1, 1 })
        {
            GamepadFlight pad = default;
            RollMotion roll = default;
            pad.Advance(default, frame, tune, false);
            var bank = new BankSample(7, sign*1.56f, sign*1.72f, MathF.PI/2);
            for (int i = 0; i < 30; i++)
            {
                pad.Advance(new(Vector2.UnitX * sign, false), frame, tune, false);
                roll.Advance(bank, frame, true, 1.05f, pad.Offset.X);
            }
            pad.Advance(default, frame, tune, false);
            check(pad.Active && pad.Offset.X == 0 && !pad.Dragging, "Neutral during a quick reversal");
            roll.Advance(bank, frame, pad.Active, 1.05f, pad.Offset.X);
            pad.Advance(new(-Vector2.UnitX * sign, false), frame, tune, false);
            var pose = roll.Advance(bank, frame, pad.Active, 1.05f, pad.Offset.X);
            check(roll.Active && pose.Direction == sign, "Full reversal initiates the normal roll");
        }
        Console.WriteLine("Gamepad: input isolation, rates, look, neutral, steep-bank reversal and mount presets");
    }
}
