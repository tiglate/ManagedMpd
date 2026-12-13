using System.Text;

namespace ManagedMpd.Config;

/// <summary>Indicates the severity of a configuration diagnostic reported for an <see cref="MpdConfigDocument"/>.</summary>
public enum MpdConfigSeverity
{
    /// <summary>A non-fatal issue such as a deprecated option or an unknown directive that a newer MPD release might accept.</summary>
    Warning,

    /// <summary>A syntax, structural, or value error that prevents MPD from accepting the configuration.</summary>
    Error,
}

/// <summary>Describes a syntax, schema, or value problem detected in an <c>mpd.conf</c> document.</summary>
/// <param name="Line">The 1-based source line number, or <c>0</c> for diagnostics on newly inserted nodes.</param>
/// <param name="Severity">Whether the diagnostic is a <see cref="MpdConfigSeverity.Warning"/> or <see cref="MpdConfigSeverity.Error"/>.</param>
/// <param name="Message">An English description of the issue aligned with MPD's own parser diagnostics.</param>
/// <param name="Code">An optional machine-readable validation code (for example <c>NotNumber</c>, <c>OutOfRange</c>, or <c>PluginMissing</c>).</param>
/// <param name="Subject">An optional setting or <c>block/field</c> path identifying the offending parameter.</param>
public sealed record MpdConfigDiagnostic(
    int Line,
    MpdConfigSeverity Severity,
    string Message,
    string? Code = null,
    string? Subject = null);

/// <summary>
/// Represents a losslessly parsed <c>mpd.conf</c> document that preserves comments, blank lines, byte-order marks,
/// line endings, column alignment, inline trailing comments, <c>include</c> directives, and unrecognized lines byte-for-byte.
/// </summary>
public sealed class MpdConfigDocument
{
    private const char ByteOrderMark = '\uFEFF';

    private readonly List<MpdConfigEntry> entries = [];
    private readonly List<MpdConfigDiagnostic> diagnostics = [];
    private bool hasByteOrderMark;

    private MpdConfigDocument(string newLine) => NewLine = newLine;

    /// <summary>Gets all top-level entries (lines, settings, and blocks) in file order.</summary>
    public IReadOnlyList<MpdConfigEntry> Entries => entries;

    /// <summary>Gets the lexical and structural errors encountered while parsing the document.</summary>
    public IReadOnlyList<MpdConfigDiagnostic> Diagnostics => diagnostics;

    /// <summary>Gets the dominant line ending (<c>"\n"</c> or <c>"\r\n"</c>) used when inserting new lines into the document.</summary>
    public string NewLine { get; }

    /// <summary>Creates an empty <see cref="MpdConfigDocument"/> using <c>"\n"</c> line endings.</summary>
    /// <returns>A new empty <see cref="MpdConfigDocument"/>.</returns>
    public static MpdConfigDocument CreateEmpty() => new("\n");

    /// <summary>Parses raw <c>mpd.conf</c> text into a lossless <see cref="MpdConfigDocument"/>.</summary>
    /// <param name="text">The configuration file text.</param>
    /// <returns>The parsed <see cref="MpdConfigDocument"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public static MpdConfigDocument Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        bool bom = text.Length > 0 && text[0] == ByteOrderMark;
        if (bom) text = text[1..];
        List<(string Text, string Ending)> rows = Split(text);
        int crlf = rows.Count(row => row.Ending == "\r\n");
        int lf = rows.Count(row => row.Ending == "\n");
        MpdConfigDocument document = new(crlf > lf ? "\r\n" : "\n") { hasByteOrderMark = bom };
        document.Read(rows);
        return document;
    }

    private static List<(string Text, string Ending)> Split(string text)
    {
        List<(string, string)> rows = [];
        int start = 0;
        while (start < text.Length)
        {
            int newline = text.IndexOf('\n', start);
            if (newline < 0)
            {
                rows.Add((text[start..], string.Empty));
                break;
            }
            bool carriage = newline > start && text[newline - 1] == '\r';
            int end = carriage ? newline - 1 : newline;
            rows.Add((text[start..end], carriage ? "\r\n" : "\n"));
            start = newline + 1;
        }
        return rows;
    }

    private void Read(List<(string Text, string Ending)> rows)
    {
        MpdConfigBlock? block = null;
        for (int index = 0; index < rows.Count; index++)
        {
            (string text, string ending) = rows[index];
            int number = index + 1;
            string trimmed = text.TrimStart(' ', '\t', '\r', '\f', '\v');
            bool plain = trimmed.Length == 0 || trimmed[0] == '#';
            if (block is not null)
            {
                if (plain) block.Lines.Add(new MpdConfigLine(text, ending, number));
                else if (trimmed[0] == '}') block = Close(block, text, ending, number, trimmed);
                else block.Lines.Add(ParseSettingLine(text, ending, number));
                continue;
            }
            if (plain)
            {
                entries.Add(new MpdConfigLine(text, ending, number));
                continue;
            }
            int nameEnd = MpdConfigSyntax.ReadName(trimmed, 0, out string name, out string? nameError);
            if (nameEnd < 0)
            {
                entries.Add(Report(new MpdConfigLine(text, ending, number), nameError!));
                continue;
            }
            int afterSpace = nameEnd;
            while (afterSpace < trimmed.Length && MpdConfigSyntax.IsSpace(trimmed[afterSpace])) afterSpace++;
            if (afterSpace < trimmed.Length && trimmed[afterSpace] == '{')
            {
                MpdConfigLine open = new(text, ending, number);
                string rest = trimmed[(afterSpace + 1)..].TrimStart(' ', '\t', '\r', '\f', '\v');
                if (rest.Length > 0 && rest[0] != '#') Report(open, "Unknown tokens after '{'");
                block = new MpdConfigBlock(name, open);
                entries.Add(block);
                continue;
            }
            entries.Add(ParseSettingLine(text, ending, number));
        }
        if (block is not null) Report(block.Open, "Expected '}' before end-of-file");
    }

    private MpdConfigBlock? Close(MpdConfigBlock block, string text, string ending, int number, string trimmed)
    {
        MpdConfigLine close = new(text, ending, number);
        string rest = trimmed[1..].TrimStart(' ', '\t', '\r', '\f', '\v');
        if (rest.Length > 0 && rest[0] != '#') Report(close, "Unknown tokens after '}'");
        block.Close = close;
        return null;
    }

    private MpdConfigLine Report(MpdConfigLine line, string message)
    {
        line.Error = message;
        diagnostics.Add(new MpdConfigDiagnostic(line.Number, MpdConfigSeverity.Error, message));
        return line;
    }

    private MpdConfigLine ParseSettingLine(string text, string ending, int number)
    {
        int start = 0;
        while (start < text.Length && MpdConfigSyntax.IsSpace(text[start])) start++;
        int nameEnd = MpdConfigSyntax.ReadName(text, start, out string name, out string? error);
        if (nameEnd < 0) return Fail(text, ending, number, error!);
        int index = nameEnd;
        while (index < text.Length && MpdConfigSyntax.IsSpace(text[index])) index++;
        string? value = null;
        int valueStart = -1;
        int valueLength = 0;
        if (index >= text.Length || text[index] == '#')
        {
            bool optionalValue = MpdSettingCatalog.FindSetting(name)?.Repeatable == true;
            if (!optionalValue) return Fail(text, ending, number, "Value missing");
        }
        else
        {
            int end = MpdConfigSyntax.ReadQuoted(text, index, out string parsed, out error);
            if (end < 0) return Fail(text, ending, number, error!);
            value = parsed;
            valueStart = index;
            valueLength = end - index;
            int tail = end;
            while (tail < text.Length && MpdConfigSyntax.IsSpace(text[tail])) tail++;
            if (tail < text.Length && text[tail] != '#') return Fail(text, ending, number, "Unknown tokens after value");
        }
        return new MpdConfigSetting(text, ending, number, name, value, valueStart, valueLength);
    }

    private MpdConfigLine Fail(string text, string ending, int number, string message) =>
        Report(new MpdConfigLine(text, ending, number), message);

    /// <summary>Serializes the entire document back to <c>mpd.conf</c> text. An unedited document serializes identically to its input.</summary>
    /// <returns>The serialized configuration file contents.</returns>
    public string Serialize()
    {
        StringBuilder builder = new();
        if (hasByteOrderMark) builder.Append(ByteOrderMark);
        foreach (MpdConfigEntry entry in entries) Append(builder, entry);
        return builder.ToString();
    }

    /// <summary>Returns the serialized <c>mpd.conf</c> text (equivalent to <see cref="Serialize"/>).</summary>
    /// <returns>The serialized configuration file contents.</returns>
    public override string ToString() => Serialize();

    private static void Append(StringBuilder builder, MpdConfigEntry entry)
    {
        switch (entry)
        {
            case MpdConfigLine line:
                builder.Append(line.Text).Append(line.LineEnding);
                break;
            case MpdConfigBlock block:
                builder.Append(block.Open.Text).Append(block.Open.LineEnding);
                foreach (MpdConfigLine line in block.Lines) builder.Append(line.Text).Append(line.LineEnding);
                if (block.Close is { } close) builder.Append(close.Text).Append(close.LineEnding);
                break;
        }
    }

    /// <summary>Gets all top-level <see cref="MpdConfigSetting"/> nodes in file order.</summary>
    public IEnumerable<MpdConfigSetting> Settings => entries.OfType<MpdConfigSetting>();

    /// <summary>Gets all top-level <c>include</c> and <c>include_optional</c> directives (preserved in place and never inlined).</summary>
    public IEnumerable<MpdConfigSetting> Includes => Settings.Where(setting => setting.Name is "include" or "include_optional");

    /// <summary>Gets all top-level <see cref="MpdConfigBlock"/> nodes in file order.</summary>
    public IEnumerable<MpdConfigBlock> Blocks => entries.OfType<MpdConfigBlock>();

    /// <summary>Gets all top-level blocks matching <paramref name="name"/> (for example <c>audio_output</c>), in file order.</summary>
    /// <param name="name">The block identifier.</param>
    /// <returns>The matching <see cref="MpdConfigBlock"/> nodes.</returns>
    public IEnumerable<MpdConfigBlock> BlocksNamed(string name) => Blocks.Where(block => block.Name == name);

    /// <summary>Gets the effective value of top-level setting <paramref name="name"/> (the last occurrence in the file), or <see langword="null"/> if absent.</summary>
    /// <param name="name">The setting identifier.</param>
    /// <returns>The effective unescaped value, or <see langword="null"/>.</returns>
    public string? Get(string name) => Settings.LastOrDefault(setting => setting.Name == name)?.Value;

    /// <summary>
    /// Gets all effective values of a repeatable top-level setting <paramref name="name"/>.
    /// An occurrence without a value clears earlier occurrences, matching MPD's own evaluation semantics.
    /// </summary>
    /// <param name="name">The repeatable setting identifier (such as <c>bind_to_address</c> or <c>password</c>).</param>
    /// <returns>The active values in file order.</returns>
    public IReadOnlyList<string> GetAll(string name)
    {
        List<string> values = [];
        foreach (MpdConfigSetting setting in Settings.Where(item => item.Name == name))
        {
            if (setting.Value is null) values.Clear();
            else values.Add(setting.Value);
        }
        return values;
    }

    /// <summary>
    /// Sets top-level setting <paramref name="name"/> to <paramref name="value"/>, updating the last existing directive in place,
    /// inserting a new directive after existing top-level settings when absent, or removing all occurrences when <paramref name="value"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="name">The valid <c>mpd.conf</c> setting name.</param>
    /// <param name="value">The new value, or <see langword="null"/> to remove the setting.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is invalid, or <paramref name="value"/> contains a line break or NUL.</exception>
    public void Set(string name, string? value)
    {
        MpdConfigSyntax.RequireName(name);
        List<MpdConfigSetting> existing = [.. Settings.Where(setting => setting.Name == name)];
        if (value is null)
        {
            foreach (MpdConfigSetting setting in existing) entries.Remove(setting);
            return;
        }
        if (existing.Count > 0)
        {
            existing[^1].Value = value;
            return;
        }
        Insert(new MpdConfigSetting(string.Empty, name, value, NewLine), AfterLastSetting());
    }

    /// <summary>Replaces all occurrences of repeatable setting <paramref name="name"/> with <paramref name="values"/>, reusing existing lines in order.</summary>
    /// <param name="name">The valid <c>mpd.conf</c> setting name.</param>
    /// <param name="values">The replacement values.</param>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is invalid, or an element of <paramref name="values"/> contains a line break or NUL.</exception>
    public void SetAll(string name, IReadOnlyList<string> values)
    {
        MpdConfigSyntax.RequireName(name);
        ArgumentNullException.ThrowIfNull(values);
        List<MpdConfigSetting> existing = [.. Settings.Where(setting => setting.Name == name)];
        for (int index = 0; index < existing.Count; index++)
        {
            if (index < values.Count) existing[index].Value = values[index];
            else entries.Remove(existing[index]);
        }
        int kept = Math.Min(existing.Count, values.Count);
        int position = kept > 0 ? entries.IndexOf(existing[kept - 1]) + 1 : AfterLastSetting();
        for (int index = kept; index < values.Count; index++)
            Insert(new MpdConfigSetting(string.Empty, name, values[index], NewLine), position++);
    }

    /// <summary>Appends a new <c>name { ... }</c> block at the end of the document, separated by a blank line when preceded by content.</summary>
    /// <param name="name">The valid <c>mpd.conf</c> block name (such as <c>audio_output</c>).</param>
    /// <returns>The newly appended <see cref="MpdConfigBlock"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a valid block identifier.</exception>
    public MpdConfigBlock AddBlock(string name)
    {
        MpdConfigSyntax.RequireName(name);
        EnsureLastLineEnds();
        if (entries.Count > 0 && !LastLineIsBlank())
            entries.Add(new MpdConfigLine(string.Empty, NewLine, 0));
        MpdConfigBlock block = new(name, new MpdConfigLine($"{name} {{", NewLine, 0))
        {
            Close = new MpdConfigLine("}", NewLine, 0),
        };
        entries.Add(block);
        return block;
    }

    /// <summary>Removes <paramref name="block"/> from the document along with its separating blank line when redundant.</summary>
    /// <param name="block">The block to remove.</param>
    /// <returns><see langword="true"/> if <paramref name="block"/> was found and removed; otherwise <see langword="false"/>.</returns>
    public bool Remove(MpdConfigBlock block)
    {
        int index = entries.IndexOf(block);
        if (index < 0) return false;
        entries.RemoveAt(index);
        if (index > 0
            && entries[index - 1] is MpdConfigLine { IsBlank: true }
            && (index >= entries.Count || entries[index] is MpdConfigLine { IsBlank: true }))
        {
            entries.RemoveAt(index - 1);
        }
        return true;
    }

    /// <summary>Removes a specific top-level <see cref="MpdConfigSetting"/> node.</summary>
    /// <param name="setting">The setting line to remove.</param>
    /// <returns><see langword="true"/> if <paramref name="setting"/> was found and removed; otherwise <see langword="false"/>.</returns>
    public bool Remove(MpdConfigSetting setting) => entries.Remove(setting);

    /// <summary>
    /// Swaps <paramref name="block"/> with the nearest sibling block of the same <see cref="MpdConfigBlock.Name"/>
    /// before it (<paramref name="offset"/> &lt; 0) or after it (<paramref name="offset"/> &gt; 0).
    /// </summary>
    /// <param name="block">The block to move.</param>
    /// <param name="offset">A negative value to move earlier, or a positive value to move later.</param>
    /// <returns><see langword="true"/> if a sibling block of the same name was found and swapped; otherwise <see langword="false"/>.</returns>
    public bool Move(MpdConfigBlock block, int offset)
    {
        int from = entries.IndexOf(block);
        if (from < 0 || offset == 0) return false;
        int step = Math.Sign(offset);
        for (int index = from + step; index >= 0 && index < entries.Count; index += step)
        {
            if (entries[index] is not MpdConfigBlock other || other.Name != block.Name) continue;
            (entries[from], entries[index]) = (entries[index], entries[from]);
            return true;
        }
        return false;
    }

    private bool LastLineIsBlank() => entries[^1] is MpdConfigLine { IsBlank: true };

    private int AfterLastSetting()
    {
        int last = entries.FindLastIndex(entry => entry is MpdConfigSetting);
        if (last >= 0) return last + 1;
        int firstBlock = entries.FindIndex(entry => entry is MpdConfigBlock);
        return firstBlock >= 0 ? firstBlock : entries.Count;
    }

    private void Insert(MpdConfigEntry entry, int position)
    {
        if (position >= entries.Count) EnsureLastLineEnds();
        entries.Insert(position, entry);
    }

    private void EnsureLastLineEnds()
    {
        MpdConfigLine? last = entries.Count == 0 ? null : entries[^1] switch
        {
            MpdConfigLine line => line,
            MpdConfigBlock block => block.Close ?? block.Lines.LastOrDefault() ?? block.Open,
            _ => null,
        };
        if (last is { LineEnding.Length: 0 }) last.LineEnding = NewLine;
    }

    /// <summary>
    /// Validates the document against MPD's structural and schema rules, combining parse errors with checks for
    /// duplicate non-repeatable blocks, duplicate parameters inside blocks, field values, required plugin keys,
    /// deprecated parameters, and unrecognized names.
    /// </summary>
    /// <returns>All <see cref="MpdConfigDiagnostic"/> items found in the document.</returns>
    public IReadOnlyList<MpdConfigDiagnostic> Validate()
    {
        List<MpdConfigDiagnostic> found = [.. diagnostics];
        foreach (MpdConfigSetting setting in Settings)
        {
            if (setting.Name is "include" or "include_optional")
            {
                if (setting.Value is null)
                    found.Add(new MpdConfigDiagnostic(setting.Number, MpdConfigSeverity.Error, "Value missing"));
                continue;
            }
            MpdSettingDefinition? definition = MpdSettingCatalog.FindSetting(setting.Name);
            if (definition is null)
                found.Add(new MpdConfigDiagnostic(setting.Number, MpdConfigSeverity.Warning, $"Unrecognized parameter: {setting.Name}; this MPD version may not accept it"));
            else if (definition.Deprecated)
                found.Add(new MpdConfigDiagnostic(setting.Number, MpdConfigSeverity.Warning, $"{setting.Name} is deprecated"));
            if (definition is not null && MpdFieldEditor.Validate(definition, setting.Value) is { } code)
                found.Add(new MpdConfigDiagnostic(setting.Number, MpdConfigSeverity.Error, $"{setting.Name}: {code}", code, setting.Name));
        }
        foreach (IGrouping<string, MpdConfigBlock> group in Blocks.GroupBy(block => block.Name))
        {
            MpdBlockDefinition? definition = MpdSettingCatalog.FindBlock(group.Key);
            if (definition is null)
            {
                foreach (MpdConfigBlock block in group)
                    found.Add(new MpdConfigDiagnostic(block.Number, MpdConfigSeverity.Warning, $"Unrecognized parameter: {block.Name}; this MPD version may not accept it"));
                continue;
            }
            if (!definition.Repeatable && group.Count() > 1)
                found.Add(new MpdConfigDiagnostic(group.ElementAt(1).Number, MpdConfigSeverity.Error, $"{group.Key} may appear only once"));
            foreach (MpdConfigBlock block in group)
            {
                MpdBlockEditor editor = new(block, definition, () => { });
                foreach (MpdFieldEditor field in editor.Fields.Where(field => field.Error is not null))
                    found.Add(new MpdConfigDiagnostic(block.Number, MpdConfigSeverity.Error,
                        $"{block.Name}/{field.Name}: {field.Error}", field.Error, $"{block.Name}/{field.Name}"));
                if (definition.PluginKey is { } key && block.Get(key) is null)
                    found.Add(new MpdConfigDiagnostic(block.Number, MpdConfigSeverity.Error,
                        $"{block.Name}: {key} is missing", "PluginMissing", $"{block.Name}/{key}"));
                if (definition.Deprecated)
                    found.Add(new MpdConfigDiagnostic(block.Number, MpdConfigSeverity.Warning, $"{block.Name} is deprecated"));
                foreach (IGrouping<string, MpdConfigSetting> duplicate in block.Settings.GroupBy(setting => setting.Name).Where(item => item.Count() > 1))
                    found.Add(new MpdConfigDiagnostic(duplicate.ElementAt(1).Number, MpdConfigSeverity.Error, $"{duplicate.Key} is duplicate"));
            }
        }
        return found;
    }
}
