namespace ManagedMpd.Config;

/// <summary>Describes the expected value syntax and validation rules for an <c>mpd.conf</c> setting.</summary>
public enum MpdValueKind
{
    /// <summary>Free-form single-line text.</summary>
    Text,

    /// <summary>A filesystem directory or file path.</summary>
    Path,

    /// <summary>A boolean literal (<c>yes</c>/<c>no</c>, <c>true</c>/<c>false</c>, or <c>1</c>/<c>0</c>).</summary>
    Boolean,

    /// <summary>A signed integer value, optionally bounded by minimum and maximum limits.</summary>
    WholeNumber,

    /// <summary>A finite floating-point number, optionally bounded by minimum and maximum limits.</summary>
    RealNumber,

    /// <summary>One of a fixed (or open) set of enumerated string choices.</summary>
    Choice,

    /// <summary>An MPD audio format descriptor (<c>samplerate:bits:channels</c> or DSD shorthand such as <c>dsd64:2</c>).</summary>
    AudioFormat,

    /// <summary>Sensitive secret text such as a password or API key.</summary>
    Secret,
}

/// <summary>Categorizes top-level <c>mpd.conf</c> settings by functional area.</summary>
public enum MpdSettingGroup
{
    /// <summary>Music directory, playlist directory, symlink handling, and filesystem character set.</summary>
    Files,

    /// <summary>Bind addresses and TCP port configuration.</summary>
    Network,

    /// <summary>Client passwords and default, local, and host permissions.</summary>
    Permissions,

    /// <summary>Global audio output format, mixer type, resampler selection, normalization, and MixRamp analysis.</summary>
    Audio,

    /// <summary>ReplayGain mode, preamp, missing-tag preamp, and clipping protection.</summary>
    ReplayGain,

    /// <summary>Database file, sticker database, and automatic filesystem update options.</summary>
    Database,

    /// <summary>Connection timeout, maximum connections, queue length, and buffer size limits.</summary>
    Limits,

    /// <summary>Daemon user/group, PID file, log destination/verbosity, and saved state options.</summary>
    Process,

    /// <summary>Enabled metadata tag selection and legacy encoding settings.</summary>
    Metadata,

    /// <summary>Zeroconf / Avahi / Bonjour service advertisement options.</summary>
    Zeroconf,

    /// <summary>Deprecated top-level HTTP proxy settings.</summary>
    Proxy,
}

/// <summary>Describes a known <c>mpd.conf</c> setting, either at top level or inside a configuration block.</summary>
/// <param name="Name">The exact MPD directive identifier.</param>
/// <param name="Kind">The value syntax accepted by MPD.</param>
/// <param name="Group">The functional category used for top-level settings.</param>
/// <param name="Default">The default value documented by MPD when the directive is omitted, or <see langword="null"/>.</param>
/// <param name="Choices">Allowed or suggested values when <paramref name="Kind"/> is <see cref="MpdValueKind.Choice"/>, or <see langword="null"/>.</param>
/// <param name="Minimum">An optional inclusive numeric lower bound.</param>
/// <param name="Maximum">An optional inclusive numeric upper bound.</param>
/// <param name="Repeatable">Whether the directive may appear multiple times at top level.</param>
/// <param name="Deprecated">Whether MPD marks the directive as deprecated.</param>
/// <param name="OpenChoices">
/// When <see langword="true"/>, <paramref name="Choices"/> are suggestions rather than an exhaustive list so newer MPD plugins are accepted.
/// </param>
public sealed record MpdSettingDefinition(
    string Name,
    MpdValueKind Kind = MpdValueKind.Text,
    MpdSettingGroup Group = MpdSettingGroup.Files,
    string? Default = null,
    IReadOnlyList<string>? Choices = null,
    double? Minimum = null,
    double? Maximum = null,
    bool Repeatable = false,
    bool Deprecated = false,
    bool OpenChoices = false);

/// <summary>Describes a selectable plugin within an <c>mpd.conf</c> block together with its plugin-specific parameters.</summary>
/// <param name="Name">The plugin identifier (for example <c>alsa</c>, <c>pipewire</c>, <c>flac</c>, or <c>soxr</c>).</param>
/// <param name="Fields">The plugin-specific setting definitions accepted inside the block.</param>
public sealed record MpdPluginDefinition(string Name, IReadOnlyList<MpdSettingDefinition> Fields);

/// <summary>Describes a known <c>name { ... }</c> block type in <c>mpd.conf</c> (such as <c>audio_output</c> or <c>decoder</c>).</summary>
/// <param name="Name">The block directive identifier.</param>
/// <param name="Repeatable">Whether multiple blocks of this type may appear in the same configuration.</param>
/// <param name="PluginKey">
/// The parameter inside the block that selects its plugin (<c>type</c>, <c>plugin</c>, or <c>name</c>),
/// or <see langword="null"/> for blocks without plugins.
/// </param>
/// <param name="CommonFields">Parameters accepted by every instance of this block regardless of plugin.</param>
/// <param name="Plugins">Known plugins available for this block type.</param>
/// <param name="Deprecated">Whether MPD marks this block type as deprecated.</param>
public sealed record MpdBlockDefinition(
    string Name,
    bool Repeatable,
    string? PluginKey,
    IReadOnlyList<MpdSettingDefinition> CommonFields,
    IReadOnlyList<MpdPluginDefinition> Plugins,
    bool Deprecated = false)
{
    /// <summary>Looks up a plugin definition by <paramref name="name"/>, returning <see langword="null"/> if unknown.</summary>
    /// <param name="name">The plugin name, or <see langword="null"/>.</param>
    /// <returns>The matching <see cref="MpdPluginDefinition"/>, or <see langword="null"/>.</returns>
    public MpdPluginDefinition? FindPlugin(string? name) => Plugins.FirstOrDefault(plugin => plugin.Name == name);
}
