using System.Globalization;
using System.Net.Sockets;
using System.Text;

namespace ManagedMpd;

/// <summary>
/// Represents a single protocol response from MPD: an ordered list of <c>key: value</c> pairs and, for binary commands
/// such as <c>readpicture</c> or <c>albumart</c>, an optional binary payload.
/// </summary>
/// <param name="Pairs">The <c>key: value</c> header lines returned before <c>OK</c> (or <c>list_OK</c>), in wire order.</param>
/// <param name="Binary">The binary chunk returned after a <c>binary: &lt;length&gt;</c> line, or <see langword="null"/> when none was returned.</param>
public sealed record MpdResponse(IReadOnlyList<KeyValuePair<string, string>> Pairs, byte[]? Binary = null)
{
    /// <summary>Gets an empty <see cref="MpdResponse"/> with no key-value pairs and no binary payload.</summary>
    public static MpdResponse Empty { get; } = new([]);

    /// <summary>Returns the value of the first pair whose key equals <paramref name="key"/> (ordinal), or <see langword="null"/> if absent.</summary>
    /// <param name="key">The response key to search for.</param>
    /// <returns>The first matching value, or <see langword="null"/>.</returns>
    public string? First(string key)
    {
        foreach ((string pairKey, string pairValue) in Pairs)
        {
            if (string.Equals(pairKey, key, StringComparison.Ordinal))
                return pairValue;
        }
        return null;
    }
}

/// <summary>
/// Manages a serialized, stateful protocol connection to an MPD server over TCP or a Unix domain socket.
/// </summary>
/// <remarks>
/// <para>
/// MPD connections execute one command (or command list) at a time. Concurrent calls to <see cref="SendAsync"/>,
/// <see cref="SendCommandListAsync"/>, and <see cref="IdleAsync"/> are serialized internally. Because <see cref="IdleAsync"/>
/// holds the connection until a subsystem changes or cancellation sends <c>noidle</c>, real-time watchers should open a dedicated
/// <see cref="MpdConnection"/> (or use <see cref="MpdIdleWatcher"/>).
/// </para>
/// <para>
/// If a command is cancelled while bytes are already in flight on the wire, or if the server sends malformed framing, the underlying
/// stream is immediately closed and the connection transitions to a faulted state (<see cref="IsConnected"/> becomes
/// <see langword="false"/>) so unread bytes can never corrupt subsequent commands.
/// </para>
/// </remarks>
public sealed class MpdConnection : IAsyncDisposable
{
    private const int MaximumLine = 1 << 20;
    private const int MaximumBinary = 16 << 20;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Stream stream;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly SemaphoreSlim writeGate = new(1, 1);
    private readonly byte[] buffer = new byte[16 * 1024];
    private int start;
    private int end;
    private int disposed;
    private volatile bool faulted;

    private MpdConnection(Stream stream) => this.stream = stream;

    /// <summary>Gets the protocol version announced in the server's <c>OK MPD &lt;version&gt;</c> greeting (for example <c>0.23.5</c>).</summary>
    public string ProtocolVersion { get; private set; } = string.Empty;

    /// <summary>Gets a value indicating whether the connection is open and has not encountered a framing or mid-transfer cancellation error.</summary>
    public bool IsConnected => Volatile.Read(ref disposed) == 0 && !faulted;

    /// <summary>
    /// Gets or sets the maximum time <see cref="IdleAsync"/> waits for MPD to acknowledge <c>noidle</c> after cancellation before
    /// closing the underlying transport. Defaults to 5 seconds.
    /// </summary>
    public TimeSpan NoIdleTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Connects to an MPD server over TCP or a Unix domain socket, reads the <c>OK MPD &lt;version&gt;</c> greeting,
    /// and authenticates when <see cref="MpdEndpoint.Password"/> is provided.
    /// </summary>
    /// <param name="endpoint">The TCP or Unix domain socket endpoint to connect to.</param>
    /// <param name="cancellationToken">A token to cancel establishing or authenticating the connection.</param>
    /// <returns>An authenticated <see cref="MpdConnection"/> ready to send commands.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><see cref="MpdEndpoint.Host"/> is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="MpdEndpoint.Port"/> is outside <c>1</c>–<c>65535</c> for a TCP endpoint.</exception>
    /// <exception cref="MpdProtocolException">The server did not send a valid MPD greeting or rejected the password.</exception>
    public static async Task<MpdConnection> ConnectAsync(MpdEndpoint endpoint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(endpoint.Host);
        if (!endpoint.IsLocalSocket && endpoint.Port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(endpoint), "TCP port must be between 1 and 65535.");

        Socket socket = endpoint.IsLocalSocket
            ? new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified)
            : new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            if (endpoint.IsLocalSocket)
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string expanded = MpdEndpoint.ExpandHome(endpoint.Host, home);
                string path = expanded.StartsWith('@') ? "\0" + expanded[1..] : expanded;
                await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                string host = MpdEndpoint.StripIpv6Brackets(endpoint.Host);
                await socket.ConnectAsync(host, endpoint.Port, cancellationToken).ConfigureAwait(false);
            }
            return await OpenAsync(new NetworkStream(socket, ownsSocket: true), endpoint.Password, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Initializes an MPD session over an already-open bidirectional <see cref="Stream"/> by reading the server greeting
    /// and sending <paramref name="password"/> when provided.
    /// </summary>
    /// <param name="stream">The connected duplex stream owned by the returned <see cref="MpdConnection"/>.</param>
    /// <param name="password">An optional password to send via the <c>password</c> command, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">A token to cancel greeting or authentication I/O.</param>
    /// <returns>An open <see cref="MpdConnection"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>.</exception>
    /// <exception cref="MpdProtocolException">The stream did not start with <c>OK MPD &lt;version&gt;</c> or authentication failed.</exception>
    public static async Task<MpdConnection> OpenAsync(Stream stream, string? password = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        MpdConnection connection = new(stream);
        try
        {
            string greeting = await connection.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (!greeting.StartsWith("OK MPD ", StringComparison.Ordinal))
                throw new MpdProtocolException($"This is not an MPD server (it said: {Truncate(greeting)}).");
            string version = greeting["OK MPD ".Length..].Trim();
            if (version.Length == 0)
                throw new MpdProtocolException("MPD sent an empty protocol version in its greeting.");
            connection.ProtocolVersion = version;
            if (!string.IsNullOrEmpty(password))
                await connection.SendAsync(MpdCommand.Format("password", password), cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static string Truncate(string text) => text.Length > 40 ? text[..40] + "…" : text;

    /// <summary>Sends a single formatted MPD command line and reads the server's response.</summary>
    /// <param name="command">A single MPD command line without line breaks (see <see cref="MpdCommand.Format"/>).</param>
    /// <param name="cancellationToken">A token to cancel waiting for or executing the command.</param>
    /// <returns>The parsed <see cref="MpdResponse"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="command"/> is empty, contains a line break or NUL character,
    /// or is an idle or command-list control command requiring the dedicated API.</exception>
    /// <exception cref="ObjectDisposedException">The connection has been disposed.</exception>
    /// <exception cref="IOException">The connection was previously faulted by an I/O error or mid-transfer cancellation.</exception>
    /// <exception cref="MpdProtocolException">MPD returned an <c>ACK</c> error or malformed framing.</exception>
    public async Task<MpdResponse> SendAsync(string command, CancellationToken cancellationToken = default)
    {
        ValidateBatchCommandLine(command, nameof(command));
        ThrowIfUnavailable();
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfUnavailable();
            try
            {
                await WriteLineAsync(command, cancellationToken).ConfigureAwait(false);
                return await ReadSingleResponseAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (AckReceivedException ack)
            {
                throw ack.ProtocolException;
            }
            catch
            {
                await FaultAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Executes multiple commands in a single round-trip using <c>command_list_ok_begin</c> and <c>command_list_end</c>,
    /// returning one <see cref="MpdResponse"/> per command in order.
    /// </summary>
    /// <remarks>A failed command stops the list; commands already executed are not rolled back.</remarks>
    /// <param name="commands">The formatted single-line commands to execute inside the list.</param>
    /// <param name="cancellationToken">A token to cancel waiting for or executing the batch.</param>
    /// <returns>An ordered list of <see cref="MpdResponse"/> values corresponding 1-to-1 with <paramref name="commands"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="commands"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// An element of <paramref name="commands"/> is empty, contains a line break or NUL character, or attempts to nest
    /// <c>command_list_*</c>, <c>idle</c>, or <c>noidle</c>.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The connection has been disposed.</exception>
    /// <exception cref="IOException">The connection was previously faulted by an I/O error or mid-transfer cancellation.</exception>
    /// <exception cref="MpdProtocolException">
    /// MPD aborted the command list with an <c>ACK</c> reply (inspect <see cref="MpdProtocolException.ListIndex"/> for the failing command index).
    /// </exception>
    public async Task<IReadOnlyList<MpdResponse>> SendCommandListAsync(
        IReadOnlyList<string> commands,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(commands);
        StringBuilder batch = new("command_list_ok_begin\n");
        for (int index = 0; index < commands.Count; index++)
        {
            string command = commands[index];
            ValidateBatchCommandLine(command, nameof(commands));
            batch.Append(command).Append('\n');
        }
        batch.Append("command_list_end\n");

        ThrowIfUnavailable();
        if (commands.Count == 0) return [];

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfUnavailable();
            try
            {
                await WriteRawAsync(Utf8NoBom.GetBytes(batch.ToString()), cancellationToken).ConfigureAwait(false);
                return await ReadCommandListResponseAsync(commands.Count, cancellationToken).ConfigureAwait(false);
            }
            catch (AckReceivedException ack)
            {
                throw ack.ProtocolException;
            }
            catch
            {
                await FaultAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Enters MPD's <c>idle</c> mode until at least one watched subsystem changes or <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    /// <param name="subsystems">
    /// Optional subsystem names to filter on (such as <c>player</c>, <c>playlist</c>, <c>mixer</c>, or <c>database</c>),
    /// or <see langword="null"/> to watch all subsystems.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancelling this token sends <c>noidle</c> to MPD so the wait ends cleanly with an empty (or concurrently triggered) subsystem list,
    /// leaving the connection reusable.
    /// </param>
    /// <returns>The names of the subsystems that changed, or an empty list if ended via <c>noidle</c> before any change occurred.</returns>
    /// <exception cref="ObjectDisposedException">The connection has been disposed.</exception>
    /// <exception cref="IOException">The connection is faulted or closed before <c>idle</c> completes.</exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was cancelled before <c>idle</c> could be sent, or the server did not answer <c>noidle</c>
    /// within <see cref="NoIdleTimeout"/>.
    /// </exception>
    public async Task<IReadOnlyList<string>> IdleAsync(
        IEnumerable<string>? subsystems = null,
        CancellationToken cancellationToken = default)
    {
        string command = subsystems is null ? "idle" : MpdCommand.Format("idle", [.. subsystems.Cast<object?>()]);
        ThrowIfUnavailable();
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfUnavailable();
            using CancellationTokenSource noIdleAbort = new();
            int cancelTriggered = 0;
            Task noIdleWrite = Task.CompletedTask;
            try
            {
                await WriteLineAsync(command, cancellationToken).ConfigureAwait(false);
                CancellationTokenRegistration registration = cancellationToken.Register(() =>
                {
                    if (Interlocked.Exchange(ref cancelTriggered, 1) == 0)
                    {
                        TimeSpan timeout = NoIdleTimeout;
                        if (timeout <= TimeSpan.Zero)
                            noIdleAbort.Cancel();
                        else
                            noIdleAbort.CancelAfter(timeout);
                        noIdleWrite = TrySendNoIdleAsync(noIdleAbort.Token);
                    }
                });
                try
                {
                    MpdResponse response = await ReadSingleResponseAsync(noIdleAbort.Token).ConfigureAwait(false);
                    return [.. response.Pairs.Where(pair => pair.Key == "changed").Select(pair => pair.Value)];
                }
                finally
                {
                    // Finish cancellation before releasing the command gate, so a delayed noidle cannot
                    // cancel a subsequent idle request on this connection.
                    await registration.DisposeAsync().ConfigureAwait(false);
                    await noIdleWrite.ConfigureAwait(false);
                }
            }
            catch (AckReceivedException ack)
            {
                throw ack.ProtocolException;
            }
            catch (OperationCanceledException) when (Volatile.Read(ref cancelTriggered) != 0 && cancellationToken.IsCancellationRequested)
            {
                await FaultAsync().ConfigureAwait(false);
                throw new OperationCanceledException(cancellationToken);
            }
            catch
            {
                await FaultAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private static void ValidateSingleCommandLine(string command, string paramName)
    {
        ArgumentException.ThrowIfNullOrEmpty(command, paramName);
        if (command.AsSpan().IndexOfAny('\n', '\r', '\0') >= 0)
            throw new ArgumentException("A single MPD command cannot contain a line break or NUL character.", paramName);
    }

    private static void ValidateBatchCommandLine(string command, string paramName)
    {
        ValidateSingleCommandLine(command, paramName);
        ReadOnlySpan<char> trimmed = command.AsSpan().TrimStart();
        int space = trimmed.IndexOfAny(' ', '\t');
        ReadOnlySpan<char> verb = space >= 0 ? trimmed[..space] : trimmed;
        if (verb is "command_list_begin" or "command_list_ok_begin" or "command_list_end" or "idle" or "noidle")
            throw new ArgumentException($"'{verb}' cannot be nested inside an MPD command list.", paramName);
    }

    private void ThrowIfUnavailable()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (faulted)
            throw new IOException("The MPD connection is no longer usable due to an earlier transport error or mid-command cancellation.");
    }

    private async Task FaultAsync()
    {
        faulted = true;
        try
        {
            await stream.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            // Ignore secondary close errors while faulting the connection.
        }
    }

    private Task WriteLineAsync(string command, CancellationToken cancellationToken) =>
        WriteRawAsync(Utf8NoBom.GetBytes(command + "\n"), cancellationToken);

    private async Task WriteRawAsync(byte[] bytes, CancellationToken cancellationToken)
    {
        await writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            writeGate.Release();
        }
    }

    private async Task TrySendNoIdleAsync(CancellationToken cancellationToken)
    {
        byte[] bytes = "noidle\n"u8.ToArray();
        bool entered = false;
        try
        {
            await writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            entered = true;
            if (Volatile.Read(ref disposed) != 0 || faulted) return;
            await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // A cancelled or failed write may have sent only part of noidle. Close even when
            // a concurrent change already completed the read, so the next command is safe.
            await FaultAsync().ConfigureAwait(false);
        }
        finally
        {
            if (entered) writeGate.Release();
        }
    }

    private async Task<MpdResponse> ReadSingleResponseAsync(CancellationToken cancellationToken)
    {
        List<KeyValuePair<string, string>> pairs = [];
        byte[]? binary = null;
        while (true)
        {
            string line = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line == "OK")
                return new MpdResponse(pairs, binary);
            if (line.StartsWith("ACK", StringComparison.Ordinal))
                throw new AckReceivedException(MpdProtocolException.Parse(line));
            if (line == "list_OK")
                continue;
            binary = await ParseContentLineAsync(line, pairs, binary, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<IReadOnlyList<MpdResponse>> ReadCommandListResponseAsync(int expectedCount, CancellationToken cancellationToken)
    {
        List<MpdResponse> responses = new(expectedCount);
        List<KeyValuePair<string, string>> pairs = [];
        byte[]? binary = null;
        while (true)
        {
            string line = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line == "list_OK")
            {
                responses.Add(new MpdResponse(pairs, binary));
                pairs = [];
                binary = null;
                continue;
            }
            if (line == "OK")
            {
                if (responses.Count != expectedCount || pairs.Count > 0 || binary is not null)
                    throw new MpdProtocolException("MPD returned an incomplete or malformed command-list response.");
                return responses;
            }
            if (line.StartsWith("ACK", StringComparison.Ordinal))
                throw new AckReceivedException(MpdProtocolException.Parse(line));
            binary = await ParseContentLineAsync(line, pairs, binary, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<byte[]?> ParseContentLineAsync(
        string line,
        List<KeyValuePair<string, string>> pairs,
        byte[]? existingBinary,
        CancellationToken cancellationToken)
    {
        int colon = line.IndexOf(": ", StringComparison.Ordinal);
        if (colon < 0)
        {
            if (line.EndsWith(':'))
                pairs.Add(new KeyValuePair<string, string>(line[..^1], string.Empty));
            return existingBinary;
        }

        string key = line[..colon];
        string value = line[(colon + 2)..];
        if (key == "binary")
        {
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int length))
                throw new MpdProtocolException("MPD sent an invalid binary block size.");
            if (length > MaximumBinary)
                throw new MpdProtocolException("MPD sent a binary block that is too large.");
            byte[] chunk = await ReadBytesAsync(length, cancellationToken).ConfigureAwait(false);
            byte[] newline = await ReadBytesAsync(1, cancellationToken).ConfigureAwait(false);
            if (newline[0] != (byte)'\n')
                throw new MpdProtocolException("MPD sent a malformed binary block.");
            return chunk;
        }

        pairs.Add(new KeyValuePair<string, string>(key, value));
        return existingBinary;
    }

    private async Task<byte[]> ReadBytesAsync(int count, CancellationToken cancellationToken)
    {
        if (count == 0) return [];
        byte[] result = new byte[count];
        int filled = 0;
        while (filled < count)
        {
            if (start == end && !await FillAsync(cancellationToken).ConfigureAwait(false))
                throw new EndOfStreamException("MPD closed the connection.");
            int take = Math.Min(count - filled, end - start);
            Buffer.BlockCopy(buffer, start, result, filled, take);
            start += take;
            filled += take;
        }
        return result;
    }

    private async Task<string> ReadLineAsync(CancellationToken cancellationToken)
    {
        MemoryStream? overflow = null;
        try
        {
            while (true)
            {
                int newline = start < end ? Array.IndexOf(buffer, (byte)'\n', start, end - start) : -1;
                if (newline >= 0)
                {
                    string text;
                    if (overflow is null)
                    {
                        text = Utf8NoBom.GetString(buffer, start, newline - start);
                    }
                    else
                    {
                        overflow.Write(buffer, start, newline - start);
                        if (overflow.Length > MaximumLine)
                            throw new MpdProtocolException("MPD sent a line that is too long.");
                        text = Utf8NoBom.GetString(overflow.GetBuffer(), 0, (int)overflow.Length);
                    }
                    start = newline + 1;
                    return text.TrimEnd('\r');
                }
                if (start < end)
                {
                    overflow ??= new MemoryStream();
                    overflow.Write(buffer, start, end - start);
                    if (overflow.Length > MaximumLine)
                        throw new MpdProtocolException("MPD sent a line that is too long.");
                    start = end;
                }
                if (!await FillAsync(cancellationToken).ConfigureAwait(false))
                    throw new EndOfStreamException("MPD closed the connection.");
            }
        }
        finally
        {
            overflow?.Dispose();
        }
    }

    private async Task<bool> FillAsync(CancellationToken cancellationToken)
    {
        start = 0;
        end = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        return end > 0;
    }

    /// <summary>Asynchronously closes the underlying transport stream.</summary>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous disposal.</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        await stream.DisposeAsync().ConfigureAwait(false);
    }

    private sealed class AckReceivedException(MpdProtocolException protocolException) : Exception
    {
        public MpdProtocolException ProtocolException { get; } = protocolException;
    }
}
