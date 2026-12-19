using AeroFlight;
using System.Numerics;

internal static class TurnChecks
{
    internal static void Run(Action<bool, string> check)
    {
        ArcTests(check);
        FramingTests(check);
        WingTests(check);
        FlipTests(check);
        TurnChord keys = default;
        check(keys.Read(true, false, true, 100) == 0 && keys.Read(true, true, true, 249) == 1,
            "A then D turns left");
        check(keys.Read(true, true, true, 2000) == 0 && keys.Read(false, true, true, 2010) == 0 &&
            keys.Read(true, true, true, 2020) == 0, "One turn until both released");
        keys.Read(false, false, true, 2200);
        keys.Read(false, true, true, 2210);
        check(keys.Read(true, true, true, 2220) == -1, "D then A turns right");
        keys.Read(false, false, true, 2230);
        check(keys.Read(true, true, true, 2240) == 1, "Same-frame press works");
        keys.Read(false, false, true, 2400);
        keys.Read(true, false, true, 2410);
        check(keys.Read(true, true, true, 2561) == 0, "Do not steal an ongoing strafe");
        keys.Read(false, false, true, 2600);
        keys.Read(true, false, false, 2610);
        check(keys.Read(true, true, true, 2630) == 0, "No key carry from typing");
        check(keys.Read(true, true, false, 2700) == 0 && keys.Read(true, true, true, 2710) == 0,
            "No activation on returning to game");

        var original = new FlightAxes { Forward=1, Left=-1, Elevation=.12f, Turn=.3f, Mode=1, KeepFacing=1 };
        var axes = original;
        check(!TurnBrake.Apply(0,0,100,80,ref axes) && !TurnBrake.Apply(1,2,100,80,ref axes) &&
            !TurnBrake.Apply(1,1,100,101,ref axes) && axes.Equals(original), "Owner and time guard");
        check(TurnBrake.Apply(1,1,100,95,ref axes) && axes.Forward==0 && axes.Left==0 &&
            axes.Turn==0 && axes.Elevation==0 && axes.Mode==1 && axes.KeepFacing==1, "Only neutralize this input sample");
        foreach(var forward in new[]{0f,1f})
        {
            axes = new FlightAxes { Forward=forward };
            check(!TurnBrake.Apply(0,1,0,120,ref axes) && axes.Forward==forward, "Released W stays released, held W returns");
        }
        axes = new FlightAxes { Forward=1, Mode=3 };
        check(!TurnBrake.Apply(1,1,200,101,ref axes) && axes.Forward==1, "Don't change unknown inputs");
        TurnClock clock = default;
        clock.Begin(10,1.35f);
        check(!clock.Step(100,false) && clock.Active && !clock.Step(170,false) && !clock.Active, "No motion without pause acknowledgement");
        clock.Begin(500,1.35f);
        check(clock.Step(514,true) && !clock.Step(540,false) && !clock.Active, "Stop on lost pause");
        clock.Begin(600,1.35f);
        check(clock.Step(618,true) && !clock.Step(850,true) && !clock.Active, "No completion after long stalls");

        var config = new Settings {TurnSeconds=float.NaN};
        config.Validate();
        check(config.TurnSeconds==1.35f, "Reset invalid duration");
        const float deg = MathF.PI/180;
        float largestStep=0, peakSwing=0;
        foreach(var hz in new[]{30,60,144,240})
        foreach(var side in new[]{-1,1})
        foreach(var duration in new[]{.85f,1.35f,2f})
        foreach(var start in new[]{-179,-90,0,105,179})
        foreach(var offset in new[]{-18,0,22})
        {
            float yaw = start*deg, camera = TurnShot.Wrap(yaw + MathF.PI + offset*deg);
            float prevFacing = yaw, prevAzimuth = camera;
            clock.Begin(1000,duration);
            for(int i=0; ;i++)
            {
                double now=1012+1000.0*i/hz;
                check(clock.Step(now,true), "Valid turn tick");
                var shot = TurnShot.At(yaw,camera,side,clock.Progress);
                float da = side*TurnShot.Wrap(shot.Facing-prevFacing);
                float az = TurnShot.Wrap(shot.Camera+shot.Swing);
                float dv = side*TurnShot.Wrap(az-prevAzimuth);
                largestStep=Math.Max(largestStep,dv/deg);
                peakSwing=Math.Max(peakSwing,Math.Abs(shot.Swing)/deg);
                check(da>=-.00001f && da < 11f/hz, "Continuous real facing across pi");
                check(dv>=-.00001f && dv < 12f/hz, "Uninterrupted camera sweep with no unwind");
                check(shot.Weight is >= 0 and <= 1.00001f && Math.Abs(shot.Bank)<16*deg, "Bounded camera bank and blend");
                if(i==0 || clock.Progress>=1)
                    check(shot.Lift==0 && shot.Bank==0 && shot.Weight==0 && shot.Swing==0 && shot.Pullback==0, "Zero residual pose");
                if(clock.Progress>=1)
                {
                    check(Math.Abs(TurnShot.Wrap(shot.Facing-yaw-MathF.PI))<.00001f &&
                        Math.Abs(TurnShot.Wrap(shot.Camera-yaw))<.00001f, "180 degrees and rear camera");
                    check(now-1012 >= duration*1000-1 && now-1012 < duration*1000+1000f/hz+1, "Frame-accurate duration");
                    break;
                }
                prevFacing=shot.Facing;
                prevAzimuth=az;
            }
        }
        var mid=TurnShot.At(0,MathF.PI,1,.5f);
        foreach(var pitch in new[]{-85,-60,0,60,85})
        foreach(var distance in new[]{.5f,1.3f,3.5f,20})
        {
            var pivot=new Vector3(18,32,113);
            var pitchQ=Quaternion.CreateFromAxisAngle(Vector3.UnitX,pitch*deg);
            var point=pivot+Vector3.Transform(Vector3.UnitZ*distance,pitchQ);
            check(mid.TryOrbit(point,pivot,Vector3.Transform(Vector3.UnitY,pitchQ),out var eye,out var up) &&
                Vector3.Distance(pivot,eye)>distance && Math.Abs(Vector3.Dot(Vector3.Normalize(eye-pivot),up))<.0001f &&
                Math.Abs(up.Length()-1)<.0001f, "Pullback and orthogonal horizon at steep views");
        }
        check(!mid.TryOrbit(default,default,Vector3.UnitY,out _,out _) &&
            !mid.TryOrbit(new(float.NaN,1,2),default,Vector3.UnitY,out _,out _), "Invalid scene skipped");
        Console.WriteLine($"Turnaround sweep: peak lag {peakSwing:0.0} deg, largest yaw step {largestStep:0.0} deg");
    }

    private static void ArcTests(Action<bool,string> check)
    {
        const float step = .0005f;
        foreach (float join in new[] {TurnArc.Entry, TurnArc.Exit})
        {
            var lo = TurnArc.At(join-step);
            var at = TurnArc.At(join);
            var hi = TurnArc.At(join+step);
            check(Math.Abs((at.Forward-lo.Forward)/step-(hi.Forward-at.Forward)/step)<.01f &&
                Math.Abs(lo.Height-hi.Height)<.00001f && Math.Abs(lo.Pitch-hi.Pitch)<.001f,
                "No stop or angle snap at either end of the U");
        }
        for (int i=1; i<1000; i++)
        {
            float t=i/1000f;
            var arc=TurnArc.At(t);
            var lo=TurnArc.At(t-step);
            var hi=TurnArc.At(t+step);
            check(arc.Forward*arc.Forward+arc.Height*arc.Height < TurnArc.OffsetLimitSquared &&
                arc.Forward is >=0 and <3.65f, "Animation stays within pose guard");
            if(t<TurnArc.Entry)
                check(arc.Forward>lo.Forward && arc.Height==0 && arc.Pitch==0, "Straight visual run before pitching");
            else if(t<TurnArc.Exit)
            {
                var tangent = new Vector2(hi.Forward-lo.Forward,hi.Height-lo.Height)/(2*step);
                check(tangent.Length()>8 && Vector2.Dot(Vector2.Normalize(tangent),
                    new Vector2(MathF.Cos(arc.Pitch),MathF.Sin(arc.Pitch)))>.99999f,
                    "Body follows continuous velocity through the half loop");
            }
            else check(hi.Forward<=lo.Forward && hi.Height<=lo.Height, "Return toward real anchor");
        }
        check(TurnArc.At(TurnArc.Entry).Forward is >2.45f and <2.47f &&
            TurnArc.Lead*WingPosture.Travel.Z is >1.52f and <1.53f, "Visible lead before either rig starts pitching");
        foreach (int side in new[]{-1,1})
        foreach (float camera in new[]{MathF.PI, -3.0f, 2.85f})
        foreach (Vector3 scale in new[]{Vector3.One, WingPosture.Travel})
        {
            float previous = 0;
            for (int i=0; i<=500; i++)
            {
                float t=i/1000f;
                var shot=TurnShot.At(0,camera,side,t,true);
                var motion=TurnMotion.At(t,side,shot.FacingDelta);
                var run=motion.WorldOffset(shot.Facing)*scale;
                var view=shot.FollowArc(run,t);
                var original=TurnShot.At(0,camera,side,t);
                check(shot.Facing==original.Facing && shot.FacingDelta==original.FacingDelta,
                    "Extra travel never changes actual turn timing");
                if(t<=TurnArc.Entry)
                {
                    check(view.Camera==camera && view.Swing==0 && view.Lift==0 && view.Pullback==0 &&
                        view.Bank==0 && view.Focus==Vector3.Zero && view.Weight<=.002f &&
                        !view.TryOrbit(-Vector3.UnitZ*3,default,Vector3.UnitY,out _,out _),
                        "The full run stays visible from the entry camera");
                    if(t>=.02f) check(view.Weight>.001f,"Hold the POV+ seat through the visual run");
                    continue;
                }
                float ratio=view.Focus.Z/run.Z;
                check(ratio>0 && ratio>=previous-.00001f && ratio<=.76001f && view.Focus.Y<=run.Y &&
                    Math.Abs(view.Focus.X)<.0001f, "Catch the mount progressively during ascent");
                if (i==201) check(view.Focus.Length()<.00001f && Math.Abs(view.Swing)<.00001f &&
                    Math.Abs(view.Lift)<.00001f, "Start tracking with no catch-up jump");
                if (i==350) check(Math.Abs(ratio-.38f)<.0001f, "Half of the camera blend at mid-transition");
                previous=ratio;
            }
        }
        Console.WriteLine($"Turnaround U: straight {TurnArc.Lead:F2} m, wing {TurnArc.Lead*WingPosture.Travel.Z:F2} m");
    }

    private static void FramingTests(Action<bool,string> check)
    {
        // Project the rider pivot in an unobstructed 16:9 view. Include
        // close shoulders on both sides and a centered stock camera.
        float worst=0;
        foreach (int side in new[]{-1,1})
        foreach (float shoulder in new[]{-.46f,0,.46f})
        foreach (float length in new[]{1.3f,2.6f})
        foreach (float fov in new[]{.78f,1.65f})
        foreach (var scale in new[]{Vector3.One,WingPosture.Travel})
        for (int i=0; i<=250; i++)
        {
            float t=i/250f;
            var shot=TurnShot.At(0,MathF.PI,side,t,true);
            var rider=TurnMotion.At(t,side,shot.FacingDelta).WorldOffset(shot.Facing)*scale;
            shot=shot.FollowArc(rider,t);
            var yaw=Quaternion.CreateFromAxisAngle(Vector3.UnitY,shot.Camera);
            var look=Vector3.Transform(Vector3.UnitX*shoulder*(1-shot.Weight),yaw);
            var start=look + Vector3.Transform(Vector3.UnitZ*length,yaw);
            shot.TryOrbit(start,look,Vector3.UnitY,out var eye,out var up,fov);
            var axis=Vector3.Normalize(look-eye);
            var delta=rider-(eye+shot.Focus);
            float depth=Vector3.Dot(delta,axis);
            float x=Vector3.Dot(delta,Vector3.Cross(axis,up))*9f/16f;
            float y=Vector3.Dot(delta,up);
            float extent=Math.Max(Math.Abs(x),Math.Abs(y))/(depth*MathF.Tan(fov*.5f));
            worst=Math.Max(worst,extent);
            check(depth>0 && extent<.70f,"Rider pivot stays in frame during launch, catch and reverse");
            if(t>=.73f) check(shot.Camera==TurnShot.At(0,MathF.PI,side,t).Camera,
                "Camera heading is ready when native forward movement resumes");
        }
        Console.WriteLine($"Turnaround framing: peak {worst:P1} of half-frame to rider pivot");
    }

    private static void WingTests(Action<bool, string> check)
    {
        const float deg = MathF.PI / 180;
        Quaternion Pitch(float angle) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle);
        Quaternion Yaw(float angle) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle);
        foreach (int side in new[]{-1,1})
        foreach (float entry in new[]{0f, .5f, MathF.PI/2})
        foreach (float exit in new[]{0f, MathF.PI/2})
        foreach (int hz in new[]{30,60,144})
        {
            int count = (int)MathF.Ceiling(hz * 1.35f);
            Vector3 prev = default;
            for (int i = 0; i <= count; i++)
            {
                float t = i/(float)count;
                float lean = entry * (1-TurnShot.Ease(t,0,.20f)) + exit * TurnShot.Ease(t,.73f,.98f);
                // Seat tilt and rider motion both vary independently as the
                // client switches from glide to hover and back.
                var pivot = Pitch(.28f * lean);
                var seat = Pitch(.14f * lean);
                var torso = Vector3.Transform(Vector3.UnitY,Pitch(.58f * lean));
                var sample = new WingPosture(55,torso,entry,t);
                var shot = TurnShot.At(3.12f,-.02159f,side,t,true);
                var original = TurnMotion.At(t,side,shot.FacingDelta);
                float lag = side * TurnShot.Pulse(t,0,.37f,.70f) * 100 * deg;
                var pose = sample.Rebase(original, lag);
                var actual = Yaw(shot.FacingDelta-lag);
                var position = Vector3.Transform(pose.Offset, actual);
                var body = Vector3.Transform(torso,actual * sample.Adapt(pivot,seat,pose.Rotation) * pivot * seat);
                check(MathF.Abs(position.X)<.0001f && position.Y is >=0 and <1.18f && position.Z is >=-.00001f and <2.263f,
                    "Six-wing trajectory stays in the original vertical plane despite delayed draw yaw");
                check(float.IsFinite(body.LengthSquared()) && MathF.Abs(body.LengthSquared()-1)<.00001f,
                    "Wing pose remains normalized");
                if (i>0) check(Vector3.Distance(prev,body)*hz < 12, "Continuous transition from flat flight to upright hover");
                if (t is >= .56f and <= .64f) check(body.Z<-.98f,"Rider points along reversed flight at crest");
                if (i==0 || i==count)
                    check(Vector3.Distance(body,Vector3.Transform(Vector3.UnitY,actual*Pitch(lean)))<.0001f &&
                        position==Vector3.Zero, "Return exactly to current live wing posture");
                prev = body;
            }
        }
        Console.WriteLine("Turnaround wings: hover, flat flight, changing seat tilt and 100 deg draw lag");
    }

    private static unsafe void FlipTests(Action<bool, string> check)
    {
        var cfg = new Settings { TurnFlip = false };
        check(!cfg.ExperimentalQuickTurn, "A+D requires explicit opt-in on a clean install");
        cfg.ExperimentalQuickTurn = true;
        check(cfg.TurnCameraEnabled, "Existing settings keep the camera on");
        cfg.TurnCameraEnabled = false;
        cfg.TurnFlip = true;
        var observe = new TurnView(cfg.TurnCameraEnabled);
        cfg.RestoreDefaults();
        check(cfg.TurnFlip && !cfg.ExperimentalQuickTurn && cfg.TurnCameraEnabled, "Reset disables experimental A+D");
        var follow = new TurnView(cfg.TurnCameraEnabled);
        check(!observe.Cinematic && observe.AllowsLook(true,false,false) && observe.AllowsLook(true,true,false) &&
            !observe.AllowsLook(true,false,true), "Manual side view is available outside the UI");
        check(!follow.AllowsLook(true,false,false) && !follow.AllowsLook(false,true,false) &&
            follow.AllowsLook(false,false,false), "Free look still cancels the cinematic orbit");
        foreach (var weight in new[]{0f,.01f,.35f,1f})
            check(observe.Signal(weight) == -1 && follow.Signal(weight) == Math.Max(.0001f,weight),
                "Independent camera modes remain fixed for the entire turn");
        TurnSettle settle = default;
        TurnClock clock = default;
        clock.Begin(0, 1.35f);
        for (int i = 0; i < 9; i++)
        {
            bool slow = settle.Sample(new(0,0,.25f*i), i*20);
            check(!clock.Step(i*20, i>0, slow) && clock.Active, "Wait out actual glide");
        }
        check(clock.Step(180, true, settle.Sample(new(0,0,2),180)) && clock.Progress==0,
            "Start full arc only at rest");
        clock.Begin(0,1.35f);
        for(int i = 1; i <= 10; i++) clock.Step(i*50, true, false);
        check(!clock.Active, "Cannot hold forward controls indefinitely during continued travel");
        foreach (int fps in new[] {30,60,144,240})
        foreach (float duration in new[] {.85f,1.35f,2f})
        {
            clock.Begin(0,duration);
            int grants=0;
            for (int i=0; ;i++)
            {
                check(clock.Step(i*1000d/fps, !clock.Coasting, !clock.Coasting),
                    "Camera completes independently once native input has resumed");
                check(!clock.ReleaseAtHeading(165), "Never resume forward flight before near reversal");
                if (clock.ReleaseAtHeading(175.5f)) grants++;
                if (clock.Progress < .73f) check(!clock.Coasting, "No forward input during pitch-over");
                if (clock.Progress >= 1) break;
            }
            check(grants == 1 && clock.CoastSeconds <= duration*.27001f && clock.CoastSeconds >= duration*.27f - 1f/fps,
                "Exactly one release into descent, including measured 175.5 degree turns");
        }
        var rig = new TurnRig(10, 20, 4, Vector3.One);
        var orbit = TurnShot.At(0, MathF.PI, 1, .5f, true) with { Focus = Vector3.UnitY };
        var eye = -Vector3.UnitZ * 2.6f;
        check(orbit.TryOrbit(eye, default, Vector3.UnitY, out var normal, out _, .78f) &&
            orbit.TryOrbit(eye, default, Vector3.UnitY, out var wide, out _, .78f + 50 * MathF.PI / 180) &&
            wide.Length() > 3.6f && wide.Length() < normal.Length() - .9f, "Keep the flip visible with a 50 degree glide lens");
        check(rig.Valid && !(rig with {Scale=Vector3.Zero}).Valid && !(rig with {Bone=0}).Valid,
            "An invalid rig cannot receive turn offsets");
        float native=.4f;
        check(!TurnMotion.At(.5f,1,1).Apply(rig,21,&native) && native==.4f,
            "Never animate a different seat or touch its bank output");
        Quaternion Yaw(float angle) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle);
        var animated = Quaternion.CreateFromYawPitchRoll(.6f, .22f, -.25f);
        var maxSpeed=0f;
        float maxHeight=0, maxForward=0;
        foreach(var side in new[]{-1,1})
        foreach(var hz in new[]{30,60,144,240})
        foreach(var seconds in new[]{.85f,1.35f,2f})
        foreach(var yaw in new[]{0f,3.13f,-3.13f,1.6f})
        {
            Quaternion previous = Yaw(yaw);
            Vector3 position=default;
            float angle=TurnShot.Wrap(yaw + MathF.PI);
            int frames=(int)MathF.Ceiling(seconds*hz);
            for (int i=0; i<=frames; i++)
            {
                float t = i/(float)frames;
                var shot=TurnShot.At(yaw,TurnShot.Wrap(yaw+MathF.PI),side,t,true);
                var pose=TurnMotion.At(t,side,shot.FacingDelta);
                var display=Yaw(shot.Facing)*pose.Rotation;
                var direction=Vector3.Transform(Vector3.UnitZ,display);
                var top=Vector3.Transform(Vector3.UnitY,display);
                var path=pose.WorldOffset(shot.Facing);
                var local=Vector3.Transform(path,Yaw(-yaw));
                maxHeight=Math.Max(maxHeight,local.Y);
                maxForward=Math.Max(maxForward,local.Z);
                var speed=2*MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(previous,display)),0,1))*hz;
                maxSpeed=Math.Max(speed,maxSpeed);
                check(speed<19 && MathF.Abs(display.LengthSquared()-1)<.00001f, "No pose snap at vertical or yaw wrap");
                check(MathF.Abs(local.X)<.0001f && local.Y is >=0 and <=1.901f && local.Z is >=-.0001f and <3.65f &&
                    (path-position).Length()*hz < 18, "Continuous world arc regardless of heading");
                float bank=pose.BankMix*1.4f;
                var lean=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,bank);
                var rendered=lean*pose.Compose(animated,bank);
                check(MathF.Abs(Quaternion.Dot(rendered,pose.Rotation*lean*animated))>.99999f,"Retain animated pose and fold in native bank once");
                if (t is >.38f and <.42f) check(direction.Y>.96f, "Nose points up on climb");
                if (t is >.56f and <.635f) check(top.Y<-.95f && local.Y>1.88f, "Readable inverted silhouette before roll");
                if (t is >.85f and <.885f) check(direction.Y<-.19f && top.Y>.90f, "Roll upright into descent");
                float nextAngle=TurnShot.Wrap(shot.Camera+shot.Swing);
                float delta=side*TurnShot.Wrap(nextAngle-angle);
                check(delta>=-.00001f && delta*hz<10 && MathF.Abs(shot.Bank)<.31f, "Camera follows without reversing or inverting");
                if(i==0||i==frames)
                    check(path==Vector3.Zero && pose.Rotation==Quaternion.Identity && pose.BankMix==1 &&
                        shot.Pullback==0 && shot.Swing==0 && shot.Bank==0 && shot.Lift==0, "No exit residue");
                if(t is >.48f and <.64f)
                    check(Math.Abs(Vector3.Dot(Vector3.Transform(Vector3.UnitZ,Yaw(nextAngle)),
                        Vector3.Transform(Vector3.UnitZ,Yaw(yaw)))) < .32f, "Camera sees inverted seat in profile");
                previous=display;
                position=path;
                angle=nextAngle;
            }
        }
        Console.WriteLine($"Turnaround flip: {maxForward:F2} m out, {maxHeight:F2} m up, peak {maxSpeed:F2} rad/s across test speeds");
    }
}
