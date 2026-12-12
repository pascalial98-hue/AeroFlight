using Dalamud.Configuration;

namespace AeroFlight;

[Serializable]
public sealed class Settings : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool English;
    public bool Pinned;
    public bool VirtualStick;
    public bool EnhanceBank;
    public bool StickBankAssist = true;
    public bool AutoRoll = true;
    public float RollSeconds = 1.05f;
    public float RollInertia = .045f;
    public float BankReturnSeconds = .68f;
    public float BankDegrees = 55;
    public float BankResponse = 1;
    public float Radius = 13;
    public float Gain = 1;
    public float DeadZone = 6;
    public float Exponent = 1.65f;
    public float YawRate = 700;
    public float PitchRate = 460;
    public float Ease = 0.09f;
    public bool Reverse;
    public bool ShowCenter = true;
    public float Opacity = 80;

    internal void RestoreDefaults()
    {
        var d = new Settings();
        VirtualStick = EnhanceBank = Reverse = false;
        StickBankAssist = d.StickBankAssist;
        AutoRoll = d.AutoRoll;
        RollSeconds = d.RollSeconds;
        RollInertia = d.RollInertia;
        BankReturnSeconds = d.BankReturnSeconds;
        ShowCenter = true;
        (BankDegrees, BankResponse, Radius, Gain, DeadZone, Exponent) =
            (d.BankDegrees, d.BankResponse, d.Radius, d.Gain, d.DeadZone, d.Exponent);
        (YawRate, PitchRate, Ease, Opacity) = (d.YawRate, d.PitchRate, d.Ease, d.Opacity);
    }

    internal Tuning Tuning => new(Radius / 100, Gain, DeadZone / 100, Exponent, YawRate, PitchRate, Ease, Reverse);
    private static float Limit(float v, float min, float max, float fallback) =>
        float.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
    internal void Validate()
    {
        Radius = Limit(Radius, 6, 24, 13);
        Gain = Limit(Gain, 0.3f, 3, 1);
        DeadZone = Limit(DeadZone, 2, 25, 6);
        Exponent = Limit(Exponent, 1, 3, 1.65f);
        YawRate = Limit(YawRate, 100, 1800, 700);
        PitchRate = Limit(PitchRate, 100, 1500, 460);
        Ease = Limit(Ease, 0, 0.4f, 0.09f);
        BankDegrees = Limit(BankDegrees, 5, 90, 55);
        BankResponse = Limit(BankResponse, 0.5f, 2, 1);
        RollSeconds = Limit(RollSeconds, .6f, 1.8f, 1.05f);
        RollInertia = Limit(RollInertia, .02f, .09f, .045f);
        BankReturnSeconds = Limit(BankReturnSeconds, 0, 1.6f, .68f);
        Opacity = Limit(Opacity, 25, 100, 80);
    }
}
