namespace ManagedMpd.Config;

/// <summary>Represents an abstract syntax node in an <see cref="MpdConfigDocument"/>: a raw line, a setting, or a <c>name { ... }</c> block.</summary>
public abstract class MpdConfigEntry
{
    private protected MpdConfigEntry()
    {
    }
}

/// <summary>
/// Represents a single line in an <c>mpd.conf</c> document together with its trailing line ending.
/// Blank lines, comments, and syntactically invalid lines remain unmodified <see cref="MpdConfigLine"/> nodes
/// so round-trip serialization preserves the original file verbatim.
/// </summary>
public class MpdConfigLine : MpdConfigEntry
{
    internal MpdConfigLine(string text, string lineEnding, int number)
    {
        Text = text;
        LineEnding = lineEnding;
        Number = number;
    }

    /// <summary>Gets the line content excluding <see cref="LineEnding"/>.</summary>
    public string Text { get; internal set; }

    /// <summary>Gets the line ending following <see cref="Text"/> (<c>"\n"</c>, <c>"\r\n"</c>, or empty on an unterminated final line).</summary>
    public string LineEnding { get; internal set; }

    /// <summary>Gets the 1-based line number when parsed from text, or <c>0</c> for lines inserted programmatically.</summary>
    public int Number { get; }

    /// <summary>Gets the lexical or structural error detected on this line, or <see langword="null"/> when valid.</summary>
    public string? Error { get; internal set; }

    /// <summary>Gets a value indicating whether the line contains only whitespace.</summary>
    public bool IsBlank => string.IsNullOrWhiteSpace(Text);

    /// <summary>Gets a value indicating whether the first non-whitespace character on the line is <c>#</c>.</summary>
    public bool IsComment => Text.AsSpan().TrimStart().StartsWith("#", StringComparison.Ordinal);
}

/// <summary>
/// Represents a <c>name "value"</c> directive line (including <c>include</c>, <c>include_optional</c>, and value-less reset directives).
/// </summary>
public sealed class MpdConfigSetting : MpdConfigLine
{
    private string? value;
    private int valueStart = -1;
    private int valueLength;

    internal MpdConfigSetting(string text, string lineEnding, int number, string name, string? value, int valueStart, int valueLength)
        : base(text, lineEnding, number)
    {
        Name = name;
        int indentEnd = 0;
        while (indentEnd < text.Length && MpdConfigSyntax.IsSpace(text[indentEnd])) indentEnd++;
        Indent = text[..indentEnd];
        this.value = value;
        this.valueStart = valueStart;
        this.valueLength = valueLength;
    }

    internal MpdConfigSetting(string indent, string name, string? value, string lineEnding)
        : base(string.Empty, lineEnding, 0)
    {
        Name = name;
        Indent = indent;
        Text = indent + name;
        if (value is not null) Value = value;
    }

    private string Indent { get; }

    /// <summary>Gets the directive identifier (for example <c>music_directory</c> or <c>port</c>).</summary>
    public string Name { get; }

    /// <summary>
    /// Gets or sets the unescaped string value of the setting, or <see langword="null"/> for a repeatable setting written
    /// without a value (which clears earlier values in MPD).
    /// </summary>
    /// <remarks>
    /// Updating <see cref="Value"/> splices only the quoted literal within <see cref="MpdConfigLine.Text"/>, preserving
    /// leading indentation, column alignment, and trailing <c>#</c> comments.
    /// </remarks>
    /// <exception cref="ArgumentException">The assigned value contains a line break or NUL character.</exception>
    public string? Value
    {
        get => value;
        set
        {
            if (string.Equals(this.value, value, StringComparison.Ordinal) && (value is null || valueStart >= 0)) return;
            if (value is not null)
            {
                string quoted = MpdConfigSyntax.Quote(value);
                this.value = value;
                Error = null;
                if (valueStart >= 0)
                {
                    Text = string.Concat(Text.AsSpan(0, valueStart), quoted, Text.AsSpan(valueStart + valueLength));
                    valueLength = quoted.Length;
                }
                else
                {
                    Text = $"{(Text.Length > 0 ? Text.TrimEnd() : Indent + Name)} {quoted}";
                    valueStart = Text.Length - quoted.Length;
                    valueLength = quoted.Length;
                }
            }
            else
            {
                this.value = null;
                Error = null;
                Text = Indent + Name;
                valueStart = -1;
                valueLength = 0;
            }
        }
    }
}

/// <summary>Represents a <c>name { ... }</c> configuration block such as <c>audio_output</c>, <c>decoder</c>, or <c>database</c>.</summary>
public sealed class MpdConfigBlock : MpdConfigEntry
{
    internal MpdConfigBlock(string name, MpdConfigLine open)
    {
        Name = name;
        Open = open;
    }

    /// <summary>Gets the block type identifier (for example <c>audio_output</c>).</summary>
    public string Name { get; }

    internal MpdConfigLine Open { get; }

    internal MpdConfigLine? Close { get; set; }

    internal List<MpdConfigLine> Lines { get; } = [];

    /// <summary>Gets the 1-based line number of the opening brace line, or <c>0</c> for blocks added programmatically.</summary>
    public int Number => Open.Number;

    /// <summary>Gets a value indicating whether the block has a matching closing <c>}</c> line.</summary>
    public bool IsClosed => Close is not null;

    /// <summary>Gets alllines inside the block (settings, comments, and blank lines), in file order.</summary>
    public IReadOnlyList<MpdConfigLine> AllLines => Lines;

    /// <summary>Gets the parsed <see cref="MpdConfigSetting"/> directives inside the block, in file order.</summary>
    public IEnumerable<MpdConfigSetting> Settings => Lines.OfType<MpdConfigSetting>();

    /// <summary>Gets the first value of setting <paramref name="name"/> inside the block, or <see langword="null"/> if absent.</summary>
    /// <param name="name">The block parameter name (for example <c>type</c>, <c>name</c>, or <c>device</c>).</param>
    /// <returns>The unescaped value, or <see langword="null"/>.</returns>
    public string? Get(string name) => Settings.FirstOrDefault(item => item.Name == name)?.Value;

    /// <summary>Gets all non-null values of setting <paramref name="name"/> inside the block, in file order.</summary>
    /// <param name="name">The block parameter name.</param>
    /// <returns>The values present in the block.</returns>
    public IReadOnlyList<string> GetAll(string name) =>
        [.. Settings.Where(item => item.Name == name && item.Value is not null).Select(item => item.Value!)];

    /// <summary>
    /// Sets parameter <paramref name="name"/> inside the block, updating an existing line in place, inserting a new indented
    /// line after the last setting when absent, or removing all lines named <paramref name="name"/> when <paramref name="value"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="name">The valid <c>mpd.conf</c> parameter name.</param>
    /// <param name="value">The new value, or <see langword="null"/> to remove the parameter.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is invalid, or <paramref name="value"/> contains a line break or NUL.</exception>
    public void Set(string name, string? value)
    {
        MpdConfigSyntax.RequireName(name);
        MpdConfigSetting? existing = Settings.FirstOrDefault(item => item.Name == name);
        if (value is null)
        {
            Lines.RemoveAll(line => line is MpdConfigSetting setting && setting.Name == name);
            return;
        }
        if (existing is not null)
        {
            existing.Value = value;
            return;
        }
        string ending = Open.LineEnding.Length > 0 ? Open.LineEnding : "\n";
        MpdConfigSetting added = new("    ", name, value, ending);
        int last = Lines.FindLastIndex(line => line is MpdConfigSetting);
        Lines.Insert(last + 1, added);
    }

    /// <summary>Removes a specific <see cref="MpdConfigSetting"/> node from the block.</summary>
    /// <param name="setting">The setting line to remove.</param>
    /// <returns><see langword="true"/> if <paramref name="setting"/> belonged to this block and was removed; otherwise <see langword="false"/>.</returns>
    public bool Remove(MpdConfigSetting setting) => Lines.Remove(setting);
}
