using System.Text.Json;

namespace Darwinbots.Desktop.Core;

public sealed record ComputeAdapter(string Name, string Api, string DeviceType);

public sealed record EngineCapabilities(
    int Version,
    string ActiveBackend,
    bool GpuAvailable,
    string? FallbackReason)
{
    public ComputeAdapter? Adapter { get; init; }

    public static EngineCapabilities FromJson(ReadOnlyMemory<byte> payload)
    {
        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;
        var capabilities = new EngineCapabilities(
            root.GetProperty("version").GetInt32(),
            root.GetProperty("active").GetString() ?? "Unknown",
            root.GetProperty("gpu_available").GetBoolean(),
            ReadString(root, "fallback_reason"));
        if (!root.TryGetProperty("adapter", out var adapter) || adapter.ValueKind != JsonValueKind.Object)
            return capabilities; // Original version-1 libraries did not expose an adapter.

        var name = ReadString(adapter, "name");
        var api = ReadString(adapter, "api");
        var deviceType = ReadString(adapter, "device_type");
        return !string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(api) && !string.IsNullOrWhiteSpace(deviceType)
            ? capabilities with { Adapter = new(name, api, deviceType) }
            : capabilities;
    }

    private static string? ReadString(JsonElement parent, string key) =>
        parent.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
