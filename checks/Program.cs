using AeroFlight;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.System.Input;

int checks = 0;
void Check(bool pass, string what)
{
    if (!pass)
    {
        Console.Error.WriteLine($"FAIL after {checks} checks: {what}");
        Environment.Exit(1);
    }
    checks++;
}

if (args is ["--bank-trace", var traceFile])
{
    // Optional offline replay. Fixed-point rows in 1e-5 units, with the
    // origin and initial heading removed (time, x, z, yaw, request, angle).
    ClassicBank bankTrace = default;
    BankReturn recovery = default;
    RollMotion motion = default;
    float previous = -1;
    foreach (var line in File.ReadLines(traceFile))
    {
        var row = line.Split(' ').Select(s => int.Parse(s) / 100000f).ToArray();
        var sample = new BankSample(1, row[5], row[4], MathF.PI/2);
        float dt = previous < 0 ? 1f/60 : row[0] - previous;
        previous = row[0];
        var corrected = bankTrace.Advance(sample, new(row[1], 0, row[2]), row[3], 2f, dt);
        var filtered = recovery.Advance(corrected, dt, 1f, motion.Active, MathF.Abs(sample.Request) > .0001f && !bankTrace.Returning);
        var pose = motion.Advance(filtered, dt, true, 1.25f).WithRecovery(sample.Angle, filtered.Angle);
        float deg = 180/MathF.PI;
        Console.WriteLine(FormattableString.Invariant($"{row[0]:F4} {sample.Request*deg:F2} {sample.Angle*deg:F2} {corrected.Angle*deg:F2} {pose.Compose(sample.Angle)*deg:F2} {(motion.Active ? 1 : 0)}"));
    }
    return;
}

RollWeightChecks.Run(Check);
GamepadChecks.Run(Check);
ProfileChecks.Run(Check);
TurnChecks.Run(Check);
var defaults = new Settings();
Check(!defaults.VirtualStick && !defaults.EnhanceBank, "Default inert");
Check(defaults.Tuning == Tuning.Default, "UI defaults match math");
Check(defaults.BankReturnSeconds == .68f, "Default bank recovery");
var invalid = new Settings { Radius = float.NaN, Gain = -7, BankDegrees = 160, YawRate = float.PositiveInfinity };
invalid.BankReturnSeconds = float.PositiveInfinity;
invalid.RollInertia = float.NaN;
invalid.RollSeconds = float.NegativeInfinity;
invalid.Validate();
Check(invalid.RollSeconds == 1.05f && invalid.RollInertia == .045f, "Roll tuning recovers invalid inputs");
Check(invalid.BankReturnSeconds == .68f, "Invalid recovery time");
Check(invalid.Radius == 13 && invalid.Gain == 0.3f && invalid.BankDegrees == 90 && invalid.YawRate == 700, "Clamp");
invalid.RestoreDefaults();
Check(invalid.Tuning == Tuning.Default, "Reset");
Check(invalid.BankReturnSeconds == defaults.BankReturnSeconds, "Recovery reset");

var t = defaults.Tuning;
for (int direction = 0; direction < 36; ++direction)
{
    var ray = Vector2.Transform(Vector2.UnitX, Matrix3x2.CreateRotation(direction * MathF.Tau / 36));
    var previous = 0f;
    for (int k = 0; k <= 120; k++)
    {
        var command = t.Command(k * 0.01f * ray);
        Check(command.Length() >= previous - 1e-5f && command.Length() < 1.00001f, "Radially monotone");
        if (k <= 5) Check(command == Vector2.Zero, "Dead zone");
        if (k >= 100) Check(Vector2.Distance(command, ray) < .0001f, "Circular saturation");
        previous = command.Length();
    }
}
foreach (bool reverse in new[] {true, false})
foreach (float ease in new[] {0f, .09f, .4f})
foreach (float fraction in new[] {.08f, .25f, .5f, 1f})
foreach (int fps in new[] {30, 60, 100, 144, 240})
{
    FlightStick stick = default;
    var tune = t with { Reverse = reverse, Ease = ease };
    Vector2 expectedDirection = new Vector2(.6f, -.8f) * fraction;
    Vector2 total = default;
    for (int i = 0; i < fps * 3; ++i)
    {
        var step = stick.Advance(i == 0 ? expectedDirection * 200 : default, 200, 1f/fps, tune);
        total += new Vector2(step.X, step.Y);
    }
    var expectation = tune.Command(expectedDirection) * new Vector2(t.Horizontal, reverse ? -t.Vertical : t.Vertical) *
        (3 - (ease == 0 ? 0 : ease * (1 - MathF.Exp(-3 / ease))));
    Check(Vector2.Distance(total, expectation) < .73f, $"Held stick at {fps} fps {total} vs {expectation}");
    Check(stick.Advance(-expectedDirection * 200, 200, 1f/fps, tune) == (0,0) && stick.Demand == default, "No residual motion at center");
    stick.Advance(new Vector2(1000,0), 200, 1f/fps, tune);
    Check(stick.Offset == Vector2.UnitX, "Clamp without accumulated overshoot");
    stick.Observe();
    Check(stick.IsReturning && stick.Advance(default,200,1f/fps,tune)==(0,0) && stick.Offset == default, "Free look");
    stick.Advance(new Vector2(100, 100),200,1f/fps,tune);
    Check(!stick.IsReturning && stick.Demand.Length() > 0, "Take back control");
    stick.Advance(default,200,.5f,tune);
    Check(stick.Offset == default && stick.Demand == default, "Frame stall");
    stick.Advance(new(90,110),200,1f/fps,tune);
    stick.Center();
    Check(stick.Offset == default && stick.Demand == default && !stick.IsReturning &&
          stick.Advance(default,200,1f/fps,tune)==(0,0), "Release and re-engage without residual input");
}
for(int i=0;i<128;i++)
{
    bool Bit(int n) => (i & (1 << n)) != 0;
    var p = new PilotState(Bit(0),Bit(1),Bit(2),Bit(3),Bit(4),Bit(5),Bit(6));
    Check(p.CanSteer == (i==7), "Only steer normal solo flight outside first person");
    Check(p.FlyingSolo == (i==7 || i==71), "Flight visuals");
}
unsafe
{
    var both = MouseButtonFlags.LBUTTON | MouseButtonFlags.RBUTTON;
    const MouseButtonFlags right = MouseButtonFlags.RBUTTON;
    Check(StickInput.CanStart(right, 0, false) && StickInput.CanStart(right, right, false),
        "Enter with a right press outside the panel");
    Check(!StickInput.CanStart(right, right, true) && !StickInput.CanStart(0, right, false),
        "Do not capture a UI press or pick it up mid-drag outside");
    Check(!StickInput.CanStart(0, 0, false) && !StickInput.CanStart(MouseButtonFlags.LBUTTON, 0, false) &&
        !StickInput.CanStart(both,0,false) && !StickInput.CanStart(right,both,false),
        "Leave cursor, left orbit and ongoing slider drags alone");
    // ImGui may stop drawing with any of these flags set. A hidden HUD must
    // neither block a new press nor interrupt a right drag already in progress.
    for (int flags = 0; flags < 8; flags++)
    {
        bool text = (flags & 1) != 0, hover = (flags & 2) != 0, open = (flags & 4) != 0;
        var hidden = FlightUi.ForInput(true, text, hover, open);
        Check(hidden.AllowsStick && StickInput.CanStart(right, right, hidden.MouseOnUi),
            "Scroll Lock allows a fresh RMB press despite stale UI capture");
        Check(!StickInput.CanStart(0, right, hidden.MouseOnUi) &&
              !StickInput.CanStart(both, both, hidden.MouseOnUi), "Hiding UI cannot synthesize a drag");
        Check(hidden.AllowsRoll(true) && hidden.AllowsRoll(false), "Both modes can roll with UI hidden");
        var shown = FlightUi.ForInput(false, text, hover, open);
        Check(shown.AllowsStick == !text && StickInput.CanStart(right, right, shown.MouseOnUi) == !hover,
            "Visible UI still protects typing and panel clicks");
        Check(shown.AllowsRoll(false) == (!text && !open) && shown.AllowsRoll(true) == !text,
            "Visible settings retain classic and virtual stick roll behavior");
    }
    FlightStick heldStick = default, uninterrupted = default;
    foreach (bool hidden in new[] { false, true, true, false })
    {
        var ui = FlightUi.ForInput(hidden, hidden, true, true);
        if (!ui.AllowsStick) heldStick.Center();
        var delta = new Vector2(32, -8);
        var actual = heldStick.Advance(delta, 200, 1f/60, t);
        var expected = uninterrupted.Advance(delta, 200, 1f/60, t);
        Check(actual == expected && heldStick.Offset == uninterrupted.Offset &&
            heldStick.Demand == uninterrupted.Demand, "Scroll Lock preserves held input and response smoothing");
    }
    var raw = new CursorInputData { MouseButtonHeldFlags = both, MouseButtonPressedFlags = both,
        MouseButtonReleasedFlags = both, MouseButtonHeldThrottledFlags = both,
        IsGameWindowFocused = true, MouseWheel = 3 };
    StickInput.Filter(ref raw, 1720, 720, 0, 0);
    Check(raw.MouseButtonHeldFlags == 0 && raw.MouseButtonPressedFlags == 0 &&
        raw.MouseButtonReleasedFlags == 0 && raw.MouseButtonHeldThrottledFlags == 0, "Suppress native L+R");
    Check(raw.IsGameWindowFocused && raw.MouseWheel == 3 && raw.PositionX == 1720 && raw.PositionY == 720,
        "Preserve wheel and focus at ultrawide center");
    // Standalone model tree. Reproduce the observed 402 profile/cache mismatch.
    const int table = 0x12340;
    Character rider = default, mount = default, other = default;
    rider.Mount.MountObject = &mount;
    rider.Mount.MountId = 402;
    mount.ObjectKind = FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Mount;
    mount.Effects.MountTiltSetupState1 = 3;
    mount.Effects.MountTiltSetupState2 = 0x12345600;
    mount.Effects.MountFlightSwimTiltAngle = 90;
    mount.Effects.MountFlightSwimTiltSpeed = 2;
    mount.Effects.MountGroundTiltAngle = 15;
    mount.Effects.RiderFlightSwimTiltAngle = 6;
    var cfg = new Settings { BankDegrees = 90, BankResponse = 2 };
    var bank = new FlightBank(table);
    BankController ctrl = new() { Table = table, GroundRadians = MathF.PI/12, GroundResponse = 1,
        AirRadians = MathF.PI/4, AirResponse = 1 };
    MountMotion motion = default;
    MountModel model = default;
    bank.Update(&rider, true, cfg);
    Check(!bank.Applied, "No draw object");
    mount.DrawObject = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.DrawObject*)&model;
    bank.Update(&rider,true,cfg);
    Check(!bank.Applied,"No motion");
    model.Motion = &motion;
    bank.Update(&rider,true,cfg);
    Check(!bank.Applied,"No controller");
    motion.Bank = &ctrl;
    var savedMount = mount;
    var savedRider = rider;
    var original = ctrl;
    static bool Equal<T>(T* a,T* b) where T : unmanaged =>
        new ReadOnlySpan<byte>(a,sizeof(T)).SequenceEqual(new ReadOnlySpan<byte>(b,sizeof(T)));
    foreach (var tableId in new[]{0,table+8})
    {
        var invalidBank = new FlightBank(tableId);
        invalidBank.Update(&rider,true,cfg);
        Check(!invalidBank.Applied && Equal(&ctrl,&original), "Client/table mismatch");
    }
    foreach (var phase in new[] {0,1,2,99})
    {
        mount.Effects.MountTiltSetupState1 = phase;
        bank.Update(&rider,true,cfg);
        Check(!bank.Applied && Equal(&ctrl,&original), "Inactive or rebuilding");
    }
    mount = savedMount;
    bank.Update(&rider,true,cfg,0);
    Check(bank.Applied && bank.Status!.Contains("正在确认"),"Confirm on a later frame");
    var desired = original;
    desired.AirRadians = MathF.PI/2;
    desired.AirResponse = 2;
    for (int i=1; i<=120; ++i) {
        bank.Update(&rider,true,cfg,i*10);
        Check(Equal(&ctrl,&desired) && Equal(&mount,&savedMount) && Equal(&rider,&savedRider),
            "Only two visual fields, no refresh, ground tilt, actor or travel changes");
    }
    Check(bank.Status!.Contains("原始 45°") && bank.Status.Contains("动作上限 90°") &&
        bank.Status.Contains("响应 2.00×"),"Use actual controller, not EXD copy");
    Check(bank.TakeReport(899)==null && bank.TakeReport(900)!.Contains("controller=45°/1") &&
        bank.TakeReport(901)==null,"One report");
    ctrl.OutputRadians = -MathF.PI/3;
    bank.Update(&rider,true,cfg);
    ctrl.OutputRadians = 0;
    bank.Update(&rider,true,cfg);
    Check(bank.Output == 0 && MathF.Abs(bank.Peak-60)<0.001f, "Keep both directions' peak while hovering");
    ctrl.OutputRadians = float.NaN;
    bank.Update(&rider,true,cfg);
    Check(bank.Output == null && float.IsFinite(bank.Peak), "Ignore invalid outputs");
    ctrl.OutputRadians = 0;
    for (int angle=5;angle<=90;angle++) {
        cfg.BankDegrees = angle;
        cfg.BankResponse = angle % 2 == 0 ? 2 : .5f;
        bank.Update(&rider,true,cfg);
        Check(bank.Sample.Controller == (nint)(&ctrl), "Keep pose identity while adjusting sliders in flight");
        Check(Math.Abs(ctrl.AirRadians*180/MathF.PI-angle)<.001 && ctrl.AirResponse==cfg.BankResponse &&
            bank.Peak==0, "Live adjustments without compounding or rebuilding");
    }
    bank.Update(&rider,false,cfg);
    Check(!bank.Applied && Equal(&ctrl,&original), "Exact restore to 45° EXD override");
    foreach (float origin in new[]{15,45,-15,-45}) {
        ctrl.AirRadians = origin * (MathF.PI / 180f);
        ctrl.AirResponse = 1.5f;
        var saved = ctrl;
        bank.Update(&rider,true,cfg);
        Check(ctrl.AirRadians == MathF.CopySign(MathF.PI/2,origin) && ctrl.AirResponse == 3,"Signed limits and base multiplier");
        mount.Effects.MountTiltSetupState1 = 2;
        bank.Update(&rider,true,cfg);
        Check(!bank.Applied && Equal(&saved,&ctrl),"Restore on inactive state");
        mount = savedMount;
    }
    ctrl = original;
    bank.Update(&rider,true,cfg);
    ctrl.AirRadians = .67f;
    bank.Update(&rider,true,cfg);
    bank.Update(&rider,true,cfg);
    Check(!bank.Applied && ctrl.AirRadians == .67f && ctrl.AirResponse == 1, "Withdraw on external angle change");
    bank.Update(&rider,false,cfg);
    ctrl = original;
    bank.Update(&rider,true,cfg);
    ctrl.AirResponse = .75f;
    bank.Update(&rider,false,cfg);
    Check(ctrl.AirResponse == .75f && ctrl.AirRadians == original.AirRadians, "Leave changed response alone");
    ctrl = original;
    bank.Update(&rider,true,cfg);
    var fresh = original;
    fresh.AirRadians = MathF.PI/12;
    var before = fresh;
    motion.Bank = &fresh;
    bank.Update(&rider,true,cfg);
    bank.Update(&rider,false,cfg);
    Check(Equal(&fresh,&before) && Equal(&ctrl,&desired), "Redraw: restore only live instance");
    motion.Bank = &ctrl;
    ctrl = original;
    bank.Update(&rider,true,cfg);
    rider.Mount.MountObject = &other;
    bank.Update(&rider,false,cfg);
    Check(!bank.Applied && Equal(&ctrl,&desired), "Never dereference old mount");
    rider = savedRider;
    ctrl = original;
    bank.Update(&rider,true,cfg);
    motion.Bank = null;
    bank.Update(&rider,false,cfg);
    Check(!bank.Applied && Equal(&ctrl,&desired), "Never dereference stale controller");
    motion.Bank = &ctrl;
    foreach (float bad in new[]{0,float.NaN,float.PositiveInfinity,2.0f}) {
        ctrl.AirRadians = bad;
        var was = ctrl;
        bank.Update(&rider,true,cfg);
        Check(!bank.Applied && Equal(&ctrl,&was), "Unrecognized angle");
    }
    bank.Update(null,false,cfg);
    Check(BankController.ClientTable() == 0, "Offline process rejected");

    // Replay the measured type-0 turn filter. Its 40-41 degree steady request at
    // 700 px/s is independent of how quickly the animation follows that request.
    Check(cfg.StickBankAssist, "Assist default for existing settings");
    cfg.VirtualStick = true;
    cfg.BankDegrees = 90;
    cfg.BankResponse = 2;
    var baseline = original;
    baseline.TurnStrength = 9;
    foreach (var fps in new[] {30,60,100,144,240})
    foreach (var sign in new[] {-1f,1f})
    foreach (var strength in new[] {40.5f,60f,110f})
    {
        ctrl = baseline;
        var dt = 1f / fps;
        var stick = new FlightStick();
        for (var i=0; i<fps*2; i++)
        {
            stick.Advance(i==0 ? new Vector2(200*sign,0) : default,200,dt,cfg.Tuning);
            var native = stick.Demand.X * (strength + 1.25f * MathF.Sin(i)) * (MathF.PI / 180);
            ctrl.BeforeLimit += (native * ctrl.TurnStrength / 9 - ctrl.BeforeLimit) * MathF.Min(1,18.5f*dt);
            ctrl.OutputRadians = Math.Clamp(ctrl.BeforeLimit,-ctrl.AirRadians,ctrl.AirRadians);
            bank.Update(&rider,true,cfg,i*1000/fps,MathF.Abs(stick.Demand.X),dt);
            if (i >= fps)
                Check(ctrl.OutputRadians*sign >= 89.9f*MathF.PI/180 && ctrl.TurnStrength is >= 9 and <= 27,
                    $"Sustained bank {fps}Hz {sign} {strength}");
        }
        Check(bank.Peak >= 89.9f && (strength < 90 || ctrl.TurnStrength==9), "No boost required for an already fast turn");
        bank.Update(&rider,true,cfg,2010,0,dt);
        Check(ctrl.TurnStrength == 9, "Center or free look restores turn gain");
        bank.Update(&rider,false,cfg);
        ctrl.BeforeLimit = ctrl.OutputRadians = 0;
        Check(Equal(&ctrl,&baseline) && Equal(&mount,&savedMount) && Equal(&rider,&savedRider), "Motion isolation after replay");
    }
    ctrl = baseline;
    ctrl.BeforeLimit = .7f;
    bank.Update(&rider,true,cfg,0);
    bank.Update(&rider,true,cfg,10,1,.01f);
    var boosted = baseline;
    boosted.AirRadians = MathF.PI/2;
    boosted.AirResponse = 2;
    boosted.TurnStrength = ctrl.TurnStrength;
    boosted.BeforeLimit = .7f;
    Check(boosted.TurnStrength > 9 && Equal(&ctrl,&boosted), "Only visual strength added");
    ctrl.OutputRadians = 1.1f;
    bank.Update(&rider,true,cfg,20,1,.01f);
    cfg.VirtualStick = false;
    ctrl.OutputRadians = 0;
    bank.Update(&rider,true,cfg,30,1,.01f);
    Check(ctrl.TurnStrength == 9 && bank.Peak == 0, "Classic has separate peak and no boost");
    cfg.VirtualStick = true;
    cfg.StickBankAssist = false;
    bank.Update(&rider,true,cfg,40,1,.01f);
    Check(ctrl.TurnStrength == 9, "Opt out");
    cfg.StickBankAssist = true;
    bank.Update(&rider,true,cfg,50,.25f,.01f);
    Check(ctrl.TurnStrength == 9, "Fine steering stays native");
    ctrl.TiltMode = 1;
    bank.Update(&rider,true,cfg,60,1,.01f);
    Check(ctrl.TurnStrength == 9, "Skip unsupported bank mode");
    ctrl.TiltMode = 0;
    bank.Update(&rider,true,cfg,70,1,.01f);
    ctrl.TurnStrength = 7;
    bank.Update(&rider,true,cfg,80,1,.01f);
    bank.Update(&rider,true,cfg,90,1,.01f);
    bank.Update(&rider,false,cfg);
    Check(ctrl.TurnStrength == 7 && ctrl.AirRadians == original.AirRadians,"External gain preserved");
    ctrl = baseline;
    bank.Update(&rider,true,cfg,0);
    bank.Update(&rider,true,cfg,10,1,.01f);
    Check(ctrl.TurnStrength == 9, "No turn, no forced bank");
    ctrl.BeforeLimit = .6f;
    bank.Update(&rider,true,cfg,20,1,.01f);
    bank.Update(&rider,false,cfg);
    Check(ctrl.TurnStrength == 9 && ctrl.BeforeLimit == .6f, "Landing while in turn restores only owned fields");
    cfg.StickBankAssist = false;
    cfg.RestoreDefaults();
    Check(cfg.StickBankAssist && !cfg.EnhanceBank && !cfg.VirtualStick,"Reset leaves features inactive");
}
// A sharp counter-turn should continue through inverted to the other bank.
// Returning to neutral, a shallow turn, an old gesture or loss of the mount must not roll.
foreach (var fps in new[] {30,60,100,144,240})
foreach (var sign in new[] {-1,1})
{
    var dt = 1f/fps;
    BankSample turn = new(123,sign*1.45f,sign*1.7f,MathF.PI/2);
    var opposite = turn with { Angle=sign*1.18f, Request=-sign*.74f };
    RollMotion motion = default;
    for (int i=0;i<fps;i++) motion.Advance(turn,dt,true,1.05f);
    Check(!motion.Active, "Holding a steep bank alone never rolls");
    var center = motion;
    for(int i=0;i<fps;i++) center.Advance(turn with { Request=0 },dt,true,1);
    Check(center.Advance(opposite,dt,true,1).Direction==0, "Slow reversal and centering");
    var copy = motion;
    Check(copy.Advance(opposite,dt,false,1).Direction==0, "Disabled auto");
    copy = motion;
    Check(copy.Advance(opposite with { Controller=124 },dt,true,1).Direction==0, "Never reuse previous mount arm");
    copy = motion;
    Check(copy.Advance(opposite,.4f,true,1).Direction==0, "Drop stale gesture on stall");
    copy = default;
    for(int i=0;i<fps;i++) copy.Advance(turn with {Angle=sign*.5f},dt,true,1);
    Check(copy.Advance(opposite,dt,true,1).Direction==0, "Shallow bank rejected");
    var first = motion.Advance(opposite,dt,true,1.05f);
    Check(motion.Active && first.Direction==sign && sign*(first.Compose(opposite.Angle)-opposite.Angle)>0, "Immediate entry in original direction");
    var previousAngle = first.Compose(opposite.Angle);
    var count = 0;
    var inverted = false;
    while (motion.Active && count < fps*2)
    {
        count++;
        var a = -sign * 1.4f + sign * 2.58f * MathF.Exp(-count*dt*7);
        var pose = motion.Advance(opposite with {Angle=a},dt,true,1.05f);
        var visible = pose.Compose(a);
        var delta = MathF.IEEERemainder(visible-previousAngle,MathF.Tau)*sign;
        Check(delta>=-.001f && delta<.35f,$"Counter-roll stays smooth and takes the outside path at {fps}Hz frame {count}, d={delta}, angle={visible}, native={a}");
        inverted |= MathF.Cos(visible)<-.98f;
        previousAngle = visible;
    }
    Check(inverted && !motion.Active && count*dt is > 1.15f and < 1.95f, $"Pass inverted at partial classic input ({count*dt}s)");
    for(int i=0;i<fps/3;i++) motion.Advance(turn,dt,true,1);
    Check(motion.Advance(opposite,dt,true,1).Direction==sign && motion.Active,"Fresh deliberate reversal requires no fixed cooldown");
    motion.Advance(default,dt,false,1);
    Check(!motion.Active, "No pose without active controller");
}
// A raw stick sweep can cross center while the native signal still points
// in the old direction. Test every visible frame, including the pre-trigger ones.
foreach (var fps in new[] {30,60,100,144,240})
foreach (var stickSide in new[] {-1,1})
foreach (var bankSign in new[] {-1,1})
{
    var dt = 1f / fps;
    var held = new BankSample(402,bankSign * 1.56f,bankSign * 1.72f,MathF.PI / 2);
    RollMotion armed = default;
    for(int i=0;i<fps/2;i++) armed.Advance(held,dt,true,1.05f,stickSide);
    foreach (var sweep in new[]{.08f,.12f,.20f,.28f})
    {
        var move = armed;
        var triggered = false;
        var inverted = false;
        var last = held.Angle;
        var prev = held;
        for (int i=1;i<fps*2;i++)
        {
            var time = i*dt;
            var x = stickSide*Math.Max(-1,1-2*time/sweep);
            var request = time < sweep+.07f ? 1.25f : -1.6f;
            var angle = -1.56f + 3.12f*MathF.Exp(-time/.25f);
            var s = held with {Angle=bankSign*angle, Request=bankSign*request};
            var pose = move.Advance(s,dt,true,1.05f,x);
            var visible = pose.Compose(s.Angle);
            var delta = bankSign*MathF.IEEERemainder(visible-last,MathF.Tau);
            Check(delta>=-.0001f || inverted, $"Stick unwound at {fps} Hz, sweep {sweep}, frame {i}");
            Check(MathF.Abs(delta)<.38f, "No discontinuity during reversal");
            if (x*stickSide > -.16f && !triggered)
                Check(pose.Preview && !move.Active && visible==held.Angle, "Keep the original bank across center");
            else if (!triggered)
            {
                Check(move.Active && pose.Direction==bankSign && delta>0 && request>0,
                    "Trigger on the same stick sample without waiting for the native turn");
                triggered=true;
            }
            inverted |= MathF.Cos(visible)<-.98f;
            last = visible;
            prev = s;
            if (triggered && !move.Active && !pose.Preview) break;
        }
        Check(triggered && inverted && !move.Active && last==prev.Angle, "Rejoin live bank after inversion");
    }
    foreach (var end in new[]{0f,-.08f,1f})
    {
        var move=armed;
        for(int i=1;i<fps;i++)
        {
            var x=i*dt>.1f ? end : Math.Max(0,1-i*dt*10);
            var s=held with {Angle=held.Angle*MathF.Exp(-i*dt/.14f),Request=0};
            var pose=move.Advance(s,dt,true,1.05f,x*stickSide);
            Check(!move.Active && (i*dt < .55f || MathF.Abs(pose.Compose(s.Angle)-s.Angle)<.01f),
                $"Cancel on center or aborted reversal {i*dt} {pose} vs {s.Angle}");
        }
    }
    var slow=armed;
    for(int i=1;i<=fps;i++)
    {
        var x=stickSide*(1-2*i*dt);
        var pose=slow.Advance(held with { Angle=held.Angle*x*stickSide,Request=held.Request*x*stickSide },dt,true,1.05f,x);
        Check(pose.Direction==0,"Slow steering leaves native output alone");
    }
    var fast=armed;
    fast.Advance(held,dt,true,1.05f,-stickSide);
    var aborted = fast;
    for(int i=0;i<fps;i++)
    {
        var pose=aborted.Advance(held,dt,true,1.05f,stickSide);
        Check(MathF.Abs(pose.Compose(held.Angle))<MathF.PI, "Pull back before inversion to abort a flick");
    }
    Check(!aborted.Active, "Aborted counter-turn handed back to native pose");
    var soft=fast;
    for(int i=0;i<fps/5;i++)
    {
        fast.Advance(held,dt,true,1.05f,-stickSide);
        soft.Advance(held,dt,true,1.05f,-.25f*stickSide);
    }
    Check(bankSign*(fast.Pose.Compose(held.Angle)-soft.Pose.Compose(held.Angle)) > .35f,
        "Roll speed continues to follow stick after triggering");
}
// Continuous-control regressions. Start with the same bank, then vary the
// pilot's input independently of the game's slower presentation signal.
var probes = new List<string>();
foreach (int fps in new[] {30,60,100,144,240})
foreach (int side in new[] {-1,1})
{
    const float fullRate = MathF.Tau/1.05f;
    float dt=1f/fps;
    var start = new BankSample(402,side*1.56f,side*1.7f,MathF.PI/2);
    var far = start with { Angle=-start.Angle, Request=-start.Request };
    var neutral = start with {Angle=0, Request=0};
    RollMotion armed=default;
    for(int i=0;i<fps/2;i++) armed.Advance(start,dt,true,1.05f,1);
    foreach(float fraction in new[]{.25f,.5f,.75f,1f})
    {
        var axis=armed;
        for(int i=0;i<Math.Round(.2f*fps);i++)
        {
            axis.Advance(far,dt,true,1.05f,-(.06f+.94f*fraction));
            Check(axis.Active && axis.AngularRate*side>0 && axis.AngularRate*side <= fullRate*fraction+.001f,
                "No step to a preset minimum rate");
            if(i==0) Check(axis.AngularRate*side<fullRate*fraction*.55f,"Smooth acceleration at entry");
        }
        Check(MathF.Abs(axis.AngularRate*side/fullRate - fraction)<.016f,"Rate is proportional to live input");
        if(side==1 && fps==60) probes.Add($"{fraction:P0} input => {axis.AngularRate*180/MathF.PI:F1} deg/s after 200 ms");
    }
    // Beyond the old timeout: even a tiny deflection steers at its own speed.
    var slow=armed;
    slow.Advance(far,dt,true,1.05f,-.2f);
    for(int i=0;i<fps*3;i++) slow.Advance(far,dt,true,1.05f,-.107f);
    Check(slow.Active && slow.Pose.Angle*side<MathF.PI && MathF.Abs(slow.AngularRate*side/fullRate-.05f)<.001f,
        "No fixed duration or minimum rate");
    // Exercise the full-rate to partial-rate to released stick path with a
    // moving reference. A presentation-frame discontinuity would be visible
    // even if the last sample of the maneuver was correct.
    var variable=armed;
    float previous=start.Angle, speed=0;
    for(int i=0;i<fps*4;i++)
    {
        var time=i*dt;
        var x=time<.16f ? -1f : time<.4f ? -.53f : time<.65f ? -1f : 0f;
        var a=side*(1.56f-3.12f*(1-MathF.Exp(-time/.21f)))*MathF.Exp(-MathF.Max(0,time-.65f)/.14f);
        var pose=variable.Advance(far with {Angle=a},dt,true,1.05f,x);
        var visible=pose.Compose(a);
        var v=MathF.IEEERemainder(visible-previous,MathF.Tau)/dt;
        Check(MathF.Abs(v)<=fullRate+.01f && MathF.Abs(v-speed)<dt*240+.01f,
            $"No pose or speed step on release {fps}Hz, frame {i}, {speed} to {v}");
        speed=v;
        previous=visible;
    }
    Check(!variable.Active && MathF.Abs(previous)<.001f,"Natural recovery into a changing reference");

    foreach(float changeAt in new[]{.17f,.365f,.46f})
    {
        var turn=armed;
        for(int i=0;i<Math.Round(fps*changeAt);i++) turn.Advance(far,dt,true,1.05f,-1);
        var angle=side*turn.Pose.Angle;
        Check(turn.Active && (changeAt<.3f ? angle<MathF.PI : angle>MathF.PI),"Testing both sides of inversion");
        var back=turn;
        var priorRate=side*turn.AngularRate;
        for(int i=0;i<Math.Ceiling(.12f*fps);i++)
        {
            back.Advance(far,dt,true,1.05f,1);
            var rate=side*back.AngularRate;
            Check(rate<=priorRate+.001f,"Progressively brake and reverse, including after inversion");
            priorRate=rate;
        }
        Check(back.Active && priorRate < -.75f*fullRate,"Reverse authority after inversion");
        if(side==1 && fps==60 && changeAt==.365f)
            probes.Add($"Opposite input at {angle*180/MathF.PI:F1} deg => {priorRate*180/MathF.PI:F1} deg/s in 8 frames");
        for(int i=0;i<fps*2;i++) back.Advance(start,dt,true,1.05f,1);
        Check(!back.Active && MathF.Abs(back.Pose.Compose(start.Angle)-start.Angle)<.001f, "Return to initial bank");
        // Neutral may coast but must level naturally on either side of the top.
        var released=turn;
        var prev=turn.Pose.Angle;
        for(int i=0;i<fps*3;i++)
        {
            var pose=released.Advance(neutral,dt,true,1.05f,0);
            float visible=pose.Compose(0);
            var delta=MathF.IEEERemainder(visible-prev,MathF.Tau);
            Check(Math.Abs(delta) <= dt*fullRate+.002f, "Release cannot snap the visual pose");
            prev=visible;
        }
        Check(!released.Active && MathF.Abs(prev)<.001f,"Released bank settles to level");
    }
    foreach(float inertia in new[]{.02f,.045f,.09f})
    foreach(float seconds in new[]{.60f,1.05f,1.80f})
    {
        var turn=armed;
        var prev=start.Angle;
        float lastRate=0,total=0;
        for(int i=0;i<4*fps;i++)
        {
            var pose=turn.Advance(far,dt,true,seconds,-1,inertia);
            var current=pose.Compose(far.Angle);
            var delta=side*MathF.IEEERemainder(current-prev,MathF.Tau);
            Check(delta>=-.0001f && delta<=dt*MathF.Tau/seconds+.0001f,"No unwinding, overshoot or double roll");
            if(!turn.Active && lastRate>.6f) Check(false, $"Native tracking resumed while still moving fast {i}/{fps}, inertia {inertia}, seconds {seconds}, rate {lastRate} -> {turn.AngularRate}, d={delta}");
            total+=delta;
            lastRate=Math.Abs(turn.AngularRate);
            prev=current;
        }
        Check(MathF.Abs(total-(MathF.Tau-3.12f))<.0005f && !turn.Active,"Full stick holds opposite bank, no endless rotation");
    }
}
// Test the visual return against a worst-case hard snap in the source. No
// dependency on the mouse or virtual stick mode, including with roll disabled.
foreach(var fps in new[] {30,60,100,144,240})
foreach(var direction in new[] {-1f,1f})
{
    float dt=1f/fps;
    var peak = new BankSample(17, direction*MathF.PI/2, direction*1.8f, MathF.PI/2);
    var flat = peak with {Angle=0,Request=0};
    BankReturn recovery=default;
    Check(recovery.Advance(flat,dt,.68f,false,false)==flat &&
          recovery.Advance(peak,dt,.68f,false,true)==peak,"No delay to bank attack");
    var original=recovery;
    var previousAngle=MathF.PI/2;
    for(int i=1;i<=fps*2;i++)
    {
        var current=recovery.Advance(flat,dt,.68f,false,false).Angle*direction;
        Check(current>=0 && current<=previousAngle+.00001f, "No snap back or overshoot on release");
        if(i==1) Check(current>1.5f, "Retain more than 95% bank on first frame");
        if(i==(int)MathF.Ceiling(.68f*fps)) Check(current is >.019f and <.033f,"98% recovery at slider time");
        if(fps==60 && direction>0 && i is 1 or 12 or 24 or 41)
            probes.Add($"90 deg release, {1000*i/fps} ms: {current*180/MathF.PI:F2} deg");
        previousAngle=current;
    }
    Check(previousAngle==0, "Neutral settles");
    recovery=original;
    Check(recovery.Advance(flat,dt,0,false,false)==flat,"Opt out");
    recovery=original;
    Check(recovery.Advance(flat,dt,.68f,true,false)==flat,"No double filtering of active roll");
    recovery=original;
    Check(recovery.Advance(flat with {Controller=21},dt,.68f,false,false).Angle==0,"No stale bank on mount change");
    var turning=peak with {Angle=-peak.Angle,Request=-peak.Request};
    recovery=original;
    RollMotion motion=default;
    for (int i=0;i<fps;i++) motion.Advance(peak,dt,true,1.05f,1);
    var changed=recovery.Advance(turning,dt,.68f,false,true);
    var moving=motion.Advance(changed,dt,true,1.05f,-1);
    Check(motion.Active && moving.Angle*direction>1.56f,"Fast reversal still goes over top immediately");
}
// Feed both motion stages a smooth, low-angle reversal. Track the displayed
// result, including the first frame on the new side of level.
foreach (int fps in new[] { 30, 60, 100, 144, 240 })
foreach (float direction in new[] { -1f, 1f })
foreach (float degrees in new[] { 6f, 1.5f, 2.01f, 12f })
foreach (float seconds in new[] { 1f, .68f, 1.6f, .23f })
{
    const float rad = MathF.PI / 180;
    float dt = 1f / fps, extent = degrees * rad;
    BankSteering intent = default;
    BankReturn recovery = default;
    RollMotion motion = default;
    float last = extent, peakDelta = 0, centerStep = 0;
    int crossed = 0;
    for (int i = 0; i <= fps * 2; ++i)
    {
        float x = MathF.Cos(MathF.PI * Math.Min(1, i * dt / .36f));
        float native = extent * direction * x;
        var sample = new BankSample(61, native, native, MathF.PI / 2);
        float stickX = direction * x * .2f;
        var turning = intent.Update(true, stickX, .06f, sample.Request, dt);
        var filtered = recovery.Advance(sample, dt, seconds, false, turning);
        var roll = motion.Advance(filtered, dt, true, 1.25f, stickX).WithRecovery(native, filtered.Angle);
        Check(roll == default && filtered == sample, "No animation override on continuous low-angle sweeps");
        float current = direction * roll.Compose(native);
        float delta = last - current;
        Check(!motion.Active && delta >= -.00001f && current >= -extent-.00001f, "Small reversal is monotone, with no roll or overshoot");
        if (last > 0 && current <= 0) crossed++;
        else if (last <= 0) centerStep = Math.Max(centerStep, delta);
        peakDelta = Math.Max(peakDelta, delta);
        last = current;
    }
    Check(crossed == 1 && last == -extent, "Cross level once and match the held bank");
    Check(peakDelta <= extent * 16 * dt + .00003f,
        $"Small reversal jumped at {fps} FPS, {degrees} deg, recovery={seconds}s: {peakDelta/rad:F3} deg in one frame");
    if (direction == 1 && degrees == 6 && seconds == 1)
        probes.Add($"{fps} FPS +/-6 deg: peak {peakDelta/rad:F3} deg/frame, after center {centerStep/rad:F3}");
}
// Keep reversing before either side has settled. Release halfway, reapply
// the same side, then switch sides again while recovery is still in flight.
foreach (int fps in new[] { 30, 60, 144, 240 })
foreach (float side in new[] { -1f, 1f })
{
    float dt = 1f / fps;
    float extent = side * (6 * MathF.PI / 180);
    BankReturn recovery = default;
    var start = new BankSample(17, extent, extent, MathF.PI / 2);
    float previous = recovery.Advance(start, dt, 1, false, true).Angle;
    int flips = 0;
    for (int i = 1; i <= fps * 6; i++)
    {
        float time = i * dt;
        float x = time < 3 ? MathF.Cos(MathF.Tau * time) :
                  time < 3.25f ? 0 : time < 3.42f ? 1 : time < 3.8f ? -1 : 0;
        float target = extent * x;
        var next = recovery.Advance(start with { Angle=target, Request=target }, dt, 1, false, x != 0);
        Check(MathF.Abs(next.Angle - previous) <= 20 * dt * MathF.Abs(extent) + .00003f,
            "No jump on repeated reversals or reapplying bank while returning");
        Check(next.Angle >= Math.Min(previous, target) - .000001f &&
              next.Angle <= Math.Max(previous, target) + .000001f, "No motion away from the current bank target");
        if (previous * next.Angle < 0) flips++;
        previous = next.Angle;
    }
    Check(flips == 7 && previous == 0, "One level crossing per reversal and no wobble on final release");
    Check(recovery.Advance(start, dt, 1, false, true) == start, "Immediate native attack after settling");
}
// Replay a ruler-straight mouse sweep with real integer pixels. The cursor
// traverses the whole dead zone and drag reports zero for multiple frames.
foreach (int fps in new[] { 30, 60, 144, 240 })
foreach (int direction in new[] { -1, 1 })
foreach (bool autoRoll in new[] { false, true })
{
    const float rad = MathF.PI / 180;
    float dt = 1f / fps;
    FlightStick stick = default;
    BankSteering intent = default;
    BankReturn recovery = default;
    RollMotion motion = default;
    int zeroFrames = 0, position = 0;
    for (int i = 0; i <= fps; ++i)
    {
        int cursor = direction * (int)MathF.Round(40f - 80f*i/fps);
        var drag = stick.Advance(new(cursor-position,0), 200, dt, Tuning.Default);
        position = cursor;
        float x = stick.Offset.X;
        if (MathF.Abs(x) <= .06f && drag.X == 0) ++zeroFrames;
        float native = x * 30 * rad;
        var sample = new BankSample(27, native, drag.X * rad, MathF.PI/2);
        var driving = intent.Update(true, x, .06f, sample.Request, dt);
        var filtered = recovery.Advance(sample, dt, 1, motion.Active, driving);
        var pose = motion.Advance(filtered, dt, autoRoll, 1.25f, autoRoll ? x : null)
            .WithRecovery(sample.Angle, filtered.Angle);
        float live = native - direction * dt * 12 * rad;
        Check(driving && pose.Direction == 0 && pose.Compose(live) == live, "No stale animation sample during a continuous stick sweep");
    }
    Check(zeroFrames > fps / 5, "Exercise sustained zero input while crossing the dead zone");
    var released = intent.Update(true, null, .06f, .25f, dt);
    var flat = new BankSample(27, 0, 0, MathF.PI / 2);
    var returning = recovery.Advance(flat, dt, 1, false, released);
    var correction = motion.Advance(returning, dt, false, 1.25f).WithRecovery(0, returning.Angle);
    Check(!released && -direction * correction.Compose(0) > 5.8f * rad, "Right-button release softens immediately despite residual turn demand");
    Check(!intent.Update(true, 0, .06f, 0, dt), "A new centered press is neutral");
    Check(intent.Update(true, .15f, .06f, 0, dt), "Held stick retains intent even between drag pixels");
    for (int i = 0; i < fps / 4; i++) intent.Update(true, 0, .06f, 0, dt);
    Check(!intent.Update(true, 0, .06f, 0, dt), "Parking inside the dead zone allows normal return");
    Check(intent.Update(false, null, .06f, -.2f, dt) && !intent.Update(false, null, .06f, 0, dt), "Classic steering and release use the native request");
}
// Exercise the same requested turn on aligned and slipping arcs through the
// +/-pi seam. No manual key, cursor, or camera state enters this prediction.
foreach (int fps in new[] { 30, 60, 144, 240 })
foreach (float side in new[] { -1f, 1f })
foreach (float limit in new[] { 45f, 90f })
foreach (float axis in new[] { -1f, 1f })
{
    const float rad = MathF.PI / 180;
    float dt = 1f/fps;
    ClassicBank manual = default, aligned = default, low = default, native = default;
    ClassicBank still = default, reverse = default, slow = default;
    Vector3 pos = default, straight = default;
    float last = 0;
    for (int i = 0; i < fps * 3; ++i)
    {
        float yaw = side * (3.1f + MathF.PI * dt * i);
        float course = yaw + side * 39 * rad;
        var path = new Vector3(MathF.Sin(course), 0, MathF.Cos(course));
        var forward = new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw));
        pos += path * (20 * dt);
        straight += forward * (20 * dt);
        float signal = -side * axis;
        var sample = new BankSample(41, 0, signal * 102 * rad, limit * rad);
        yaw = MathF.IEEERemainder(yaw, MathF.Tau);
        var boosted = manual.Advance(sample, pos, yaw, 2, dt);
        var weak = slow.Advance(sample, pos, yaw, .5f, dt);
        float angle = boosted.Angle * signal;
        Check(angle >= last-.0001f && angle <= limit * rad+.00001f && angle-last < 4*dt,
            "Manual turn builds progressively, bounded by signed limit");
        Check(boosted with { Angle = 0 } == sample, "Only visual angle changes");
        if (i == fps) Check(angle > weak.Angle * signal + .2f, "Mount response controls assisted bank");
        last = angle;
        Check(aligned.Advance(sample, straight, yaw, 2, dt) == sample, "Forward autorun arc has no bank correction");
        Check(still.Advance(sample, Vector3.Zero, yaw, 2, dt) == sample, "Turning in place is not a slipping turn");
        Check(reverse.Advance(sample, -pos, yaw, 2, dt) == sample, "No correction while flying backward");
        var small = sample with {Request = signal * 10 * rad};
        Check(low.Advance(small, pos, yaw, 2, dt) == small, "Small undulations stay native");
        var full = sample with {Angle = signal * limit * rad};
        Check(native.Advance(full, pos, yaw, 2, dt) == full, "Never amplify a healthy native animation");
    }
    Check(last > .98f * limit * rad, "Sustained suppressed bank reaches configured limit");
    var flat = new BankSample(41, 0, 0, limit * rad);
    var saved = manual;
    var next = manual.Advance(flat, pos, 0, 2, dt);
    Check(manual.Returning && MathF.Abs(next.Angle) > .55f * last, "Give a real release to the return damper");
    for (int i=0; i<fps*3; i++) next = manual.Advance(flat, pos, 0, 2, dt);
    Check(next == flat && !manual.Returning, "No residual correction while stationary");
    manual = saved;
    Check(manual.Advance(flat with {Controller=42}, pos, 0, 2, dt).Angle == 0, "No stale assist on mount change");
    manual = saved;
    Check(manual.Advance(flat, pos + new Vector3(100,0,0), 0, 2, dt) == flat, "Reset after a position discontinuity");
    manual = saved;
    Check(manual.Advance(flat, pos, 0, 2, .25f) == flat, "Reset after frame stall");
}
// The visible roll can reach level before the mount settles, or the native
// bank may remain on the wrong side of the commanded upright endpoint.
foreach (int fps in new[] { 30, 60, 144, 240 })
foreach (int sign in new[] { -1, 1 })
foreach (bool stick in new[] { true, false })
foreach (float inertia in new[] { .02f, .045f, .09f })
{
    const float deg = MathF.PI / 180;
    float dt = 1f / fps;
    var held = new BankSample(77, sign*86*deg, sign*1.7f, MathF.PI/2);
    var level = held with { Angle=0, Request=0 };
    RollMotion armed = default;
    for (int i = 0; i < fps/3; ++i)
        armed.Advance(held, dt, true, 1.25f, stick ? sign : null, inertia);
    foreach (int scenario in new[] { 0, 1, 2, 3 })
    {
        var roll = armed;
        bool inverted = false, released = false;
        float atLevel = -1, last = held.Angle;
        for (int i=0; i<fps*5; ++i)
        {
            float time = i*dt;
            float native = scenario switch
            {
                0 => 1.4f,
                1 => 2.2f*MathF.Sin(18*time),
                _ => 0
            };
            released |= scenario == 3 && sign*last > MathF.PI+.15f;
            var sample = released ? level : held with { Angle = sign*native*deg, Request = -held.Request };
            var pose = roll.Advance(sample, dt, !released, 1.25f, stick && !released ? -sign : null, inertia);
            float angle = pose.Compose(sample.Angle);
            float offset = MathF.IEEERemainder(angle, MathF.Tau);
            inverted |= MathF.Cos(angle) < -.98f;
            Check(MathF.Abs(MathF.IEEERemainder(angle-last,MathF.Tau)) <= dt * 5.1f, "No snap at handoff to level");
            last = angle;
            if (inverted && Math.Abs(offset) <= 5*deg)
            {
                atLevel = time;
                break;
            }
        }
        Check(inverted && atLevel > 0, "Get over the top before testing a light correction");
        var captured = roll.Active;
        float worst = 0;
        for (int i = 1; i <= fps; ++i)
        {
            var correction = level with { Angle=sign * 6*deg * (1 - MathF.Exp(-i*dt*6)), Request=sign*.23f };
            var pose = roll.Advance(correction, dt, true, 1.25f, stick ? sign*.21f : null, inertia);
            float visible = pose.Compose(correction.Angle);
            Check(!roll.Active && MathF.Abs(MathF.IEEERemainder(visible-last,MathF.Tau)) < 5.2f*dt,
                "A light input after leveling cannot reverse or restart the previous roll");
            last = visible;
            worst = MathF.Max(worst,MathF.Abs(MathF.IEEERemainder(visible,MathF.Tau)));
        }
        Check(!captured && !roll.Active && worst < 8*deg,
            $"Roll still capturing after visible level: {fps}Hz, stick={stick}, inertia={inertia}, case={scenario}, light steer moved {worst/deg:F1} deg");
        if (scenario==0 && sign==1 && stick && fps==30 && inertia==.02f)
            probes.Add($"Correction after level, 6 deg requested: max {worst/deg:F2} deg");
    }
}
foreach(var line in probes) Console.WriteLine(line);
unsafe
{
    var result = stackalloc float[4] { 11, .17f, 22, 33 };
    var p = new RollPose(1, MathF.PI + .17f, false);
    Check(!RollRenderer.Apply(20,21,(nint)result,p) && result[1]==.17f, "Other mounts untouched");
    Check(!RollRenderer.Apply(20,20,0,p) && !RollRenderer.Apply(20,20,(nint)result,default), "Missing output or pose");
    Check(RollRenderer.Apply(20,20,(nint)result,p) && result[0]==11 && result[2]==22 &&
        result[3]==33 && Math.Abs(result[1]-MathF.PI-.17f)<.00001f, "Only frame bank modified");
}
// Reloaded.Hooks retains a dispatch entry after a plugin reload. The client
// image must match in full, and the rest of the live callback must be intact.
var cleanEntry = RollBinding.Expected.ToArray();
var sharedEntry = cleanEntry.ToArray();
new byte[]{0xff,0x24,0x25,0x18,0x24,0x01,0x10,0x90,0x90,0x90,0x90,0x90,0x90}.CopyTo(sharedEntry,0);
Check(RollBinding.Matches(cleanEntry,cleanEntry),"Clean animation callback");
Check(RollBinding.Matches(cleanEntry,sharedEntry),"Known shared callback after reload");
Check(!RollBinding.Matches(sharedEntry,sharedEntry),"A live stub cannot verify itself");
Check(!RollBinding.Matches(cleanEntry,sharedEntry.AsSpan(0,13)),"Truncated callback rejected");
for(int i=0;i<cleanEntry.Length;i++)
{
    var changed = cleanEntry.ToArray();
    changed[i] ^= 1;
    Check(!RollBinding.Matches(changed,sharedEntry), "All 32 original bytes checked");
    if(i>=3 && i<7) continue;
    changed = sharedEntry.ToArray();
    changed[i] ^= 1;
    Check(!RollBinding.Matches(cleanEntry,changed), "Changed live layout refused");
}
sharedEntry.AsSpan(3,4).Clear();
Check(!RollBinding.Matches(cleanEntry,sharedEntry),"Empty shared target refused");
if(args is ["--check-roll-entry",var imagePath,var sampled])
{
    var observed=Convert.FromHexString(sampled);
    Check(!observed.AsSpan().SequenceEqual(cleanEntry) && RollBinding.MatchesFile(imagePath,observed),
        "Installed client and sampled shared entry verified");
    Console.WriteLine("PASS live shared callback against original client image");
}
Console.WriteLine($"PASS {checks} checks. RMB capture, steering, bank recovery, roll and animation binding.");
