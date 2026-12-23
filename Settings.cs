using Dalamud.Configuration;

namespace AeroFlight;

[Serializable]
public sealed class Settings : FlightSettings, IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool English;
    public bool Pinned;
    // Existing top-level flight fields remain the shared default in old saves.
    public Dictionary<ushort, FlightSettings> MountPresets = new();
}

[Serializable]
public class FlightSettings
{
    public bool VirtualStick;
    public bool GamepadStick = true;
    public LookShoulder GamepadLook = LookShoulder.Left;
    // Local prototypes stored QuickTurn=true by default. Require an explicit
    // opt-in on the public build, while retaining duration and camera tuning.
    public bool ExperimentalQuickTurn;
    public bool TurnFlip = true;
    public bool TurnCameraEnabled = true;
    public float TurnSeconds = 1.35f;
    public bool EnhanceBank;
    public bool StickBankAssist = true;
    public bool AutoRoll = true;
    public float RollSeconds = 1.05f;
    public float RollInertia = .045f;
    public float RollEasePercent = 70;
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

    internal void RestoreDefaults() => CopyFrom(new FlightSettings());

    internal void CopyFrom(FlightSettings d)
    {
        VirtualStick = d.VirtualStick;
        GamepadStick = d.GamepadStick;
        GamepadLook = d.GamepadLook;
        EnhanceBank = d.EnhanceBank;
        Reverse = d.Reverse;
        ExperimentalQuickTurn = d.ExperimentalQuickTurn;
        TurnFlip = d.TurnFlip;
        TurnCameraEnabled = d.TurnCameraEnabled;
        TurnSeconds = d.TurnSeconds;
        StickBankAssist = d.StickBankAssist;
        AutoRoll = d.AutoRoll;
        RollSeconds = d.RollSeconds;
        RollInertia = d.RollInertia;
        RollEasePercent = d.RollEasePercent;
        BankReturnSeconds = d.BankReturnSeconds;
        ShowCenter = d.ShowCenter;
        (BankDegrees, BankResponse, Radius, Gain, DeadZone, Exponent) =
            (d.BankDegrees, d.BankResponse, d.Radius, d.Gain, d.DeadZone, d.Exponent);
        (YawRate, PitchRate, Ease, Opacity) = (d.YawRate, d.PitchRate, d.Ease, d.Opacity);
    }

    internal Tuning Tuning => new(Radius / 100, Gain, DeadZone / 100, Exponent, YawRate, PitchRate, Ease, Reverse);
    private static float Limit(float v, float min, float max, float fallback) =>
        float.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
    internal void Validate()
    {
        if (!Enum.IsDefined(GamepadLook)) GamepadLook = LookShoulder.Left;
        Radius = Limit(Radius, 6, 24, 13);
        TurnSeconds = Limit(TurnSeconds, .85f, 2, 1.35f);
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
        RollEasePercent = Limit(RollEasePercent, 0, 100, 70);
        BankReturnSeconds = Limit(BankReturnSeconds, 0, 1.6f, .68f);
        Opacity = Limit(Opacity, 25, 100, 80);
    }
}
