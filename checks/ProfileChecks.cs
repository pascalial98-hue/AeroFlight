using AeroFlight;
using Newtonsoft.Json;

internal static class ProfileChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var prototype = Environment.GetEnvironmentVariable("AF_TEST_BUILD_CONFIG") is { } prototypePath ?
            File.ReadAllText(prototypePath) :
            """{"QuickTurn":true,"TurnSeconds":1.7,"MountPresets":{"42":{"QuickTurn":true,"TurnSeconds":1.1,"TurnCameraEnabled":false}}}""";
        var upgraded = new FlightProfiles(JsonConvert.DeserializeObject<Settings>(prototype)!);
        check(!upgraded.Active.ExperimentalQuickTurn,"Local prototype defaults never opt the player into A+D");
        foreach (var (id,preset) in upgraded.Store.MountPresets)
        {
            upgraded.Track(id);
            check(!upgraded.Active.ExperimentalQuickTurn && upgraded.Active==preset, "Each old mount requires opt-in");
        }
        if (upgraded.Store.MountPresets.Count>0)
        {
            var id = upgraded.Mounted;
            upgraded.Editor.ExperimentalQuickTurn=true;
            var saved = new FlightProfiles(JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(upgraded.Store))!);
            check(!saved.Active.ExperimentalQuickTurn, "Enabling a mount keeps default A+D off");
            saved.Track(id);
            check(saved.Active.ExperimentalQuickTurn && saved.Active.TurnSeconds==upgraded.Active.TurnSeconds &&
                  saved.Active.TurnCameraEnabled==upgraded.Active.TurnCameraEnabled,"Preserve explicit opt-in and turn tuning");
        }
        if (Environment.GetEnvironmentVariable("AF_PRE_EASING_CONFIG") is { } file)
        {
            var existing = new FlightProfiles(JsonConvert.DeserializeObject<Settings>(File.ReadAllText(file))!);
            check(existing.Active.RollEasePercent==70,"Existing default receives the new curve");
            foreach (var id in existing.Store.MountPresets.Keys)
            {
                existing.Track(id);
                check(existing.ActiveId==id && existing.Active.RollEasePercent==70,"Legacy per-mount easing default");
                existing.Editor.RollEasePercent=32;
                check(existing.Store.RollEasePercent==70,"Mounted easing edit stays local");
            }
            Console.WriteLine($"Presets: loaded old settings plus {existing.Store.MountPresets.Count} live mount overrides");
        }
        var legacy = Environment.GetEnvironmentVariable("AF_OLD_SETTINGS") is { } path ?
            File.ReadAllText(path) : """{"VirtualStick":true,"RollSeconds":1.3,"Pinned":true,"TurnSeconds":1.7,"Gain":0.7}""";
        var store = JsonConvert.DeserializeObject<Settings>(legacy)!;
        var before = JsonConvert.SerializeObject(store);
        var profiles = new FlightProfiles(store);
        profiles.Track(161);
        check(profiles.Active == store && profiles.ActiveId == 0 && profiles.Mounted==161 &&
            profiles.EditingLive && store.MountPresets.Count==0 && JsonConvert.SerializeObject(store)==before,
            "Legacy settings become the default unchanged");
        check(!profiles.Create(0) && !profiles.Edit(77) && !profiles.Remove(0), "Protect default and unknown IDs");
        check(profiles.Create(161) && profiles.ActiveId==161 && profiles.Editor==profiles.Active &&
            profiles.Active!=store, "Creating for the current mount takes effect immediately");
        var current=profiles.Active;
        current.BankDegrees=42;
        current.RollEasePercent=33;
        current.TurnSeconds=1.12f;
        check(!profiles.Create(161) && profiles.Active==current && profiles.Active.BankDegrees==42,
            "Duplicate creation never overwrites tuning");
        check(profiles.Create(42) && !profiles.EditingLive && profiles.Active==current &&
            profiles.EditingId==42 && profiles.Editor.TurnSeconds==store.TurnSeconds,
            "Other mount starts from the shared default and does not replace live controls");
        profiles.Editor.BankDegrees=77;
        profiles.Editor.VirtualStick=!current.VirtualStick;
        var other=profiles.Editor;
        profiles.Track(999);
        check(profiles.Active==store && profiles.Editor==other && current.BankDegrees==42, "Unknown mount falls back");
        profiles.Track(42);
        check(profiles.Active==other && profiles.EditingLive && profiles.Active.BankDegrees==77, "Automatic match");
        profiles.Track(0);
        check(profiles.Active==store && profiles.Editor==store, "Dismount restores default");
        profiles.Track(161);
        check(profiles.Active==current && profiles.Editor==current, "Remount restores profile");
        check(profiles.Edit(0) && !profiles.EditingLive && profiles.Editor==store, "Edit default independently");
        profiles.Editor.BankDegrees=60;
        check(current.BankDegrees==42 && other.BankDegrees==77, "Changing the default preserves both overrides");
        profiles.Follow();

        var options=new JsonSerializerSettings {TypeNameHandling=TypeNameHandling.All};
        string json=JsonConvert.SerializeObject(store,options);
        var reloaded=new FlightProfiles(JsonConvert.DeserializeObject<Settings>(json,options)!);
        check(reloaded.ActiveId==0 && reloaded.Mounted==0 && reloaded.EditingId==0 &&
            reloaded.Store.English==store.English && reloaded.Store.Pinned==store.Pinned,
            "UI preferences persist globally, mount selection is runtime only");
        reloaded.Track(161);
        check(reloaded.Active.TurnSeconds==1.12f && reloaded.Active.BankDegrees==42 && reloaded.Active.RollEasePercent==33,
            "Re-open settings with mount preset selected");
        check(reloaded.Remove(161) && reloaded.Active==reloaded.Store && reloaded.Active.BankDegrees==60,
            "Deleting an active preset immediately falls back");
        check(reloaded.Edit(42) && reloaded.Remove(42) && reloaded.EditingLive && reloaded.Store.MountPresets.Count==0,
            "Deleting the offline edit target leaves no stale editor");

        var bad = new Settings { MountPresets = new() { [0]=new(), [13]=null!,
            [401]=new() { Radius=-1, Gain=float.NaN, BankDegrees=121, EnhanceBank=true } } };
        var safe = new FlightProfiles(bad);
        safe.Track(401);
        check(bad.MountPresets.Count==1 && safe.Active.Radius==6 && safe.Active.Gain==1 &&
            safe.Active.BankDegrees==90 && safe.Active.EnhanceBank && !bad.EnhanceBank, "Validate each loaded preset");
        var defaults=new Settings { Pinned=true, English=true };
        var fields=typeof(FlightSettings).GetFields();
        var map=new FlightProfiles(defaults);
        check(!map.Active.ExperimentalQuickTurn && !map.Active.VirtualStick && !map.Active.EnhanceBank,"Inactive default");
        map.Create(502);
        check(!map.Editor.ExperimentalQuickTurn,"New mount inherits inactive default");
        map.Editor.ExperimentalQuickTurn=true;
        map.Track(502);
        check(map.Active.ExperimentalQuickTurn, "Active mount overrides an inactive default");
        foreach (var f in fields)
            f.SetValue(defaults, f.FieldType==typeof(bool) ? !(bool)f.GetValue(defaults)! :
                f.FieldType==typeof(LookShoulder) ? LookShoulder.Right : 123f);
        map.Create(503);
        foreach(var field in fields)
            check(Equals(field.GetValue(defaults),field.GetValue(map.Editor)), "Copy tuning field "+field.Name);
        map.Editor.RestoreDefaults();
        check(defaults.English && defaults.Pinned && defaults.MountPresets.Count==2 &&
            map.Active.ExperimentalQuickTurn && !map.Editor.ExperimentalQuickTurn && map.Editor.Gain==1 && defaults.Gain==123, "Factory reset is scoped to one preset");

        var catalog=new MountCatalog();
        catalog.Add(42,"Flying mount");catalog.Add(104,"Flying mount");catalog.Add(205,"陆行鸟");
        check(catalog.Search("fLY").SequenceEqual(new ushort[]{42,104}) &&
            catalog.Search("行鸟").Single()==205 && catalog.Search(" #42 ").Single()==42 &&
            catalog.Search("500").Single()==500 && !catalog.Search("0").Any() &&
            !catalog.Search("65536").Any(), "Name matches, duplicate names, and exact ID fallback");
        Console.WriteLine($"Presets: legacy load, JSON round trip, {fields.Length} tuning fields, live/offline edits, switch and fallback");
    }
}
