using System.Globalization;
using System.Text.RegularExpressions;

namespace ManagedMpd.Config;

/// <summary>
/// Reads, validates, and mutates a single <c>mpd.conf</c> setting according to its <see cref="MpdSettingDefinition"/>.
/// </summary>
public sealed partial class MpdFieldEditor
{
    private readonly Func<string?> read;
    private readonly Action<string?> write;
    private readonly Action changed;

    internal MpdFieldEditor(MpdSettingDefinition definition, Func<string?> read, Action<string?> write, Action changed)
    {
        Definition = definition;
        this.read = read;
        this.write = write;
        this.changed = changed;
    }

    /// <summary>Gets the catalog <see cref="MpdSettingDefinition"/> for this field.</summary>
    public MpdSettingDefinition Definition { get; }

    /// <summary>Gets the MPD directive name.</summary>
    public string Name => Definition.Name;

    /// <summary>Gets the current unescaped value in the document, or <see langword="null"/> when omitted.</summary>
    public string? Value => read();

    /// <summary>Gets a value indicating whether the setting is explicitly present in the document.</summary>
    public bool IsSet => Value is not null;

    /// <summary>Gets MPD's documented default value when the setting is omitted, or <see langword="null"/>.</summary>
    public string? Default => Definition.Default;

    /// <summary>Gets a validation error code for the current <see cref="Value"/>, or <see langword="null"/> when valid or unset.</summary>
    public string? Error => Validate(Definition, Value);

    /// <summary>Sets the setting value, removing the directive when <paramref name="text"/> is <see langword="null"/> or empty.</summary>
    /// <param name="text">The new value, or <see langword="null"/>/empty to unset.</param>
    public void SetValue(string? text)
    {
        string? next = string.IsNullOrEmpty(text) ? null : text;
        if (string.Equals(next, Value, StringComparison.Ordinal)) return;
        write(next);
        changed();
    }

    /// <summary>
    /// Sets the exact raw value, preserving an empty string (<c>""</c>) when non-null (useful for directives such as
    /// <c>default_permissions ""</c>) and removing the directive only when <paramref name="text"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="text">The exact string value, or <see langword="null"/> to remove the directive.</param>
    public void SetRaw(string? text)
    {
        if (string.Equals(text, Value, StringComparison.Ordinal)) return;
        write(text);
        changed();
    }

    /// <summary>Gets the parsed three-state boolean value (<see langword="null"/> when unset or invalid).</summary>
    public bool? BooleanValue => MpdConfigSyntax.ParseBoolean(Value);

    /// <summary>Sets a boolean field as <c>"yes"</c>, <c>"no"</c>, or removes it when <paramref name="value"/> is <see langword="null"/>.</summary>
    /// <param name="value">The desired three-state boolean value.</param>
    public void SetBoolean(bool? value) => SetValue(value is null ? null : value.Value ? "yes" : "no");

    /// <summary>
    /// Validates <paramref name="text"/> against <paramref name="definition"/>, returning <see langword="null"/> when valid or
    /// one of <c>LineBreak</c>, <c>NotNumber</c>, <c>OutOfRange</c>, <c>NotYesNo</c>, <c>NotChoice</c>, or <c>NotAudioFormat</c>.
    /// </summary>
    /// <param name="definition">The setting definition to validate against.</param>
    /// <param name="text">The candidate value, or <see langword="null"/> when unset.</param>
    /// <returns><see langword="null"/> if valid; otherwise a short machine-readable error code.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="definition"/> is <see langword="null"/>.</exception>
    public static string? Validate(MpdSettingDefinition definition, string? text)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (text is null) return null;
        if (text.AsSpan().IndexOfAny('\n', '\r', '\0') >= 0) return "LineBreak";
        switch (definition.Kind)
        {
            case MpdValueKind.WholeNumber:
                if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long whole))
                    return "NotNumber";
                return OutOfRange(definition, whole) ? "OutOfRange" : null;
            case MpdValueKind.RealNumber:
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double real) || !double.IsFinite(real))
                    return "NotNumber";
                return OutOfRange(definition, real) ? "OutOfRange" : null;
            case MpdValueKind.Boolean:
                return MpdConfigSyntax.ParseBoolean(text) is null ? "NotYesNo" : null;
            case MpdValueKind.Choice:
                return definition.OpenChoices || definition.Choices?.Contains(text, StringComparer.Ordinal) == true ? null : "NotChoice";
            case MpdValueKind.AudioFormat:
                return AudioFormatPattern().IsMatch(text) ? null : "NotAudioFormat";
            default:
                return null;
        }
    }

    private static bool OutOfRange(MpdSettingDefinition definition, double value) =>
        (definition.Minimum is { } minimum && value < minimum) || (definition.Maximum is { } maximum && value > maximum);

    // samplerate:bits:channels, each part a number or *; or the short DSD form such as dsd64:2.
    [GeneratedRegex(@"^(?:(?:\*|\d+|dsd\d*)?:(?:\*|8|16|24|32|f|dsd)?:(?:\*|\d+)?|dsd\d*:\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex AudioFormatPattern();
}
