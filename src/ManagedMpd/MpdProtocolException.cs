using System.Globalization;

namespace ManagedMpd;

/// <summary>
/// Represents a protocol error returned by an MPD server (such as an <c>ACK [error@index] {command} message</c> response)
/// or a malformed server frame.
/// </summary>
public sealed class MpdProtocolException : Exception
{
    /// <summary>The <c>ACK_ERROR_NOT_LIST</c> code (<c>1</c>).</summary>
    public const int NotList = 1;

    /// <summary>The <c>ACK_ERROR_ARG</c> code (<c>2</c>) for an invalid command argument.</summary>
    public const int Argument = 2;

    /// <summary>The <c>ACK_ERROR_PASSWORD</c> code (<c>3</c>) for an incorrect password.</summary>
    public const int Password = 3;

    /// <summary>The <c>ACK_ERROR_PERMISSION</c> code (<c>4</c>) for insufficient client permissions.</summary>
    public const int Permission = 4;

    /// <summary>The <c>ACK_ERROR_UNKNOWN</c> code (<c>5</c>) for an unrecognized command.</summary>
    public const int Unknown = 5;

    /// <summary>The <c>ACK_ERROR_NO_EXIST</c> code (<c>50</c>) for a missing song, file, playlist, or sticker.</summary>
    public const int NoExist = 50;

    /// <summary>The <c>ACK_ERROR_PLAYLIST_MAX</c> code (<c>51</c>) when the queue has reached its configured maximum length.</summary>
    public const int PlaylistMax = 51;

    /// <summary>The <c>ACK_ERROR_SYSTEM</c> code (<c>52</c>) for a server-side operating system error.</summary>
    public const int System = 52;

    /// <summary>The <c>ACK_ERROR_PLAYLIST_LOAD</c> code (<c>53</c>) when loading a playlist fails.</summary>
    public const int PlaylistLoad = 53;

    /// <summary>The <c>ACK_ERROR_UPDATE_ALREADY</c> code (<c>54</c>) when a database update is already running.</summary>
    public const int UpdateAlready = 54;

    /// <summary>The <c>ACK_ERROR_PLAYER_SYNC</c> code (<c>55</c>) for a player synchronization error.</summary>
    public const int PlayerSync = 55;

    /// <summary>The <c>ACK_ERROR_EXIST</c> code (<c>56</c>) when the target object already exists.</summary>
    public const int Exist = 56;

    /// <summary>Initializes a new instance of the <see cref="MpdProtocolException"/> class with a default message.</summary>
    public MpdProtocolException()
        : base("MPD reported a protocol error.")
    {
    }

    /// <summary>Initializes a new instance of the <see cref="MpdProtocolException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public MpdProtocolException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MpdProtocolException"/> class with a specified error message
    /// and a reference to the inner exception that caused this exception.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that caused the current exception.</param>
    public MpdProtocolException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MpdProtocolException"/> class from a structured MPD <c>ACK</c> reply.
    /// </summary>
    /// <param name="code">The numeric MPD <c>ACK</c> error code.</param>
    /// <param name="listIndex">The 0-based index of the failing command within a command list, or <c>0</c> for a single command.</param>
    /// <param name="command">The name of the command that failed, or an empty string if none was reported.</param>
    /// <param name="message">The human-readable error message returned by MPD.</param>
    public MpdProtocolException(int code, int listIndex, string command, string message)
        : base(message)
    {
        Code = code;
        ListIndex = listIndex;
        Command = command ?? string.Empty;
    }

    /// <summary>Gets the numeric MPD <c>ACK</c> error code, or <c>0</c> when the exception was not parsed from a structured <c>ACK</c> reply.</summary>
    public int Code { get; }

    /// <summary>Gets the 0-based index of the failing command in a command list, or <c>0</c> for a single command.</summary>
    public int ListIndex { get; }

    /// <summary>Gets the command name reported in the <c>ACK</c> reply, or an empty string when absent.</summary>
    public string Command { get; } = string.Empty;

    /// <summary>
    /// Parses an MPD <c>ACK [error@command_listNum] {current_command} message_text</c> line into an <see cref="MpdProtocolException"/>.
    /// </summary>
    /// <param name="line">The raw <c>ACK</c> line read from the server.</param>
    /// <returns>A populated <see cref="MpdProtocolException"/> instance.</returns>
    /// <remarks>
    /// If <paramref name="line"/> does not follow the standard <c>ACK</c> structure, an <see cref="MpdProtocolException"/> with
    /// <see cref="Code"/> set to <c>0</c> and <see cref="Exception.Message"/> containing the remaining text is returned.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="line"/> is <see langword="null"/>.</exception>
    public static MpdProtocolException Parse(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        string trimmed = line.TrimEnd('\r', '\n');
        string rest = trimmed.StartsWith("ACK", StringComparison.Ordinal) ? trimmed[3..].TrimStart() : trimmed;
        int close = rest.IndexOf(']', StringComparison.Ordinal);
        if (rest.StartsWith('[') && close > 0)
        {
            string[] numbers = rest[1..close].Split('@');
            string tail = rest[(close + 1)..].TrimStart();
            string command = string.Empty;
            if (tail.StartsWith('{'))
            {
                int end = tail.IndexOf('}', StringComparison.Ordinal);
                if (end > 0)
                {
                    command = tail[1..end];
                    tail = tail[(end + 1)..].TrimStart();
                }
            }
            if (numbers.Length == 2
                && int.TryParse(numbers[0], NumberStyles.None, CultureInfo.InvariantCulture, out int code)
                && int.TryParse(numbers[1], NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            {
                return new MpdProtocolException(code, index, command, tail);
            }
        }
        return new MpdProtocolException(0, 0, string.Empty, rest);
    }
}
