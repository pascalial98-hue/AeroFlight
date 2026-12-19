using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;

namespace AeroFlight;

// Temporary result of the client's flight input reader. The movement controller
// consumes this on its stack. No actor position, movement state or speed fields.
[StructLayout(LayoutKind.Explicit, Size = 0x18)]
internal struct FlightAxes
{
    [FieldOffset(0)] internal float Forward;
    [FieldOffset(4)] internal float Left;
    [FieldOffset(8)] internal float Elevation;
    [FieldOffset(12)] internal float Turn;
    [FieldOffset(16)] internal float Extra;
    [FieldOffset(20)] internal byte Mode;
    [FieldOffset(21)] internal byte KeepFacing;

    // Equivalent to centering the native movement keys for this one sample.
    // Preserve movement mode and autorun state. Never generate forward input.
    internal bool Neutralize()
    {
        if (Mode > 1 || KeepFacing > 1 ||
            !float.IsFinite(Forward + Left + Elevation + Turn + Extra)) return false;
        Forward = Left = Elevation = Turn = Extra = 0;
        return true;
    }
}

internal static class FlightBinding
{
    internal const int Rva = 0x1831D20;
    internal static ReadOnlySpan<byte> Entry =>
        [0x48,0x8b,0xc4,0x53,0x57,0x48,0x81,0xec,0xa8,0,0,0,0x0f,0x29,0x70,0xc8,
         0x48,0x8b,0xfa,0x44,0x0f,0x29,0x40,0xa8,0x0f,0x57,0xf6,0x48,0x89,0x68,0x08,0x45];

    internal static bool Matches(string path, ReadOnlySpan<byte> live)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var image = new PEReader(stream);
        bool At(int rva, ReadOnlySpan<byte> bytes) =>
            image.GetSectionData(rva).GetContent(0, bytes.Length).AsSpan().SequenceEqual(bytes);
        return MatchesEntry(Entry, image.GetSectionData(Rva).GetContent(0, Entry.Length).AsSpan(), live, 12)
            && At(0x18304fa, [0x48,0x8d,0x54,0x24,0x70,0x48,0x8b,0xce,0xe8,0x19,0x18,0,0])
            && At(0x18321d3, [0xf3,0x0f,0x11,0x7f,4,0xf3,0x44,0x0f,0x11,0x5f,8])
            && At(0x1830eb6, [0x41,0x0f,0x2f,0xf8,0xf3,0x0f,0x10,0x7c,0x24,0x78,0x76,4,0x41,0x0f,0x57,0xfc]);
    }

    internal static bool MatchesEntry(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> original, ReadOnlySpan<byte> live,
        int prefix)
    {
        if (expected.Length < 16 || !original.SequenceEqual(expected) || live.Length != expected.Length) return false;
        if (live.SequenceEqual(expected)) return true;
        // Only the observed shared entry for each method is accepted. The address is
        // owned by Dalamud. Do not resolve it, patch it or restore any bytes.
        return prefix is 12 or 13 && live[0] == 0xff && live[1] == 0x24 && live[2] == 0x25 &&
            live[3..7].ContainsAnyExcept((byte)0) && !live[7..prefix].ContainsAnyExcept((byte)0x90) &&
            live[prefix..].SequenceEqual(expected[prefix..]);
    }
}

// A short, renewable pause for the local character only. If no valid flight
// sample arrives, the camera and facing are not allowed to start moving.
internal sealed unsafe class TurnBrake : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ReadFlight(nint source, FlightAxes* result);
    private readonly Hook<ReadFlight> hook;
    private nint owner;
    private long until, acknowledged;

    internal TurnBrake(IGameInteropProvider interop, ISigScanner scanner)
    {
        var address = scanner.Module.BaseAddress + FlightBinding.Rva;
        if (BankController.ClientTable() == 0 || FlightBinding.Rva < scanner.TextSectionOffset ||
            FlightBinding.Rva + FlightBinding.Entry.Length > scanner.TextSectionOffset + scanner.TextSectionSize ||
            !FlightBinding.Matches(scanner.Module.FileName, new ReadOnlySpan<byte>((void*)address, FlightBinding.Entry.Length)))
            throw new InvalidOperationException("Flight input is unavailable for this client.");
        hook = interop.HookFromAddress<ReadFlight>(address, Read);
        try { hook.Enable(); }
        catch { hook.Dispose(); throw; }
    }

    internal const int Lease = 150;
    internal void Pause(nint controller, long now)
    {
        if (owner != controller) acknowledged = 0;
        owner = controller;
        until = now + Lease;
    }

    internal bool Ready(long now) => owner != 0 && acknowledged != 0 && now - acknowledged is >= 0 and <= Lease;

    internal static bool Apply(nint requested, nint actual, long deadline, long now, ref FlightAxes axes) =>
        requested != 0 && requested == actual && now <= deadline && axes.Neutralize();

    private void Read(nint source, FlightAxes* result)
    {
        hook.Original(source, result);
        if (owner == 0 || result == null || source == 0) return;
        long now = Environment.TickCount64;
        if (Apply(owner, *(nint*)(source + 0x30), until, now, ref *result)) acknowledged = now;
    }

    internal void Stop()
    {
        owner = 0;
        until = acknowledged = 0;
    }

    public void Dispose()
    {
        Stop();
        hook.Dispose();
    }
}
