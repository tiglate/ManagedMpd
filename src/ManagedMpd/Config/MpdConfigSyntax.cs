using System.Text;

namespace ManagedMpd.Config;

/// <summary>
/// Implements the lexical rules of <c>mpd.conf</c>: bare ASCII identifier names, double-quoted string literals with
/// backslash character escapes, <c>#</c> comments, and MPD boolean values.
/// </summary>
public static class MpdConfigSyntax
{
    /// <summary>Formats <paramref name="value"/> as a double-quoted <c>mpd.conf</c> literal with backslashes and double quotes escaped.</summary>
    /// <param name="value">The raw setting value to quote.</param>
    /// <returns>The double-quoted <c>mpd.conf</c> value literal.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> contains a line break or NUL character.</exception>
    public static string Quote(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.AsSpan().IndexOfAny('\n', '\r', '\0') >= 0)
            throw new ArgumentException("A setting value cannot contain a line break or NUL character.", nameof(value));
        return string.Concat(
            "\"",
            value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal),
            "\"");
    }

    /// <summary>
    /// Determines whether <paramref name="name"/> is a valid <c>mpd.conf</c> setting or block identifier
    /// (an ASCII letter followed by ASCII letters, digits, or underscores).
    /// </summary>
    /// <param name="name">The candidate identifier.</param>
    /// <returns><see langword="true"/> if <paramref name="name"/> is valid; otherwise <see langword="false"/>.</returns>
    public static bool IsValidName(string? name)
    {
        if (string.IsNullOrEmpty(name) || !char.IsAsciiLetter(name[0])) return false;
        foreach (char ch in name)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && ch != '_') return false;
        }
        return true;
    }

    internal static void RequireName(string name)
    {
        if (!IsValidName(name))
            throw new ArgumentException($"'{name}' is not a valid setting name.", nameof(name));
    }

    /// <summary>Determines whether <paramref name="ch"/> is horizontal/inline whitespace recognized by MPD's tokenizer.</summary>
    internal static bool IsSpace(char ch) => ch is ' ' or '\t' or '\r' or '\f' or '\v';

    /// <summary>Reads a leading identifier starting at <paramref name="start"/>, returning the index after it or <c>-1</c> on error.</summary>
    internal static int ReadName(string text, int start, out string name, out string? error)
    {
        name = string.Empty;
        error = null;
        if (start >= text.Length || !char.IsAsciiLetter(text[start]))
        {
            error = "Letter expected";
            return -1;
        }
        int end = start + 1;
        while (end < text.Length && !IsSpace(text[end]))
        {
            if (!char.IsAsciiLetterOrDigit(text[end]) && text[end] != '_')
            {
                error = "Invalid word character";
                return -1;
            }
            end++;
        }
        name = text[start..end];
        return end;
    }

    /// <summary>
    /// Reads a double-quoted value starting at <paramref name="start"/>. The closing quote must be followed by whitespace
    /// or end-of-line. Returns the index after the closing quote, or <c>-1</c> with <paramref name="error"/>.
    /// </summary>
    internal static int ReadQuoted(string text, int start, out string value, out string? error)
    {
        value = string.Empty;
        error = null;
        if (start >= text.Length || text[start] != '"')
        {
            error = "'\"' expected";
            return -1;
        }
        StringBuilder builder = new();
        int index = start + 1;
        while (true)
        {
            if (index >= text.Length)
            {
                error = "Missing closing '\"'";
                return -1;
            }
            char ch = text[index];
            if (ch == '"') break;
            if (ch == '\\')
            {
                index++;
                if (index >= text.Length)
                {
                    error = "Missing closing '\"'";
                    return -1;
                }
                ch = text[index];
            }
            builder.Append(ch);
            index++;
        }
        index++;
        if (index < text.Length && !IsSpace(text[index]))
        {
            error = "Space expected after closing '\"'";
            return -1;
        }
        value = builder.ToString();
        return index;
    }

    /// <summary>
    /// Parses an MPD configuration boolean literal (<c>yes</c>, <c>true</c>, <c>1</c>, <c>no</c>, <c>false</c>, or <c>0</c>, case-insensitive).
    /// </summary>
    /// <param name="value">The raw text value, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/>, <see langword="false"/>, or <see langword="null"/> when unset or unrecognized.</returns>
    public static bool? ParseBoolean(string? value)
    {
        if (value is null) return null;
        if (value.Equals("yes", StringComparison.OrdinalIgnoreCase) || value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1")
            return true;
        if (value.Equals("no", StringComparison.OrdinalIgnoreCase) || value.Equals("false", StringComparison.OrdinalIgnoreCase) || value == "0")
            return false;
        return null;
    }
}
