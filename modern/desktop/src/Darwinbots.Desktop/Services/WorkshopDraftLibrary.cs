using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Services;

internal sealed record WorkshopFounderRecipe(string Name, FounderStyle Style, int Thrust, int StartingEnergy, int SplitThreshold,
    int OffspringSharePercent = BotWorkshop.DefaultOffspringSharePercent, WorkshopGeneRackRecipe? SnapInGenes = null,
    string? CustomRawRpn = null)
{
    public SpeciesImport Build()
    {
        var draft = BotWorkshop.Build(Name, Style, Thrust, StartingEnergy, SplitThreshold, OffspringSharePercent, SnapInGenes);
        return CustomRawRpn is not null ? draft with { Dna = CustomRawRpn } : draft;
    }
}

internal sealed record WorkshopDraftList(IReadOnlyList<WorkshopFounderRecipe> Recipes, int Unreadable);

/// <summary>Profile-only starting recipes. No current world, settings, autosave or DNA file is touched.</summary>
internal sealed class WorkshopDraftLibrary(string directory)
{
    private const string Kind = "darwinbots.workshop-draft";
    private const int LegacyVersion = 1;
    private const int OffspringShareVersion = 2;
    private const int RackVersion = 3;
    private const int RawRpnVersion = 4;
    private const int MaxBytes = 1024;
    private const int MaxRawRpnBytes = 65_536;
    private const string Suffix = ".workshop-draft.json";
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 4,
    };

    public async Task<bool> SaveNewAsync(WorkshopFounderRecipe recipe)
    {
        var validated = Check(recipe);
        var key = Key(validated.Name);
        var path = Path.Combine(directory, key + Suffix);
        // Keep version 1-3 and their bytes when CustomRawRpn is absent.
        var customShare = validated.OffspringSharePercent != BotWorkshop.DefaultOffspringSharePercent;
        var rack = validated.SnapInGenes is { IsEmpty: false } configured ? configured : null;
        var customRaw = validated.CustomRawRpn;
        var version = customRaw is not null ? RawRpnVersion : rack is not null ? RackVersion : customShare ? OffspringShareVersion : LegacyVersion;
        var draft = new DraftFile(Kind, version,
            validated.Name, StyleName(validated.Style), validated.Thrust, validated.StartingEnergy,
            validated.SplitThreshold, ProgramFingerprint(validated),
            version != LegacyVersion ? JsonSerializer.SerializeToElement(validated.OffspringSharePercent) : default,
            rack is not null ? JsonSerializer.SerializeToElement(rack, Json) : default,
            customRaw is not null ? JsonSerializer.SerializeToElement(customRaw) : default);
        var contents = JsonSerializer.SerializeToUtf8Bytes(draft, Json);
        var limit = version == RawRpnVersion ? MaxRawRpnBytes : MaxBytes;
        if (contents.Length > limit) throw new InvalidDataException("Workshop draft is too large.");
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        ThrowIfLink(directory);
        if (File.Exists(path)) return false;

        var temporary = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous,
        };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        // The no-overwrite move publishes only the complete new file. A same-name race never truncates the prior draft.
        var stream = new FileStream(temporary, options);
        try
        {
            await using (stream)
            {
                await stream.WriteAsync(contents);
                await stream.FlushAsync();
            }
            try { File.Move(temporary, path); }
            catch (IOException) when (File.Exists(path)) { return false; }
            return true;
        }
        finally { File.Delete(temporary); }
    }

    public async Task<WorkshopDraftList> ListAsync()
    {
        string[] files;
        try
        {
            ThrowIfLink(directory);
            files = Directory.GetFiles(directory, "*" + Suffix);
        }
        catch (DirectoryNotFoundException) { return new([], 0); }
        catch (FileNotFoundException) { return new([], 0); }
        var recipes = new List<WorkshopFounderRecipe>();
        var unreadable = 0;
        foreach (var path in files)
        {
            try { recipes.Add(await ReadAsync(path)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException)
            {
                unreadable++;
            }
        }
        return new(recipes.OrderBy(recipe => recipe.Name, StringComparer.OrdinalIgnoreCase).ToArray(), unreadable);
    }

    private static async Task<WorkshopFounderRecipe> ReadAsync(string path)
    {
        ThrowIfLink(path);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096,
            FileOptions.Asynchronous);
        var bytes = new byte[MaxRawRpnBytes + 1];
        var read = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false);
        if (read > MaxRawRpnBytes) throw new InvalidDataException("Workshop draft is too large.");
        var draft = JsonSerializer.Deserialize<DraftFile>(bytes.AsSpan(0, read), Json)
            ?? throw new InvalidDataException("Missing Workshop draft.");
        if (draft.Kind != Kind)
            throw new InvalidDataException("Unsupported Workshop draft format.");
        if (draft.Version != RawRpnVersion && read > MaxBytes)
            throw new InvalidDataException("Workshop draft is too large.");

        WorkshopGeneRackRecipe? rack = null;
        if (draft.Version == RackVersion)
        {
            if (draft.SnapInGenes.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Unsupported Workshop gene rack.");
            rack = draft.SnapInGenes.Deserialize<WorkshopGeneRackRecipe>(Json);
            if (rack is not { IsEmpty: false })
                throw new InvalidDataException("The Workshop draft has no equipped genes.");
        }
        else if (draft.Version == RawRpnVersion)
        {
            if (draft.SnapInGenes.ValueKind == JsonValueKind.Object)
            {
                rack = draft.SnapInGenes.Deserialize<WorkshopGeneRackRecipe>(Json);
                if (rack is not { IsEmpty: false })
                    throw new InvalidDataException("The Workshop draft has an empty gene rack.");
            }
            else if (draft.SnapInGenes.ValueKind != JsonValueKind.Undefined)
                throw new InvalidDataException("Unsupported Workshop gene rack.");
        }
        else if (draft.SnapInGenes.ValueKind != JsonValueKind.Undefined)
        {
            throw new InvalidDataException("Unsupported Workshop gene rack.");
        }

        string? customRawRpn = null;
        if (draft.Version == RawRpnVersion)
        {
            if (draft.CustomRawRpn.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(customRawRpn = draft.CustomRawRpn.GetString()))
                throw new InvalidDataException("Unsupported Workshop custom raw RPN.");
        }
        else if (draft.CustomRawRpn.ValueKind != JsonValueKind.Undefined)
        {
            throw new InvalidDataException("Unsupported Workshop custom raw RPN.");
        }

        var share = draft.Version switch
        {
            LegacyVersion when draft.OffspringSharePercent.ValueKind == JsonValueKind.Undefined =>
                BotWorkshop.DefaultOffspringSharePercent,
            OffspringShareVersion when draft.OffspringSharePercent.ValueKind == JsonValueKind.Number
                && draft.OffspringSharePercent.TryGetInt32(out var custom) && custom != BotWorkshop.DefaultOffspringSharePercent => custom,
            RackVersion or RawRpnVersion when draft.OffspringSharePercent.ValueKind == JsonValueKind.Number
                && draft.OffspringSharePercent.TryGetInt32(out var value) => value,
            _ => throw new InvalidDataException("Unsupported Workshop draft version or offspring share."),
        };
        var style = draft.Style switch
        {
            "grazer" => FounderStyle.Grazer,
            "roamer" => FounderStyle.Roamer,
            "sun-cell" => FounderStyle.SunCell,
            _ => throw new InvalidDataException("Unsupported Workshop behavior."),
        };
        var recipe = Check(new(draft.Name, style, draft.Thrust, draft.StartingEnergy, draft.SplitThreshold, share, rack, customRawRpn));
        if (Path.GetFileName(path) != Key(recipe.Name) + Suffix
            || draft.ProgramSha256 != ProgramFingerprint(recipe))
            throw new InvalidDataException("The Workshop draft no longer matches its saved program.");
        return recipe;
    }

    private static WorkshopFounderRecipe Check(WorkshopFounderRecipe recipe)
    {
        if (recipe.Name is not { } name || name != name.Trim()
            || recipe.Thrust % 5 != 0 || recipe.StartingEnergy % 500 != 0 || recipe.SplitThreshold % 50 != 0)
            throw new InvalidDataException("Unsupported Workshop draft settings.");
        if (recipe.CustomRawRpn is not null && string.IsNullOrWhiteSpace(recipe.CustomRawRpn))
            throw new InvalidDataException("Custom Raw RPN cannot be blank.");
        _ = recipe.Build(); // existing Workshop limits apply; nothing is loaded into the engine
        return recipe;
    }

    private static string StyleName(FounderStyle style) => style switch
    {
        FounderStyle.Grazer => "grazer",
        FounderStyle.Roamer => "roamer",
        FounderStyle.SunCell => "sun-cell",
        _ => throw new InvalidDataException("Unsupported Workshop behavior."),
    };

    private static string Key(string name) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name.Normalize().ToUpperInvariant())));

    private static string ProgramFingerprint(WorkshopFounderRecipe recipe)
    {
        var code = recipe.Build().Dna.ReplaceLineEndings("\n");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
    }

    private static void ThrowIfLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Workshop drafts must be local profile files.");
    }

    private sealed record DraftFile(string Kind, int Version, string Name, string Style, int Thrust,
        int StartingEnergy, int SplitThreshold, string ProgramSha256,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] JsonElement OffspringSharePercent = default,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] JsonElement SnapInGenes = default,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] JsonElement CustomRawRpn = default);
}
