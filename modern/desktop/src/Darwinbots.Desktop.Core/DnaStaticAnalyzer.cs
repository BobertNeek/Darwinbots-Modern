using System.Globalization;
using System.Text;

namespace Darwinbots.Desktop.Core;

public enum DnaDiagnosticSeverity
{
    Info,
    Warning,
    Error,
}

public sealed record DnaDiagnostic(
    int Line,
    DnaDiagnosticSeverity Severity,
    string Code,
    string Message);

public sealed record DnaSymbolInfo(
    string Name,
    string Category,
    int? Address,
    string Summary);

public sealed record DnaGeneBlock(
    int Index,
    int StartLine,
    int EndLine,
    string Title,
    string Summary,
    string RawText);

public sealed record DnaAnalysisReport(
    IReadOnlyList<DnaDiagnostic> Diagnostics,
    IReadOnlyList<DnaGeneBlock> Genes,
    int BasePairs,
    int StoreCount,
    bool UsesTies,
    bool UsesViruses,
    bool UsesShots,
    bool UsesReproduction)
{
    public bool HasWarningsOrErrors => Diagnostics.Any(d => d.Severity != DnaDiagnosticSeverity.Info);
}

/// <summary>
/// Static analyzer, sysvar reference catalog, and gene-block parser/splicer for classic Darwinbots 2 RPN DNA.
/// </summary>
public static class DnaStaticAnalyzer
{
    private static readonly Dictionary<string, DnaSymbolInfo> Symbols = BuildSymbolTable();

    private static readonly Dictionary<string, (int PopInt, int PushInt, int PopBool, int PushBool)> StackEffects =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // Basic arithmetic & stack
            ["add"] = (2, 1, 0, 0),
            ["sub"] = (2, 1, 0, 0),
            ["mult"] = (2, 1, 0, 0),
            ["div"] = (2, 1, 0, 0),
            ["mod"] = (2, 1, 0, 0),
            ["rnd"] = (1, 1, 0, 0),
            ["sgn"] = (1, 1, 0, 0),
            ["abs"] = (1, 1, 0, 0),
            ["dup"] = (1, 2, 0, 0),
            ["dupint"] = (1, 2, 0, 0),
            ["drop"] = (1, 0, 0, 0),
            ["dropint"] = (1, 0, 0, 0),
            ["swap"] = (2, 2, 0, 0),
            ["swapint"] = (2, 2, 0, 0),
            ["over"] = (2, 3, 0, 0),
            ["overint"] = (2, 3, 0, 0),
            ["*"] = (1, 1, 0, 0),
            // Advanced math
            ["angle"] = (2, 1, 0, 0),
            ["dist"] = (2, 1, 0, 0),
            ["ceil"] = (2, 1, 0, 0),
            ["floor"] = (2, 1, 0, 0),
            ["sqr"] = (1, 1, 0, 0),
            ["sqrt"] = (1, 1, 0, 0),
            ["pow"] = (2, 1, 0, 0),
            ["pyth"] = (2, 1, 0, 0),
            ["anglecmp"] = (2, 1, 0, 0),
            ["root"] = (2, 1, 0, 0),
            ["logx"] = (2, 1, 0, 0),
            ["sin"] = (1, 1, 0, 0),
            ["cos"] = (1, 1, 0, 0),
            // Bitwise
            ["~"] = (1, 1, 0, 0),
            ["bitnot"] = (1, 1, 0, 0),
            ["&"] = (2, 1, 0, 0),
            ["bitand"] = (2, 1, 0, 0),
            ["|"] = (2, 1, 0, 0),
            ["bitor"] = (2, 1, 0, 0),
            ["^"] = (2, 1, 0, 0),
            ["bitxor"] = (2, 1, 0, 0),
            ["++"] = (1, 1, 0, 0),
            ["bitinc"] = (1, 1, 0, 0),
            ["--"] = (1, 1, 0, 0),
            ["bitdec"] = (1, 1, 0, 0),
            ["-"] = (1, 1, 0, 0),
            ["neg"] = (1, 1, 0, 0),
            ["<<"] = (1, 1, 0, 0),
            [">>"] = (1, 1, 0, 0),
            // Comparisons
            ["<"] = (2, 0, 0, 1),
            [">"] = (2, 0, 0, 1),
            ["="] = (2, 0, 0, 1),
            ["!="] = (2, 0, 0, 1),
            ["=!"] = (2, 0, 0, 1),
            ["%="] = (2, 0, 0, 1),
            ["!%="] = (2, 0, 0, 1),
            ["~="] = (2, 0, 0, 1),
            ["!~="] = (2, 0, 0, 1),
            [">="] = (2, 0, 0, 1),
            ["=>"] = (2, 0, 0, 1),
            ["<="] = (2, 0, 0, 1),
            ["=<"] = (2, 0, 0, 1),
            // Boolean logic
            ["and"] = (0, 0, 2, 1),
            ["or"] = (0, 0, 2, 1),
            ["xor"] = (0, 0, 2, 1),
            ["not"] = (0, 0, 1, 1),
            ["true"] = (0, 0, 0, 1),
            ["false"] = (0, 0, 0, 1),
            ["dropbool"] = (0, 0, 1, 0),
            ["dupbool"] = (0, 0, 1, 2),
            ["swapbool"] = (0, 0, 2, 2),
            ["overbool"] = (0, 0, 2, 3),
            // Stores
            ["store"] = (2, 0, 0, 0),
            ["inc"] = (1, 0, 0, 0),
            ["increase"] = (1, 0, 0, 0),
            ["dec"] = (1, 0, 0, 0),
            ["addstore"] = (2, 0, 0, 0),
            ["+="] = (2, 0, 0, 0),
            ["substore"] = (2, 0, 0, 0),
            ["-="] = (2, 0, 0, 0),
            ["multstore"] = (2, 0, 0, 0),
            ["*="] = (2, 0, 0, 0),
            ["divstore"] = (2, 0, 0, 0),
            ["/="] = (2, 0, 0, 0),
            ["ceilstore"] = (2, 0, 0, 0),
            ["floorstore"] = (2, 0, 0, 0),
            ["rndstore"] = (1, 0, 0, 0),
            ["sgnstore"] = (1, 0, 0, 0),
            ["absstore"] = (1, 0, 0, 0),
            ["sqrstore"] = (1, 0, 0, 0),
            ["negstore"] = (1, 0, 0, 0),
        };

    private static readonly HashSet<string> StoreOps = new(StringComparer.OrdinalIgnoreCase)
    {
        "store", "inc", "increase", "dec", "addstore", "+=", "substore", "-=",
        "multstore", "*=", "divstore", "/=", "ceilstore", "floorstore",
        "rndstore", "sgnstore", "absstore", "sqrstore", "negstore",
    };

    private static readonly HashSet<string> TieSysvars = new(StringComparer.OrdinalIgnoreCase)
    {
        "tie", "deltie", "tieloc", "tieval", "tienum", "tiepres", "stifftie",
        "fixang", "fixlen", "readtie", "numties", "multi",
    };

    private static readonly HashSet<string> VirusSysvars = new(StringComparer.OrdinalIgnoreCase)
    {
        "mkvirus", "vshoot", "vtimer",
    };

    public static DnaSymbolInfo? TryGetDocumentation(string? rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken)) return null;
        var token = rawToken.Trim();
        var deref = token.StartsWith("*.", StringComparison.Ordinal);
        var sysvar = deref ? token[2..] : token.StartsWith('.') ? token[1..] : token;

        if (Symbols.TryGetValue(sysvar, out var info))
        {
            if (deref && info.Address.HasValue)
            {
                return info with
                {
                    Name = $"*.{info.Name}",
                    Summary = $"Reads value from memory address {info.Address} (.{info.Name}): {info.Summary}",
                };
            }
            if (token.StartsWith('.') && info.Address.HasValue)
            {
                return info with
                {
                    Name = $".{info.Name}",
                    Summary = $"Pushes address {info.Address} (.{info.Name}) onto the stack: {info.Summary}",
                };
            }
            return info;
        }
        return null;
    }

    public static DnaAnalysisReport Analyze(string? dna)
    {
        var source = dna ?? string.Empty;
        var lines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var diagnostics = new List<DnaDiagnostic>();
        var customDefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var inCond = false;
        var inBody = false;
        var inElse = false;
        var seenEnd = false;
        var condStartLine = 0;
        var bodyStartLine = 0;
        var intDepth = 0;
        var boolDepth = 0;
        var basePairs = 0;
        var storeCount = 0;
        var usesTies = false;
        var usesViruses = false;
        var usesShots = false;
        var usesRepro = false;

        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            var lineNumber = lineIndex + 1;
            var rawLine = lines[lineIndex];
            var commentAt = rawLine.IndexOf('\'');
            var code = commentAt >= 0 ? rawLine[..commentAt] : rawLine;
            var tokens = code.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) continue;

            if (tokens.Length >= 3 && tokens[0].Equals("def", StringComparison.OrdinalIgnoreCase))
            {
                customDefs.Add(tokens[1]);
                if (!int.TryParse(tokens[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var addr) || addr < 1 || addr > 1000)
                {
                    diagnostics.Add(new(lineNumber, DnaDiagnosticSeverity.Warning, "DEF_ADDR",
                        $"Custom def '{tokens[1]}' uses unusual memory address '{tokens[2]}' (expected 1..1000)."));
                }
                continue;
            }

            foreach (var token in tokens)
            {
                if (seenEnd) continue;
                var lower = token.ToLowerInvariant();
                if (lower == "end")
                {
                    seenEnd = true;
                    break;
                }

                basePairs++;

                if (lower == "cond")
                {
                    if (inCond)
                    {
                        diagnostics.Add(new(lineNumber, DnaDiagnosticSeverity.Warning, "NESTED_COND",
                            $"Nested 'cond' before previous 'cond' (line {condStartLine}) reached 'start'."));
                    }
                    else if (inBody)
                    {
                        diagnostics.Add(new(lineNumber, DnaDiagnosticSeverity.Warning, "UNCLOSED_START",
                            $"New 'cond' started before 'start' block (line {bodyStartLine}) was closed with 'stop'."));
                    }
                    inCond = true;
                    inBody = false;
                    inElse = false;
                    condStartLine = lineNumber;
                    intDepth = 0;
                    boolDepth = 0;
                    continue;
                }

                if (lower == "start")
                {
                    if (inBody)
                    {
                        diagnostics.Add(new(lineNumber, DnaDiagnosticSeverity.Warning, "NESTED_START",
                            $"Nested 'start' before previous 'start' (line {bodyStartLine}) was closed with 'stop'."));
                    }
                    inCond = false;
                    inBody = true;
                    inElse = false;
                    bodyStartLine = lineNumber;
                    intDepth = 0;
                    continue;
                }

                if (lower == "else")
                {
                    if (!inBody || inElse)
                    {
                        diagnostics.Add(new(lineNumber, DnaDiagnosticSeverity.Warning, "STRAY_ELSE",
                            "'else' appears outside an active 'start' gene body."));
                    }
                    inElse = true;
                    intDepth = 0;
                    continue;
                }

                if (lower is "stop" or "stopd")
                {
                    if (!inBody && !inCond)
                    {
                        diagnostics.Add(new(lineNumber, DnaDiagnosticSeverity.Warning, "STRAY_STOP",
                            "'stop' has no matching 'start' or 'cond' block."));
                    }
                    if (inCond && !inBody)
                    {
                        diagnostics.Add(new(lineNumber, DnaDiagnosticSeverity.Warning, "COND_WITHOUT_START",
                            $"'cond' (line {condStartLine}) closed by 'stop' without a 'start' body."));
                    }
                    inCond = false;
                    inBody = false;
                    inElse = false;
                    intDepth = 0;
                    boolDepth = 0;
                    continue;
                }

                if (lower is "clear" or "clearint")
                {
                    intDepth = 0;
                    continue;
                }
                if (lower == "clearbool")
                {
                    boolDepth = 0;
                    continue;
                }

                if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                {
                    intDepth++;
                    continue;
                }

                if (token.StartsWith("*.", StringComparison.Ordinal) || token.StartsWith('.'))
                {
                    var name = token.StartsWith("*.", StringComparison.Ordinal) ? token[2..] : token[1..];
                    if (TieSysvars.Contains(name)) usesTies = true;
                    if (VirusSysvars.Contains(name)) usesViruses = true;
                    if (name.Equals("shoot", StringComparison.OrdinalIgnoreCase) || name.Equals("shootval", StringComparison.OrdinalIgnoreCase))
                        usesShots = true;
                    if (name.Equals("repro", StringComparison.OrdinalIgnoreCase) || name.Equals("mrepro", StringComparison.OrdinalIgnoreCase) || name.Equals("sexrepro", StringComparison.OrdinalIgnoreCase))
                        usesRepro = true;

                    if (!string.IsNullOrEmpty(name) && !int.TryParse(name, out _) && !Symbols.ContainsKey(name) && !customDefs.Contains(name))
                    {
                        diagnostics.Add(new(lineNumber, DnaDiagnosticSeverity.Warning, "UNKNOWN_SYSVAR",
                            $"Unknown name '{token}'. Check the spelling or define it with def."));
                    }
                    intDepth++;
                    continue;
                }

                if (token.StartsWith('*') && token.Length > 1 && int.TryParse(token[1..], NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                {
                    intDepth++;
                    continue;
                }

                if (StackEffects.TryGetValue(lower, out var effect))
                {
                    if (StoreOps.Contains(lower))
                    {
                        storeCount++;
                        if (inCond && !inBody)
                        {
                            diagnostics.Add(new(lineNumber, DnaDiagnosticSeverity.Warning, "STORE_IN_COND",
                                $"'{token}' appears inside a 'cond' section; stores only execute inside 'start'..'stop'."));
                        }
                    }

                    if (intDepth < effect.PopInt)
                    {
                        diagnostics.Add(new(lineNumber, DnaDiagnosticSeverity.Warning, "INT_UNDERFLOW",
                            $"Possible integer stack underflow at '{token}' (needs {effect.PopInt}, stack depth {intDepth})."));
                        intDepth = effect.PushInt;
                    }
                    else
                    {
                        intDepth = intDepth - effect.PopInt + effect.PushInt;
                    }

                    if (boolDepth < effect.PopBool)
                    {
                        diagnostics.Add(new(lineNumber, DnaDiagnosticSeverity.Warning, "BOOL_UNDERFLOW",
                            $"Possible boolean stack underflow at '{token}' (needs {effect.PopBool}, stack depth {boolDepth})."));
                        boolDepth = effect.PushBool;
                    }
                    else
                    {
                        boolDepth = boolDepth - effect.PopBool + effect.PushBool;
                    }
                }
            }
        }

        if (inCond)
        {
            diagnostics.Add(new(condStartLine, DnaDiagnosticSeverity.Error, "UNCLOSED_COND",
                $"Unclosed 'cond' block opened at line {condStartLine} without matching 'start' and 'stop'."));
        }
        else if (inBody)
        {
            diagnostics.Add(new(bodyStartLine, DnaDiagnosticSeverity.Warning, "UNCLOSED_START",
                $"Unclosed 'start' block opened at line {bodyStartLine} without matching 'stop'."));
        }

        var genes = ParseGenes(source);
        return new DnaAnalysisReport(diagnostics, genes, basePairs, storeCount, usesTies, usesViruses, usesShots, usesRepro);
    }

    private readonly record struct GeneRange(int Start, int End, int FirstLine, int LastLine);

    // Exports can put an entire genome on one line. Match the simulation's flow
    // boundaries, including the first start/else belonging to the preceding cond.
    private static List<GeneRange> FindGenes(string source, out int terminator)
    {
        var ranges = new List<GeneRange>();
        var start = -1;
        var last = 0;
        var firstLine = 0;
        var lastLine = 0;
        var note = -1;
        var noteLine = 0;
        var expectingBody = false;
        terminator = -1;

        void Finish()
        {
            if (start >= 0) ranges.Add(new(start, last, firstLine, lastLine));
            start = -1;
            expectingBody = false;
        }

        var line = 1;
        for (int pos = 0, next; pos < source.Length; pos = next, line++)
        {
            var newline = source.IndexOf('\n', pos);
            var end = newline < 0 ? source.Length : newline;
            next = end + 1;
            var comment = source.IndexOf('\'', pos, end - pos);
            var limit = comment < 0 ? end : comment;
            var i = pos;
            while (i < limit && char.IsWhiteSpace(source[i])) i++;
            if (i == limit)
            {
                // Generation, mutation and checksum headers describe the export, never a gene.
                if (comment == -1 || source.AsSpan(comment + 1, end - comment - 1).TrimStart().StartsWith("#"))
                    note = -1;
                else if (start < 0 && note < 0)
                    (note, noteLine) = (comment, line);
                continue;
            }
            var first = i;
            while (i < limit)
            {
                var token = i;
                while (i < limit && !char.IsWhiteSpace(source[i])) i++;
                var word = source.AsSpan(token, i - token);
                if (token == first && word.Equals("def", StringComparison.OrdinalIgnoreCase))
                {
                    note = -1;
                    break;
                }
                if (word.Equals("end", StringComparison.OrdinalIgnoreCase))
                {
                    Finish();
                    terminator = token;
                    return ranges;
                }
                var condition = word.Equals("cond", StringComparison.OrdinalIgnoreCase);
                var branch = word.Equals("start", StringComparison.OrdinalIgnoreCase)
                    || word.Equals("else", StringComparison.OrdinalIgnoreCase);
                if (condition || branch && !expectingBody)
                {
                    Finish();
                    (start, firstLine) = note < 0 ? (token, line) : (note, noteLine);
                    expectingBody = condition;
                }
                else if (branch) expectingBody = false;
                note = -1;
                if (start >= 0) (last, lastLine) = (i, line);
                if (word.Equals("stop", StringComparison.OrdinalIgnoreCase)
                    || word.Equals("stopd", StringComparison.OrdinalIgnoreCase))
                    Finish();
                while (i < limit && char.IsWhiteSpace(source[i])) i++;
            }
        }
        Finish();
        return ranges;
    }

    public static IReadOnlyList<DnaGeneBlock> ParseGenes(string? dna)
    {
        var source = (dna ?? "").ReplaceLineEndings("\n");
        return FindGenes(source, out _).Select((range, i) =>
        {
            var raw = source[range.Start..range.End];
            return new DnaGeneBlock(i + 1, range.FirstLine, range.LastLine,
                InferGeneTitle(raw, i + 1), SummarizeGene(raw), raw);
        }).ToArray();
    }

    public static string SpliceGene(string targetDna, DnaGeneBlock donorGene, int? insertBeforeGeneIndex = null)
    {
        var source = (targetDna ?? "").ReplaceLineEndings("\n");
        var genes = FindGenes(source, out var end);
        var at = insertBeforeGeneIndex is { } number && number >= 1 && number <= genes.Count
            ? genes[number - 1].Start : end >= 0 ? end : source.Length;
        var prefix = source[..at].TrimEnd();
        var suffix = source[at..].TrimStart();
        var donor = $"' Spliced gene: {donorGene.Title}\n{donorGene.RawText.Trim()}";
        return $"{prefix}\n\n{donor}\n\n{suffix}".Trim() + (end < 0 ? "\nend\n" : "\n");
    }

    // Only used for copies from the pond. Do not reflow hand-written editor text.
    public static string FormatForSplicing(string dna)
    {
        var formatted = new StringBuilder();
        foreach (var line in dna.ReplaceLineEndings("\n").Split('\n'))
        {
            var code = line.Split('\'', 2)[0].Trim();
            if (code.Length == 0) continue;
            if (code.StartsWith("def ", StringComparison.OrdinalIgnoreCase))
            {
                formatted.AppendLine(code);
                continue;
            }
            foreach (var token in code.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                var flow = token.ToLowerInvariant();
                if (flow is "start" or "cond" or "else" or "stop" or "stopd" or "end")
                {
                    if (formatted.Length > 0 && formatted[^1] != '\n') formatted.AppendLine();
                    formatted.AppendLine(token);
                    if (flow == "end") return formatted.ToString();
                    if (flow is "stop" or "stopd") formatted.AppendLine();
                }
                else
                {
                    if (formatted.Length == 0 || formatted[^1] == '\n') formatted.Append("  ");
                    else formatted.Append(' ');
                    formatted.Append(token);
                    if (StoreOps.Contains(token)) formatted.AppendLine();
                }
            }
        }
        return formatted.ToString().TrimEnd() + "\n";
    }

    private static string InferGeneTitle(string raw, int index)
    {
        foreach (var line in raw.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith('\''))
            {
                var text = trimmed.TrimStart('\'', ' ', '-', '=');
                if (text.Length >= 3) return text.Length > 48 ? text[..48] + "…" : text;
            }
        }

        var lower = raw.ToLowerInvariant();
        if (lower.Contains(".flag") || lower.Contains(".hair")) return "Propulsion";
        if (lower.Contains(".out1")) return "Family signal";
        if (lower.Contains(".mkshell") || lower.Contains(".mkslime")) return "Defense";
        if (lower.Contains(".repro") || lower.Contains(".mrepro") || lower.Contains(".sexrepro"))
            return $"Gene {index}: Reproduction";
        if (lower.Contains(".mkvirus") || lower.Contains(".vshoot"))
            return $"Gene {index}: Viral Payload";
        if (lower.Contains(".tie") || lower.Contains(".tieloc") || lower.Contains(".tieval"))
            return $"Gene {index}: Tie / Multibot";
        if (lower.Contains(".shoot"))
            return $"Gene {index}: Feeding & Combat";
        if (lower.Contains(".shell") || lower.Contains(".slime") || lower.Contains(".venom") || lower.Contains(".poison"))
            return $"Gene {index}: Defense";
        if (lower.Contains(".aimdx") || lower.Contains(".aimsx") || lower.Contains(".eye"))
            return $"Gene {index}: Vision & Steering";
        if (lower.Contains(".up") || lower.Contains(".dn") || lower.Contains(".dx") || lower.Contains(".sx"))
            return $"Gene {index}: Locomotion";
        if (lower.Contains(".mkchlr") || lower.Contains(".chloroplasts"))
            return $"Gene {index}: Photosynthesis";
        return $"Gene {index}";
    }

    private static string SummarizeGene(string raw)
    {
        var stores = new List<string>();
        var tokens = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < tokens.Length; i++)
        {
            if (tokens[i].StartsWith('.') && i + 1 < tokens.Length && StoreOps.Contains(tokens[i + 1]))
            {
                if (!stores.Contains(tokens[i], StringComparer.OrdinalIgnoreCase))
                    stores.Add(tokens[i]);
            }
        }
        return stores.Count > 0 ? $"Writes: {string.Join(", ", stores.Take(4))}" : "Conditional / stack logic";
    }

    private static Dictionary<string, DnaSymbolInfo> BuildSymbolTable()
    {
        var map = new Dictionary<string, DnaSymbolInfo>(StringComparer.OrdinalIgnoreCase);
        void Add(string name, string category, int? address, string summary) =>
            map[name] = new DnaSymbolInfo(name, category, address, summary);

        // Share the parser's address book. Aliases and undocumented names are
        // still valid, and a tooltip must never point at the wrong register.
        using var reader = new StreamReader(typeof(DnaStaticAnalyzer).Assembly.GetManifestResourceStream("Darwinbots.Sysvars")!);
        var entries = reader.ReadToEnd().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < entries.Length; i += 2)
            Add(entries[i], "Memory", int.Parse(entries[i + 1], CultureInfo.InvariantCulture), "Cell memory register.");

        void Describe(string name, string category, string summary) =>
            Add(name, category, map[name].Address, summary);

        Describe("setboy", "Buoyancy", "Set buoyancy. Higher values let the cell float upward.");
        Describe("rdboy", "Buoyancy", "Read the cell’s current buoyancy.");
        // Movement
        Describe("up", "Movement", "Forward thrust along heading. Higher values accelerate faster and cost energy.");
        Describe("dn", "Movement", "Reverse thrust opposite heading.");
        Describe("sx", "Movement", "Strafe left perpendicular to heading.");
        Describe("dx", "Movement", "Strafe right perpendicular to heading.");
        Describe("aimdx", "Movement", "Turn clockwise (right) by N/1256 of a full circle.");
        Describe("aimright", "Movement", "Alias for .aimdx — turn clockwise.");
        Describe("aimsx", "Movement", "Turn counter-clockwise (left) by N/1256 of a full circle.");
        Describe("aimleft", "Movement", "Alias for .aimsx — turn counter-clockwise.");
        Describe("aim", "Movement", "Current heading angle (0..1255).");
        Describe("setaim", "Movement", "Directly set heading angle (0..1255).");
        Describe("vel", "Velocity", "Forward velocity component (alias for .velup).");
        Describe("velup", "Velocity", "Velocity along bot's forward axis.");
        Describe("veldn", "Velocity", "Velocity along bot's backward axis.");
        Describe("veldx", "Velocity", "Velocity to the bot's right.");
        Describe("velsx", "Velocity", "Velocity to the bot's left.");
        Describe("velscalar", "Velocity", "Total speed scalar.");
        Describe("fixpos", "Movement", "Write non-zero to anchor/fix bot in place (resists currents).");
        Describe("fixed", "Movement", "Non-zero if bot is currently anchored in place.");

        // Combat & Shots
        Describe("shoot", "Combat", "Fire shot: -1 energy feed, -6 body feed, -3 venom, -4 waste, -5 poison, -7 virus, >0 info shot.");
        Describe("shootval", "Combat", "Modifies power/range of the next shot (higher values cost extra energy).");
        Describe("hit", "Combat", "Non-zero if struck by a shot on the previous tick.");
        Describe("shflav", "Combat", "Flavor/kind of the last shot that hit this bot (-1, -6, -3, -5, -7, etc.).");
        Describe("pain", "Combat", "Energy lost during the previous cycle.");
        Describe("pleas", "Combat", "Energy gained during the previous cycle.");
        Describe("kills", "Combat", "Total kills scored by this bot.");

        // Reproduction & Metabolism
        Describe("repro", "Reproduction", "Asexual division: value (1..99) is percent of energy & body given to offspring.");
        Describe("mrepro", "Reproduction", "Asexual division with forced mutation rate.");
        Describe("sexrepro", "Reproduction", "Sexual reproduction using stored fertilized sperm DNA.");
        Describe("nrg", "Resources", "Current free energy reserve (0..32000). Reaches 0 => death.");
        Describe("body", "Resources", "Structural body mass (grows radius & inertia; 1 body = 10 energy).");
        Describe("fdbody", "Resources", "Convert body mass back into free energy.");
        Describe("strbody", "Resources", "Convert free energy into structural body mass.");
        Describe("robage", "Lifecycle", "Age of the bot in simulation cycles.");
        Describe("mass", "Physics", "Current physical mass.");
        Describe("maxvel", "Physics", "Maximum velocity limit.");
        Describe("timer", "Lifecycle", "Global cycle timer.");
        Describe("xpos", "Position", "Current X coordinate in world units.");
        Describe("ypos", "Position", "Current Y coordinate (depth).");
        Describe("depth", "Position", "Alias for .ypos (vertical depth in pond).");
        Describe("daytime", "Environment", "Non-zero while sun/light is active.");
        Describe("sun", "Environment", "Current sunlight intensity.");

        // Defense & Waste
        Describe("shell", "Defense", "Current chitinous shell armor (blocks -1 energy shots; weak to -6 body shots).");
        Describe("mkshell", "Defense", "Spend energy to build chitinous .shell armor.");
        Describe("slime", "Defense", "Current outer slime gel (defends against ties and -7 viral infection).");
        Describe("mkslime", "Defense", "Spend energy to secrete protective .slime.");
        Describe("venom", "Defense", "Stored venom ammo (injected via -3 .shoot to scramble enemy memory).");
        Describe("strvenom", "Defense", "Synthesize .venom from energy.");
        Describe("vloc", "Combat", "Target memory address overwritten when firing -3 venom.");
        Describe("venval", "Combat", "Value written into enemy's .vloc by -3 venom.");
        Describe("poison", "Defense", "Stored defensive poison (retaliates against -1 energy feeders).");
        Describe("strpoison", "Defense", "Synthesize defensive .poison from energy.");
        Describe("ploc", "Defense", "Memory address targeted by poison retaliation.");
        Describe("pval", "Defense", "Value written by poison retaliation.");
        Describe("waste", "Metabolism", "Temporary metabolic waste; excess triggers Alzheimer's random memory corruption.");
        Describe("pwaste", "Metabolism", "Permanent accumulated waste.");
        Describe("chlr", "Photosynthesis", "Chloroplast count (generates energy inside illuminated light zones).");
        Describe("mkchlr", "Photosynthesis", "Spend energy to synthesize chloroplasts.");
        Add("flagella", "Propulsion", 930, "Number of biological flagella grown on the membrane (0-6).");
        Add("flagangle", "Propulsion", 931, "Primary flagellum mount offset from rear tail in DB2 aim units (0=rear, ±314=flanks, 628=front).");
        Add("flagspread", "Propulsion", 932, "Angular spacing between multiple flagella in DB2 aim units (0-628).");
        Add("flagbeat", "Propulsion", 933, "Steady tail beat power (0-50) that pushes opposite your tails automatically.");
        Add("hairs", "Swim Hairs", 934, "Grow tiny swim hairs around your cell (0-3) for nimble turning and mud grip.");
        Add("hairpull", "Swim Hairs", 935, "Set to 1 to gently pull nearby food cells in front straight toward your mouth.");
        Add("dropscent", "Smell Trails", 936, "Drop a fading scent trail behind you (1 = Food, 2 = Danger, 3 = Home).");
        Add("smellfood", "Smell Trails", 937, "Read-only sensor: how strong nearby food scents smell (0-1000).");
        Add("smelldanger", "Smell Trails", 938, "Read-only sensor: how strong nearby danger scents smell (0-1000).");
        Add("smellturn", "Smell Trails", 939, "Read-only sensor: turn hint (-100..+100) toward food scents and away from danger.");
        Add("stealsun", "Solar Thief", 940, "Set to 1 to steal solar blobs from plants you eat so you make free bonus sunlight energy.");
        Add("sleep", "Hibernation", 941, "Set to 1 to curl up inside a tough Hibernation Shell that saves energy during famines.");
        Add("harpoon", "Hunting", 942, "Fire a sticky harpoon dart (1-100 power) that hooks and yanks a nearby target closer.");
        Add("harpoondir", "Hunting", 943, "Aim offset for your sticky harpoon (-628..+628, 0 = straight ahead).");
        Add("arm", "Hunting", 944, "Set to 1 to stretch out a sticky arm that grabs and drains close prey.");
        Add("armdir", "Hunting", 945, "Direction to stretch your sticky arm (-628..+628, 0 = straight ahead).");
        Add("packcount", "Teamwork", 946, "Read-only sensor: how many family friends are swimming right next to you.");
        Add("nestglue", "Teamwork", 947, "Set to 1 to lock into a tough sticky nest whenever 2+ family friends huddle together.");
        Add("bubbles", "Buoyancy", 948, "Inflate internal air bubbles (0-100) to float up toward bright surface sunlight.");
        Add("sharegene", "Teamwork", 949, "Gene Buddy: gene slot (1-12) to kindly copy into touching family friends.");
        Add("glow", "Tricks", 950, "Flash bright light (0-100); 30+ startles and pushes back close predators.");
        Add("disguise", "Tricks", 951, "Set to 1 to disguise yourself by copying the color of the closest cell.");
        Describe("rmchlr", "Photosynthesis", "Recycle chloroplasts back into energy.");

        // Eyes & Conspec Recognition
        for (var i = 1; i <= 9; i++)
        {
            var desc = i == 5
                ? "Central forward retinal cone (0 = empty, higher = closer target)."
                : $"Retinal cone #{i} ({(i < 5 ? "left" : "right")} peripheral vision; 0 = empty, higher = closer).";
            Describe($"eye{i}", "Vision", desc);
            Describe($"eye{i}dir", "Vision", $"Angular offset for eye{i}.");
            Describe($"eye{i}width", "Vision", $"Cone width adjustment for eye{i}.");
        }
        Describe("focuseye", "Vision", "Selects which eye (-4..+4, 0 = eye5) fills .ref* target registers.");
        Describe("refeye", "Conspec", "Number of eye references in the focused target's DNA (classic conspec check).");
        Describe("myeye", "Conspec", "Number of eye references in this bot's own DNA.");
        Describe("refshoot", "Conspec", "Number of .shoot references in focused target's DNA.");
        Describe("myshoot", "Conspec", "Number of .shoot references in this bot's own DNA.");
        Describe("refbody", "Vision", "Body size of the organism in the focused eye.");
        Describe("refnrg", "Vision", "Energy reserve of the organism in the focused eye.");
        Describe("refage", "Vision", "Age of the organism in the focused eye.");
        Describe("refvelup", "Vision", "Target's velocity relative to your forward axis (for velocity matching).");
        Describe("refveldx", "Vision", "Target's lateral velocity relative to your right axis.");
        Describe("refxpos", "Vision", "X position of the organism in the focused eye.");
        Describe("refypos", "Vision", "Y position of the organism in the focused eye.");
        Describe("refshell", "Vision", "Shell armor of the organism in the focused eye.");
        for (var i = 1; i <= 10; i++)
        {
            Describe($"out{i}", "Conspec", $"Broadcast register #{i} readable by onlookers as .in{i} (conspeccing handshake).");
            Describe($"in{i}", "Conspec", $"Reads the focused target's .out{i} broadcast register.");
            Describe($"tout{i}", "Ties", $"Tie broadcast register #{i} sent across active tie.");
            Describe($"tin{i}", "Ties", $"Reads tied partner's .tout{i} broadcast register.");
        }

        // Ties & Multibots
        Describe("tie", "Ties", "Fire a tie with numeric ID N at the bot in your focused eye (hardens after 20 cycles).");
        Describe("deltie", "Ties", "Sever the tie with the given ID.");
        Describe("tienum", "Ties", "Select which tie ID subsequent tie commands (.tieloc/.tieval/.fixlen) address.");
        Describe("tiepres", "Ties", "ID of the most recently created or addressed tie.");
        Describe("tieloc", "Ties", "Tie operation: -1 energy transfer, -6 body transfer, -4 waste, or memory address.");
        Describe("tieval", "Ties", "Amount transferred via .tieloc (negative drains target, positive shares energy).");
        Describe("stifftie", "Ties", "Stiffness of the selected hardened tie.");
        Describe("fixlen", "Ties", "Target spring length for a hardened tie.");
        Describe("fixang", "Ties", "Target relative angle for a hardened tie.");
        Describe("numties", "Ties", "Number of active ties attached to this bot.");
        Describe("multi", "Ties", "Non-zero when this bot belongs to a hardened multibot organism.");
        Describe("readtie", "Ties", "Select tie ID to populate .tref* partner registers.");
        Describe("sharenrg", "Ties", "Percent of energy shared equally across hardened multibot ties.");
        Describe("sharewaste", "Ties", "Percent of waste shared across hardened multibot ties.");
        Describe("shareshell", "Ties", "Percent of shell shared across hardened multibot ties.");
        Describe("shareslime", "Ties", "Percent of slime shared across hardened multibot ties.");

        // Viruses
        Describe("mkvirus", "Viruses", "Copy gene number N into viral assembly buffer (starts .vtimer countdown).");
        Describe("vtimer", "Viruses", "Countdown ticks until assembled virus is ready to fire (1 = ready).");
        Describe("vshoot", "Viruses", "Launch the assembled -7 virus packet with power/range N.");
        Describe("dnalen", "Genome", "Total DNA length in base pairs.");
        Describe("genes", "Genome", "Number of genes in this bot's genome.");
        Describe("delgene", "Genome", "Delete gene number N from this bot's genome.");
        Describe("thisgene", "Genome", "1-based index of the currently executing gene.");

        // Flow & Core Operators
        Add("cond", "Flow", null, "Opens a gene condition block. Evaluates boolean expressions until 'start'.");
        Add("start", "Flow", null, "Opens a gene execution body. Runs if preceding 'cond' is true (or always if no 'cond').");
        Add("else", "Flow", null, "Runs only if the preceding 'cond' evaluated to false.");
        Add("stop", "Flow", null, "Closes the current gene block.");
        Add("end", "Flow", null, "Terminates the genome; any code after 'end' is ignored.");
        Add("store", "Store", null, "Pops (value, address) and writes value into bot memory[address].");
        Add("inc", "Store", null, "Pops (address) and increments memory[address] by 1.");
        Add("dec", "Store", null, "Pops (address) and decrements memory[address] by 1.");
        Add("add", "Math", null, "Pops two integers and pushes (a + b).");
        Add("sub", "Math", null, "Pops two integers and pushes (a - b).");
        Add("mult", "Math", null, "Pops two integers and pushes (a * b).");
        Add("div", "Math", null, "Pops two integers and pushes integer (a / b).");
        Add("rnd", "Math", null, "Pops N and pushes a random integer in 0..N.");
        Add("and", "Logic", null, "Pops two booleans and pushes their logical AND.");
        Add("or", "Logic", null, "Pops two booleans and pushes their logical OR.");
        Add("not", "Logic", null, "Negates top boolean value on the boolean stack.");

        return map;
    }
}
