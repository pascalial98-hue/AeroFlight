using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using MountRow = Lumina.Excel.Sheets.Mount;
using SceneManager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager;

namespace AeroFlight;

public sealed unsafe partial class Plugin : IDalamudPlugin
{
    private readonly IDalamudPluginInterface pi;
    private readonly IFramework framework;
    private readonly ICommandManager commands;
    private readonly IGameInteropProvider interop;
    private readonly ISigScanner scanner;
    private readonly IObjectTable objects;
    private readonly IClientState client;
    private readonly ICondition conditions;
    private readonly IPluginLog log;
    private readonly IGameGui gui;
    internal IGamepadState Gamepad { get; }
    private readonly FlightBank bank = new(BankController.ClientTable());
    private RollRenderer? rollRenderer;
    private RollMotion roll;
    private BankReturn recovery;
    private bool rollUnavailable;
    private string? rollStatus;
    private StickInput? input;
    private bool opened, editing, mouseOnUi, disposed, failed;
    internal FlightUi Ui => FlightUi.ForInput(gui.GameUiHidden, editing, mouseOnUi, opened);
    private string? fault;
    private nint lastMount;
    private const string CommandName = "/afly";
    internal static readonly string DisplayVersion = typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "dev";
    private readonly FlightProfiles profiles;
    private readonly IDataManager data;
    private MountCatalog? catalog;
    internal FlightSettings Config => profiles.Active;

    public Plugin(IDalamudPluginInterface pi, IFramework framework, ICommandManager commands,
        IGameInteropProvider interop, IObjectTable objects, IClientState client, ICondition conditions,
        IPluginLog log, IGameGui gui, ISigScanner scanner, ITextureProvider textures, IDataManager data,
        IGamepadState gamepad)
    {
        this.pi = pi;
        this.framework = framework;
        this.commands = commands;
        this.interop = interop;
        this.scanner = scanner;
        this.objects = objects;
        this.client = client;
        this.conditions = conditions;
        this.log = log;
        this.gui = gui;
        Gamepad = gamepad;
        this.data = data;
        profiles = new(pi.GetPluginConfig() as Settings ?? new());
        try { mark = textures.GetFromManifestResource(typeof(Plugin).Assembly, "AeroFlight.mark.png"); }
        catch (Exception ex) { log.Warning(ex, "AeroFlight icon unavailable"); }
        if (!commands.AddHandler(CommandName, new CommandInfo(Command)
            { HelpMessage = "高级飞控设置 / Flight controls · stick, classic, off" }))
            throw new InvalidOperationException("命令 /afly 已被占用");
        pi.UiBuilder.Draw += Draw;
        pi.UiBuilder.OpenConfigUi += Open;
        pi.UiBuilder.OpenMainUi += Open;
        framework.Update += Tick;
        LinkTurn();
        log.Information("AeroFlight {Version} ready. Use /afly to configure.", DisplayVersion);
    }

    private void Open()
    {
        profiles.Follow();
        if (catalog == null)
        {
            try
            {
                var mounts = new MountCatalog();
                foreach (var row in data.GetExcelSheet<MountRow>())
                    if (row.RowId is > 0 and <= ushort.MaxValue)
                        mounts.Add((ushort)row.RowId, row.Singular.ExtractText());
                catalog = mounts;
            }
            catch (Exception ex) { log.Warning(ex, "Mount names unavailable. Use mount IDs instead."); }
        }
        opened = true;
        input?.Release();
    }

    private void Command(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "stick": SelectMode(true); break;
            case "classic": SelectMode(false); break;
            case "off": Config.EnhanceBank = Config.ExperimentalQuickTurn = false; SelectMode(false); break;
            default: Open(); break;
        }
    }

    private void SelectMode(bool stick)
    {
        StopTurn();
        Config.VirtualStick = stick;
        if (stick && !failed) input?.Resume();
        input?.Release();
        opened = false;
        Save();
    }

    private void Save()
    {
        Config.Validate();
        if (!profiles.EditingLive) profiles.Editor.Validate();
        pi.SavePluginConfig(profiles.Store);
    }

    private Character* Player() => objects.LocalPlayer is { } p ? (Character*)p.Address : null;
    private ushort CurrentMount()
    {
        if (!client.IsLoggedIn || conditions[ConditionFlag.BetweenAreas] || conditions[ConditionFlag.BetweenAreas51] ||
            !conditions[ConditionFlag.Mounted]) return 0;
        var player = Player();
        return player == null ? (ushort)0 : player->Mount.MountId;
    }
    private bool Excluded() => disposed || failed || !client.IsLoggedIn || client.IsGPosing ||
        conditions[ConditionFlag.BetweenAreas] || conditions[ConditionFlag.BetweenAreas51] ||
        conditions[ConditionFlag.WatchingCutscene] || conditions[ConditionFlag.WatchingCutscene78] ||
        conditions[ConditionFlag.OccupiedInCutSceneEvent] || conditions[ConditionFlag.InCombat] ||
        conditions[ConditionFlag.Unconscious] || conditions[ConditionFlag.OccupiedInQuestEvent];

    private PilotState State()
    {
        if (Excluded()) return default;
        var player = Player();
        if (player == null || player->Mount.MountObject == null || player->Mount.MountId == 0)
            return default;
        var manager = CameraManager.Instance();
        var camera = manager != null ? manager->Camera : null;
        var scene = SceneManager.Instance();
        var blocked = camera == null || camera->IsEventCameraAutoControl ||
            manager->GetActiveCamera() != camera || scene == null ||
            scene->CurrentCamera != &((CameraBase*)camera)->SceneCamera;
        return new(true, conditions[ConditionFlag.Mounted], conditions[ConditionFlag.InFlight],
            conditions[ConditionFlag.RidingPillion], conditions[ConditionFlag.Diving], blocked,
            blocked || camera->ZoomMode != CameraZoomMode.ThirdPerson);
    }

    internal bool WantsStick() => Config.VirtualStick && Ui.AllowsStick && State().CanSteer;

    private void Tick(IFramework _)
    {
        try
        {
            // Draw may stop entirely during Scroll Lock. Discard stale ImGui focus
            // so it cannot block the first input frame when the HUD comes back.
            if (gui.GameUiHidden) editing = mouseOnUi = false;
            // Track before the all-features-off fast path. A mount can have
            // its own controls even when the default profile is inactive.
            if (!disposed && !failed) profiles.Track(CurrentMount());
            if (disposed || failed || !Config.VirtualStick)
            {
                input?.Dispose();
                input = null;
            }
            if (failed || disposed || (!Config.VirtualStick && !Config.EnhanceBank && !Config.ExperimentalQuickTurn && !opened))
            {
                EndFlight();
                return;
            }
            var state = State();
            if (!state.FlyingSolo)
            {
                EndFlight();
                return;
            }
            var player = Player();
            if (player == null) { EndFlight(); return; }
            var mount = (nint)player->Mount.MountObject;
            if (mount != lastMount)
            {
                StopTurn();
                ResetChord();
                StopRoll();
                lastMount = mount;
                input?.Release();
            }
            input?.Watchdog();
            UpdateTurn(player, state.CanSteer);
            bank.Update(player, Config.EnhanceBank, Config, Environment.TickCount64,
                state.CanSteer ? input?.BankDemand ?? 0 : 0, (float)framework.UpdateDelta.TotalSeconds);
            UpdateRoll(state.CanSteer, (float)framework.UpdateDelta.TotalSeconds, player);
            if (bank.TakeReport(Environment.TickCount64) is { } report)
                log.Information("AeroFlight bank {Profile}", report);
            if (state.CanSteer && Config.VirtualStick && input == null)
                input = new StickInput(this, interop);
        }
        catch (Exception e)
        {
            InputFailure(e);
            EndFlight();
        }
    }

    private void EndFlight()
    {
        StopTurn();
        StopRoll();
        input?.Release();
        if (lastMount == 0) return;
        bank.Update(Player(), false, Config);
        lastMount = 0;
    }

    internal void InputFailure(Exception error)
    {
        if (failed) return;
        failed = true;
        fault = "飞控已暂停，请查看卫月日志并重新加载";
        log.Error(error, "AeroFlight stopped. Native controls restored.");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        pi.UiBuilder.Draw -= Draw;
        pi.UiBuilder.OpenConfigUi -= Open;
        pi.UiBuilder.OpenMainUi -= Open;
        framework.Update -= Tick;
        commands.RemoveHandler(CommandName);
        EndFlight();
        DisposeTurn();
        rollRenderer?.Dispose();
        rollRenderer = null;
        input?.Dispose();
        input = null;
    }
}
