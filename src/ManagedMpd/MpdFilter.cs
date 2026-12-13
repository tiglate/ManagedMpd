using System.Globalization;
using System.Text;

namespace ManagedMpd;

/// <summary>
/// Builds safely escaped MPD filter expressions for <c>find</c>, <c>search</c>, <c>count</c>, and <c>list</c> queries.
/// </summary>
/// <remarks>
/// MPD filter expressions follow the parenthesized syntax introduced in MPD 0.21, such as
/// <c>((Artist == 'Radiohead') AND (base 'Rock'))</c>. Values are single-quoted with backslashes and single quotes escaped,
/// and control characters that could break command framing are rejected.
/// </remarks>
public sealed class MpdFilter : IEquatable<MpdFilter>
{
    private readonly string expression;

    private MpdFilter(string expression) => this.expression = expression;

    /// <summary>Creates a filter matching songs whose <paramref name="tag"/> equals <paramref name="value"/> (<c>(tag == 'value')</c>).</summary>
    /// <param name="tag">The tag identifier (such as <c>Artist</c>, <c>Album</c>, <c>any</c>, or <c>file</c>).</param>
    /// <param name="value">The value to match.</param>
    /// <returns>A new <see cref="MpdFilter"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="tag"/> is invalid, or <paramref name="value"/> contains a line break or NUL.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="tag"/> or <paramref name="value"/> is <see langword="null"/>.</exception>
    public static MpdFilter Equals(string tag, string value) => Compare(tag, "==", value);

    /// <summary>Creates a filter matching songs whose <paramref name="tag"/> does not equal <paramref name="value"/> (<c>(tag != 'value')</c>).</summary>
    /// <param name="tag">The tag identifier.</param>
    /// <param name="value">The value to exclude.</param>
    /// <returns>A new <see cref="MpdFilter"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="tag"/> is invalid, or <paramref name="value"/> contains a line break or NUL.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="tag"/> or <paramref name="value"/> is <see langword="null"/>.</exception>
    public static MpdFilter NotEquals(string tag, string value) => Compare(tag, "!=", value);

    /// <summary>Creates a filter matching songs whose <paramref name="tag"/> contains <paramref name="value"/> as a substring (<c>(tag contains 'value')</c>).</summary>
    /// <param name="tag">The tag identifier (or <c>any</c> / <c>file</c>).</param>
    /// <param name="value">The substring to search for.</param>
    /// <returns>A new <see cref="MpdFilter"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="tag"/> is invalid, or <paramref name="value"/> contains a line break or NUL.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="tag"/> or <paramref name="value"/> is <see langword="null"/>.</exception>
    public static MpdFilter Contains(string tag, string value) => Compare(tag, "contains", value);

    /// <summary>Creates a filter matching songs whose <paramref name="tag"/> starts with <paramref name="prefix"/> (<c>(tag starts_with 'prefix')</c>).</summary>
    /// <param name="tag">The tag identifier.</param>
    /// <param name="prefix">The prefix to match.</param>
    /// <returns>A new <see cref="MpdFilter"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="tag"/> is invalid, or <paramref name="prefix"/> contains a line break or NUL.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="tag"/> or <paramref name="prefix"/> is <see langword="null"/>.</exception>
    public static MpdFilter StartsWith(string tag, string prefix) => Compare(tag, "starts_with", prefix);

    /// <summary>Creates a regular-expression filter (<c>(tag =~ 'pattern')</c>).</summary>
    /// <param name="tag">The tag identifier.</param>
    /// <param name="pattern">The Perl-compatible regular expression evaluated by MPD.</param>
    /// <returns>A new <see cref="MpdFilter"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="tag"/> is invalid, or <paramref name="pattern"/> contains a line break or NUL.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="tag"/> or <paramref name="pattern"/> is <see langword="null"/>.</exception>
    public static MpdFilter Regex(string tag, string pattern) => Compare(tag, "=~", pattern);

    /// <summary>Creates a negated regular-expression filter (<c>(tag !~ 'pattern')</c>).</summary>
    /// <param name="tag">The tag identifier.</param>
    /// <param name="pattern">The Perl-compatible regular expression evaluated by MPD.</param>
    /// <returns>A new <see cref="MpdFilter"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="tag"/> is invalid, or <paramref name="pattern"/> contains a line break or NUL.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="tag"/> or <paramref name="pattern"/> is <see langword="null"/>.</exception>
    public static MpdFilter NotRegex(string tag, string pattern) => Compare(tag, "!~", pattern);

    /// <summary>Creates a filter restricting results to songs under <paramref name="directory"/> (<c>(base 'directory')</c>).</summary>
    /// <param name="directory">The directory path relative to MPD's music directory.</param>
    /// <returns>A new <see cref="MpdFilter"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="directory"/> contains a line break or NUL.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="directory"/> is <see langword="null"/>.</exception>
    public static MpdFilter Base(string directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        return new MpdFilter($"(base {QuoteSingle(directory)})");
    }

    /// <summary>Creates a filter matching a specific song URI (<c>(file == 'uri')</c>).</summary>
    /// <param name="uri">The song URI relative to MPD's music directory.</param>
    /// <returns>A new <see cref="MpdFilter"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="uri"/> contains a line break or NUL.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="uri"/> is <see langword="null"/>.</exception>
    public static MpdFilter File(string uri) => Compare("file", "==", uri);

    /// <summary>Creates a filter matching songs modified at or after <paramref name="timestamp"/> (<c>(modified-since 'ISO-8601')</c>).</summary>
    /// <param name="timestamp">The cutoff timestamp (converted to UTC ISO-8601 format).</param>
    /// <returns>A new <see cref="MpdFilter"/>.</returns>
    public static MpdFilter ModifiedSince(DateTimeOffset timestamp) =>
        new($"(modified-since '{timestamp.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)}')");

    /// <summary>Negates the specified filter (<c>(!filter)</c>).</summary>
    /// <param name="filter">The filter to negate.</param>
    /// <returns>A negated <see cref="MpdFilter"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="filter"/> is <see langword="null"/>.</exception>
    public static MpdFilter Not(MpdFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return new MpdFilter($"(!{filter.expression})");
    }

    /// <summary>Combines two or more filters with logical <c>AND</c> (<c>(a AND b ...)</c>).</summary>
    /// <param name="filters">The filters that must all match.</param>
    /// <returns>A combined <see cref="MpdFilter"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="filters"/> is empty or contains a <see langword="null"/> element.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="filters"/> is <see langword="null"/>.</exception>
    public static MpdFilter And(params IEnumerable<MpdFilter> filters)
    {
        ArgumentNullException.ThrowIfNull(filters);
        List<MpdFilter> items = [.. filters];
        if (items.Count == 0)
            throw new ArgumentException("At least one filter is required.", nameof(filters));
        if (items.Any(item => item is null))
            throw new ArgumentException("Filter elements cannot be null.", nameof(filters));
        if (items.Count == 1)
            return items[0];

        StringBuilder builder = new("(");
        for (int index = 0; index < items.Count; index++)
        {
            if (index > 0) builder.Append(" AND ");
            builder.Append(items[index].expression);
        }
        builder.Append(')');
        return new MpdFilter(builder.ToString());
    }

    /// <summary>Wraps a pre-formatted raw MPD filter expression after checking that it is non-empty and free of line breaks.</summary>
    /// <param name="expression">The raw MPD filter expression, such as <c>(Genre == 'Jazz')</c>.</param>
    /// <returns>An <see cref="MpdFilter"/> wrapping <paramref name="expression"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="expression"/> is empty, whitespace, or contains a line break or NUL.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="expression"/> is <see langword="null"/>.</exception>
    public static MpdFilter Raw(string expression)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expression);
        if (expression.AsSpan().IndexOfAny('\n', '\r', '\0') >= 0)
            throw new ArgumentException("An MPD filter expression cannot contain a line break or NUL character.", nameof(expression));
        return new MpdFilter(expression);
    }

    /// <summary>Returns a new filter representing the logical conjunction of this filter and <paramref name="other"/>.</summary>
    /// <param name="other">The additional filter condition.</param>
    /// <returns>A combined <see cref="MpdFilter"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is <see langword="null"/>.</exception>
    public MpdFilter And(MpdFilter other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new MpdFilter($"({expression} AND {other.expression})");
    }

    /// <summary>Returns a new filter representing the logical negation of this filter.</summary>
    /// <returns>A negated <see cref="MpdFilter"/>.</returns>
    public MpdFilter Negate() => Not(this);

    /// <summary>Returns the MPD protocol filter expression string.</summary>
    /// <returns>The parenthesized MPD filter expression.</returns>
    public override string ToString() => expression;

    /// <inheritdoc />
    public bool Equals(MpdFilter? other) => other is not null && string.Equals(expression, other.expression, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is MpdFilter other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(expression);

    private static MpdFilter Compare(string tag, string op, string value)
    {
        ValidateIdentifier(tag, nameof(tag));
        ArgumentNullException.ThrowIfNull(value);
        return new MpdFilter($"({tag} {op} {QuoteSingle(value)})");
    }

    internal static void ValidateIdentifier(string identifier, string paramName)
    {
        ArgumentException.ThrowIfNullOrEmpty(identifier, paramName);
        foreach (char ch in identifier)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && ch is not '_' and not '-')
                throw new ArgumentException($"'{identifier}' is not a valid MPD filter identifier.", paramName);
        }
    }

    private static string QuoteSingle(string value)
    {
        if (value.AsSpan().IndexOfAny('\n', '\r', '\0') >= 0)
            throw new ArgumentException("An MPD filter value cannot contain a line break or NUL character.", nameof(value));
        string escaped = value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("'", "\\'", StringComparison.Ordinal);
        return string.Concat("'", escaped, "'");
    }
}
