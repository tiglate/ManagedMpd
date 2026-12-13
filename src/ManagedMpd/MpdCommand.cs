using System.Globalization;
using System.Text;

namespace ManagedMpd;

/// <summary>Formats MPD protocol command lines with safe argument quoting and filter escaping.</summary>
public static class MpdCommand
{
    /// <summary>
    /// Wraps an argument in double quotes and escapes backslashes (<c>\\</c>) and double quotes (<c>\"</c>) according to MPD's tokenizer rules.
    /// </summary>
    /// <param name="value">The raw argument text to quote.</param>
    /// <returns>The double-quoted MPD argument literal.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> contains a newline, carriage return, or NUL character.</exception>
    public static string Quote(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.AsSpan().IndexOfAny('\n', '\r', '\0') >= 0)
            throw new ArgumentException("An MPD argument cannot contain a line break or NUL character.", nameof(value));
        return string.Concat(
            "\"",
            value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal),
            "\"");
    }

    /// <summary>
    /// Formats a command name followed by its typed arguments.
    /// </summary>
    /// <param name="name">The MPD command name (for example <c>play</c>, <c>addid</c>, or <c>find</c>).</param>
    /// <param name="arguments">
    /// The command arguments. Integral and floating-point numbers and <see cref="MpdRange"/> values are formatted with invariant culture,
    /// booleans as <c>0</c> or <c>1</c>, <see cref="TimeSpan"/> values as fractional seconds, <see cref="MpdFilter"/> expressions and strings as
    /// double-quoted tokens, and other values via invariant string conversion and quoting.
    /// </param>
    /// <returns>A single formatted MPD command line without a trailing newline.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="arguments"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> is empty or contains whitespace/control characters, an element of <paramref name="arguments"/> is <see langword="null"/>,
    /// or a text argument contains a line break or NUL character.
    /// </exception>
    public static string Format(string name, params object?[] arguments)
    {
        ValidateCommandName(name);
        ArgumentNullException.ThrowIfNull(arguments);
        StringBuilder builder = new(name);
        foreach (object? argument in arguments)
        {
            builder.Append(' ');
            builder.Append(argument switch
            {
                null => throw new ArgumentException("An MPD argument cannot be null.", nameof(arguments)),
                bool flag => flag ? "1" : "0",
                int number => number.ToString(CultureInfo.InvariantCulture),
                long number => number.ToString(CultureInfo.InvariantCulture),
                double number when double.IsFinite(number) => number.ToString("0.###", CultureInfo.InvariantCulture),
                double => throw new ArgumentException("Floating-point MPD arguments must be finite.", nameof(arguments)),
                TimeSpan time => time.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture),
                MpdRange range => range.ToString(),
                MpdFilter filter => Quote(filter.ToString()),
                string text => Quote(text),
                _ => Quote(Convert.ToString(argument, CultureInfo.InvariantCulture) ?? string.Empty),
            });
        }
        return builder.ToString();
    }

    /// <summary>Builds a <c>(base 'folder')</c> filter expression restricting a query to songs under <paramref name="folder"/>.</summary>
    /// <param name="folder">The directory path relative to MPD's music directory.</param>
    /// <returns>The MPD filter expression string.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="folder"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="folder"/> contains a line break or NUL character.</exception>
    public static string BaseFilter(string folder) => MpdFilter.Base(folder).ToString();

    /// <summary>Builds a <c>(tag contains 'text')</c> filter expression with <paramref name="text"/> escaped for MPD's filter syntax.</summary>
    /// <param name="tag">The tag name to inspect, or <c>any</c> / <c>file</c>.</param>
    /// <param name="text">The substring to match.</param>
    /// <returns>The MPD filter expression string.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="tag"/> or <paramref name="text"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="tag"/> is invalid, or <paramref name="text"/> contains a line break or NUL character.</exception>
    public static string ContainsFilter(string tag, string text) => MpdFilter.Contains(tag, text).ToString();

    private static void ValidateCommandName(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        foreach (char ch in name)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch))
                throw new ArgumentException("An MPD command name cannot contain whitespace or control characters.", nameof(name));
        }
    }
}
