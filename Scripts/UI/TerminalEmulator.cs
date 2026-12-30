using UsurperRemake.Utils;
using UsurperRemake.BBS;
using UsurperRemake.Systems;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Text;
using System.Linq;

public partial class TerminalEmulator
{
    private const int COLUMNS = 80;
    private const int ROWS = 25;

    private readonly object? display = null;   // Legacy UI display - always null in console mode
    private readonly object? inputLine = null; // Legacy UI input - always null in console mode

    private Queue<string> outputBuffer = new Queue<string>();
    private int cursorX = 0, cursorY = 0;
    private string currentColor = "white";

    // BBS 80x25 pagination — tracks lines written since last screen clear or user input
    private int _bbsLineCount = 0;
    private const int BBS_PAGE_LIMIT = 23; // Leave 2 rows for "-- More --" prompt

    // BBS idle timeout warning tracking
    private bool _idleWarningShown = false;

    // BBS disconnect detection — consecutive empty reads from a dead connection
    private int _consecutiveEmptyInputs = 0;
    private const int MAX_CONSECUTIVE_EMPTY_INPUTS = 5;

    // Output capture — when enabled, Write/WriteLine append ANSI text to this buffer
    // Used by group combat to capture action output for broadcasting to other players
    private StringBuilder? _captureBuffer;
    public void StartCapture() => _captureBuffer = new StringBuilder();
    public string? StopCapture() { var result = _captureBuffer?.ToString(); _captureBuffer = null; return result; }
    /// <summary>1.3.3: true while a capture runs (its text reaches group followers from the capture).</summary>
    public bool IsCapturing => _captureBuffer != null;

    // Keep a menu and the reader's input out of the combat transcript. Resume the
    // same capture afterwards, including when the reader disconnects at the prompt.
    internal async Task<string> PrivateChoice(Func<Task<string>> prompt)
    {
        if (!IsCapturing) return await prompt();
        var saved = _captureBuffer;
        _captureBuffer = null;
        var menu = Loc.BeginRecording();
        try { return await prompt(); }
        finally
        {
            Loc.EndRecording(menu);
            _captureBuffer = saved;
        }
    }

    /// <summary>
    /// Show "-- More --" prompt and wait for keypress in BBS door mode.
    /// Resets the line counter so the next page of output can begin.
    /// </summary>
    private void ShowBBSMorePrompt()
    {
        if (ShouldUseBBSAdapter())
        {
            BBSTerminalAdapter.Instance!.Write("-- More --", "bright_yellow");
            BBSTerminalAdapter.Instance!.GetInput("").GetAwaiter().GetResult();
        }
        else
        {
            // Console/stdio BBS mode
            if (DoorMode.ShouldUseAnsiOutput)
                Console.Write($"\x1b[{GetAnsiColorCode("bright_yellow")}m-- More --\x1b[0m");
            else
            {
                var old = Console.ForegroundColor;
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.Write("-- More --");
                Console.ForegroundColor = old;
            }

            if (Console.IsInputRedirected)
                Console.In.ReadLine();
            else
                Console.ReadLine();
        }
        _bbsLineCount = 0;
    }

    // Stream-based I/O for MUD server mode (each session gets its own reader/writer)
    private StreamReader? _streamReader;
    private StreamWriter? _streamWriter;
    internal readonly object _streamWriterLock = new object(); // Protects all _streamWriter.Write calls
    private readonly SemaphoreSlim _streamReadLock = new(1, 1); // Serializes all _streamReader reads

    // Tracks whether the previous input character was \r so we can discard the
    // following \n in a \r\n pair (standard NVT telnet: \r\n = single newline).
    // Without this, Mudlet (and most MUD clients) trigger two empty line returns
    // per Enter press because they send \r\n as the line terminator.
    private bool _prevInputWasCR = false;

    /// <summary>
    /// When true, ReadLineInteractiveAsync echoes characters, backspace, and Enter
    /// back to the TCP stream. Set true ONLY for direct raw-TCP MUD connections
    /// (Mudlet, TinTin++, VIP Mud) where the server sent IAC WILL ECHO and the
    /// client disabled its local echo.
    ///
    /// For SSH relay connections (web terminal, direct SSH) the SSH PTY already
    /// echoes every keystroke. If the server echoes too, every character appears
    /// twice. Leave false for all AUTH-header relay sessions.
    /// </summary>
    public bool ServerEchoes { get; set; } = false;

    /// <summary>v1.0.6: the text on the current output line, used to redraw the real prompt after a mid-input message.</summary>
    private readonly OutputLineTracker _lineTracker = new();

    /// <summary>Returns true when this terminal is backed by a TCP stream (MUD mode).</summary>
    public bool IsStreamBacked => _streamWriter != null;

    /// <summary>Internal accessor for the stream writer, used by spectator mode to register streams.</summary>
    internal StreamWriter? StreamWriterInternal => _streamWriter;

    /// <summary>
    /// When true, output to the TCP stream is encoded as CP437 (classic DOS/telnet encoding)
    /// instead of UTF-8. Used for raw-TCP MUD client connections that expect CP437.
    /// </summary>
    public bool UseCp437 { get; set; } = false;

    /// <summary>
    /// When true, strip all ANSI escape codes and box-drawing characters before writing
    /// to the TCP stream. Used for screen-reader MUD clients (e.g. VIP Mud) that cannot
    /// parse ANSI art and read the escape sequences aloud as garbled text.
    /// </summary>
    public bool IsPlainText { get; set; } = false;

    /// <summary>
    /// Convert a string to plain ASCII for screen-reader clients:
    ///   1. Strip [colorname]...[/] markup tags (keep inner text)
    ///   2. Strip ANSI escape sequences (\x1b[...m)
    ///   3. Replace box-drawing characters with ASCII equivalents
    /// </summary>
    private static string ToPlainText(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        var sb = new System.Text.StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            // Strip ANSI escape sequences (\x1b[...m)
            if (text[i] == '\x1b' && i + 1 < text.Length && text[i + 1] == '[')
            {
                i += 2;
                while (i < text.Length && (char.IsDigit(text[i]) || text[i] == ';')) i++;
                if (i < text.Length) i++; // consume the final letter (m, A, B, etc.)
                continue;
            }

            // Strip [colorname]...[/] or [/] markup tags
            if (text[i] == '[')
            {
                int j = text.IndexOf(']', i + 1);
                if (j > i)
                {
                    string tag = text.Substring(i + 1, j - i - 1);
                    if (tag == "/" || System.Text.RegularExpressions.Regex.IsMatch(
                            tag, @"^[a-z_]+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    {
                        i = j + 1;
                        continue;
                    }
                }
            }

            // Replace box-drawing characters with ASCII
            char c = text[i] switch
            {
                '╔' or '╗' or '╚' or '╝' or '╠' or '╣' or '╦' or '╩' or '╬' or
                '┌' or '┐' or '└' or '┘' or '├' or '┤' or '┬' or '┴' or '┼' => '+',
                '═' or '─' or '━' or '─' => '-',
                '║' or '│' or '┃' => '|',
                '★' => '*',
                _ => text[i]
            };
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private static System.Text.Encoding? _cp437Encoding;
    private static System.Text.Encoding Cp437Encoding
    {
        get
        {
            if (_cp437Encoding == null)
            {
                System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
                _cp437Encoding = System.Text.Encoding.GetEncoding(437,
                    new System.Text.EncoderReplacementFallback("?"),
                    new System.Text.DecoderReplacementFallback("?"));
            }
            return _cp437Encoding;
        }
    }

    /// <summary>
    /// Replace Unicode characters that have no CP437 equivalent with visually similar
    /// ASCII/CP437 alternatives before encoding. Characters that ARE in CP437 (like ═ ║ ╔ etc.)
    /// pass through unchanged and are correctly encoded by Encoding.GetEncoding(437).
    /// </summary>
    private static string PreTranslateCp437(string text)
    {
        if (!text.Any(c => c > 127)) return text; // fast path: all ASCII, nothing to translate
        var sb = new System.Text.StringBuilder(text.Length);
        foreach (char c in text)
        {
            sb.Append(c switch
            {
                '━' => '═',  // heavy horizontal → double horizontal
                '┃' => '║',  // heavy vertical → double vertical
                '┄' or '┅' or '┈' or '┉' or '╌' or '╍' => '-',
                '┆' or '┇' or '┊' or '┋' or '╎' or '╏' => '|',
                '★' or '☆' => '*',
                '●' or '○' or '◉' => '*',
                '→' => '>',
                '←' => '<',
                '↑' => '^',
                '↓' => 'v',
                '…' => '.',
                '\u2019' or '\u2018' => '\'',  // curly single quotes
                '\u201C' or '\u201D' => '"',   // curly double quotes
                '\u2014' => '-',               // em dash
                '\u2013' => '-',               // en dash
                // v0.65.12 (loc audit): Hungarian double-acute vowels do not
                // exist in CP437 and were degrading to '?' on BBS terminals --
                // 7,500+ occurrences across 24% of hu.json. Hungarians read
                // the umlaut forms without difficulty; '?' is unreadable.
                '\u0151' => '\u00F6',               // \u0151
                '\u0171' => '\u00FC',               // \u0171
                '\u0150' => '\u00D6',               // \u0150
                '\u0170' => '\u00DC',               // \u0170
                _ => c
            });
        }
        return sb.ToString();
    }

    /// <summary>
    /// Write an ANSI string to the TCP stream encoded as CP437 bytes.
    /// Bypasses the StreamWriter's UTF-8 encoding by writing directly to BaseStream.
    /// Spectators always receive the original UTF-8 string.
    /// </summary>
    private void WriteCp437ToStream(string ansi, string? spectatorAnsi = null)
    {
        _lineTracker.Track(ansi); // bypasses the tracking writer, so track here
        var translated = PreTranslateCp437(ansi);
        var bytes = Cp437Encoding.GetBytes(translated);
        _streamWriter!.BaseStream.Write(bytes, 0, bytes.Length);
        _streamWriter.BaseStream.Flush();
        ForwardToSpectators(spectatorAnsi ?? ansi);
    }

    // Spectator mode: output is duplicated to all spectator terminals in real-time
    private readonly List<TerminalEmulator> _spectatorTerminals = new();
    private readonly object _spectatorLock = new object();

    /// <summary>
    /// When set, GetInput() runs a background pump that calls this function every ~100ms
    /// to check for incoming messages. Returns a pre-formatted ANSI string, or null if empty.
    /// Only used in MUD stream mode for real-time chat delivery.
    /// </summary>
    public Func<string?>? MessageSource { get; set; }

    // A grouped player is already reading an empty prompt when the leader opens
    // a turn or loot choice. Restore that live prompt after chat, including its time left.
    private Func<string>? _followerPrompt;
    internal void SetFollowerPrompt(Func<string>? build)
    {
        lock (_streamWriterLock)
        {
            _followerPrompt = build;
            if (build != null) Write(build(), "bright_white");
        }
    }

    /// <summary>
    /// Default constructor for console mode (single-player, BBS door).
    /// </summary>
    public TerminalEmulator() { }

    /// <summary>
    /// 1.3.9: runs <paramref name="action"/> holding the writer lock, after flushing any pending text,
    /// so bytes another thread writes straight to this terminal's stream (a GMCP frame for a grouped
    /// player) never land inside a text write. The action must not take this lock again from another
    /// thread or wait on one that does.
    /// </summary>
    internal void RunUnderWriterLock(Action action)
    {
        lock (_streamWriterLock)
        {
            try { _streamWriter?.Flush(); }
            catch (System.IO.IOException) { }
            catch (ObjectDisposedException) { }
            action();
        }
    }

    /// <summary>
    /// Create a stream-backed terminal for MUD server sessions.
    /// Each player session gets its own TerminalEmulator connected to their TCP stream.
    /// </summary>
    public TerminalEmulator(System.IO.Stream inputStream, System.IO.Stream outputStream)
    {
        _streamReader = new StreamReader(inputStream, System.Text.Encoding.UTF8);
        _streamWriter = new LineTrackingStreamWriter(outputStream, new System.Text.UTF8Encoding(false), _lineTracker)
        {
            AutoFlush = true,
            NewLine = "\r\n" // Telnet/terminal convention
        };
    }
    
    // Static instance property for compatibility
    // In MUD mode, per-session terminal is stored in SessionContext
    private static TerminalEmulator? _fallbackInstance;
    public static TerminalEmulator Instance
    {
        get
        {
            var ctx = UsurperRemake.Server.SessionContext.Current;
            if (ctx?.Terminal != null) return ctx.Terminal;
            return _fallbackInstance!;
        }
        private set
        {
            var ctx = UsurperRemake.Server.SessionContext.Current;
            if (ctx != null) ctx.Terminal = value;
            else _fallbackInstance = value;
        }
    }
    
    // ANSI color mappings - hex strings for terminal output
    private readonly Dictionary<string, string> ansiColors = new Dictionary<string, string>
    {
        { "black", "000000" },
        { "darkred", "800000" },
        { "dark_red", "800000" },
        { "darkgreen", "008000" },
        { "dark_green", "008000" },
        { "darkyellow", "808000" },
        { "dark_yellow", "808000" },
        { "brown", "808000" },
        { "darkblue", "000080" },
        { "dark_blue", "000080" },
        { "darkmagenta", "800080" },
        { "dark_magenta", "800080" },
        { "darkcyan", "008080" },
        { "dark_cyan", "008080" },
        { "gray", "C0C0C0" },
        { "darkgray", "808080" },
        { "dark_gray", "808080" },
        { "red", "FF0000" },
        { "green", "00FF00" },
        { "yellow", "FFFF00" },
        { "blue", "0000FF" },
        { "magenta", "FF00FF" },
        { "cyan", "00FFFF" },
        { "white", "FFFFFF" },
        { "bright_white", "FFFFFF" },
        { "bright_red", "FF6060" },
        { "bright_green", "60FF60" },
        { "bright_yellow", "FFFF60" },
        { "bright_blue", "6060FF" },
        { "bright_magenta", "FF60FF" },
        { "bright_cyan", "60FFFF" }
    };
    
    /// <summary>1.3.24: a BBS door's single-key read does not show the key; every other read does (or the client did).</summary>
    internal bool KeyReadIsSilent => (_streamWriter == null || _streamReader == null) && ShouldUseBBSAdapter();

    /// <summary>
    /// Returns true when running in BBS socket mode (non-local, non-stdio).
    /// In this case, all I/O must go through BBSTerminalAdapter → SocketTerminal
    /// instead of Console, because Console output goes to the hidden local window.
    /// </summary>
    private bool ShouldUseBBSAdapter()
    {
        return display == null
            && BBSTerminalAdapter.Instance != null
            && DoorMode.SessionInfo?.CommType != ConnectionType.Local;
    }

    public void _Ready()
    {
        Instance = this; // Set static instance for compatibility
        // display and inputLine remain null — all I/O goes through console/BBS adapter
    }

    private void SetupDisplay()
    {
        // No-op in console mode
    }

    private void SetupInput()
    {
        // No-op in console mode
    }
    
    // Combat translations must match the bytes after markup and row wrapping.
    private static void AppendCapturedLine(StringBuilder buffer, string text, string color)
    {
        buffer.Append($"\x1b[{GetAnsiColorCode(color)}m");
        AppendCapturedContent(buffer, text);
    }

    private static void AppendCapturedContent(StringBuilder buffer, string text)
    {
        if (text.Contains("[") && text.Contains("[/]"))
            RenderMarkupToStringBuilder(buffer, text);
        else
            buffer.Append(text);
        buffer.AppendLine("\x1b[0m");
    }

    // WriteLine inherits the current color. Match the content after its ANSI prefix,
    // keeping that prefix and any colors inside the translated sentence intact.
    internal static (string original, string replacement)? CapturedTranslation(
        string captured, IEnumerable<string> rows, string translation)
    {
        var buffer = new StringBuilder();
        int start = -1, end = -1;
        foreach (string row in rows)
        {
            buffer.Clear();
            AppendCapturedContent(buffer, row);
            string content = buffer.ToString();
            if (start < 0)
            {
                start = captured.IndexOf(content, StringComparison.Ordinal);
                if (start < 0) return null;
                end = start + content.Length;
                continue;
            }

            // A wrapped message starts its next row with another base color.
            if (!captured.AsSpan(end).StartsWith("\x1b[")) return null;
            int next = captured.IndexOf('m', end + 2);
            if (next < 0 || !captured.AsSpan(next + 1).StartsWith(content, StringComparison.Ordinal)) return null;
            end = next + 1 + content.Length;
        }
        if (start < 0) return null;
        buffer.Clear();
        AppendCapturedContent(buffer, translation);
        return (captured[start..end], buffer.ToString());
    }

    public void WriteLine(string text, string color = "white") => WriteLineCore(text, color, capture: true);

    // Keep the complete row, including color codes and its newline, out of group broadcasts.
    internal void WritePrivateLine(string text, string color = "white") => WriteLineCore(text, color, capture: false);

    private void WriteLineCore(string text, string color, bool capture)
    {
        Column = 0;
        RowsSinceClear += 1 + (text?.Count(c => c == '\n') ?? 0);
        // Capture output for group combat broadcasting
        if (capture && _captureBuffer != null)
        {
            AppendCapturedLine(_captureBuffer, text, color);
        }

        // BBS 80x25 pagination — pause before overflow (only in BBS door mode, not MUD stream)
        if (_streamWriter == null && display == null && DoorMode.IsInDoorMode && _bbsLineCount >= BBS_PAGE_LIMIT)
        {
            ShowBBSMorePrompt();
        }

        if (_streamWriter != null)
        {
            // MUD stream mode — write ANSI-colored output to TCP stream
            WriteLineToStream(text, color);
        }
        // display is always null in console mode
        else if (ShouldUseBBSAdapter())
        {
            // BBS socket mode - route through BBSTerminalAdapter → SocketTerminal
            BBSTerminalAdapter.Instance!.WriteLine(text, color);
            _bbsLineCount++;
        }
        else
        {
            // Console fallback - parse and render inline color tags
            WriteLineWithColors(text, color);
            _bbsLineCount++;
        }
    }

    /// <summary>
    /// Console-mode output with inline color tag parsing
    /// Handles [colorname]text[/] format for console output
    /// </summary>
    private void WriteLineWithColors(string text, string baseColor)
    {
        if (string.IsNullOrEmpty(text))
        {
            Console.WriteLine();
            return;
        }

        // In door/online mode, use ANSI escape codes since Console.ForegroundColor doesn't travel through SSH
        if (DoorMode.ShouldUseAnsiOutput)
        {
            if (!text.Contains("[") || !text.Contains("[/]"))
            {
                Console.Write($"\x1b[{GetAnsiColorCode(baseColor)}m");
                Console.WriteLine(text);
                Console.Write("\x1b[0m");
            }
            else
            {
                Console.Write($"\x1b[{GetAnsiColorCode(baseColor)}m");
                WriteMarkupToConsoleAnsi(text);
                Console.WriteLine();
                Console.Write("\x1b[0m");
            }
            return;
        }

        // Check if text contains color tags
        if (!text.Contains("[") || !text.Contains("[/]"))
        {
            // No tags, just output with base color
            var oldColor = Console.ForegroundColor;
            Console.ForegroundColor = ColorNameToConsole(baseColor);
            Console.WriteLine(text);
            Console.ForegroundColor = oldColor;
            return;
        }

        // Parse and render with colors
        var savedColor = Console.ForegroundColor;
        Console.ForegroundColor = ColorNameToConsole(baseColor);
        WriteMarkupToConsole(text);
        Console.WriteLine();
        Console.ForegroundColor = savedColor;
    }

    /// <summary>
    /// Parse inline [colorname]text[/] markup and output to console with colors
    /// </summary>
    private void WriteMarkupToConsole(string text)
    {
        var oldColor = Console.ForegroundColor;
        int pos = 0;

        while (pos < text.Length)
        {
            // Look for opening color tag [colorname]
            var tagMatch = System.Text.RegularExpressions.Regex.Match(
                text.Substring(pos), @"^\[([a-z_]+)\]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            if (tagMatch.Success)
            {
                string colorName = tagMatch.Groups[1].Value;
                var color = ColorNameToConsole(colorName);
                pos += tagMatch.Length;

                // Find content and closing tag
                int depth = 1;
                int contentStart = pos;
                int contentEnd = pos;

                while (pos < text.Length && depth > 0)
                {
                    // Check for [/]
                    if (pos + 2 <= text.Length - 1 && text[pos] == '[' && text[pos + 1] == '/' && text[pos + 2] == ']')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            contentEnd = pos;
                            pos += 3;
                            break;
                        }
                        pos += 3;
                        continue;
                    }

                    // Check for nested opening tag
                    var nestedMatch = System.Text.RegularExpressions.Regex.Match(
                        text.Substring(pos), @"^\[([a-z_]+)\]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (nestedMatch.Success)
                    {
                        depth++;
                        pos += nestedMatch.Length;
                        continue;
                    }

                    pos++;
                }

                // Render content with color
                string content = text.Substring(contentStart, contentEnd - contentStart);
                Console.ForegroundColor = color;
                WriteMarkupToConsole(content); // Recursive for nested tags
                Console.ForegroundColor = oldColor;
                continue;
            }

            // Check for stray [/]
            if (pos + 2 <= text.Length - 1 && text[pos] == '[' && text[pos + 1] == '/' && text[pos + 2] == ']')
            {
                pos += 3;
                continue;
            }

            // Regular character
            Console.Write(text[pos]);
            pos++;
        }

        Console.ForegroundColor = oldColor;
    }

    /// <summary>
    /// Convert simplified [colorname]text[/] markup to ANSI color codes for terminal output
    /// </summary>
    private string ConvertSimplifiedColorToBBCode(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        // Replace [colorname] with [color=#hex] using actual hex values from ansiColors
        text = System.Text.RegularExpressions.Regex.Replace(
            text,
            @"\[([a-z_]+)\]",
            match =>
            {
                string colorName = match.Groups[1].Value;
                if (ansiColors.TryGetValue(colorName, out string? hex))
                {
                    return $"[color=#{hex}]";
                }
                // Fallback to white if color not found
                return $"[color=#{ansiColors["white"]}]";
            }
        );

        // Replace [/] with [/color]
        text = text.Replace("[/]", "[/color]");

        return text;
    }
    
    // Overload for cases with no text parameter
    public void WriteLine()
    {
        WriteLine("", currentColor);
    }

    // Overload for single string parameter - uses currentColor set by SetColor()
    public void WriteLine(string text)
    {
        WriteLine(text, currentColor);
    }
    
    /// <summary>
    /// v1.2.5: the visible column the next Write lands on: the width written since the last line end
    /// (ANSI sequences and [colour] markup not counted). The stat tails use it to wrap at 79 columns.
    /// v1.3.8: counted in display columns, so a double width character advances two.
    /// </summary>
    public int Column { get; private set; }

    /// <summary>v1.2.5: rows written since the last ClearScreen; the BBS shop lists size a page by it.</summary>
    public int RowsSinceClear { get; private set; }

    private static readonly System.Text.RegularExpressions.Regex ColumnMarkup =
        new(@"\x1b\[[0-9;?]*[A-Za-z]|\[(?:/|/?[a-z_]+)\]", System.Text.RegularExpressions.RegexOptions.Compiled);

    private void AdvanceColumn(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        int nl = text.LastIndexOf('\n');
        if (nl >= 0) RowsSinceClear += text.Count(c => c == '\n');
        string tail = nl >= 0 ? text.Substring(nl + 1) : text;
        int width = UsurperRemake.UI.TextWidth.Width(ColumnMarkup.Replace(tail, ""));
        Column = nl >= 0 ? width : Column + width;
    }

    public void Write(string text, string? color = null)
    {
        AdvanceColumn(text);
        // Use current color if no color specified
        string effectiveColor = color ?? currentColor;

        // Capture output for group combat broadcasting
        if (_captureBuffer != null)
        {
            if (text.Contains("[") && text.Contains("[/]"))
            {
                _captureBuffer.Append($"\x1b[{GetAnsiColorCode(effectiveColor)}m");
                RenderMarkupToStringBuilder(_captureBuffer, text);
            }
            else
            {
                _captureBuffer.Append($"\x1b[{GetAnsiColorCode(effectiveColor)}m{text}");
            }
        }

        if (_streamWriter != null)
        {
            // MUD stream mode — write ANSI-colored output to TCP stream
            WriteToStream(text, effectiveColor);
        }
        // display is always null in console mode
        else if (ShouldUseBBSAdapter())
        {
            // BBS socket mode - route through BBSTerminalAdapter → SocketTerminal
            BBSTerminalAdapter.Instance!.Write(text, effectiveColor);
        }
        else if (DoorMode.ShouldUseAnsiOutput)
        {
            // In door/online mode, use ANSI escape codes since Console.ForegroundColor doesn't travel through SSH
            // v1.2.8: a text with [colour]...[/] markup is rendered, as WriteLine renders it (same test,
            // same parser); after each pair the colour goes back to the colour of this Write.
            if (text.Contains("[") && text.Contains("[/]"))
                Console.Write(RenderMarkupInColor(text, effectiveColor));
            else
            {
                Console.Write($"\x1b[{GetAnsiColorCode(effectiveColor)}m");
                Console.Write(text);
            }
            // Don't reset here - let next Write/WriteLine handle color
        }
        else
        {
            // Console fallback – approximate ANSI colour mapping
            ConsoleColor oldColor = Console.ForegroundColor;
            Console.ForegroundColor = ColorNameToConsole(effectiveColor);
            // v1.2.8: markup is rendered by the parser WriteLine uses here; it returns to this colour after a pair
            if (text.Contains("[") && text.Contains("[/]"))
                WriteMarkupToConsole(text);
            else
                Console.Write(text);
            Console.ForegroundColor = oldColor;
        }

        cursorX += text.Length;
    }

    /// <summary>
    /// Write raw ANSI escape-coded text directly to the output stream.
    /// Used for pre-rendered ANSI art (e.g. race/class portraits).
    /// </summary>
    public void WriteRawAnsi(string text)
    {
        if (_streamWriter != null)
        {
            lock (_streamWriterLock)
            {
                if (IsPlainText)
                {
                    var plain = ToPlainText(text);
                    _streamWriter.Write(plain);
                    _streamWriter.Flush();
                }
                else if (UseCp437)
                    WriteCp437ToStream(text);
                else
                {
                    _streamWriter.Write(text);
                    _streamWriter.Flush();
                    ForwardToSpectators(text);
                }
            }
        }
        else if (display != null)
        {
            // display is always null in console mode
        }
        else if (ShouldUseBBSAdapter())
        {
            // BBS adapter: pass raw ANSI through without prepending any color codes.
            // The server output already contains its own ANSI escape sequences.
            BBSTerminalAdapter.Instance!.WriteRaw(text);
        }
        else
        {
            // Console mode — raw ANSI pass-through (VT processing required)
            Console.Write(text);
        }
    }

    private ConsoleColor ColorNameToConsole(string colorName)
    {
        var resolved = ColorTheme.Resolve(colorName);
        // Full color map supporting dark_*, bright_*, and base color names
        return resolved?.ToLower() switch
        {
            "black" => ConsoleColor.Black,

            // Red variants
            "dark_red" or "darkred" => ConsoleColor.DarkRed,
            "red" => ConsoleColor.Red,
            "bright_red" => ConsoleColor.Red,

            // Green variants
            "dark_green" or "darkgreen" or "dim_green" => ConsoleColor.DarkGreen,
            "green" => ConsoleColor.Green,
            "bright_green" => ConsoleColor.Green,

            // Yellow/Brown variants
            "dark_yellow" or "darkyellow" or "brown" => ConsoleColor.DarkYellow,
            "yellow" => ConsoleColor.Yellow,
            "bright_yellow" => ConsoleColor.Yellow,

            // Blue variants
            "dark_blue" or "darkblue" => ConsoleColor.DarkBlue,
            "blue" => ConsoleColor.Blue,
            "bright_blue" => ConsoleColor.Blue,

            // Magenta variants
            "dark_magenta" or "darkmagenta" => ConsoleColor.DarkMagenta,
            "magenta" => ConsoleColor.Magenta,
            "bright_magenta" => ConsoleColor.Magenta,

            // Cyan variants
            "dark_cyan" or "darkcyan" => ConsoleColor.DarkCyan,
            "cyan" => ConsoleColor.Cyan,
            "bright_cyan" => ConsoleColor.Cyan,

            // Gray/White variants
            "dark_gray" or "darkgray" => ConsoleColor.DarkGray,
            "gray" or "grey" => ConsoleColor.Gray,
            "white" => ConsoleColor.White,
            "bright_white" => ConsoleColor.White,

            null or _ => ConsoleColor.White
        };
    }

    // ANSI color codes for door mode (when Console.ForegroundColor doesn't work)
    private static readonly Dictionary<string, string> AnsiColorCodes = new()
    {
        { "black", "30" },
        { "red", "31" }, { "bright_red", "91" },
        { "green", "32" }, { "bright_green", "92" },
        { "yellow", "33" }, { "bright_yellow", "93" },
        { "blue", "34" }, { "bright_blue", "94" },
        { "magenta", "35" }, { "bright_magenta", "95" },
        { "cyan", "36" }, { "bright_cyan", "96" },
        { "white", "37" }, { "bright_white", "97" },
        { "gray", "90" }, { "grey", "90" },
        { "darkgray", "90" }, { "dark_gray", "90" },
        { "darkred", "31" }, { "dark_red", "31" },
        { "darkgreen", "32" }, { "dark_green", "32" },
        { "dim_green", "2;32" },
        { "darkyellow", "33" }, { "dark_yellow", "33" }, { "brown", "33" },
        { "darkblue", "34" }, { "dark_blue", "34" },
        { "darkmagenta", "35" }, { "dark_magenta", "35" },
        { "darkcyan", "36" }, { "dark_cyan", "36" }
    };

    /// <summary>
    /// BBS-compatible ANSI codes using bold attribute (SGR 1) for bright colors.
    /// Many BBS terminals (SyncTERM, NetRunner, mTelnet) only support the traditional
    /// "bold + standard color" format (e.g., ESC[1;33m) instead of the extended
    /// bright color codes (ESC[93m). Uses "0;" prefix on standard colors to reset
    /// bold when switching from a bright color.
    /// </summary>
    private static readonly Dictionary<string, string> BbsAnsiColorCodes = new()
    {
        { "black", "0;30" },
        { "red", "0;31" }, { "bright_red", "1;31" },
        { "green", "0;32" }, { "bright_green", "1;32" },
        { "yellow", "0;33" }, { "bright_yellow", "1;33" },
        { "blue", "0;34" }, { "bright_blue", "1;34" },
        { "magenta", "0;35" }, { "bright_magenta", "1;35" },
        { "cyan", "0;36" }, { "bright_cyan", "1;36" },
        { "white", "0;37" }, { "bright_white", "1;37" },
        { "gray", "0;37" }, { "grey", "0;37" },
        { "darkgray", "1;30" }, { "dark_gray", "1;30" },
        { "darkred", "0;31" }, { "dark_red", "0;31" },
        { "darkgreen", "0;32" }, { "dark_green", "0;32" },
        { "dim_green", "0;32" },
        { "darkyellow", "0;33" }, { "dark_yellow", "0;33" }, { "brown", "0;33" },
        { "darkblue", "0;34" }, { "dark_blue", "0;34" },
        { "darkmagenta", "0;35" }, { "dark_magenta", "0;35" },
        { "darkcyan", "0;36" }, { "dark_cyan", "0;36" }
    };

    private static string GetAnsiColorCode(string color)
    {
        var resolved = ColorTheme.Resolve(color);
        var key = resolved?.ToLower() ?? "white";

        // Use BBS-compatible codes (bold for bright) when running as a BBS door
        if (DoorMode.IsInDoorMode)
        {
            if (BbsAnsiColorCodes.TryGetValue(key, out var bbsCode))
                return bbsCode;
            return "0;37"; // Default white
        }

        if (AnsiColorCodes.TryGetValue(key, out var code))
            return code;
        return "37"; // Default white
    }

    /// <summary>
    /// Parse inline [colorname]text[/] markup and output to console using ANSI codes (for door mode)
    /// </summary>
    private void WriteMarkupToConsoleAnsi(string text)
    {
        int pos = 0;

        while (pos < text.Length)
        {
            // Look for opening color tag [colorname]
            var tagMatch = System.Text.RegularExpressions.Regex.Match(
                text.Substring(pos), @"^\[([a-z_]+)\]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            if (tagMatch.Success)
            {
                string colorName = tagMatch.Groups[1].Value;
                pos += tagMatch.Length;

                // Find content and closing tag
                int depth = 1;
                int contentStart = pos;
                int contentEnd = pos;

                while (pos < text.Length && depth > 0)
                {
                    // Check for [/]
                    if (pos + 2 <= text.Length - 1 && text[pos] == '[' && text[pos + 1] == '/' && text[pos + 2] == ']')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            contentEnd = pos;
                            pos += 3;
                            break;
                        }
                        pos += 3;
                        continue;
                    }

                    // Check for nested opening tag
                    var nestedMatch = System.Text.RegularExpressions.Regex.Match(
                        text.Substring(pos), @"^\[([a-z_]+)\]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (nestedMatch.Success)
                    {
                        depth++;
                        pos += nestedMatch.Length;
                        continue;
                    }

                    pos++;
                }

                // Render content with ANSI color
                string content = text.Substring(contentStart, contentEnd - contentStart);
                Console.Write($"\x1b[{GetAnsiColorCode(colorName)}m");
                WriteMarkupToConsoleAnsi(content); // Recursive for nested tags
                Console.Write("\x1b[0m");
                continue;
            }

            // Check for stray [/]
            if (pos + 2 <= text.Length - 1 && text[pos] == '[' && text[pos + 1] == '/' && text[pos + 2] == ']')
            {
                pos += 3;
                continue;
            }

            // Regular character
            Console.Write(text[pos]);
            pos++;
        }
    }

    public void ClearScreen()
    {
        Column = 0;
        RowsSinceClear = 0;
        // Screen reader mode: don't clear the screen — screen readers lose their
        // reading position when the buffer is wiped. Instead, output a separator
        // so the screen reader buffer grows naturally and the user hears each new
        // section announced in order.
        if (GameConfig.ScreenReaderMode)
        {
            // Reset line count FIRST so the separator lines don't trigger
            // BBS pagination ("-- More --") which interrupts the screen reader
            _bbsLineCount = 0;
            cursorX = 0;
            cursorY = 0;
            WriteLine("");
            WriteLine("---");
            WriteLine("");
            return;
        }

        // MUD streaming mode: never wipe the scroll buffer — output flows continuously
        // downward like a real MUD. Location banners print once on entry, then actions
        // and chat accumulate naturally in the terminal history.
        // Exception: when the player opts into auto-look, emit a real ANSI clear for capable
        // (non-plain-text) clients so the location redraw matches single-player. Plain-text /
        // raw-MUD / screen-reader sessions keep their scroll buffer (SR already returned above).
        if (UsurperRemake.BBS.DoorMode.IsMudServerMode)
        {
            _bbsLineCount = 0;
            if (!GameConfig.AutoLook || IsPlainText)
                return;
            // else fall through to the ANSI clear in the _streamWriter block below
        }

        if (_streamWriter != null)
        {
            if (IsPlainText)
            {
                // Plain text / screen-reader mode — never clear; output a separator instead
                lock (_streamWriterLock)
                {
                    _streamWriter.Write("\r\n---\r\n");
                    _streamWriter.Flush();
                }
                return;
            }
            // MUD stream mode — ANSI clear screen
            var clearAnsi = "\x1b[2J\x1b[H";
            lock (_streamWriterLock)
            {
                _streamWriter.Write(clearAnsi);
                _streamWriter.Flush();
            }
            ForwardToSpectators(clearAnsi);
        }
        // display is always null in console mode
        else if (ShouldUseBBSAdapter())
        {
            // BBS socket mode - route through BBSTerminalAdapter → SocketTerminal
            BBSTerminalAdapter.Instance!.ClearScreen();
        }
        else if (DoorMode.ShouldUseAnsiOutput)
        {
            // In door/online mode, use ANSI escape codes instead of Console.Clear()
            // Console.Clear() throws when stdin/stdout are redirected pipes.
            // v0.65.5: when startup painted the terminal dark (DarkTerminalPaint, Unix local
            // terminals only), set black background before the clear so background-color-erase
            // fills the screen dark even on terminals that ignored the OSC 11 default-color set.
            Console.Write(GameConfig.DarkTerminalPaint ? "\x1b[40m\x1b[2J\x1b[H" : "\x1b[2J\x1b[H");
        }
        else
        {
            try
            {
                if (GameConfig.DarkTerminalPaint)
                {
                    // ANSI clear with black BCE. The flag is only ever set on interactive
                    // Unix terminals, where raw ANSI is always safe; Console.Clear() would
                    // clear using the terminal's default (possibly white) background.
                    Console.Write("\x1b[40m\x1b[2J\x1b[H");
                }
                else
                {
                    Console.Clear();
                }
            }
            catch (System.IO.IOException)
            {
                // Fallback to ANSI if Console.Clear fails (redirected I/O)
                Console.Write("\x1b[2J\x1b[H");
            }
        }
        cursorX = 0;
        cursorY = 0;
        _bbsLineCount = 0; // Reset BBS pagination counter
    }

    public void SetCursorPosition(int x, int y)
    {
        cursorX = x;
        cursorY = y;
        // Note: In a full ANSI implementation, this would move cursor
        // For now, we'll just track position for box drawing
    }
    
    // v1.1.13: a line typed at a pause in a line-based mode, handed to the next prompt instead of being lost
    private string? _pendingLine;
    internal bool HasPendingLine => _pendingLine != null;

    // A timed interaction can end while the player is typing. Poll only local state
    // while waiting, then validate against the authoritative state before accepting a line.
    internal sealed record InputGuard(Func<bool> Expired, Func<Task<bool>> Validate);
    internal sealed class InputClosedException : OperationCanceledException { }
    private readonly AsyncLocal<InputGuard?> _inputGuard = new();
    internal InputGuard? CurrentInputGuard { get => _inputGuard.Value; set => _inputGuard.Value = value; }

    public async Task<string> GetInput(string prompt = "> ")
    {
        var guard = CurrentInputGuard;
        string line = await GetInputCore(prompt);
        if (guard != null && !await guard.Validate()) throw new InputClosedException();
        return line;
    }

    private async Task<string> GetInputCore(string prompt)
    {
        // 1.3.9: a web client session's footer values (HP, level, gold, potions, XP) as they are now, before
        // every prompt and pause; a no-op on every other session
        UsurperRemake.Server.GmcpBridge.EmitWebRefreshIfChanged(this);

        // v1.1.13: a command typed at a pause is the answer to this prompt
        if (_pendingLine != null)
        {
            string typed = _pendingLine;
            _pendingLine = null;
            Write(prompt, "bright_white");
            WriteLine(typed, "white");
            return typed;
        }

        // Electron graphical client — signal that we're waiting for input
        if (GameConfig.ElectronMode)
        {
            ElectronBridge.Emit("input_prompt", new { prompt = prompt.Trim() });
        }

        // MUD stream mode - read from TCP stream
        if (_streamWriter != null && _streamReader != null)
        {
            // Check for wizard /force injected commands before blocking on input
            var forceCtx = UsurperRemake.Server.SessionContext.Current;
            if (forceCtx != null)
            {
                var forceServer = UsurperRemake.Server.MudServer.Instance;
                if (forceServer != null && forceServer.ActiveSessions.TryGetValue(forceCtx.Username.ToLowerInvariant(), out var forceSess)
                    && forceSess.ForcedCommands.TryDequeue(out var forcedCmd))
                {
                    Write(prompt, "bright_white");
                    WriteLine(forcedCmd, "bright_magenta");
                    return forcedCmd;
                }
            }

            Write(prompt, "bright_white");

            // Serialize reads — prevents concurrent reads from GroupFollowerLoop
            // and CombatEngine.ProcessGroupedPlayerTurn
            await _streamReadLock.WaitAsync();
            try
            {
                return await ReadLineInteractiveAsync(prompt);
            }
            finally
            {
                _streamReadLock.Release();
            }
        }

        // BBS/Online disconnect and timeout checks
        if (DoorMode.IsInDoorMode || DoorMode.IsOnlineMode)
        {
            // Check for detected disconnection (socket closed, stdin EOF, or repeated empty reads)
            if (DoorMode.IsDisconnected)
            {
                await AutoSaveAndExit("connection lost");
                return "";
            }

            // Check for session time expiry (from drop file TimeLeftMinutes)
            if (DoorMode.IsSessionExpired)
            {
                await HandleSessionExpired();
                return "";
            }

            // Check for idle timeout
            if (DoorMode.IsIdleTimedOut)
            {
                await HandleIdleTimeout();
                return "";
            }

            // Show warning 1 minute before idle timeout
            var idleMinutes = (DateTime.UtcNow - DoorMode.LastInputTime).TotalMinutes;
            if (idleMinutes >= DoorMode.IdleTimeoutMinutes - 1 && !_idleWarningShown)
            {
                WriteLine("", "white");
                foreach (var row in FramedRows(UsurperRemake.Systems.Loc.Get("ui.idle_warning")))
                    WriteLine(row, "bright_yellow");
                WriteLine("", "white");
                _idleWarningShown = true;
            }
        }

        // BBS socket mode - delegate entirely to BBSTerminalAdapter which reads from socket
        if (ShouldUseBBSAdapter())
        {
            _bbsLineCount = 0; // Reset BBS pagination counter on input
            var bbsResult = await BBSTerminalAdapter.Instance!.GetInput(prompt);

            // Only reset idle timer on real input, not empty reads from a dead connection
            if (!string.IsNullOrEmpty(bbsResult))
            {
                DoorMode.LastInputTime = DateTime.UtcNow;
                _idleWarningShown = false;
                _consecutiveEmptyInputs = 0;
            }
            else if (DoorMode.IsDisconnected)
            {
                await AutoSaveAndExit("connection lost");
                return "";
            }
            else
            {
                _consecutiveEmptyInputs++;
                if (_consecutiveEmptyInputs >= MAX_CONSECUTIVE_EMPTY_INPUTS)
                {
                    DoorMode.IsDisconnected = true;
                    await AutoSaveAndExit("connection lost (repeated empty input)");
                    return "";
                }
            }
            return bbsResult;
        }

        Write(prompt, "bright_white");

        // In online/door mode, Console.ReadLine() doesn't handle backspace properly.
        {
            // In online/door mode, Console.ReadLine() doesn't handle backspace properly.
            // On redirected stdin: raw 0x7F/0x08 bytes leak through.
            // On PTY (SSH): .NET console may not process DEL correctly.
            // Use our robust ReadLineWithBackspace() for all remote connections.
            string result;
            if (DoorMode.ShouldUseAnsiOutput || Console.IsInputRedirected)
            {
                result = ReadLineWithBackspace();
            }
            else
            {
                var rawLine = Console.ReadLine();
                if (rawLine == null && (DoorMode.IsInDoorMode || DoorMode.IsOnlineMode))
                    DoorMode.IsDisconnected = true;
                result = rawLine ?? string.Empty;
            }
            _bbsLineCount = 0; // Reset BBS pagination counter on input

            // Update idle timeout tracker for non-BBS door/online modes
            // Only reset on real input — empty reads from dead connections should NOT reset the timer
            if (DoorMode.IsInDoorMode || DoorMode.IsOnlineMode)
            {
                if (!string.IsNullOrEmpty(result))
                {
                    DoorMode.LastInputTime = DateTime.UtcNow;
                    _idleWarningShown = false;
                    _consecutiveEmptyInputs = 0;
                }
                else if (DoorMode.IsDisconnected)
                {
                    await AutoSaveAndExit("connection lost");
                    return "";
                }
                else
                {
                    _consecutiveEmptyInputs++;
                    if (_consecutiveEmptyInputs >= MAX_CONSECUTIVE_EMPTY_INPUTS)
                    {
                        DoorMode.IsDisconnected = true;
                        await AutoSaveAndExit("connection lost (repeated empty input)");
                        return "";
                    }
                }
            }

            return result;
        }
    }

    /// <summary>
    /// v1.2.5: "*** text ***" in rows of at most 79 columns: one row when it fits, else the text word wrapped
    /// with the frame on the first and the last row.
    /// </summary>
    internal static List<string> FramedRows(string text)
    {
        string framed = $"*** {text} ***";
        if (framed.Length <= UsurperRemake.UI.UIHelper.WrapWidth) return new List<string> { framed };
        return UsurperRemake.UI.UIHelper.WordWrap(framed, UsurperRemake.UI.UIHelper.WrapWidth);
    }

    /// <summary>
    /// Handle idle timeout — auto-save and disconnect the player.
    /// </summary>
    private async Task HandleIdleTimeout()
    {
        WriteLine("", "white");
        foreach (var row in FramedRows(UsurperRemake.Systems.Loc.Get("ui.idle_timeout_title")))
            WriteLine(row, "bright_red");
        WriteLine(UsurperRemake.Systems.Loc.Get("ui.idle_no_input", DoorMode.IdleTimeoutMinutes), "yellow");
        WriteLine(UsurperRemake.Systems.Loc.Get("ui.auto_saving_disconnecting"), "yellow");
        await AutoSaveAndExit("idle timeout");
    }

    /// <summary>
    /// Handle session time expiry — auto-save and disconnect the player.
    /// </summary>
    private async Task HandleSessionExpired()
    {
        WriteLine("", "white");
        foreach (var row in FramedRows(UsurperRemake.Systems.Loc.Get("ui.time_limit_title")))
            WriteLine(row, "bright_red");
        WriteLine(UsurperRemake.Systems.Loc.Get("ui.session_expired"), "yellow");
        WriteLine(UsurperRemake.Systems.Loc.Get("ui.auto_saving_disconnecting"), "yellow");
        await AutoSaveAndExit("session time expired");
    }

    /// <summary>1.3.24: the save before the game ends by itself, and what is said of it: "saved" only when the store wrote it.
    /// It goes under AutoSave's key: on a door or online that is the account, and the hero's shown name may be another's.</summary>
    internal static async Task<(string Said, string Color)> SaveBeforeLeaving(Character player)
    {
        try
        {
            if (await UsurperRemake.Systems.SaveSystem.Instance.SaveGame(UsurperRemake.Systems.SaveSystem.AutoSaveKey(player), player)) return ("ui.game_saved", "bright_green");
            UsurperRemake.Systems.DebugLogger.Instance.LogError("TIMEOUT", "Auto-save failed: the store did not write it");
        }
        catch (Exception ex)
        {
            UsurperRemake.Systems.DebugLogger.Instance.LogError("TIMEOUT", $"Auto-save failed: {ex.Message}");
        }
        return ("engine.save_failed", "bright_red");
    }

    /// <summary>
    /// Auto-save the current player and exit the process.
    /// Used by idle timeout and session expiry handlers.
    /// </summary>
    private async Task AutoSaveAndExit(string reason)
    {
        var engine = GameEngine.Instance;
        if (engine?.CurrentPlayer != null)
        {
            var (said, color) = await SaveBeforeLeaving(engine.CurrentPlayer);
            WriteLine(Loc.Get(said), color);
            UsurperRemake.Systems.DebugLogger.Instance.LogGameExit(engine.CurrentPlayer.Name, reason);
        }
        else
        {
            UsurperRemake.Systems.DebugLogger.Instance.LogInfo("TIMEOUT", $"Disconnecting ({reason}) — no active player to save");
        }
        await Task.Delay(2000);
        Environment.Exit(0);
    }

    /// <summary>
    /// Read a SINGLE keypress from redirected/stdio input (BBS door, --stdio, online relay)
    /// without waiting for Enter. "Press any key..." prompts used ReadLineWithBackspace, which
    /// loops until a newline and therefore ignores every key except Enter (issue #103: in a
    /// stdio door, "Press any key" really meant "Press Enter"). The BBS forwards each keystroke,
    /// so Console.In.Read() returns on the first key. A CR/LF pair is coalesced and a full escape
    /// sequence (arrow/function keys) is consumed so no stray bytes leak into the next prompt.
    /// </summary>
    internal static void ReadSingleKeyRedirected()
    {
        // Real console without redirected stdin (e.g. --local on a terminal that still routes
        // through door/ANSI output): ReadKey gives a true single keypress. Console.In.Read()
        // would block until Enter there because the console is in cooked/line mode.
        if (!Console.IsInputRedirected)
        {
            try
            {
                Console.ReadKey(intercept: true);
                Console.Out.Write("\r\n");
                Console.Out.Flush();
                return;
            }
            catch
            {
                // ReadKey unavailable (no attached console) — fall through to the stream read.
            }
        }

        int ch = Console.In.Read();
        if (ch == -1)
        {
            DoorMode.IsDisconnected = true;
            return;
        }

        // Enter arrives as CR, CRLF, or LF; swallow the trailing LF of a CRLF pair so it does
        // not get read as a phantom empty line by the next prompt.
        if (ch == '\r' && Console.In.Peek() == '\n')
        {
            Console.In.Read();
        }
        // Arrow/function keys arrive as ESC [ ... <final byte>. Consume the whole sequence
        // (mirrors ReadLineWithBackspace) so its tail does not corrupt the next read.
        else if (ch == 0x1B && Console.In.Peek() == '[')
        {
            Console.In.Read(); // consume '['
            while (true)
            {
                int next = Console.In.Peek();
                if (next == -1) break;
                Console.In.Read();
                if ((next >= 'A' && next <= 'Z') || (next >= 'a' && next <= 'z') || next == '~')
                    break;
            }
        }

        // Advance to a fresh line after the prompt: a non-Enter key produces no newline echo.
        Console.Out.Write("\r\n");
        Console.Out.Flush();
    }

    /// <summary>
    /// Read a line with manual backspace handling. Works on redirected stdin, PTY, and console.
    /// Handles DEL (0x7F), BS (0x08), ConsoleKey.Backspace, and ANSI escape sequences.
    /// Used for all online/door mode input where Console.ReadLine() may not handle backspace.
    /// </summary>
    internal static string ReadLineWithBackspace(bool maskPassword = false)
    {
        var buffer = new System.Text.StringBuilder();

        if (Console.IsInputRedirected)
        {
            // In BBS door mode, the BBS software (e.g. Synchronet) echoes characters back
            // to the user through the telnet session. If the game also echoes, the user sees
            // every character twice (e.g. "dd" instead of "d").
            // Backspace handling is tricky: some BBSes echo 0x7F as a visible ⌂ glyph (CP437),
            // others process it as cursor-back. We can't know which, so we use ANSI
            // save/restore cursor to always redraw from the correct position.
            bool bbsEchoes = DoorMode.IsInDoorMode;

            // Save cursor position at the start of the input area (right after prompt)
            if (bbsEchoes)
            {
                Console.Out.Write("\x1b[s"); // ANSI save cursor position
                Console.Out.Flush();
            }

            // Redirected stdin (pipe) - read raw bytes, handle 0x7F/0x08 manually
            while (true)
            {
                int ch = Console.In.Read();
                if (ch == -1 || ch == '\n' || ch == '\r')
                {
                    if (ch == -1)
                        DoorMode.IsDisconnected = true;
                    if (ch == '\r' && Console.In.Peek() == '\n')
                        Console.In.Read();
                    if (!bbsEchoes)
                    {
                        Console.Out.Write("\r\n");
                        Console.Out.Flush();
                    }
                    break;
                }
                else if (ch == 0x7F || ch == 0x08) // DEL or BS
                {
                    bool hadContent = buffer.Length > 0;
                    if (hadContent)
                        buffer.Remove(buffer.Length - 1, 1);

                    if (bbsEchoes)
                    {
                        // Restore cursor to saved position (start of input area),
                        // rewrite the current buffer, then clear to end of line.
                        // This handles all BBS behaviors: ⌂ echo, cursor-back, or anything else.
                        Console.Out.Write("\x1b[u");  // Restore cursor to start of input
                        Console.Out.Write(maskPassword ? new string('*', buffer.Length) : buffer.ToString());
                        Console.Out.Write("\x1b[K");  // Clear from cursor to end of line
                        Console.Out.Flush();
                    }
                    else if (hadContent)
                    {
                        // Non-BBS redirected stdin: standard single backspace erase
                        Console.Out.Write("\b \b");
                        Console.Out.Flush();
                    }
                }
                else if (ch == 0x1B) // ESC - skip escape sequences
                {
                    if (Console.In.Peek() == '[')
                    {
                        Console.In.Read(); // consume '['
                        while (true)
                        {
                            int next = Console.In.Peek();
                            if (next == -1) break;
                            Console.In.Read();
                            if ((next >= 'A' && next <= 'Z') || (next >= 'a' && next <= 'z') || next == '~')
                                break;
                        }
                    }
                }
                else if (ch >= 32) // Printable characters only
                {
                    buffer.Append((char)ch);
                    if (bbsEchoes)
                    {
                        if (maskPassword)
                        {
                            // BBS already echoed the real char — overwrite with asterisks
                            // by restoring cursor to start of input and rewriting masked buffer
                            Console.Out.Write("\x1b[u");  // Restore cursor to start of input
                            Console.Out.Write(new string('*', buffer.Length));
                            Console.Out.Write("\x1b[K");  // Clear any trailing chars
                            Console.Out.Flush();
                        }
                        // else: BBS echo is fine for normal (non-password) input
                    }
                    else
                    {
                        Console.Out.Write(maskPassword ? '*' : (char)ch);
                        Console.Out.Flush();
                    }
                }
            }
        }
        else
        {
            // PTY or real console - use ReadKey for reliable keystroke capture
            // Console.ReadLine() on a PTY may not handle backspace (0x7F) correctly
            // when .NET's console subsystem interferes with terminal settings.
            while (true)
            {
                try
                {
                    var key = Console.ReadKey(intercept: true);
                    if (key.Key == ConsoleKey.Enter)
                    {
                        Console.Out.Write("\r\n");
                        Console.Out.Flush();
                        break;
                    }
                    else if (key.Key == ConsoleKey.Backspace)
                    {
                        if (buffer.Length > 0)
                        {
                            buffer.Remove(buffer.Length - 1, 1);
                            Console.Out.Write("\b \b");
                            Console.Out.Flush();
                        }
                    }
                    else if (key.KeyChar >= 32) // Printable characters
                    {
                        buffer.Append(key.KeyChar);
                        Console.Out.Write(maskPassword ? '*' : key.KeyChar);
                        Console.Out.Flush();
                    }
                }
                catch (InvalidOperationException)
                {
                    // ReadKey not supported (rare edge case) - fall back to ReadLine
                    return Console.ReadLine() ?? string.Empty;
                }
            }
        }

        return buffer.ToString();
    }
    
    public async Task<int> GetMenuChoice(List<MenuOption> options)
    {
        WriteLine("");
        for (int i = 0; i < options.Count; i++)
        {
            WriteLine($"{i + 1}. {options[i].Text}", "yellow");
        }
        WriteLine($"0. {UsurperRemake.Systems.Loc.Get("ui.go_back")}", "gray");
        WriteLine("");
        
        while (true)
        {
            var input = await GetInput(UsurperRemake.Systems.Loc.Get("ui.your_choice"));
            if (int.TryParse(input, out int choice))
            {
                if (choice == 0) return -1;
                if (choice > 0 && choice <= options.Count)
                    return choice - 1;
            }

            WriteLine(UsurperRemake.Systems.Loc.Get("engine.invalid_choice"), "red");
        }
    }
    
    public void ShowASCIIArt(string artName)
    {
        if (GameConfig.ScreenReaderMode) return;
        var artPath = $"Assets/ASCII/{artName}.ans";
        if (File.Exists(artPath))
        {
            var content = File.ReadAllText(artPath);
            // Parse ANSI art and display
            DisplayANSI(content);
        }
        else
        {
            // Show ASCII title as fallback
            ShowUsurperTitle();
        }
    }
    
    private void ShowUsurperTitle()
    {
        WriteLine("", "white");
        WriteLine("╔══════════════════════════════════════════════════════════════════════════════╗", "bright_blue");
        WriteLine("║                                                                              ║", "bright_blue");
        WriteLine("║  ██╗   ██╗███████╗██╗   ██╗██████╗ ██████╗ ███████╗██████╗                ║", "bright_red");
        WriteLine("║  ██║   ██║██╔════╝██║   ██║██╔══██╗██╔══██╗██╔════╝██╔══██╗               ║", "bright_red");
        WriteLine("║  ██║   ██║███████╗██║   ██║██████╔╝██████╔╝█████╗  ██████╔╝               ║", "bright_red");
        WriteLine("║  ██║   ██║╚════██║██║   ██║██╔══██╗██╔═══╝ ██╔══╝  ██╔══██╗               ║", "bright_red");
        WriteLine("║  ╚██████╔╝███████║╚██████╔╝██║  ██║██║     ███████╗██║  ██║               ║", "bright_red");
        WriteLine("║   ╚═════╝ ╚══════╝ ╚═════╝ ╚═╝  ╚═╝╚═╝     ╚══════╝╚═╝  ╚═╝               ║", "bright_red");
        WriteLine("║                                                                              ║", "bright_blue");
        WriteLine("║                         ██████╗ ███████╗██████╗  ██████╗ ██████╗ ███╗   ██╗║", "bright_yellow");
        WriteLine("║                         ██╔══██╗██╔════╝██╔══██╗██╔═══██╗██╔══██╗████╗  ██║║", "bright_yellow");
        WriteLine("║                         ██████╔╝█████╗  ██████╔╝██║   ██║██████╔╝██╔██╗ ██║║", "bright_yellow");
        WriteLine("║                         ██╔══██╗██╔══╝  ██╔══██╗██║   ██║██╔══██╗██║╚██╗██║║", "bright_yellow");
        WriteLine("║                         ██║  ██║███████╗██████╔╝╚██████╔╝██║  ██║██║ ╚████║║", "bright_yellow");
        WriteLine("║                         ╚═╝  ╚═╝╚══════╝╚═════╝  ╚═════╝ ╚═╝  ╚═╝╚═╝  ╚═══╝║", "bright_yellow");
        WriteLine("║                                                                              ║", "bright_blue");
        WriteLine(TitleBoxRow(UsurperRemake.Systems.Loc.Get("ui.title_tagline_1"), 26), "bright_cyan");
        WriteLine(TitleBoxRow(UsurperRemake.Systems.Loc.Get("ui.title_tagline_2"), 30), "bright_cyan");
        WriteLine("║                                                                              ║", "bright_blue");
        WriteLine("╚══════════════════════════════════════════════════════════════════════════════╝", "bright_blue");
        WriteLine("", "white");
    }
    
    /// <summary>
    /// v1.2.5: a row of the fallback title box (77 columns inside): the text `left` columns in, as the English
    /// rows were, or centred when it does not fit there, cut at 77.
    /// </summary>
    internal static string TitleBoxRow(string text, int left)
    {
        const int inner = 77;
        text = UsurperRemake.UI.TextWidth.Truncate(text, inner);
        int width = UsurperRemake.UI.TextWidth.Width(text);
        if (left + width > inner) left = Math.Max(0, (inner - width) / 2);
        return "║" + new string(' ', left) + text + new string(' ', inner - left - width) + "║";
    }

    private void DisplayANSI(string ansiContent)
    {
        // Simple ANSI parser - in a full implementation this would be much more complex
        var lines = ansiContent.Split('\n');
        foreach (var line in lines)
        {
            WriteLine(line.Replace("\r", ""), "white");
        }
    }
    
    public void DrawBox(int x, int y, int width, int height, string color = "white")
    {
        // Box drawing characters
        const string TL = "╔"; const string TR = "╗";
        const string BL = "╚"; const string BR = "╝";
        const string V = "║";

        // Draw top
        var topLine = TL + new string('═', width - 2) + TR;
        WriteLine(topLine, color);

        // Draw sides
        for (int i = 1; i < height - 1; i++)
        {
            var middleLine = V + new string(' ', width - 2) + V;
            WriteLine(middleLine, color);
        }

        // Draw bottom
        var bottomLine = BL + new string('═', width - 2) + BR;
        WriteLine(bottomLine, color);
    }
    
    public void ShowStatusBar(string playerName, int level, int hp, int maxHp, int gold, int turns)
    {
        var statusText = $"Player: {playerName} | Level: {level} | HP: {hp}/{maxHp} | Gold: {gold} | Turns: {turns}";
        SetStatusLine(statusText);
    }
    
    /// <summary>
    /// Set status line for compatibility with GameEngine
    /// </summary>
    public void SetStatusLine(string statusText)
    {
        // For now, just display it as a regular line
        // In a full implementation, this would set a persistent status bar
        WriteLine(UsurperRemake.Systems.Loc.Get("ui.status_line", statusText), "bright_cyan");
    }
    
    public async Task PressAnyKey(string? message = null)
    {
        // Electron graphical client — signal press-any-key
        ElectronBridge.EmitPressAnyKey();

        // MUD stream mode (MUD, telnet, web, relay) and BBS socket mode read a whole line.
        // v1.1.13: so the prompt asks for Enter, and a command typed here is kept for the next prompt.
        if (IsLineBasedPause)
        {
            await PauseForLine(message ?? UsurperRemake.Systems.Loc.Get("ui.press_enter"));
            return;
        }

        message ??= UsurperRemake.Systems.Loc.Get("ui.press_any_key");

        // Console mode (Steam/WezTerm/local) — accept any single keypress
        Write(message, "bright_white");
        if (!Console.IsInputRedirected && !DoorMode.ShouldUseAnsiOutput)
        {
            try
            {
                await Task.Run(() => ConsoleReadKey());
                WriteLine("");
            }
            catch
            {
                // Fallback if ReadKey fails (e.g., redirected input)
                Console.ReadLine();
            }
        }
        else
        {
            // Redirected stdin (door/online stdio) — read ONE key, Enter not required (issue #103).
            // This path used ReadLineWithBackspace, which loops until a newline, so "Press any key"
            // only advanced on Enter. ReadSingleKeyRedirected returns on the first key the BBS sends.
            if (DoorMode.ShouldUseAnsiOutput || Console.IsInputRedirected)
                ReadSingleKeyRedirected();
            else
                Console.ReadLine();
        }

        // Reset idle tracking
        if (DoorMode.IsInDoorMode || DoorMode.IsOnlineMode)
        {
            DoorMode.LastInputTime = DateTime.UtcNow;
            _idleWarningShown = false;
            _consecutiveEmptyInputs = 0;
        }
    }

    /// <summary>v1.1.13: invalid answers a menu takes before it falls back to its leave option.</summary>
    internal const int MaxInvalidChoiceAttempts = 3;

    /// <summary>
    /// v1.1.13: a menu prompt that says what is valid and asks again on an invalid answer, instead of
    /// reading a typo as "leave". Returns the chosen key in upper case. After MaxInvalidChoiceAttempts
    /// invalid answers, or when the connection is gone, returns the fallback (the menu's leave key), so
    /// a dead peer reading empty lines cannot spin here.
    /// </summary>
    public async Task<string> GetValidChoice(string prompt, IReadOnlyCollection<string> validKeys, string fallback, string? validHint = null)
    {
        var keys = validKeys.Select(k => k.ToUpperInvariant()).ToList();
        validHint ??= string.Join(", ", keys);
        for (int attempt = 0; attempt < MaxInvalidChoiceAttempts; attempt++)
        {
            string input = (await GetInput(prompt)).Trim().ToUpperInvariant();
            if (keys.Contains(input)) return input;
            if (DoorMode.IsDisconnected) break;
            WriteLine(UsurperRemake.Systems.Loc.Get("ui.invalid_choice_choose", validHint), "red");
        }
        return fallback.ToUpperInvariant();
    }

    /// <summary>v1.1.13: GetValidChoice for a numbered list 1..max with 0 to cancel; returns the number, 0 on cancel.</summary>
    public async Task<int> GetValidNumber(string prompt, int max)
    {
        var keys = Enumerable.Range(0, max + 1).Select(i => i.ToString()).ToList();
        string hint = UsurperRemake.Systems.Loc.Get("ui.choice_range_or_zero", max <= 1 ? "1" : $"1-{max}");
        return int.Parse(await GetValidChoice(prompt, keys, "0", hint));
    }

    /// <summary>
    /// v1.1.15: a strict yes/no prompt that asks again on anything but a localized yes or a localized
    /// no, instead of GameConfig.IsAffirmative alone silently reading a typo or a stray Enter as "No"
    /// (see DiscoverySystem.RunRisk, where that used to walk a player away from a dungeon discovery
    /// and use it up for the price of one wrong keystroke). Reads with GetInput(prompt); an
    /// affirmative answer in any supported language returns true, a negative answer returns false.
    /// A bare Enter (empty input) takes enterDefault when the caller gave one; otherwise it is
    /// invalid like any other junk. Any other invalid answer prints a localized re-ask line and
    /// tries again. After MaxInvalidChoiceAttempts invalid answers, or when the connection is gone,
    /// returns false (No is the safe answer; a dead peer reading empty lines must not spin here).
    /// </summary>
    public async Task<bool> AskYesNoAsync(string prompt, bool? enterDefault = null)
    {
        return await AskYesNoCore(() => GetInput(prompt), enterDefault) ?? false;
    }

    /// <summary>
    /// 1.2.7: AskYesNoAsync with no Enter default and three outcomes, for a question whose missing answer
    /// must not read as No (the telemetry consent prompt): true for a localized yes, false for a localized
    /// no, null after MaxInvalidChoiceAttempts invalid answers (Enter alone included) or when the
    /// connection is gone. A MUD peer that closes throws ConnectionClosedException, as GetInput does.
    /// 1.2.7 (T3b): with offeredYesOnly, only the yes this language's prompt offers is a yes
    /// (GameConfig.IsOfferedYes); another language's yes letter or word is asked again like any junk.
    /// The no side is unchanged.
    /// </summary>
    public async Task<bool?> AskYesNoOrNoAnswerAsync(string prompt, bool offeredYesOnly = false)
    {
        return await AskYesNoCore(() => GetInput(prompt), null, offeredYesOnly);
    }

    /// <summary>
    /// v1.1.15: the single-key sibling of AskYesNoAsync, for the handful of sites that read a yes/no
    /// answer with GetKeyInput instead of a line (no Enter needed). Shares the same strict loop and
    /// fallback through AskYesNoCore rather than duplicating it.
    /// </summary>
    public async Task<bool> AskYesNoKeyAsync(bool? enterDefault = null)
    {
        return await AskYesNoCore(GetKeyInput, enterDefault) ?? false;
    }

    /// <summary>v1.1.15: shared strict yes/no loop behind AskYesNoAsync and AskYesNoKeyAsync. 1.2.7: null
    /// when no answer came (the invalid answers ran out or the connection is gone); those two map it to No.</summary>
    private async Task<bool?> AskYesNoCore(Func<Task<string>> read, bool? enterDefault, bool offeredYesOnly = false)
    {
        for (int attempt = 0; attempt < MaxInvalidChoiceAttempts; attempt++)
        {
            string input = (await read()).Trim();
            if (offeredYesOnly ? GameConfig.IsOfferedYes(input) : GameConfig.IsAffirmative(input)) return true;
            if (GameConfig.IsNegative(input)) return false;
            if (input.Length == 0 && enterDefault.HasValue) return enterDefault.Value;
            if (DoorMode.IsDisconnected) break;
            WriteLine(UsurperRemake.Systems.Loc.Get("ui.answer_yes_no"), "red");
        }
        return null;
    }

    /// <summary>v1.1.13: MUD stream (MUD, telnet, web, relay) and BBS socket modes read a whole line at a pause.</summary>
    private bool IsLineBasedPause => (_streamWriter != null && _streamReader != null) || ShouldUseBBSAdapter();

    /// <summary>1.3.10 (play test B13): true when a pause here waits for Enter (a line), not for any one key.</summary>
    internal bool PauseNeedsEnter => IsLineBasedPause;

    /// <summary>v1.1.13: a pause that reads a line; a non-empty line is kept as the next prompt's answer.</summary>
    private async Task PauseForLine(string message)
    {
        // a line already kept waits for the real prompt; this pause still waits for Enter
        string? kept = _pendingLine;
        _pendingLine = null;
        string line = await GetInput(message);
        _pendingLine = !string.IsNullOrWhiteSpace(line) ? line.Trim() : kept;
    }

    // Missing API methods for compatibility
    public void SetColor(string color)
    {
        currentColor = color;
        if (_streamWriter != null && !IsPlainText)
        {
            lock (_streamWriterLock)
            {
                _streamWriter.Write($"\x1b[{GetAnsiColorCode(color)}m");
            }
        }
        else if (ShouldUseBBSAdapter())
        {
            BBSTerminalAdapter.Instance!.SetColor(color);
        }
        else if (DoorMode.ShouldUseAnsiOutput)
        {
            // Emit ANSI color code for stdio door/online mode
            Console.Write($"\x1b[{GetAnsiColorCode(color)}m");
        }
    }
    
    /// <summary>v1.1.15: the one-key console read; a test seam so the console branch can be driven.</summary>
    internal static Func<ConsoleKeyInfo> ConsoleReadKey = () => Console.ReadKey(intercept: true);

    public async Task<string> GetKeyInput()
    {
        // MUD stream mode - use line input since we can't read single keys from TCP
        if (_streamWriter != null && _streamReader != null)
        {
            // v0.65.0 (Darowin report): Trim before taking input[0]. A single-key
            // read must ignore any leading/trailing whitespace or stray CR a
            // MUD/relay client may prepend; otherwise input[0] can be the stray
            // byte instead of the key the player pressed -- the only viable cause
            // of ">" failing to cycle loot-compare members while "<" worked
            // (the two branches are otherwise byte-for-byte symmetric).
            var input = (await GetInput("")).Trim();
            return string.IsNullOrEmpty(input) ? "" : input[0].ToString();
        }
        // If display/inputLine are set, use line input and take first char
        else if (inputLine != null && display != null)
        {
            var input = (await GetInput("")).Trim();
            return string.IsNullOrEmpty(input) ? "" : input[0].ToString();
        }
        else if (ShouldUseBBSAdapter())
        {
            // BBS socket mode - read key from socket via BBSTerminalAdapter
            return await BBSTerminalAdapter.Instance!.GetKeyInput();
        }
        else if (DoorMode.ShouldUseAnsiOutput)
        {
            // Door/online mode (stdio) - use line input since ReadKey doesn't work with redirected I/O
            var input = (await GetInput("")).Trim();
            return string.IsNullOrEmpty(input) ? "" : input[0].ToString();
        }
        else if (GameConfig.MenuKeysNeedEnter)
        {
            // v1.1.15: single-player console, the player types the key and presses Enter, as online.
            // Pauses (PressAnyKey) do not come through here and still continue on one key.
            var input = (await GetInput("")).Trim();
            return string.IsNullOrEmpty(input) ? "" : input[0].ToString();
        }
        else
        {
            // Console mode - read single key without Enter (the "menu keys need Enter" setting is off)
            try
            {
                var keyInfo = ConsoleReadKey();
                var result = keyInfo.KeyChar.ToString();
                WriteLine(result, "cyan");
                return result;
            }
            catch (System.InvalidOperationException)
            {
                // Fallback for redirected I/O
                var input = (await GetInput("")).Trim();
                return string.IsNullOrEmpty(input) ? "" : input[0].ToString();
            }
        }
    }
    
    public async Task<string> GetStringInput(string prompt = "")
    {
        return await GetInput(prompt);
    }
    
    public async Task WaitForKeyPress(string? message = null)
    {
        // v1.1.13: a pause; a command typed here is kept for the next prompt
        // v1.2.5: the default prompt in the player's language (ui.press_enter, the same English)
        await PauseForLine(message ?? UsurperRemake.Systems.Loc.Get("ui.press_enter"));
    }
    
    // Additional compatibility methods
    public void Clear() => ClearScreen();
    
    // Additional missing async methods
    public async Task<string> GetInputAsync(string prompt = "")
    {
        return await GetInput(prompt);
    }
    
    public async Task<string> ReadLineAsync()
    {
        return await GetInput("");
    }

    /// <summary>
    /// Read a line of input with password masking (shows * for each character).
    /// Works across all I/O modes: MUD stream, BBS stdio, BBS socket, and console.
    /// </summary>
    public async Task<string> GetMaskedInput(string prompt = "")
    {
        // MUD stream mode - read character by character from TCP stream
        if (_streamWriter != null && _streamReader != null)
        {
            if (!string.IsNullOrEmpty(prompt))
                Write(prompt, "bright_white");

            await _streamReadLock.WaitAsync();
            try
            {
                // 1.3.9: tell a web client session the game is reading input, once per line read
                UsurperRemake.Server.GmcpBridge.EmitWebWaiting(this);

                var buffer = new System.Text.StringBuilder();
                var charBuf = new char[1];

                while (true)
                {
                    int read = await _streamReader.ReadAsync(charBuf, 0, 1);
                    if (read == 0) throw new ConnectionClosedException(); // v1.1.1: see ReadLineInteractiveCore

                    char ch = charBuf[0];
                    if (ch == '\r' || ch == '\n')
                    {
                        // Consume trailing \n after \r if present
                        if (ch == '\r' && !_streamReader.EndOfStream)
                        {
                            char[] peek = new char[1];
                            // Can't easily peek StreamReader, just break on \r
                        }
                        lock (_streamWriterLock)
                        {
                            _streamWriter.Write("\r\n");
                            _streamWriter.Flush();
                        }
                        break;
                    }
                    else if (ch == (char)0x7F || ch == (char)0x08) // DEL or BS
                    {
                        if (buffer.Length > 0)
                        {
                            buffer.Remove(buffer.Length - 1, 1);
                            lock (_streamWriterLock)
                            {
                                _streamWriter.Write("\b \b");
                                _streamWriter.Flush();
                            }
                        }
                    }
                    else if (ch >= ' ') // Printable
                    {
                        buffer.Append(ch);
                        lock (_streamWriterLock)
                        {
                            _streamWriter.Write('*');
                            _streamWriter.Flush();
                        }
                    }
                }
                return buffer.ToString();
            }
            finally
            {
                _streamReadLock.Release();
            }
        }

        // BBS socket mode - delegate to BBSTerminalAdapter
        if (ShouldUseBBSAdapter())
        {
            if (!string.IsNullOrEmpty(prompt))
                BBSTerminalAdapter.Instance!.Write(prompt, "bright_white");
            return await Task.Run(() => ReadLineWithBackspace(maskPassword: true));
        }

        // Console/stdio mode - use ReadLineWithBackspace with masking
        if (!string.IsNullOrEmpty(prompt))
            Write(prompt, "bright_white");
        return await Task.Run(() => ReadLineWithBackspace(maskPassword: true));
    }
    
    public async Task<string> ReadKeyAsync()
    {
        // v1.1.13: every caller uses this as a pause; in stream mode (which reads a line) a command typed
        // here is kept. The BBS socket reads a real single key here, so it is left alone.
        if (_streamWriter != null && _streamReader != null)
        {
            await PauseForLine("");
            return "";
        }
        return await GetKeyInput();
    }
    
    // Additional missing async methods for API compatibility
    public async Task WriteLineAsync(string text = "")
    {
        WriteLine(text);
        await Task.CompletedTask;
    }
    
    public async Task WriteColorLineAsync(string text, string color)
    {
        WriteLine(text, color);
        await Task.CompletedTask;
    }
    
    public async Task WriteAsync(string text)
    {
        Write(text);
        await Task.CompletedTask;
    }
    
    public async Task WriteColorAsync(string text, string color)
    {
        Write(text, color);
        await Task.CompletedTask;
    }
    
    /// <summary>
    /// Get a single character of input from the user (first character typed).
    /// </summary>
    /// <remarks>
    /// Older Pascal code frequently worked with single-character commands.  Returning the first
    /// character of the line that the user enters gives the same behaviour while still allowing
    /// users to press <Enter> as usual.  If the user simply presses <Enter> we return a null-char
    /// (\0) so the caller can treat it as a cancel/no-input event.
    /// </remarks>
    public async Task<char> GetCharAsync()
    {
        var input = await GetKeyInput();
        return string.IsNullOrEmpty(input) ? '\0' : input[0];
    }
    
    /// <summary>
    /// Convenience alias – behaves exactly the same as <see cref="GetCharAsync"/> but has a more
    /// descriptive name when reading yes/no style keystrokes.
    /// </summary>
    public async Task<char> GetKeyCharAsync() => await GetCharAsync();
    
    // Missing methods that are being called throughout the codebase
    public async Task<bool> ConfirmAsync(string? message = null)
    {
        message ??= Loc.Get("ui.confirm");
        WriteLine(message, "yellow");
        return await AskYesNoAsync("> ");
    }

    // Overload for ConfirmAsync that takes a boolean parameter
    public async Task<bool> ConfirmAsync(string message, bool defaultValue)
    {
        // v1.2.5: the letters the reader's language uses, each one GameConfig.IsAffirmative / IsNegative accepts
        string prompt = $"{message} {UsurperRemake.Systems.Loc.Get(defaultValue ? "ui.yn_default_yes" : "ui.yn_default_no")}";
        WriteLine(prompt, "yellow");
        return await AskYesNoAsync("> ", defaultValue);
    }
    
    public async Task<string> GetStringAsync(string prompt = "")
    {
        return await GetInput(prompt);
    }
    
    public async Task<int> GetNumberInput(string prompt = "", int min = 0, int max = int.MaxValue)
    {
        while (true)
        {
            var input = await GetInput(prompt);
            if (int.TryParse(input, out int result))
            {
                if (result >= min && result <= max)
                    return result;
                WriteLine(UsurperRemake.Systems.Loc.Get("ui.number_between", min, max), "red");
            }
            else
            {
                WriteLine(UsurperRemake.Systems.Loc.Get("ui.enter_valid_number"), "red");
            }
        }
    }
    
    /// <summary>
    /// Overload that omits the prompt string – maintains backwards-compatibility with legacy code that
    /// expected the Pascal signature GetNumberInput(min, max).
    /// </summary>
    public async Task<int> GetNumberInput(int min, int max)
    {
        return await GetNumberInput("", min, max);
    }
    
    // Add DisplayMessage method to handle ConsoleColor parameters
    public void DisplayMessage(string message, ConsoleColor color, bool newLine = true)
    {
        string colorName = color switch
        {
            ConsoleColor.Red => "red",
            ConsoleColor.Green => "green",
            ConsoleColor.Blue => "blue",
            ConsoleColor.Yellow => "yellow",
            ConsoleColor.Cyan => "cyan",
            ConsoleColor.Magenta => "magenta",
            ConsoleColor.White => "white",
            ConsoleColor.Gray => "gray",
            ConsoleColor.DarkGray => "darkgray",
            ConsoleColor.DarkRed => "darkred",
            ConsoleColor.DarkGreen => "darkgreen",
            ConsoleColor.DarkBlue => "darkblue",
            ConsoleColor.DarkYellow => "darkyellow",
            ConsoleColor.DarkCyan => "darkcyan",
            ConsoleColor.DarkMagenta => "darkmagenta",
            ConsoleColor.Black => "black",
            _ => "white"
        };
        
        if (newLine)
            WriteLine(message, colorName);
        else
            Write(message, colorName);
    }
    
    public void DisplayMessage(string message, string color, bool newLine = true)
    {
        if (newLine)
            WriteLine(message, color);
        else
            Write(message, color);
    }
    
    // Overload for DisplayMessage that takes 3 arguments with ConsoleColor
    public void DisplayMessage(string message, string color, ConsoleColor backgroundColor)
    {
        // For now, ignore the background color and just display the message
        WriteLine(message, color);
    }
    
    public void DisplayMessage(string message)
    {
        WriteLine(message, "white");
    }

    // Additional missing API methods for compatibility
    // WARNING: These synchronous methods can cause deadlocks in async contexts.
    // Use GetInput()/GetKeyInput() async methods when possible.
    [Obsolete("Use GetInput() async method instead to avoid potential deadlocks")]
    public string ReadLine()
    {
        // Use GetAwaiter().GetResult() instead of .Result - slightly safer in some contexts
        // but still blocking. Callers should migrate to async versions.
        return GetInput().GetAwaiter().GetResult();
    }

    [Obsolete("Use GetKeyInput() async method instead to avoid potential deadlocks")]
    public string ReadKey()
    {
        // Use GetAwaiter().GetResult() instead of .Result - slightly safer in some contexts
        // but still blocking. Callers should migrate to async versions.
        return GetKeyInput().GetAwaiter().GetResult();
    }

    public async Task ClearScreenAsync()
    {
        ClearScreen();
        await Task.CompletedTask;
    }

    public static string ColorWhite = "white";
    public static string ColorCyan = "cyan";
    public static string ColorGreen = "green";
    public static string ColorRed = "red";
    public static string ColorYellow = "yellow";
    public static string ColorBlue = "blue";
    public static string ColorMagenta = "magenta";
    public static string ColorDarkGray = "darkgray";
    
    // Missing methods causing CS1061 errors
    public void ShowANSIArt(string artName)
    {
        ShowASCIIArt(artName); // Delegate to existing method
    }
    
    /// <summary>
    /// Background read task for detecting input on redirected stdin (BBS stdio mode).
    /// Started lazily by IsInputAvailable() when stdin is redirected.
    /// Completes when ANY byte arrives, signaling "user pressed a key".
    /// </summary>
    private Task<int>? _stdinReadTask;

    /// <summary>
    /// True if a non-blocking read on the stream would return data immediately.
    /// Handles the wrappers MUD sessions actually use: raw NetworkStream and
    /// PrependedStream (leftover PROXY-probe bytes re-injected at connect).
    /// Unknown stream types report false -- StreamReader.Peek() on a
    /// network-backed stream BLOCKS until the client sends a byte, which froze
    /// auto-combat's poll loop for any session wrapped in PrependedStream.
    /// </summary>
    private static bool StreamHasReadableData(Stream stream) => stream switch
    {
        System.Net.Sockets.NetworkStream ns => ns.DataAvailable,
        UsurperRemake.Server.IReadableDataStream rs => rs.HasReadableData,   // 1.3.9: PrependedStream, and a test stream
        _ => false
    };

    /// <summary>
    /// Non-blocking check if input is available. Used by auto-combat to detect "stop" key presses.
    /// Returns true if there is pending input that can be read.
    /// </summary>
    public bool IsInputAvailable()
    {
        try
        {
            // MUD stream mode - check if the underlying stream has data
            if (_streamReader != null)
            {
                return _streamReader.BaseStream.CanRead &&
                       StreamHasReadableData(_streamReader.BaseStream);
            }

            // Console mode (local)
            if (!Console.IsInputRedirected)
            {
                return Console.KeyAvailable;
            }

            // Redirected stdin (BBS stdio mode) — start a background read and check if it completed
            if (_stdinReadTask == null)
            {
                var buf = new char[1];
                _stdinReadTask = Console.In.ReadAsync(buf, 0, 1);
            }
            return _stdinReadTask.IsCompleted;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Consume any pending input without blocking. Call after IsInputAvailable() returns true
    /// to clear the buffer so the input doesn't leak into the next prompt.
    /// </summary>
    /// <param name="alsoReaderBuffer">1.3.9: also drop the lines the stream reader already holds (two lines that
    /// arrived in one read leave the second there, where the byte discard never sees it). An encounter's prompt
    /// asks for this; the older callers keep the byte discard alone.</param>
    public void FlushPendingInput(bool alsoReaderBuffer = false)
    {
        _pendingLine = null; // v1.1.13: a flush discards a line kept from a pause too
        try
        {
            // Clear the background stdin read task if it completed
            if (_stdinReadTask != null && _stdinReadTask.IsCompleted)
            {
                _stdinReadTask = null;
            }

            if (_streamReader != null)
            {
                // Discard raw bytes straight off the stream. Going through
                // _streamReader.Read() here would pull the whole burst into the
                // reader's internal buffer after one iteration (the stream shows
                // empty while buffered chars leak into the next prompt).
                var discard = new byte[256];
                while (StreamHasReadableData(_streamReader.BaseStream))
                {
                    _streamReader.BaseStream.Read(discard, 0, discard.Length);
                }
                // 1.3.9: and, when asked, what the reader already pulled off the stream. No read is outstanding
                // here: a line read returns only after its last read completed.
                if (alsoReaderBuffer)
                {
                    try { _streamReader.DiscardBufferedData(); }
                    catch (InvalidOperationException) { }
                }
                return;
            }

            if (!Console.IsInputRedirected)
            {
                while (Console.KeyAvailable)
                {
                    Console.ReadKey(intercept: true);
                }
            }
        }
        catch { /* swallow */ }
    }

    /// <summary>
    /// Drops what was pressed on the local console until nothing has come for <paramref name="ms"/> milliseconds.
    /// There is no upper limit on purpose: a limit that ends by taking keys would let a key pressed before the
    /// question was read answer it again. Input that is redirected has no key queue to look at and does not wait.
    /// </summary>
    internal async Task DropKeysUntilQuiet(int ms)
    {
        FlushPendingInput();
        if (_streamReader != null || Console.IsInputRedirected) return;
        for (int calm = 0; calm < ms; calm += 50)
        {
            await Pacing.Wait(50);
            try
            {
                if (!Console.KeyAvailable) continue;
                while (Console.KeyAvailable) Console.ReadKey(intercept: true);
            }
            catch
            {
                return;   // no key queue here: ask at once
            }
            calm = -50;
        }
    }

    // The pause writes its own prompt. A line-based client needs Enter,
    // while the local console still accepts a single key.
    internal Task WaitForPage(bool lastPage) => PressAnyKey(IsLineBasedPause
        ? UsurperRemake.Systems.Loc.Get(lastPage ? "engine.press_enter_return" : "engine.press_enter")
        : null);

    public async Task WaitForKey()
    {
        await PressAnyKey();
    }
    
    public async Task WaitForKey(string message)
    {
        await PressAnyKey(message);
    }

    // Added overloads to accept ConsoleColor for legacy compatibility
    public void WriteLine(string text, ConsoleColor color, bool newLine = true)
    {
        var colorName = color.ToString().ToLower();
        if (newLine)
            WriteLine(text, colorName);
        else
            Write(text, colorName);
    }

    public void WriteLine(string text, ConsoleColor color)
    {
        WriteLine(text, color.ToString().ToLower());
    }

    public void Write(string text, ConsoleColor color)
    {
        Write(text, color.ToString().ToLower());
    }

    public void SetColor(ConsoleColor color)
    {
        SetColor(color.ToString().ToLower());
    }

    // Synchronous helper for legacy code paths
    public string GetInputSync(string prompt = "> ")
    {
        var result = GetInput(prompt).GetAwaiter().GetResult();
        _bbsLineCount = 0; // Reset BBS pagination counter on input
        return result;
    }

    // ═══════════════════════════════════════════════════════════════════
    // REAL-TIME MESSAGE PUMP (MUD mode only)
    // ═══════════════════════════════════════════════════════════════════

    /// <summary>
    /// Background task that polls MessageSource every 100ms and writes incoming
    /// <summary>
    /// Reads one line interactively: char-by-char with explicit echo, so that
    /// when chat or room messages arrive mid-input the game can erase the current
    /// line, display the message, and then redraw the prompt + whatever the player
    /// had already typed — rather than letting the message visually split the text.
    ///
    /// Handles: printable ASCII, backspace (0x7F / 0x08), ANSI escape sequences
    /// (arrow keys, F-keys — consumed and discarded), \r / \n as line terminator.
    /// </summary>
    private async Task<string> ReadLineInteractiveAsync(string prompt)
    {
        if (_streamReader == null || _streamWriter == null) return string.Empty;

        // 1.3.9: tell a web client session the game is reading input, once per line read
        UsurperRemake.Server.GmcpBridge.EmitWebWaiting(this);

        // Ensure all pending output is flushed to the TCP stream before blocking on input.
        // Without this, MUD clients (Mudlet) may not render the prompt text because it's
        // sitting in a StreamWriter buffer, causing the game to appear "frozen."
        try
        {
            lock (_streamWriterLock)
            {
                _streamWriter.Flush();
            }
            if (_streamWriter.BaseStream != null)
                await _streamWriter.BaseStream.FlushAsync();
        }
        catch { }

        // v1.0.6: what is on the prompt line right now (status prompt, "Press any
        // key...", etc.) is what a mid-input redraw must restore. Snapshot it once;
        // nothing written during the read (echo, the redraw itself) counts as prompt.
        string promptLine = _lineTracker.CurrentLine;
        _lineTracker.Suppress = true;
        try
        {
            return await ReadLineInteractiveCore(promptLine);
        }
        finally
        {
            _lineTracker.Suppress = false;
            // The Enter echo moved the cursor to a fresh line while tracking was
            // suppressed; without this the old prompt would prefix whatever the
            // game prints next without its own leading newline.
            _lineTracker.Reset();
        }
    }

    private async Task<string> ReadLineInteractiveCore(string promptLine)
    {
        if (_streamReader == null || _streamWriter == null) return string.Empty;

        var buffer = new System.Text.StringBuilder();
        var charBuf = new char[1];
        char pendingHigh = '\0'; // 1.3.16: first half of a surrogate pair (emoji), echoed with its second half
        int escState = 0; // 0 = normal, 1 = after ESC, 2 = inside CSI (ESC [)
        var lastKeystrokeTime = DateTime.MinValue; // track typing activity

        // Kick off the first async read.  We reuse this task across the poll loop
        // so we never have two concurrent ReadAsync calls on the same stream.
        var guard = CurrentInputGuard;
        using var cancel = guard == null ? null : new CancellationTokenSource();
        Task<int> ReadCharacter() => cancel == null
            ? _streamReader.ReadAsync(charBuf, 0, 1)
            : _streamReader.ReadAsync(charBuf.AsMemory(), cancel.Token).AsTask();
        var readTask = ReadCharacter();

        while (true)
        {
            // Wait up to 50 ms for a character; on timeout, deliver any pending
            // messages and loop back with the same readTask still outstanding.
            var completed = await Task.WhenAny(readTask, Task.Delay(50));

            if (completed != readTask)
            {
                if (guard != null && guard.Expired())
                {
                    // Await the cancelled read before releasing the stream lock. Leaving it
                    // outstanding would steal input from the next prompt.
                    cancel!.Cancel();
                    try { await readTask; }
                    catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
                    throw new InputClosedException();
                }
                // No character yet — only deliver messages if the user isn't
                // actively typing (500ms grace period prevents input stomping).
                bool userIsTyping = buffer.Length > 0
                    && (DateTime.Now - lastKeystrokeTime).TotalMilliseconds < 500;
                // Dequeue and write together so a leader flushing the queue before a
                // follower menu cannot overtake messages already taken by this read.
                if (!userIsTyping)
                    lock (_streamWriterLock)
                        DeliverPendingMessagesWithRedraw(promptLine, buffer);
                continue; // readTask is still the same pending call
            }

            // A character arrived.
            int read = await readTask;
            if (read == 0) // EOF / disconnected
            {
                // v1.1.1: a closed peer used to come back as an empty line forever. Every
                // "re-prompt on empty input" loop in the game (combat menu, loot prompt, ...)
                // then spun at full CPU until a write finally failed. Surface it the same way
                // a failed write does so PlayerSession's IOException handler ends the session.
                UpdateMudIdleTimeout(force: true);
                throw new ConnectionClosedException();
            }

            char c = charBuf[0];

            // ── Escape-sequence state machine (consume, don't echo) ──────────
            if (escState == 1) // after ESC
            {
                escState = c == '[' ? 2 : 0; // CSI or unknown — either way, skip
                readTask = ReadCharacter();
                continue;
            }
            if (escState == 2) // inside CSI (ESC [)
            {
                // Final byte: letter or '~' ends the sequence
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || c == '~')
                    escState = 0;
                readTask = ReadCharacter();
                continue;
            }
            if (c == '\x1b')
            {
                escState = 1;
                readTask = ReadCharacter();
                continue;
            }
            // ────────────────────────────────────────────────────────────────

            // Skip Unicode replacement characters — produced when a MUD client sends
            // telnet IAC bytes (0xFF) that the UTF-8 StreamReader can't decode.
            if (c == '\uFFFD')
            {
                readTask = ReadCharacter();
                continue;
            }

            if (c == '\r')
            {
                _prevInputWasCR = true;
                if (ServerEchoes)
                {
                    lock (_streamWriterLock) { _streamWriter.Write("\r\n"); _streamWriter.Flush(); }
                }
                UpdateMudIdleTimeout(force: true);
                return buffer.ToString();
            }
            else if (c == '\n')
            {
                // If \n immediately follows \r, it's the second byte of a \r\n pair
                // (standard telnet NVT). Discard it to avoid a spurious empty input.
                if (_prevInputWasCR)
                {
                    _prevInputWasCR = false;
                    readTask = ReadCharacter();
                    continue;
                }
                // Bare \n (no preceding \r) — treat as line terminator
                _prevInputWasCR = false;
                if (ServerEchoes)
                {
                    lock (_streamWriterLock) { _streamWriter.Write("\r\n"); _streamWriter.Flush(); }
                }
                UpdateMudIdleTimeout(force: true);
                return buffer.ToString();
            }
            else if (c == (char)0x7F || c == (char)0x08) // DEL or BS
            {
                _prevInputWasCR = false;
                pendingHigh = '\0';
                if (buffer.Length > 0)
                {
                    // 1.3.16: drop the whole last character (an emoji's two halves, a letter with its
                    // accent) and erase as many columns as it took on screen.
                    string removed = RemoveLastTextElement(buffer);
                    if (ServerEchoes)
                    {
                        int cols = Math.Max(1, UsurperRemake.UI.TextWidth.Width(removed));
                        string back = new string('\b', cols);
                        lock (_streamWriterLock) { _streamWriter.Write(back + new string(' ', cols) + back); _streamWriter.Flush(); }
                    }
                }
                lastKeystrokeTime = DateTime.Now;
                UpdateMudIdleTimeout(); // any keystroke resets idle (throttled)
            }
            else if (char.IsHighSurrogate(c))
            {
                // 1.3.16: an emoji arrives as two halves. Echoing and flushing each half alone sent
                // each one out as a replacement character; hold the first until the second comes.
                _prevInputWasCR = false;
                pendingHigh = c;
            }
            else if (c >= ' ') // printable
            {
                _prevInputWasCR = false;
                string typed;
                if (char.IsLowSurrogate(c))
                {
                    if (pendingHigh == '\0') { readTask = ReadCharacter(); continue; } // a lone half is dropped
                    typed = new string(new[] { pendingHigh, c });
                }
                else
                {
                    typed = c.ToString();
                }
                pendingHigh = '\0';
                buffer.Append(typed);
                if (ServerEchoes)
                {
                    lock (_streamWriterLock) { _streamWriter.Write(typed); _streamWriter.Flush(); }
                }
                lastKeystrokeTime = DateTime.Now;
                UpdateMudIdleTimeout(); // any keystroke resets idle (throttled)
            }
            // Control chars other than the above are silently dropped.

            readTask = ReadCharacter();
        }
    }

    /// <summary>1.3.16: removes the last user-perceived character (text element) from the buffer and returns it.</summary>
    internal static string RemoveLastTextElement(System.Text.StringBuilder buffer)
    {
        if (buffer.Length == 0) return string.Empty;
        string text = buffer.ToString();
        int[] starts = System.Globalization.StringInfo.ParseCombiningCharacters(text);
        int start = starts.Length > 0 ? starts[^1] : text.Length - 1;
        string removed = text.Substring(start);
        buffer.Remove(start, buffer.Length - start);
        return removed;
    }

    /// <summary>
    /// Drain the MessageSource queue and, if any messages were present, erase the
    /// current input line, print all messages, then redraw prompt + typed buffer.
    /// Called from ReadLineInteractiveAsync on every 50 ms poll tick.
    /// </summary>
    private void DeliverPendingMessagesWithRedraw(string promptLine, System.Text.StringBuilder currentBuffer)
    {
        if (MessageSource == null || _streamWriter == null) return;

        var pending = new List<string>();
        string? msg;
        while ((msg = MessageSource()) != null) pending.Add(msg);
        if (pending.Count == 0) return;

        // v1.0.6: two delivery modes, chosen by who owns the input line.
        //  - Server-echo transports (MUD clients, the web terminal, the raw-mode SSH
        //    relay): the server drew the prompt and every typed character, so it can
        //    erase the line, print the messages, and redraw prompt + buffer exactly.
        //  - Everything else (desktop/Steam client, BBS door, Electron): the client
        //    holds and displays the typed text and the server has never seen it.
        //    Erasing the line wiped text the client still held -- the "input
        //    stomping" players reported -- and Enter then submitted the invisible
        //    text. Now the server leaves that line alone, moves to a fresh line,
        //    prints the messages, and redraws the prompt only; the desktop client
        //    re-shows its own pending text underneath.
        //  Screen-reader (plain text) sessions never receive erase sequences.
        // The prompt line is the tracked output line, not GetInput's prompt argument,
        // which was usually empty or "Your choice:" while the real prompt was lost.
        bool eraseLine = ServerEchoes && !IsPlainText;
        var sb = new System.Text.StringBuilder();
        sb.Append(eraseLine ? "\r\x1b[2K" : "\r\n");
        foreach (var m in pending)
        {
            sb.Append(m);
            sb.Append("\r\n\x1b[0m");
        }
        sb.Append("\x1b[0m").Append(_followerPrompt?.Invoke() ?? promptLine);
        if (ServerEchoes && currentBuffer.Length > 0)
            sb.Append(currentBuffer);

        lock (_streamWriterLock)
        {
            WriteRawAnsi(sb.ToString()); // honours plain-text and CP437 modes, forwards to spectators
        }
    }

    /// <summary>Updates the MUD session's last-activity timestamp (idle timeout).</summary>
    private DateTime _lastIdleUpdate = DateTime.MinValue;
    private void UpdateMudIdleTimeout(bool force = false)
    {
        // Throttle to once per 5 seconds unless forced (e.g., on Enter/submit)
        var now = DateTime.UtcNow;
        if (!force && (now - _lastIdleUpdate).TotalSeconds < 5) return;
        _lastIdleUpdate = now;

        var ctx = UsurperRemake.Server.SessionContext.Current;
        if (ctx == null) return;
        var server = UsurperRemake.Server.MudServer.Instance;
        if (server != null && server.ActiveSessions.TryGetValue(ctx.Username.ToLowerInvariant(), out var session))
            session.LastActivityTime = now;
    }

    /// <summary>
    /// Legacy message pump — kept for any callers that still reference it.
    /// The primary GetInput path now uses ReadLineInteractiveAsync instead.
    /// </summary>
    private async Task RunMessagePumpAsync(string prompt, CancellationToken ct)
    {
        if (_streamWriter == null || MessageSource == null) return;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(100, ct);

                bool anyWritten = false;
                string? msg;
                while ((msg = MessageSource()) != null)
                {
                    // Move to a new line instead of erasing — preserves any text the
                    // player has typed so far (it scrolls up but stays in the PTY buffer)
                    lock (_streamWriterLock)
                    {
                        _streamWriter.Write("\r\n");       // new line, preserving current input
                        _streamWriter.Write(msg);
                        _streamWriter.Write("\r\n\x1b[0m"); // newline + reset color
                    }
                    anyWritten = true;
                }

                if (anyWritten)
                {
                    // Redraw the prompt on the new line
                    lock (_streamWriterLock)
                    {
                        _streamWriter.Write($"\x1b[{GetAnsiColorCode("bright_white")}m{prompt}");
                        _streamWriter.Flush();
                    }
                }
            }
        }
        catch (OperationCanceledException) { /* Normal cancellation when input received */ }
    }

    /// <summary>
    /// v0.65.2: synchronously drain any queued incoming messages (group/co-op
    /// broadcasts) and write them to the stream NOW, instead of waiting for the next
    /// GetInput to pump them. Used right before a blocking summary screen so queued
    /// co-op events (e.g. the final round's follower actions) appear in order BEFORE
    /// the summary rather than after it. No-op when there is no message source
    /// (single-player) or no stream. No prompt redraw.
    /// </summary>
    public void FlushIncomingMessages()
    {
        if (MessageSource == null || _streamWriter == null) return;
        try
        {
            lock (_streamWriterLock)
            {
                string? msg;
                while ((msg = MessageSource()) != null)
                    WriteRawAnsi("\r\n" + msg + "\r\n\x1b[0m");
            }
        }
        catch { }
    }

    // ═══════════════════════════════════════════════════════════════════
    // SPECTATOR OUTPUT FORWARDING
    // ═══════════════════════════════════════════════════════════════════

    /// <summary>Add a spectator's stream writer to receive duplicated output.</summary>
    public void AddSpectatorStream(TerminalEmulator spectatorTerminal)
    {
        lock (_spectatorLock)
        {
            if (!_spectatorTerminals.Contains(spectatorTerminal))
                _spectatorTerminals.Add(spectatorTerminal);
        }
    }

    /// <summary>Remove a spectator terminal.</summary>
    public void RemoveSpectatorStream(TerminalEmulator spectatorTerminal)
    {
        lock (_spectatorLock)
        {
            _spectatorTerminals.Remove(spectatorTerminal);
        }
    }

    /// <summary>Remove a spectator's stream writer (backward compat).</summary>
    public void RemoveSpectatorStream(StreamWriter writer)
    {
        lock (_spectatorLock)
        {
            _spectatorTerminals.RemoveAll(t => t.StreamWriterInternal == writer);
        }
    }

    /// <summary>Remove spectator by PlayerSession reference.</summary>
    public void RemoveSpectatorStream(UsurperRemake.Server.PlayerSession session)
    {
        var term = session.Context?.Terminal;
        if (term != null) RemoveSpectatorStream(term);
    }

    /// <summary>Remove all spectator streams.</summary>
    public void ClearSpectatorStreams()
    {
        lock (_spectatorLock)
        {
            _spectatorTerminals.Clear();
        }
    }

    // ═══════════════════════════════════════════════════════════════════
    // DB SNOOP CALLBACK (Web Admin Dashboard)
    // ═══════════════════════════════════════════════════════════════════

    /// <summary>Callback that receives plain-text output for web dashboard snoop.
    /// Set by MudServer.ExecuteAdminCommand when a snoop_start command is received.</summary>
    private Action<string>? _dbSnoopCallback;
    private readonly StringBuilder _snoopLineBuffer = new StringBuilder();

    /// <summary>Set or clear the DB snoop callback for web admin dashboard snooping.</summary>
    public void SetDbSnoopCallback(Action<string>? callback)
    {
        _dbSnoopCallback = callback;
        if (callback == null)
            _snoopLineBuffer.Clear();
    }

    /// <summary>Forward output to the DB snoop callback if active, buffering until complete lines.</summary>
    private void ForwardToDbSnoop(string rawAnsi)
    {
        var callback = _dbSnoopCallback;
        if (callback == null) return;
        try
        {
            // Strip ANSI escape codes for clean text output
            var plain = System.Text.RegularExpressions.Regex.Replace(rawAnsi, @"\x1B\[[0-9;]*[a-zA-Z]", "");
            if (string.IsNullOrEmpty(plain)) return;

            _snoopLineBuffer.Append(plain);

            // Flush complete lines to the callback
            while (true)
            {
                var buf = _snoopLineBuffer.ToString();
                int nlPos = buf.IndexOf('\n');
                if (nlPos < 0) break;

                var line = buf.Substring(0, nlPos).TrimEnd('\r');
                _snoopLineBuffer.Remove(0, nlPos + 1);

                if (line.Length > 0)
                    callback(line);
            }

            // Safety: flush if buffer gets very large (e.g., screen-clearing output with no newlines)
            if (_snoopLineBuffer.Length > 500)
            {
                callback(_snoopLineBuffer.ToString());
                _snoopLineBuffer.Clear();
            }
        }
        catch { /* Best-effort snoop */ }
    }

    /// <summary>Forward raw ANSI output to all spectator streams (thread-safe).</summary>
    private void ForwardToSpectators(string rawAnsi)
    {
        // Also forward to DB snoop callback for web admin dashboard
        ForwardToDbSnoop(rawAnsi);

        List<TerminalEmulator> snapshot;
        lock (_spectatorLock)
        {
            if (_spectatorTerminals.Count == 0) return;
            snapshot = new List<TerminalEmulator>(_spectatorTerminals);
        }

        foreach (var spectator in snapshot)
        {
            try
            {
                var sw = spectator.StreamWriterInternal;
                if (sw == null) continue;
                lock (spectator._streamWriterLock)
                {
                    sw.Write(rawAnsi);
                    sw.Flush();
                }
            }
            catch
            {
                // Spectator disconnected — remove silently
                lock (_spectatorLock) { _spectatorTerminals.Remove(spectator); }
            }
        }
    }

    /// <summary>Render markup text to a StringBuilder (for spectator forwarding).</summary>
    private static void RenderMarkupToStringBuilder(StringBuilder sb, string text)
    {
        int pos = 0;
        while (pos < text.Length)
        {
            var tagMatch = System.Text.RegularExpressions.Regex.Match(
                text.Substring(pos), @"^\[([a-z_]+)\]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            if (tagMatch.Success)
            {
                string colorName = tagMatch.Groups[1].Value;
                pos += tagMatch.Length;
                int depth = 1;
                int contentStart = pos;
                int contentEnd = pos;

                while (pos < text.Length && depth > 0)
                {
                    if (pos + 2 <= text.Length - 1 && text[pos] == '[' && text[pos + 1] == '/' && text[pos + 2] == ']')
                    {
                        depth--;
                        if (depth == 0) { contentEnd = pos; pos += 3; break; }
                        pos += 3;
                        continue;
                    }
                    var nestedMatch = System.Text.RegularExpressions.Regex.Match(
                        text.Substring(pos), @"^\[([a-z_]+)\]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (nestedMatch.Success) { depth++; pos += nestedMatch.Length; continue; }
                    pos++;
                }

                string content = text.Substring(contentStart, contentEnd - contentStart);
                sb.Append($"\x1b[{GetAnsiColorCode(colorName)}m");
                RenderMarkupToStringBuilder(sb, content);
                sb.Append("\x1b[0m");
                continue;
            }

            if (pos + 2 <= text.Length - 1 && text[pos] == '[' && text[pos + 1] == '/' && text[pos + 2] == ']')
            {
                pos += 3;
                continue;
            }

            sb.Append(text[pos]);
            pos++;
        }
    }

    /// <summary>
    /// The runs of a [colour]...[/] text, for an output that sets colours by name (the BBS socket terminal).
    /// The walk is the one RenderMarkupToStringBuilder makes: a "[word]" of letters and underscores opens a
    /// pair up to its matching "[/]", pairs nest, a "[/]" with no opening is dropped, and an opening with no
    /// matching "[/]" ends the text. A run's Color is the name of the pair it opens in; it is null from a
    /// "[/]" on, as the stream goes back to the colour of the Write after every pair. Empty runs are left out.
    /// </summary>
    internal static List<(string Text, string? Color)> MarkupSegments(string text)
    {
        var runs = new List<(string Text, string? Color)>();
        var run = new StringBuilder();
        string? color = null;
        void Flush() { if (run.Length > 0) { runs.Add((run.ToString(), color)); run.Clear(); } }
        void Walk(string part)
        {
            int pos = 0;
            while (pos < part.Length)
            {
                var tagMatch = System.Text.RegularExpressions.Regex.Match(
                    part.Substring(pos), @"^\[([a-z_]+)\]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

                if (tagMatch.Success)
                {
                    string colorName = tagMatch.Groups[1].Value;
                    pos += tagMatch.Length;
                    int depth = 1;
                    int contentStart = pos;
                    int contentEnd = pos;

                    while (pos < part.Length && depth > 0)
                    {
                        if (pos + 2 <= part.Length - 1 && part[pos] == '[' && part[pos + 1] == '/' && part[pos + 2] == ']')
                        {
                            depth--;
                            if (depth == 0) { contentEnd = pos; pos += 3; break; }
                            pos += 3;
                            continue;
                        }
                        var nestedMatch = System.Text.RegularExpressions.Regex.Match(
                            part.Substring(pos), @"^\[([a-z_]+)\]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        if (nestedMatch.Success) { depth++; pos += nestedMatch.Length; continue; }
                        pos++;
                    }

                    Flush();
                    color = colorName;
                    Walk(part.Substring(contentStart, contentEnd - contentStart));
                    Flush();
                    color = null;
                    continue;
                }

                if (pos + 2 <= part.Length - 1 && part[pos] == '[' && part[pos + 1] == '/' && part[pos + 2] == ']')
                {
                    pos += 3;
                    continue;
                }

                run.Append(part[pos]);
                pos++;
            }
        }
        Walk(text ?? "");
        Flush();
        return runs;
    }

    // ═══════════════════════════════════════════════════════════════════
    // MUD STREAM I/O HELPERS
    // ═══════════════════════════════════════════════════════════════════

    /// <summary>Write a line with ANSI color to the MUD TCP stream.</summary>
    private void WriteLineToStream(string text, string baseColor)
    {
        if (_streamWriter == null) return;

        if (string.IsNullOrEmpty(text))
        {
            lock (_streamWriterLock)
            {
                if (UseCp437)
                    WriteCp437ToStream("\r\n");
                else
                {
                    _streamWriter.WriteLine();
                    ForwardToSpectators("\r\n");
                }
            }
            return;
        }

        // Plain text mode — strip ANSI/markup/box-drawing for screen-reader clients
        if (IsPlainText)
        {
            var plain = ToPlainText(text) + "\r\n";
            lock (_streamWriterLock)
            {
                _streamWriter.Write(plain);
                _streamWriter.Flush();
            }
            return;
        }

        // Check for inline color tags
        if (!text.Contains("[") || !text.Contains("[/]"))
        {
            var ansi = $"\x1b[{GetAnsiColorCode(baseColor)}m{text}\r\n\x1b[0m";
            lock (_streamWriterLock)
            {
                if (UseCp437)
                    WriteCp437ToStream(ansi);
                else
                {
                    _streamWriter.Write(ansi);
                    ForwardToSpectators(ansi);
                }
            }
        }
        else
        {
            // Build the full ANSI string, then write atomically
            var sb = new StringBuilder();
            sb.Append($"\x1b[{GetAnsiColorCode(baseColor)}m");
            RenderMarkupToStringBuilder(sb, text);
            sb.Append("\r\n\x1b[0m");
            var fullAnsi = sb.ToString();

            lock (_streamWriterLock)
            {
                if (UseCp437)
                    WriteCp437ToStream(fullAnsi);
                else
                {
                    _streamWriter.Write(fullAnsi);
                    ForwardToSpectators(fullAnsi);
                }
            }
        }
    }

    /// <summary>Write text (no newline) with ANSI color to the MUD TCP stream.</summary>
    private void WriteToStream(string text, string color)
    {
        if (_streamWriter == null) return;

        if (IsPlainText)
        {
            var plain = ToPlainText(text);
            lock (_streamWriterLock)
            {
                _streamWriter.Write(plain);
                _streamWriter.Flush();
            }
            return;
        }

        // v1.2.8: a text with [colour]...[/] markup is rendered, as WriteLineToStream renders it (same test,
        // same parser), with no line end. A text without a pair is sent as it is.
        var ansi = text.Contains("[") && text.Contains("[/]")
            ? RenderMarkupInColor(text, color)
            : $"\x1b[{GetAnsiColorCode(color)}m{text}";
        lock (_streamWriterLock)
        {
            if (UseCp437)
                WriteCp437ToStream(ansi);
            else
            {
                _streamWriter.Write(ansi);
                ForwardToSpectators(ansi);
            }
        }
    }

    /// <summary>
    /// v1.2.8, for Write: the text in <paramref name="color"/> with its [colour]...[/] markup rendered by
    /// RenderMarkupToStringBuilder. That parser ends a pair with a reset; the colour of the Write is sent
    /// again after each reset, so the rest of the row keeps the colour it was written in.
    /// </summary>
    private string RenderMarkupInColor(string text, string color)
    {
        string baseCode = $"\x1b[{GetAnsiColorCode(color)}m";
        var sb = new StringBuilder(baseCode);
        RenderMarkupToStringBuilder(sb, text);
        sb.Replace("\x1b[0m", "\x1b[0m" + baseCode, baseCode.Length, sb.Length - baseCode.Length);
        return sb.ToString();
    }

    /// <summary>Parse [colorname]text[/] markup and write to the MUD TCP stream using ANSI codes.</summary>
    private void WriteMarkupToStream(string text)
    {
        if (_streamWriter == null) return;
        int pos = 0;

        while (pos < text.Length)
        {
            var tagMatch = System.Text.RegularExpressions.Regex.Match(
                text.Substring(pos), @"^\[([a-z_]+)\]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            if (tagMatch.Success)
            {
                string colorName = tagMatch.Groups[1].Value;
                pos += tagMatch.Length;
                int depth = 1;
                int contentStart = pos;
                int contentEnd = pos;

                while (pos < text.Length && depth > 0)
                {
                    if (pos + 2 <= text.Length - 1 && text[pos] == '[' && text[pos + 1] == '/' && text[pos + 2] == ']')
                    {
                        depth--;
                        if (depth == 0) { contentEnd = pos; pos += 3; break; }
                        pos += 3;
                        continue;
                    }
                    var nestedMatch = System.Text.RegularExpressions.Regex.Match(
                        text.Substring(pos), @"^\[([a-z_]+)\]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (nestedMatch.Success) { depth++; pos += nestedMatch.Length; continue; }
                    pos++;
                }

                string content = text.Substring(contentStart, contentEnd - contentStart);
                _streamWriter.Write($"\x1b[{GetAnsiColorCode(colorName)}m");
                WriteMarkupToStream(content);
                _streamWriter.Write("\x1b[0m");
                continue;
            }

            if (pos + 2 <= text.Length - 1 && text[pos] == '[' && text[pos + 1] == '/' && text[pos + 2] == ']')
            {
                pos += 3;
                continue;
            }

            _streamWriter.Write(text[pos]);
            pos++;
        }
    }
}

/// <summary>
/// v1.2.4: the peer closed the connection (a 0-byte read on the MUD stream). An IOException so
/// every existing IOException handler (PlayerSession ends the session) still catches it.
/// </summary>
public sealed class ConnectionClosedException : IOException
{
    public ConnectionClosedException() : base("connection closed by peer") { }

    /// <summary>
    /// v1.2.4: true when <paramref name="ex"/> (or an inner exception) means the player's
    /// connection is gone: the terminal's closed-connection signal, a socket failure under an
    /// IOException, or an IOException after the door detected the hang-up. Any other exception,
    /// a bare IOException included, is a real error.
    /// </summary>
    public static bool IsDisconnect(Exception? ex)
    {
        for (int depth = 0; ex != null && depth < 8; depth++)
        {
            if (ex is ConnectionClosedException) return true;
            if (ex is IOException && (ex.InnerException is System.Net.Sockets.SocketException || DoorMode.IsDisconnected))
                return true;
            if (ex is AggregateException agg && agg.InnerExceptions.Count == 1)
                ex = agg.InnerExceptions[0];
            else
                ex = ex.InnerException;
        }
        return false;
    }
}
