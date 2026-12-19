namespace AeroFlight;

// Only Store is serialized. Zero selects the shared defaults. Selection in
// the editor can be independent of the settings used by the pilot.
internal sealed class FlightProfiles
{
    internal Settings Store { get; }
    internal ushort Mounted { get; private set; }
    internal FlightSettings Active { get; private set; }
    internal ushort ActiveId => ReferenceEquals(Active, Store) ? (ushort)0 : Mounted;
    private ushort? editing;
    internal ushort EditingId => editing ?? ActiveId;
    internal FlightSettings Editor => editing is ushort id ? Resolve(id) : Active;
    internal bool EditingLive => EditingId == ActiveId;

    internal FlightProfiles(Settings store)
    {
        Store = store;
        Active = store;
        store.Validate();
        store.MountPresets ??= new();
        foreach (var (id, preset) in store.MountPresets.ToArray())
        {
            if (id == 0 || preset == null || preset is Settings)
                store.MountPresets.Remove(id);
            else preset.Validate();
        }
    }

    private FlightSettings Resolve(ushort id) =>
        id != 0 && Store.MountPresets.TryGetValue(id, out var value) ? value : Store;

    internal void Track(ushort id)
    {
        if (Mounted == id) return;
        Mounted = id;
        Active = Resolve(id);
        if (editing == ActiveId) Follow();
    }

    internal void Follow() => editing = null;

    internal bool Edit(ushort id)
    {
        if (id != 0 && !Store.MountPresets.ContainsKey(id)) return false;
        editing = id == ActiveId ? null : id;
        return true;
    }

    internal bool Create(ushort id)
    {
        if (id == 0 || Store.MountPresets.ContainsKey(id)) return false;
        var copy = new FlightSettings();
        copy.CopyFrom(Store);
        Store.MountPresets.Add(id, copy);
        if (Mounted == id) Active = copy;
        return Edit(id);
    }

    internal bool Remove(ushort id)
    {
        if (id == 0 || !Store.MountPresets.Remove(id)) return false;
        if (Mounted == id) Active = Store;
        if (editing == id || editing == ActiveId) Follow();
        return true;
    }
}
