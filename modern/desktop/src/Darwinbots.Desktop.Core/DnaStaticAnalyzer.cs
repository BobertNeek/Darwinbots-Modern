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
                            $"Unknown sysvar '{token}' (not in DB2 2.48 table or 'def' declarations)."));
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

    public static IReadOnlyList<DnaGeneBlock> ParseGenes(string? dna)
    {
        var source = dna ?? string.Empty;
        var lines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var genes = new List<DnaGeneBlock>();

        var currentLines = new List<string>();
        var pendingComments = new List<string>();
        var startLine = -1;
        var inGene = false;

        void Flush(int endLine)
        {
            if (currentLines.Count == 0) return;
            var raw = string.Join('\n', currentLines).Trim();
            if (string.IsNullOrWhiteSpace(raw))
            {
                currentLines.Clear();
                return;
            }
            var index = genes.Count + 1;
            var title = InferGeneTitle(raw, index);
            var summary = SummarizeGene(raw);
            genes.Add(new DnaGeneBlock(index, startLine > 0 ? startLine : endLine, endLine, title, summary, raw));
            currentLines.Clear();
            startLine = -1;
            inGene = false;
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var lineNo = i + 1;
            var line = lines[i];
            var trimmed = line.Trim();
            if (trimmed.StartsWith('\''))
            {
                if (inGene) currentLines.Add(line);
                else pendingComments.Add(line);
                continue;
            }

            var codeOnly = trimmed.Contains('\'') ? trimmed[..trimmed.IndexOf('\'')].Trim() : trimmed;
            if (string.IsNullOrWhiteSpace(codeOnly))
            {
                if (inGene) currentLines.Add(line);
                else pendingComments.Clear();
                continue;
            }

            var tokens = codeOnly.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens[0].Equals("end", StringComparison.OrdinalIgnoreCase))
            {
                if (inGene) Flush(lineNo - 1);
                break;
            }
            if (tokens[0].Equals("def", StringComparison.OrdinalIgnoreCase))
            {
                pendingComments.Clear();
                continue;
            }

            var startsGene = tokens.Any(t => t.Equals("cond", StringComparison.OrdinalIgnoreCase)
                || (!inGene && t.Equals("start", StringComparison.OrdinalIgnoreCase)));
            var endsGene = tokens.Any(t => t.Equals("stop", StringComparison.OrdinalIgnoreCase)
                || t.Equals("stopd", StringComparison.OrdinalIgnoreCase));

            if (startsGene && inGene)
            {
                Flush(lineNo - 1);
            }

            if (!inGene && startsGene)
            {
                inGene = true;
                startLine = pendingComments.Count > 0 ? lineNo - pendingComments.Count : lineNo;
                currentLines.AddRange(pendingComments);
                pendingComments.Clear();
            }

            if (inGene)
            {
                currentLines.Add(line);
                if (endsGene) Flush(lineNo);
            }
        }

        if (inGene) Flush(lines.Length);
        return genes;
    }

    public static string SpliceGene(string targetDna, DnaGeneBlock donorGene, int? insertBeforeGeneIndex = null)
    {
        var source = (targetDna ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal);
        var lines = source.Split('\n').ToList();
        var donorBlock = $"' Spliced gene: {donorGene.Title}\n{donorGene.RawText.Trim()}";

        var endIndex = lines.FindIndex(l =>
        {
            var code = l.Contains('\'') ? l[..l.IndexOf('\'')].Trim() : l.Trim();
            return code.Equals("end", StringComparison.OrdinalIgnoreCase);
        });

        var targetGenes = ParseGenes(source);
        int insertLineIndex;
        if (insertBeforeGeneIndex is { } idx && idx >= 1 && idx <= targetGenes.Count)
        {
            insertLineIndex = Math.Clamp(targetGenes[idx - 1].StartLine - 1, 0, lines.Count);
        }
        else if (endIndex >= 0)
        {
            insertLineIndex = endIndex;
        }
        else
        {
            insertLineIndex = lines.Count;
        }

        lines.Insert(insertLineIndex, string.Empty);
        lines.Insert(insertLineIndex + 1, donorBlock);
        lines.Insert(insertLineIndex + 2, string.Empty);

        var joined = string.Join('\n', lines).Trim();
        if (endIndex < 0 && !joined.EndsWith("\nend", StringComparison.OrdinalIgnoreCase) && !joined.Equals("end", StringComparison.OrdinalIgnoreCase))
        {
            joined += "\nend";
        }
        return joined + "\n";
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

        // Movement
        Add("up", "Movement", 1, "Forward thrust along heading. Higher values accelerate faster and cost energy.");
        Add("dn", "Movement", 2, "Reverse thrust opposite heading.");
        Add("sx", "Movement", 3, "Strafe left perpendicular to heading.");
        Add("dx", "Movement", 4, "Strafe right perpendicular to heading.");
        Add("aimdx", "Movement", 5, "Turn clockwise (right) by N/1256 of a full circle.");
        Add("aimright", "Movement", 5, "Alias for .aimdx — turn clockwise.");
        Add("aimsx", "Movement", 6, "Turn counter-clockwise (left) by N/1256 of a full circle.");
        Add("aimleft", "Movement", 6, "Alias for .aimsx — turn counter-clockwise.");
        Add("aim", "Movement", 18, "Current heading angle (0..1255).");
        Add("setaim", "Movement", 19, "Directly set heading angle (0..1255).");
        Add("vel", "Velocity", 200, "Forward velocity component (alias for .velup).");
        Add("velup", "Velocity", 200, "Velocity along bot's forward axis.");
        Add("veldn", "Velocity", 199, "Velocity along bot's backward axis.");
        Add("veldx", "Velocity", 198, "Velocity to the bot's right.");
        Add("velsx", "Velocity", 197, "Velocity to the bot's left.");
        Add("velscalar", "Velocity", 196, "Total speed scalar.");
        Add("fixpos", "Movement", 216, "Write non-zero to anchor/fix bot in place (resists currents).");
        Add("fixed", "Movement", 215, "Non-zero if bot is currently anchored in place.");

        // Combat & Shots
        Add("shoot", "Combat", 7, "Fire shot: -1 energy feed, -6 body feed, -3 venom, -4 waste, -5 poison, -7 virus, >0 info shot.");
        Add("shootval", "Combat", 8, "Modifies power/range of the next shot (higher values cost extra energy).");
        Add("hit", "Combat", 201, "Non-zero if struck by a shot on the previous tick.");
        Add("shflav", "Combat", 202, "Flavor/kind of the last shot that hit this bot (-1, -6, -3, -5, -7, etc.).");
        Add("pain", "Combat", 203, "Energy lost during the previous cycle.");
        Add("pleas", "Combat", 204, "Energy gained during the previous cycle.");
        Add("kills", "Combat", 220, "Total kills scored by this bot.");

        // Reproduction & Metabolism
        Add("repro", "Reproduction", 300, "Asexual division: value (1..99) is percent of energy & body given to offspring.");
        Add("mrepro", "Reproduction", 301, "Asexual division with forced mutation rate.");
        Add("sexrepro", "Reproduction", 302, "Sexual reproduction using stored fertilized sperm DNA.");
        Add("nrg", "Resources", 310, "Current free energy reserve (0..32000). Reaches 0 => death.");
        Add("body", "Resources", 311, "Structural body mass (grows radius & inertia; 1 body = 10 energy).");
        Add("fdbody", "Resources", 312, "Convert body mass back into free energy.");
        Add("strbody", "Resources", 313, "Convert free energy into structural body mass.");
        Add("robage", "Lifecycle", 9, "Age of the bot in simulation cycles.");
        Add("mass", "Physics", 10, "Current physical mass.");
        Add("maxvel", "Physics", 11, "Maximum velocity limit.");
        Add("timer", "Lifecycle", 12, "Global cycle timer.");
        Add("xpos", "Position", 219, "Current X coordinate in world units.");
        Add("ypos", "Position", 217, "Current Y coordinate (depth).");
        Add("depth", "Position", 217, "Alias for .ypos (vertical depth in pond).");
        Add("daytime", "Environment", 218, "Non-zero while sun/light is active.");
        Add("sun", "Environment", 400, "Current sunlight intensity.");

        // Defense & Waste
        Add("shell", "Defense", 821, "Current chitinous shell armor (blocks -1 energy shots; weak to -6 body shots).");
        Add("mkshell", "Defense", 822, "Spend energy to build chitinous .shell armor.");
        Add("slime", "Defense", 820, "Current outer slime gel (defends against ties and -7 viral infection).");
        Add("mkslime", "Defense", 823, "Spend energy to secrete protective .slime.");
        Add("venom", "Defense", 825, "Stored venom ammo (injected via -3 .shoot to scramble enemy memory).");
        Add("strvenom", "Defense", 824, "Synthesize .venom from energy.");
        Add("vloc", "Combat", 830, "Target memory address overwritten when firing -3 venom.");
        Add("venval", "Combat", 831, "Value written into enemy's .vloc by -3 venom.");
        Add("poison", "Defense", 827, "Stored defensive poison (retaliates against -1 energy feeders).");
        Add("strpoison", "Defense", 826, "Synthesize defensive .poison from energy.");
        Add("ploc", "Defense", 832, "Memory address targeted by poison retaliation.");
        Add("pval", "Defense", 833, "Value written by poison retaliation.");
        Add("waste", "Metabolism", 828, "Temporary metabolic waste; excess triggers Alzheimer's random memory corruption.");
        Add("pwaste", "Metabolism", 829, "Permanent accumulated waste.");
        Add("chlr", "Photosynthesis", 920, "Chloroplast count (generates energy inside illuminated light zones).");
        Add("chloroplasts", "Photosynthesis", 920, "Alias for .chlr — chloroplast count.");
        Add("mkchlr", "Photosynthesis", 921, "Spend energy to synthesize chloroplasts.");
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
        Add("rmchlr", "Photosynthesis", 922, "Recycle chloroplasts back into energy.");

        // Eyes & Conspec Recognition
        for (var i = 1; i <= 9; i++)
        {
            var desc = i == 5
                ? "Central forward retinal cone (0 = empty, higher = closer target)."
                : $"Retinal cone #{i} ({(i < 5 ? "left" : "right")} peripheral vision; 0 = empty, higher = closer).";
            Add($"eye{i}", "Vision", 500 + i, desc);
            Add($"eye{i}dir", "Vision", 520 + i, $"Angular offset for eye{i}.");
            Add($"eye{i}width", "Vision", 530 + i, $"Cone width adjustment for eye{i}.");
        }
        Add("focuseye", "Vision", 511, "Selects which eye (-4..+4, 0 = eye5) fills .ref* target registers.");
        Add("refeye", "Conspec", 695, "Number of eye references in the focused target's DNA (classic conspec check).");
        Add("myeye", "Conspec", 711, "Number of eye references in this bot's own DNA.");
        Add("refshoot", "Conspec", 696, "Number of .shoot references in focused target's DNA.");
        Add("myshoot", "Conspec", 712, "Number of .shoot references in this bot's own DNA.");
        Add("refbody", "Vision", 685, "Body size of the organism in the focused eye.");
        Add("refnrg", "Vision", 664, "Energy reserve of the organism in the focused eye.");
        Add("refage", "Vision", 665, "Age of the organism in the focused eye.");
        Add("refvelup", "Vision", 699, "Target's velocity relative to your forward axis (for velocity matching).");
        Add("refveldx", "Vision", 698, "Target's lateral velocity relative to your right axis.");
        Add("refxpos", "Vision", 688, "X position of the organism in the focused eye.");
        Add("refypos", "Vision", 689, "Y position of the organism in the focused eye.");
        Add("refshell", "Vision", 683, "Shell armor of the organism in the focused eye.");
        Add("refslime", "Vision", 682, "Slime coat of the organism in the focused eye.");
        for (var i = 1; i <= 10; i++)
        {
            Add($"out{i}", "Conspec", 800 + i - 1, $"Broadcast register #{i} readable by onlookers as .in{i} (conspeccing handshake).");
            Add($"in{i}", "Conspec", 810 + i - 1, $"Reads the focused target's .out{i} broadcast register.");
            Add($"tout{i}", "Ties", 410 + i - 1, $"Tie broadcast register #{i} sent across active tie.");
            Add($"tin{i}", "Ties", 420 + i - 1, $"Reads tied partner's .tout{i} broadcast register.");
        }

        // Ties & Multibots
        Add("tie", "Ties", 330, "Fire a tie with numeric ID N at the bot in your focused eye (hardens after 20 cycles).");
        Add("deltie", "Ties", 467, "Sever the tie with the given ID.");
        Add("tienum", "Ties", 455, "Select which tie ID subsequent tie commands (.tieloc/.tieval/.fixlen) address.");
        Add("tiepres", "Ties", 454, "ID of the most recently created or addressed tie.");
        Add("tieloc", "Ties", 452, "Tie operation: -1 energy transfer, -6 body transfer, -4 waste, or memory address.");
        Add("tieval", "Ties", 453, "Amount transferred via .tieloc (negative drains target, positive shares energy).");
        Add("stifftie", "Ties", 331, "Stiffness of the selected hardened tie.");
        Add("fixlen", "Ties", 469, "Target spring length for a hardened tie.");
        Add("fixang", "Ties", 468, "Target relative angle for a hardened tie.");
        Add("numties", "Ties", 466, "Number of active ties attached to this bot.");
        Add("multi", "Ties", 470, "Non-zero when this bot belongs to a hardened multibot organism.");
        Add("readtie", "Ties", 471, "Select tie ID to populate .tref* partner registers.");
        Add("sharenrg", "Ties", 830, "Percent of energy shared equally across hardened multibot ties.");
        Add("sharewaste", "Ties", 831, "Percent of waste shared across hardened multibot ties.");
        Add("shareshell", "Ties", 832, "Percent of shell shared across hardened multibot ties.");
        Add("shareslime", "Ties", 833, "Percent of slime shared across hardened multibot ties.");

        // Viruses
        Add("mkvirus", "Viruses", 335, "Copy gene number N into viral assembly buffer (starts .vtimer countdown).");
        Add("vtimer", "Viruses", 337, "Countdown ticks until assembled virus is ready to fire (1 = ready).");
        Add("vshoot", "Viruses", 338, "Launch the assembled -7 virus packet with power/range N.");
        Add("dnalen", "Genome", 336, "Total DNA length in base pairs.");
        Add("genes", "Genome", 339, "Number of genes in this bot's genome.");
        Add("delgene", "Genome", 340, "Delete gene number N from this bot's genome.");
        Add("thisgene", "Genome", 341, "1-based index of the currently executing gene.");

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
