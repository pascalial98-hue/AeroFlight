namespace AeroFlight;

// Names are display-only. IDs survive client language changes and duplicate names.
internal sealed class MountCatalog
{
    internal static readonly MountCatalog Empty = new();
    private readonly SortedDictionary<ushort,string> names = new();

    internal void Add(ushort id, string name)
    {
        if (id != 0 && !string.IsNullOrWhiteSpace(name)) names[id] = name.Trim();
    }

    internal string Label(ushort id) =>
        names.TryGetValue(id, out var name) ? $"{name}  #{id}" : $"#{id}";

    internal IEnumerable<ushort> Search(string filter)
    {
        filter = filter.Trim().TrimStart('#');
        // Accept exact IDs even when the client's sheet lacks the name.
        if (ushort.TryParse(filter, out var exact) && exact != 0)
        {
            yield return exact;
            yield break;
        }
        foreach (var (id, name) in names)
            if (name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                yield return id;
    }
}
