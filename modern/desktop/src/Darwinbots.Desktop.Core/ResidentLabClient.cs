using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Darwinbots.Desktop.Core;

public sealed record ResidentLabCell(uint Slot, uint Generation, uint Genome, float[] Position,
    float Radius, float NativeHeading, int Energy, int Chloroplasts, int SoilOrBodyStock,
    uint LineageMutations = 0);
public sealed record ResidentLabPacket(uint Phase, uint Owner, uint Generation, float[] Position, float[] Velocity);
public sealed record ResidentLabFrame(uint Tick, uint Fault, float[] WorldSize, ResidentLabCell[] Cells,
    uint Capacity = 0, uint Births = 0, uint Deaths = 0, uint Mutations = 0, bool MutableDna = false);
public sealed record ResidentLabAdapter(string Name, string Backend, string DeviceType);
public sealed record ResidentLabIo(ulong SubmittedTickRequests, ulong SimulationSubmissions,
    ulong CheckpointSubmissions, ulong Maps, ulong FrameReads, ulong DownloadedBytes, ulong SetupUploadBytes, ulong Waits);
public sealed record ResidentLabPresentation(ResidentLabFrame Frame, ResidentLabPacket[] Packets,
    uint LivePackets, ResidentLabAdapter Adapter, ResidentLabIo Io);

public enum ResidentLabProfile : uint
{
    Standard = 0,
    PlantPhysicsTrial = 1,
    TurboPond = 2,
}

/// <summary>Separate GPU-only simulation. No ordinary engine or save routing.</summary>
public sealed class ResidentLabClient : IDisposable
{
    public const string Extension = ".dbres";
    public const int MaximumCheckpointBytes = 64 * 1024 * 1024;
    private static readonly JsonSerializerOptions Wire = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private readonly Handle _handle;
    private readonly object _gate = new();
    private ResidentLabClient(nint handle) => _handle = new Handle(handle);

    public static ResidentLabClient Create(uint seed)
    {
        Check(Native.Create(seed, out var handle));
        return FromHandle(handle);
    }

    public static unsafe ResidentLabClient Restore(byte[] checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        if (checkpoint.Length is 0 or > MaximumCheckpointBytes)
            throw new IOException("This Lab save has an unsupported size.");
        fixed (byte* data = checkpoint)
        {
            Check(Native.Restore(data, (nuint)checkpoint.Length, out var handle));
            return FromHandle(handle);
        }
    }

    public static ResidentLabClient Create(uint seed, ResidentLabProfile profile)
    {
        if (profile == ResidentLabProfile.Standard) return Create(seed);
        ValidateTrial(profile);
        Check(Native.CreateWithProfile(seed, (uint)profile, out var handle));
        return FromHandle(handle);
    }

    public static unsafe ResidentLabClient Restore(byte[] checkpoint, ResidentLabProfile profile)
    {
        if (profile == ResidentLabProfile.Standard) return Restore(checkpoint);
        ValidateTrial(profile);
        ArgumentNullException.ThrowIfNull(checkpoint);
        if (checkpoint.Length is 0 or > MaximumCheckpointBytes)
            throw new IOException("This Lab save has an unsupported size.");
        fixed (byte* data = checkpoint)
        {
            Check(Native.RestoreWithProfile(data, (nuint)checkpoint.Length, (uint)profile, out var handle));
            return FromHandle(handle);
        }
    }

    public static ResidentLabClient CreateTurbo(uint seed, uint capacity, uint initialPlants, uint initialAnimals, uint mutationPerMillion)
    {
        Check(Native.CreateTurbo(seed, capacity, initialPlants, initialAnimals, mutationPerMillion, out var handle));
        return FromHandle(handle);
    }

    private static void ValidateTrial(ResidentLabProfile profile)
    {
        if (profile is not (ResidentLabProfile.PlantPhysicsTrial or ResidentLabProfile.TurboPond))
            throw new ArgumentOutOfRangeException(nameof(profile));
    }

    private static ResidentLabClient FromHandle(nint handle) => handle != 0
        ? new ResidentLabClient(handle)
        : throw new InvalidOperationException("Resident Lab returned no world.");

    public void Advance(uint ticks)
    {
        lock (_gate) Check(Native.Advance(_handle, ticks));
    }

    public ResidentLabPresentation Present()
    {
        lock (_gate)
        {
            var status = Native.Frame(_handle, out var bytes);
            var frame = JsonSerializer.Deserialize<ResidentLabPresentation>(ReadBuffer(status, ref bytes), Wire)
                ?? throw new InvalidDataException("The Lab returned no frame.");
            if (frame.Frame is null || !Pair(frame.Frame.WorldSize) || frame.Frame.WorldSize.Any(v => v <= 0)
                || frame.Frame.Cells is null || frame.Packets is null || frame.Adapter is null || frame.Io is null
                || frame.Frame.Cells.Any(c => !Pair(c.Position) || !float.IsFinite(c.Radius) || c.Radius <= 0
                    || !float.IsFinite(c.NativeHeading) || c.Genome > 1)
                || frame.Packets.Any(p => !Pair(p.Position) || !Pair(p.Velocity) || p.Phase is not (1 or 2)))
                throw new InvalidDataException("The Lab returned an incomplete display frame.");
            return frame;
        }
    }

    private static bool Pair(float[]? pair) => pair is { Length: 2 } && pair.All(float.IsFinite);

    public byte[] Checkpoint()
    {
        lock (_gate)
        {
            var status = Native.Checkpoint(_handle, out var bytes);
            return ReadBuffer(status, ref bytes);
        }
    }

    public string ReadSlotDna(uint slot)
    {
        lock (_gate)
        {
            var status = Native.SlotDna(_handle, slot, out var bytes);
            return System.Text.Encoding.UTF8.GetString(ReadBuffer(status, ref bytes));
        }
    }

    public void Dispose() { lock (_gate) _handle.Dispose(); }

    public static byte[] ReadLocalCheckpoint(string path)
    {
        ValidatePath(path);
        using var stream = File.OpenRead(path);
        if (stream.Length is <= 0 or > MaximumCheckpointBytes)
            throw new IOException("This Lab save has an unsupported size.");
        var data = new byte[checked((int)stream.Length)];
        stream.ReadExactly(data);
        if (stream.ReadByte() != -1) throw new IOException("The Lab save changed during reading.");
        return data;
    }

    /// <summary>Publish only a new filename. A failed write never displaces an existing save.</summary>
    public static void SaveNewLocalCheckpoint(string path, byte[] data) =>
        SaveLocalCheckpoint(path, data, overwrite: false);

    public static void SaveLocalCheckpoint(string path, byte[] data, bool overwrite)
    {
        ValidatePath(path);
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length is 0 or > MaximumCheckpointBytes)
            throw new IOException("This Lab save has an unsupported size.");
        path = Path.GetFullPath(path);
        if (!overwrite && File.Exists(path)) throw new IOException("Choose a new name. Existing Lab saves are kept.");
        var stage = Path.Combine(Path.GetDirectoryName(path)!, $".darwinbots-lab-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(data);
                stream.Flush(flushToDisk: true);
            }
            File.Move(stage, path, overwrite: overwrite);
        }
        finally
        {
            try { File.Delete(stage); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void ValidatePath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a local .dbres Lab save.");
    }

    private static byte[] ReadBuffer(int status, ref Buffer buffer)
    {
        try
        {
            Check(status);
            return Copy(buffer);
        }
        finally { Native.Free(ref buffer); }
    }

    private static byte[] Copy(Buffer buffer)
    {
        if (buffer.Data == 0 || buffer.Length is 0 or > MaximumCheckpointBytes)
            throw new InvalidDataException("The Lab returned an unsupported buffer.");
        var result = new byte[(int)buffer.Length];
        Marshal.Copy(buffer.Data, result, 0, result.Length);
        return result;
    }

    private static void Check(int status)
    {
        if (status == 0) return;
        var message = $"Resident Lab could not complete that operation (code {status}).";
        if (Native.LastError(out var error) == 0)
        {
            try
            {
                using var doc = JsonDocument.Parse(Copy(error));
                if (doc.RootElement.TryGetProperty("message", out var detail) && detail.GetString() is { Length: > 0 } text)
                    message = text;
            }
            catch (JsonException) { }
            catch (InvalidDataException) { }
            finally { Native.Free(ref error); }
        }
        throw new InvalidOperationException(message);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Buffer { public nint Data; public nuint Length; private nuint _capacity; }
    private sealed class Handle : SafeHandleZeroOrMinusOneIsInvalid
    {
        internal Handle(nint pointer) : base(true) => SetHandle(pointer);
        protected override bool ReleaseHandle() => Native.Destroy(handle) == 0;
    }

    private static class Native
    {
        private const string Name = "darwinbots_engine";
        [DllImport(Name, EntryPoint = "db_resident_lab_create", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int Create(uint seed, out nint handle);
        [DllImport(Name, EntryPoint = "db_resident_lab_restore", CallingConvention = CallingConvention.Cdecl)]
        internal static extern unsafe int Restore(byte* data, nuint length, out nint handle);
        [DllImport(Name, EntryPoint = "db_resident_lab_create_with_profile", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int CreateWithProfile(uint seed, uint profile, out nint handle);
        [DllImport(Name, EntryPoint = "db_resident_lab_create_turbo", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int CreateTurbo(uint seed, uint capacity, uint initialPlants, uint initialAnimals, uint mutationPerMillion, out nint handle);
        [DllImport(Name, EntryPoint = "db_resident_lab_restore_with_profile", CallingConvention = CallingConvention.Cdecl)]
        internal static extern unsafe int RestoreWithProfile(byte* data, nuint length, uint profile, out nint handle);
        [DllImport(Name, EntryPoint = "db_resident_lab_destroy", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int Destroy(nint handle);
        [DllImport(Name, EntryPoint = "db_resident_lab_advance", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int Advance(Handle handle, uint ticks);
        [DllImport(Name, EntryPoint = "db_resident_lab_frame", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int Frame(Handle handle, out Buffer buffer);
        [DllImport(Name, EntryPoint = "db_resident_lab_checkpoint", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int Checkpoint(Handle handle, out Buffer buffer);
        [DllImport(Name, EntryPoint = "db_resident_lab_slot_dna", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int SlotDna(Handle handle, uint slot, out Buffer buffer);
        [DllImport(Name, EntryPoint = "db_last_error_json", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int LastError(out Buffer buffer);
        [DllImport(Name, EntryPoint = "db_buffer_free", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int Free(ref Buffer buffer);
    }
}
