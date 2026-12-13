namespace ManagedMpd.Config;

/// <summary>
/// Coordinates structured editing, dirty-state tracking, schema validation, and atomic saving of an <c>mpd.conf</c> file
/// backed directly by a lossless <see cref="MpdConfigDocument"/>.
/// </summary>
public sealed class MpdConfigEditor
{
    private string baseline = string.Empty;

    /// <summary>Initializes a new instance of the <see cref="MpdConfigEditor"/> class with an empty document.</summary>
    public MpdConfigEditor() => Document = MpdConfigDocument.CreateEmpty();

    /// <summary>Gets the underlying <see cref="MpdConfigDocument"/> reflecting all edits in real time.</summary>
    public MpdConfigDocument Document { get; private set; }

    /// <summary>Gets the file path currently associated with the editor, or <see langword="null"/> before a file is loaded or chosen.</summary>
    public string? Path { get; private set; }

    /// <summary>Gets a value indicating whether the current user lacks write permission to <see cref="Path"/>.</summary>
    public bool IsReadOnly { get; private set; }

    /// <summary>Gets a value indicating whether <see cref="Document"/> differs from the last loaded or saved baseline text.</summary>
    public bool IsDirty => !string.Equals(Document.Serialize(), baseline, StringComparison.Ordinal);

    /// <summary>Raised whenever any field, repeatable line, block, or raw text edit modifies or saves the document.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised when the entire <see cref="Document"/> instance is replaced (via <see cref="Load"/>, <see cref="StartNew"/>, or <see cref="SetText"/>).</summary>
    public event EventHandler? Reloaded;

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Loads an existing <c>mpd.conf</c> file from <paramref name="path"/> and resets dirty-tracking baseline state.</summary>
    /// <param name="path">The file path to load.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is <see langword="null"/> or empty.</exception>
    public void Load(string path)
    {
        Document = MpdConfigFile.Load(path);
        Path = path;
        IsReadOnly = !MpdConfigFile.CanWrite(path);
        baseline = Document.Serialize();
        Reloaded?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Starts a fresh empty configuration associated with target <paramref name="path"/> without writing to disk yet.</summary>
    /// <param name="path">The intended save path.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is <see langword="null"/> or empty.</exception>
    public void StartNew(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        Document = MpdConfigDocument.CreateEmpty();
        Path = path;
        IsReadOnly = !MpdConfigFile.CanWrite(path);
        baseline = string.Empty;
        Reloaded?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Gets the current serialized <c>mpd.conf</c> text.</summary>
    public string Text => Document.Serialize();

    /// <summary>
    /// Replaces <see cref="Document"/> by parsing <paramref name="text"/> while keeping the saved baseline for <see cref="IsDirty"/>.
    /// </summary>
    /// <param name="text">The updated raw configuration text.</param>
    /// <param name="reload">When <see langword="true"/>, raises <see cref="Reloaded"/> before <see cref="Changed"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public void SetText(string text, bool reload = true)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (string.Equals(text, Text, StringComparison.Ordinal)) return;
        Document = MpdConfigDocument.Parse(text);
        if (reload) Reloaded?.Invoke(this, EventArgs.Empty);
        OnChanged();
    }

    /// <summary>Creates <see cref="MpdFieldEditor"/> wrappers for all non-repeatable top-level settings in <paramref name="group"/>.</summary>
    /// <param name="group">The functional setting group.</param>
    /// <returns>The field editors for <paramref name="group"/>.</returns>
    public IReadOnlyList<MpdFieldEditor> Fields(MpdSettingGroup group) =>
    [
        .. MpdSettingCatalog.Settings
            .Where(item => item.Group == group && !item.Repeatable)
            .Select(item => new MpdFieldEditor(
                item,
                () => Document.Get(item.Name),
                value => Document.Set(item.Name, value),
                OnChanged)),
    ];

    /// <summary>Gets the active values of repeatable top-level setting <paramref name="name"/> (such as <c>bind_to_address</c> or <c>password</c>).</summary>
    /// <param name="name">The repeatable setting name.</param>
    /// <returns>The current effective values.</returns>
    public IReadOnlyList<string> Lines(string name) => Document.GetAll(name);

    /// <summary>Replaces all occurrences of repeatable top-level setting <paramref name="name"/> with trimmed non-empty <paramref name="values"/>.</summary>
    /// <param name="name">The repeatable setting name.</param>
    /// <param name="values">The new values.</param>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is invalid, or an element contains a line break or NUL.</exception>
    public void SetLines(string name, IReadOnlyList<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        string[] cleaned = [.. values.Select(value => value.Trim()).Where(value => value.Length > 0)];
        if (cleaned.SequenceEqual(Document.GetAll(name), StringComparer.Ordinal)) return;
        Document.SetAll(name, cleaned);
        OnChanged();
    }

    /// <summary>Gets <see cref="MpdBlockEditor"/> wrappers for all blocks named <paramref name="blockName"/> (for example <c>audio_output</c>).</summary>
    /// <param name="blockName">The block directive name.</param>
    /// <returns>The block editors in file order.</returns>
    public IReadOnlyList<MpdBlockEditor> Blocks(string blockName) =>
        [.. Document.BlocksNamed(blockName).Select(block => new MpdBlockEditor(block, MpdSettingCatalog.FindBlock(blockName), OnChanged))];

    /// <summary>Appends a new block named <paramref name="blockName"/>, optionally pre-populating its <paramref name="plugin"/> key.</summary>
    /// <param name="blockName">The block directive name.</param>
    /// <param name="plugin">An optional initial plugin name (such as <c>alsa</c> or <c>pipewire</c>).</param>
    /// <returns>An <see cref="MpdBlockEditor"/> for the newly added block.</returns>
    public MpdBlockEditor AddBlock(string blockName, string? plugin = null)
    {
        MpdBlockDefinition? definition = MpdSettingCatalog.FindBlock(blockName);
        MpdConfigBlock block = Document.AddBlock(blockName);
        if (definition?.PluginKey is { } key && !string.IsNullOrEmpty(plugin))
            block.Set(key, plugin);
        OnChanged();
        return new MpdBlockEditor(block, definition, OnChanged);
    }

    /// <summary>Removes the block managed by <paramref name="editor"/> from the document.</summary>
    /// <param name="editor">The block editor to remove.</param>
    /// <exception cref="ArgumentNullException"><paramref name="editor"/> is <see langword="null"/>.</exception>
    public void RemoveBlock(MpdBlockEditor editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (Document.Remove(editor.Block)) OnChanged();
    }

    /// <summary>Moves <paramref name="editor"/>'s block earlier (<paramref name="offset"/> &lt; 0) or later (<paramref name="offset"/> &gt; 0) among blocks of the same type.</summary>
    /// <param name="editor">The block editor to move.</param>
    /// <param name="offset">The direction to swap (<c>-1</c> or <c>+1</c>).</param>
    /// <returns><see langword="true"/> if the block was moved; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="editor"/> is <see langword="null"/>.</exception>
    public bool MoveBlock(MpdBlockEditor editor, int offset)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (!Document.Move(editor.Block, offset)) return false;
        OnChanged();
        return true;
    }

    /// <summary>Gets top-level settings not listed in <see cref="MpdSettingCatalog"/> (excluding <c>include</c> and <c>include_optional</c>).</summary>
    public IReadOnlyList<MpdConfigSetting> OtherSettings =>
    [
        .. Document.Settings.Where(setting =>
            setting.Name is not "include" and not "include_optional"
            && MpdSettingCatalog.FindSetting(setting.Name) is null),
    ];

    /// <summary>Sets an arbitrary top-level setting by <paramref name="name"/>.</summary>
    /// <param name="name">The valid <c>mpd.conf</c> setting name.</param>
    /// <param name="value">The setting value.</param>
    public void SetOther(string name, string value)
    {
        Document.Set(name, value);
        OnChanged();
    }

    /// <summary>Removes a specific top-level <paramref name="setting"/> node.</summary>
    /// <param name="setting">The setting node to remove.</param>
    public void RemoveSetting(MpdConfigSetting setting)
    {
        if (Document.Remove(setting)) OnChanged();
    }

    /// <summary>Gets all top-level <c>include</c> and <c>include_optional</c> directives.</summary>
    public IReadOnlyList<MpdConfigSetting> Includes => [.. Document.Includes];

    /// <summary>Gets blocks whose directive names are not listed in <see cref="MpdSettingCatalog"/>.</summary>
    public IReadOnlyList<MpdConfigBlock> UnknownBlocks =>
        [.. Document.Blocks.Where(block => MpdSettingCatalog.FindBlock(block.Name) is null)];

    /// <summary>
    /// Gets all structural, catalog, field-value, and missing-plugin diagnostics currently present in <see cref="Document"/>.
    /// </summary>
    public IReadOnlyList<MpdConfigDiagnostic> Problems => Document.Validate();

    /// <summary>Gets a value indicating whether <see cref="Problems"/> contains zero <see cref="MpdConfigSeverity.Error"/> diagnostics.</summary>
    public bool CanSave => !Problems.Any(problem => problem.Severity == MpdConfigSeverity.Error);

    /// <summary>Atomically writes <see cref="Document"/> to <see cref="Path"/>, creating a timestamped backup if the file already exists.</summary>
    /// <returns>The backup file path, or <see langword="null"/> when writing a brand-new file.</returns>
    /// <exception cref="InvalidOperationException"><see cref="Path"/> is unset, or <see cref="CanSave"/> is <see langword="false"/>.</exception>
    public string? Save()
    {
        if (Path is null)
            throw new InvalidOperationException("Choose a file path first.");
        return SaveAs(Path);
    }

    /// <summary>Atomically writes <see cref="Document"/> to <paramref name="path"/> and updates <see cref="Path"/> and baseline tracking.</summary>
    /// <param name="path">The destination file path.</param>
    /// <returns>The backup file path, or <see langword="null"/> when writing a brand-new file.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is <see langword="null"/> or empty.</exception>
    /// <exception cref="InvalidOperationException"><see cref="CanSave"/> is <see langword="false"/>.</exception>
    public string? SaveAs(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!CanSave)
            throw new InvalidOperationException("The configuration contains errors that would prevent MPD from starting.");
        string? backup = MpdConfigFile.Save(Document, path);
        Path = path;
        IsReadOnly = false;
        baseline = Document.Serialize();
        OnChanged();
        return backup;
    }
}
