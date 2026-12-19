using AeroFlight;

internal static class RollWeightChecks
{
    private const float Deg = MathF.PI / 180;
    private readonly record struct Probe(float Early, float Middle, float Late, float Settle);

    private static Probe Measure(Action<bool,string> check, int fps, float inertia, bool stick, int side,
        float ease, float bank=90, float rate=220, bool lag=false)
    {
        float dt = 1f/fps;
        float seconds = 360f/rate;
        var start = new BankSample(402,side*bank*Deg,side*1.72f,bank*Deg);
        var opposite = start with {Angle=-start.Angle, Request=-start.Request};
        var neutral = start with {Angle=0, Request=0};
        RollMotion move = default;
        for (int i=0; i<fps/2; i++) move.Advance(start,dt,true,seconds,stick?side:null,inertia);
        float early=0, middle=0, late=0, last=start.Angle, travel=0;
        bool testedBrake=false;
        for (int i=1; i<=fps*5; i++)
        {
            float native=opposite.Angle+(lag?2*start.Angle*MathF.Exp(-i*dt/.18f):0);
            var pose=move.Advance(opposite with {Angle=native},dt,true,seconds,stick?-side:null,inertia,.06f,ease);
            float angle=pose.Compose(native);
            float step=side*MathF.IEEERemainder(angle-last,MathF.Tau)/Deg;
            travel+=step;
            last=angle;
            float position=travel/(360-2*bank);
            // A delayed game bank can move the endpoint back toward the
            // rider once caught. Only permit that correction past the target.
            float target=360+Math.Min(0,side*native/Deg)-bank;
            if (!(MathF.Abs(step)<=rate*dt+.002f && (step>=-.002f || lag && travel-step>=target-.01f)))
                throw new Exception($"Step {step} at {i}/{fps} Hz, side={side}, stick={stick}, ease={ease}, rate={rate}, bank={bank}, inertia={inertia}, angle={angle}, active={move.Active}");
            if (i==1) check(move.Active && step>0,"First opposite sample starts the eased roll");
            float speed=side*move.AngularRate/Deg;
            if(position>=.15f && early==0) early=speed;
            if(position>=.50f && middle==0) middle=speed;
            if(position>=.85f && late==0) late=speed;
            if(!testedBrake && position>.43f)
            {
                testedBrake=true;
                foreach(bool release in new[]{true,false})
                {
                    var command=release?neutral:start;
                    float? lever=stick && !release ? side:null;
                    var a=move; var b=move;
                    for(int j=0;j<fps/5;j++)
                    {
                        var eased=a.Advance(command,dt,!release,seconds,lever,inertia,.06f,ease);
                        var basePose=b.Advance(command,dt,!release,seconds,lever,inertia,.06f,0);
                        check(eased==basePose && a.AngularRate==b.AngularRate,"Unchanged release and countersteering from same state");
                    }
                }
            }
            if(!move.Active)
            {
                check(testedBrake && MathF.Abs(travel-target)<4.01f,"Handoff near the actual opposite bank");
                return new(early,middle,late,i*dt);
            }
        }
        throw new Exception("Eased full roll failed to finish");
    }

    internal static void Run(Action<bool,string> check)
    {
        foreach (int fps in new[]{30,60,144,240})
        foreach (float limit in new[]{40,55,90})
        {
            var cfg=new FlightSettings { BankDegrees=limit, RollSeconds=360f/220, RollInertia=.09f };
            RollPreview preview=default;
            float last=limit*Deg;
            bool clockwise=false, otherWay=false;
            for (int i=0; i<fps*7; i++)
            {
                float now=preview.Advance(cfg,1f/fps);
                float delta=MathF.IEEERemainder(now-last,MathF.Tau);
                check(MathF.Abs(delta) <= 220*Deg/fps+.0001f,"Hover animation respects rate across cycles");
                if (MathF.Cos(now)<-.9f)
                {
                    clockwise |= delta>0;
                    otherWay |= delta<0;
                }
                last=now;
            }
            check(clockwise && otherWay, "Hover preview repeats both directions");
        }
        foreach (float ease in new[] {0,40,70,100})
        {
            var p = Measure(check,240,.09f,true,1,ease);
            Console.WriteLine($"Weight {ease:F0}%: at 15/50/85% of arc {p.Early:F1}/{p.Middle:F1}/{p.Late:F1} deg/s, handoff {p.Settle:F3}s");
        }
        foreach(int fps in new[]{30,60,144,240})
        foreach(int side in new[]{-1,1})
        foreach(bool stick in new[]{true,false})
        {
            var p=Measure(check,fps,.09f,stick,side,70);
            check(p.Early<p.Middle*.81f && p.Late<p.Middle*.81f && p.Middle>180,
                "Slower at both ends and faster through the middle");
            var held = new BankSample(402,side*MathF.PI/2,side*1.72f,MathF.PI/2);
            var far = held with { Angle=-held.Angle, Request=-held.Request };
            RollMotion full=default;
            float dt=1f/fps;
            for(int i=0;i<fps/3;i++) full.Advance(held,dt,true,1.05f,stick?side:null,.09f,.06f,70);
            for(int i=0;i<fps/4;i++) full.Advance(far,dt,true,1.05f,stick?-side:null,.09f,.06f,70);
            var half=full;
            for(int i=0;i<fps/5;i++)
            {
                full.Advance(far,dt,true,1.05f,stick?-side:null,.09f,.06f,70);
                half.Advance(far with {Request=far.Request*.5f},dt,true,1.05f,stick?-side*.5f:null,.09f,.06f,70);
            }
            check(full.Active && half.Active && Math.Abs(half.AngularRate)<.75f*Math.Abs(full.AngularRate),
                "Reducing input midway still controls roll speed");
            foreach(float inertia in new[]{.02f,.045f,.09f})
            foreach(float rate in new[]{200,600})
            foreach(float bank in new[]{40,90})
            foreach(float ease in new[]{70,100})
                Measure(check,fps,inertia,stick,side,ease,bank,rate,true);
        }
    }
}
