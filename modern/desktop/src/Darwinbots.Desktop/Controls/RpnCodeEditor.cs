using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Controls;

/// <summary>
/// AvaloniaEdit-backed Darwinbots 2 RPN DNA IDE with syntax highlighting,
/// inline sysvar hover tooltips, and live static diagnostics for stack underflows
/// and mismatched cond/start/stop blocks.
/// </summary>
public sealed class RpnCodeEditor : UserControl
{
    private readonly TextEditor _editor;
    private readonly TextBlock _hoverHint;
    private readonly TextBlock _metricsBadge;
    private readonly ItemsControl _diagnosticsList;
    private bool _suppressEvent;

    public event EventHandler? TextChanged;

    public RpnCodeEditor()
    {
        _editor = new TextEditor
        {
            Name = "AvaloniaRpnTextEditor",
            ShowLineNumbers = true,
            WordWrap = false,
            FontFamily = DesktopFonts.Editor,
            FontSize = 13,
            Background = new SolidColorBrush(Color.Parse("#242C32")),
            Foreground = new SolidColorBrush(Color.Parse("#EDF3F6")),
            LineNumbersForeground = new SolidColorBrush(Color.Parse("#8A9AA6")),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Padding = new Thickness(6),
        };
        _editor.TextArea.TextView.LineTransformers.Add(new RpnSyntaxColorizer());
        _editor.TextChanged += (_, _) =>
        {
            RefreshAnalysis();
            if (!_suppressEvent) TextChanged?.Invoke(this, EventArgs.Empty);
        };
        _editor.TextArea.TextView.PointerMoved += OnEditorPointerMoved;
        _editor.TextArea.Caret.PositionChanged += (_, _) => UpdateCaretHint();

        _metricsBadge = new TextBlock
        {
            Name = "RpnMetricsBadge",
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#7EE787")),
            VerticalAlignment = VerticalAlignment.Center,
            Text = "0 bp · 0 genes · ✓ Clean",
        };

        _hoverHint = new TextBlock
        {
            Name = "RpnHoverHint",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#9FB3C8")),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Text = "Hover any DB2 sysvar (.eye5, .up, .shoot, .repro, .tieloc) for inline reference.",
        };

        _diagnosticsList = new ItemsControl
        {
            Name = "RpnDiagnosticsList",
        };

        var headerTitle = new TextBlock
        {
            Text = "DB2 RPN IDE",
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            LetterSpacing = 1.0,
            Foreground = new SolidColorBrush(Color.Parse("#7ED0C1")),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(_metricsBadge, 1);
        _metricsBadge.HorizontalAlignment = HorizontalAlignment.Right;

        var headerBar = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#343E46")),
            BorderBrush = new SolidColorBrush(Color.Parse("#53636F")),
            BorderThickness = new Thickness(1, 1, 1, 0),
            CornerRadius = new CornerRadius(6, 6, 0, 0),
            Padding = new Thickness(10, 5),
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                ColumnSpacing = 12,
                Children = { headerTitle, _metricsBadge },
            },
        };

        var editorFrame = new Border
        {
            BorderBrush = new SolidColorBrush(Color.Parse("#53636F")),
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.Parse("#242C32")),
            Child = _editor,
        };
        Grid.SetRow(editorFrame, 1);

        var footer = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#343E46")),
            BorderBrush = new SolidColorBrush(Color.Parse("#53636F")),
            BorderThickness = new Thickness(1, 0, 1, 1),
            CornerRadius = new CornerRadius(0, 0, 6, 6),
            Padding = new Thickness(10, 6),
            Child = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    _hoverHint,
                    new ScrollViewer
                    {
                        MaxHeight = 84,
                        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                        Content = _diagnosticsList,
                    },
                },
            },
        };
        Grid.SetRow(footer, 2);

        var layout = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Children = { headerBar, editorFrame, footer },
        };
        Content = layout;
        RefreshAnalysis();
    }

    public string Text
    {
        get => _editor.Text ?? string.Empty;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_editor.Text, next, StringComparison.Ordinal)) return;
            _suppressEvent = true;
            try
            {
                _editor.Text = next;
                RefreshAnalysis();
            }
            finally
            {
                _suppressEvent = false;
            }
        }
    }

    public bool IsReadOnly
    {
        get => _editor.IsReadOnly;
        set => _editor.IsReadOnly = value;
    }

    public DnaAnalysisReport LatestReport { get; private set; } = DnaStaticAnalyzer.Analyze(string.Empty);

    private void RefreshAnalysis()
    {
        var report = DnaStaticAnalyzer.Analyze(_editor.Text);
        LatestReport = report;
        var warningCount = report.Diagnostics.Count;
        _metricsBadge.Text = warningCount == 0
            ? $"{report.BasePairs} bp · {report.Genes.Count} genes · Clean"
            : $"{report.BasePairs} bp · {report.Genes.Count} genes · {warningCount} warning{(warningCount == 1 ? "" : "s")}";
        _metricsBadge.Foreground = new SolidColorBrush(Color.Parse(
            report.Diagnostics.Any(d => d.Severity == DnaDiagnosticSeverity.Error) ? "#FF7B72"
            : warningCount > 0 ? "#F2CC60"
            : "#7EE787"));

        var items = new List<Control>();
        foreach (var diagnostic in report.Diagnostics.Take(12))
        {
            var color = diagnostic.Severity == DnaDiagnosticSeverity.Error ? "#FF7B72" : "#F2CC60";
            items.Add(new TextBlock
            {
                Text = $"Line {diagnostic.Line} [{diagnostic.Code}]: {diagnostic.Message}",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.Parse(color)),
                TextWrapping = TextWrapping.Wrap,
            });
        }
        _diagnosticsList.ItemsSource = items;
    }

    private void OnEditorPointerMoved(object? sender, PointerEventArgs e)
    {
        var point = e.GetPosition(_editor.TextArea.TextView) + _editor.TextArea.TextView.ScrollOffset;
        var position = _editor.TextArea.TextView.GetPositionFloor(point);
        if (position is not { } pos)
        {
            ToolTip.SetTip(_editor, null);
            return;
        }
        var token = ExtractTokenAt(pos.Line, pos.Column);
        var info = DnaStaticAnalyzer.TryGetDocumentation(token);
        if (info is null)
        {
            ToolTip.SetTip(_editor, null);
            return;
        }
        var addr = info.Address.HasValue ? $" (addr {info.Address})" : string.Empty;
        var tip = $"{info.Name}{addr} · {info.Category}\n{info.Summary}";
        ToolTip.SetTip(_editor, tip);
        _hoverHint.Text = $"{info.Name}{addr}: {info.Summary}";
    }

    private void UpdateCaretHint()
    {
        var loc = _editor.TextArea.Caret.Location;
        var token = ExtractTokenAt(loc.Line, loc.Column);
        var info = DnaStaticAnalyzer.TryGetDocumentation(token);
        if (info is not null)
        {
            var addr = info.Address.HasValue ? $" (addr {info.Address})" : string.Empty;
            _hoverHint.Text = $"{info.Name}{addr}: {info.Summary}";
        }
    }

    private string? ExtractTokenAt(int lineNumber, int column)
    {
        var doc = _editor.Document;
        if (doc is null || lineNumber < 1 || lineNumber > doc.LineCount) return null;
        var line = doc.GetLineByNumber(lineNumber);
        var text = doc.GetText(line);
        var idx = Math.Clamp(column - 1, 0, Math.Max(0, text.Length - 1));
        if (text.Length == 0 || char.IsWhiteSpace(text[idx])) return null;

        var start = idx;
        while (start > 0 && !char.IsWhiteSpace(text[start - 1])) start--;
        var end = idx;
        while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
        return text[start..end];
    }

    private sealed class RpnSyntaxColorizer : DocumentColorizingTransformer
    {
        private static readonly IBrush FlowBrush = new SolidColorBrush(Color.Parse("#D2A8FF"));
        private static readonly IBrush SysvarBrush = new SolidColorBrush(Color.Parse("#39D0D8"));
        private static readonly IBrush StoreBrush = new SolidColorBrush(Color.Parse("#F2CC60"));
        private static readonly IBrush OperatorBrush = new SolidColorBrush(Color.Parse("#79C0FF"));
        private static readonly IBrush NumberBrush = new SolidColorBrush(Color.Parse("#7EE787"));
        private static readonly IBrush DefBrush = new SolidColorBrush(Color.Parse("#FFA657"));
        private static readonly IBrush CommentBrush = new SolidColorBrush(Color.Parse("#8B949E"));

        private static readonly HashSet<string> FlowKeywords = new(StringComparer.OrdinalIgnoreCase)
        {
            "cond", "start", "else", "stop", "stopd", "end",
        };
        private static readonly HashSet<string> StoreKeywords = new(StringComparer.OrdinalIgnoreCase)
        {
            "store", "inc", "dec", "addstore", "substore", "multstore", "divstore",
            "ceilstore", "floorstore", "rndstore", "sgnstore", "absstore", "sqrstore", "negstore",
            "+=", "-=", "*=", "/=",
        };
        private static readonly HashSet<string> OpKeywords = new(StringComparer.OrdinalIgnoreCase)
        {
            "add", "sub", "mult", "div", "mod", "rnd", "sgn", "abs", "dup", "drop", "swap", "over", "clear",
            "and", "or", "xor", "not", "true", "false", "angle", "dist", "ceil", "floor", "sqr", "sqrt", "pow", "sin", "cos",
            "=", "!=", "<", ">", "<=", ">=", "%=", "!%=", "~=", "!~=",
        };

        private static readonly Regex TokenRegex = new(@"\S+", RegexOptions.Compiled);

        protected override void ColorizeLine(DocumentLine line)
        {
            var text = CurrentContext.Document.GetText(line);
            if (string.IsNullOrEmpty(text)) return;

            var commentIdx = text.IndexOf('\'');
            var codeText = commentIdx >= 0 ? text[..commentIdx] : text;
            var lineStart = line.Offset;

            foreach (Match match in TokenRegex.Matches(codeText))
            {
                var token = match.Value;
                var start = lineStart + match.Index;
                var end = start + match.Length;

                if (token.Equals("def", StringComparison.OrdinalIgnoreCase))
                {
                    ApplyStyle(start, end, DefBrush, FontWeight.Bold, FontStyle.Normal);
                }
                else if (FlowKeywords.Contains(token))
                {
                    ApplyStyle(start, end, FlowBrush, FontWeight.Bold, FontStyle.Normal);
                }
                else if (StoreKeywords.Contains(token))
                {
                    ApplyStyle(start, end, StoreBrush, FontWeight.Bold, FontStyle.Normal);
                }
                else if (token.StartsWith("*.", StringComparison.Ordinal) || token.StartsWith('.'))
                {
                    ApplyStyle(start, end, SysvarBrush, FontWeight.Normal, FontStyle.Normal);
                }
                else if (OpKeywords.Contains(token))
                {
                    ApplyStyle(start, end, OperatorBrush, FontWeight.Normal, FontStyle.Normal);
                }
                else if (int.TryParse(token, out _))
                {
                    ApplyStyle(start, end, NumberBrush, FontWeight.Normal, FontStyle.Normal);
                }
            }

            if (commentIdx >= 0)
            {
                ApplyStyle(lineStart + commentIdx, lineStart + text.Length, CommentBrush, FontWeight.Normal, FontStyle.Italic);
            }
        }

        private void ApplyStyle(int start, int end, IBrush brush, FontWeight weight, FontStyle style)
        {
            ChangeLinePart(start, end, element =>
            {
                element.TextRunProperties.SetForegroundBrush(brush);
                var tf = element.TextRunProperties.Typeface;
                element.TextRunProperties.SetTypeface(new Typeface(tf.FontFamily, style, weight, tf.Stretch));
            });
        }
    }
}
