namespace ManagedMpd.Config;

/// <summary>
/// Provides schema-aware editing over a single <see cref="MpdConfigBlock"/>, exposing its active plugin,
/// plugin/encoder fields, and unrecognized custom parameters.
/// </summary>
public sealed class MpdBlockEditor
{
    private readonly Action changed;

    /// <summary>
    /// Initializes a new instance of the <see cref="MpdBlockEditor"/> class wrapping <paramref name="block"/>.
    /// </summary>
    /// <param name="block">The underlying configuration block node.</param>
    /// <param name="definition">The catalog block definition when known, or <see langword="null"/> for custom/unknown blocks.</param>
    /// <param name="changed">An optional callback invoked after any edit.</param>
    /// <exception cref="ArgumentNullException"><paramref name="block"/> is <see langword="null"/>.</exception>
    public MpdBlockEditor(MpdConfigBlock block, MpdBlockDefinition? definition, Action? changed = null)
    {
        Block = block ?? throw new ArgumentNullException(nameof(block));
        Definition = definition;
        this.changed = changed ?? (() => { });
    }

    /// <summary>Gets the underlying <see cref="MpdConfigBlock"/> AST node.</summary>
    public MpdConfigBlock Block { get; }

    /// <summary>Gets the catalog <see cref="MpdBlockDefinition"/>, or <see langword="null"/> when the block type is unknown.</summary>
    public MpdBlockDefinition? Definition { get; }

    /// <summary>Gets the block directive name (for example <c>audio_output</c>).</summary>
    public string BlockName => Block.Name;

    /// <summary>Gets the parameter name that selects the block's plugin (<c>type</c>, <c>plugin</c>, or <c>name</c>), or <see langword="null"/>.</summary>
    public string? PluginKey => Definition?.PluginKey;

    /// <summary>Gets the currently configured plugin identifier, or <see langword="null"/> when unset.</summary>
    public string? Plugin => PluginKey is { } key ? Block.Get(key) : null;

    /// <summary>Gets the effective encoder plugin for streaming/recording <c>audio_output</c> blocks, or <see langword="null"/>.</summary>
    public string? Encoder => BlockName == "audio_output" ? Block.Get("encoder") ?? (Plugin == "shout" ? "vorbis" : null) : null;

    /// <summary>Gets a concise human-readable summary label combining the block's configured name and plugin.</summary>
    public string Title
    {
        get
        {
            string? label = BlockName is "audio_output" or "filter" or "partition" ? Block.Get("name") : null;
            string? plugin = Plugin;
            if (BlockName == "playlist_plugin" || BlockName == "archive_plugin") return plugin ?? BlockName;
            if (plugin is not null && label is not null) return $"{label} ({plugin})";
            return label ?? plugin ?? BlockName;
        }
    }

    /// <summary>Updates or clears the block's plugin selector setting.</summary>
    /// <param name="plugin">The new plugin name, or <see langword="null"/>/empty to clear.</param>
    public void SetPlugin(string? plugin)
    {
        if (PluginKey is not { } key || string.Equals(plugin, Plugin, StringComparison.Ordinal)) return;
        Block.Set(key, string.IsNullOrEmpty(plugin) ? null : plugin);
        changed();
    }

    /// <summary>
    /// Gets <see cref="MpdFieldEditor"/> instances for all common, plugin-specific, and encoder-specific parameters
    /// applicable to the block's current <see cref="Plugin"/> and <see cref="Encoder"/>.
    /// </summary>
    public IReadOnlyList<MpdFieldEditor> Fields
    {
        get
        {
            if (Definition is null) return [];
            return
            [
                .. MpdSettingCatalog.FieldsFor(Definition, Plugin, Encoder).Select(definition => new MpdFieldEditor(
                    definition,
                    () => Block.Get(definition.Name),
                    value => Block.Set(definition.Name, value),
                    changed)),
            ];
        }
    }

    /// <summary>
    /// Gets settings present inside <see cref="Block"/> that are neither <see cref="PluginKey"/> nor covered by <see cref="Fields"/>.
    /// </summary>
    public IReadOnlyList<MpdConfigSetting> OtherSettings
    {
        get
        {
            HashSet<string> known = [.. Fields.Select(item => item.Name)];
            if (PluginKey is { } key) known.Add(key);
            return [.. Block.Settings.Where(setting => !known.Contains(setting.Name))];
        }
    }

    /// <summary>Adds or updates an arbitrary parameter inside the block by <paramref name="name"/>.</summary>
    /// <param name="name">The valid <c>mpd.conf</c> parameter name.</param>
    /// <param name="value">The parameter value.</param>
    public void SetOther(string name, string value)
    {
        Block.Set(name, value);
        changed();
    }

    /// <summary>Removes a specific <paramref name="setting"/> node from the block.</summary>
    /// <param name="setting">The setting node to remove.</param>
    public void RemoveSetting(MpdConfigSetting setting)
    {
        if (Block.Remove(setting)) changed();
    }
}
