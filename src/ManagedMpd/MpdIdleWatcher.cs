using System.Net.Sockets;

namespace ManagedMpd;

/// <summary>
/// Observes real-time server state changes so callers can synchronize player, queue, mixer, or database state without polling.
/// </summary>
public interface IMpdChangeSource
{
    /// <summary>
    /// Connects to MPD and monitors subsystem changes until <paramref name="cancellationToken"/> is cancelled,
    /// invoking <paramref name="onChanged"/> with the changed subsystem names (<c>player</c>, <c>playlist</c>, <c>mixer</c>, …).
    /// </summary>
    /// <param name="onChanged">An asynchronous callback invoked whenever one or more watched subsystems change.</param>
    /// <param name="cancellationToken">A token that cleanly ends the watch loop when cancelled.</param>
    /// <returns>A task that completes when watching stops.</returns>
    Task WatchAsync(Func<IReadOnlyList<string>, Task> onChanged, CancellationToken cancellationToken = default);
}

/// <summary>Provides the subsystem names reported by an MPD <c>idle</c> notification.</summary>
/// <param name="subsystems">The changed MPD subsystem names.</param>
public sealed class MpdSubsystemsChangedEventArgs(IReadOnlyList<string> subsystems) : EventArgs
{
    /// <summary>Gets the names of the MPD subsystems that changed.</summary>
    public IReadOnlyList<string> Subsystems { get; } = subsystems ?? throw new ArgumentNullException(nameof(subsystems));
}

/// <summary>
/// Monitors an MPD server over a dedicated connection using the <c>idle</c> command, supporting automatic reconnection
/// with exponential backoff and clean <c>noidle</c> shutdown on cancellation or disposal.
/// </summary>
public sealed class MpdIdleWatcher : IMpdChangeSource, IAsyncDisposable
{
    private static readonly TimeSpan DefaultInitialBackoff = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan DefaultMaxBackoff = TimeSpan.FromSeconds(10);

    private readonly MpdEndpoint endpoint;
    private readonly string[]? subsystems;
    private readonly bool autoReconnect;
    private readonly TimeSpan initialBackoff;
    private readonly TimeSpan maxBackoff;
    private readonly Func<MpdEndpoint, CancellationToken, Task<MpdConnection>> connectAsync;
    private readonly Lock sync = new();

    private CancellationTokenSource? backgroundStop;
    private Task? backgroundTask;
    private CancellationTokenSource? disposeCts = new();
    private bool disposed;
    private readonly HashSet<Task> activeWatches = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="MpdIdleWatcher"/> class for <paramref name="endpoint"/>.
    /// </summary>
    /// <param name="endpoint">The MPD server endpoint to watch.</param>
    /// <param name="subsystems">
    /// Optional subsystem names to watch (such as <c>player</c>, <c>playlist</c>, <c>mixer</c>), or <see langword="null"/>
    /// to watch all MPD subsystems.
    /// </param>
    /// <param name="autoReconnect">
    /// When <see langword="true"/> (the default), transient connection drops and daemon restarts automatically reconnect
    /// using exponential backoff.
    /// </param>
    /// <param name="initialBackoff">The initial reconnection delay before doubling (defaults to 250 ms).</param>
    /// <param name="maxBackoff">The upper bound on reconnection backoff delay (defaults to 10 seconds).</param>
    /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="initialBackoff"/> or <paramref name="maxBackoff"/> is not positive.</exception>
    public MpdIdleWatcher(
        MpdEndpoint endpoint,
        IEnumerable<string>? subsystems = null,
        bool autoReconnect = true,
        TimeSpan? initialBackoff = null,
        TimeSpan? maxBackoff = null)
        : this(endpoint, subsystems, autoReconnect, initialBackoff, maxBackoff, MpdConnection.ConnectAsync)
    {
    }

    internal MpdIdleWatcher(
        MpdEndpoint endpoint,
        IEnumerable<string>? subsystems,
        bool autoReconnect,
        TimeSpan? initialBackoff,
        TimeSpan? maxBackoff,
        Func<MpdEndpoint, CancellationToken, Task<MpdConnection>> connectAsync)
    {
        this.endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        this.subsystems = subsystems is null ? null : [.. subsystems];
        this.autoReconnect = autoReconnect;
        this.initialBackoff = initialBackoff ?? DefaultInitialBackoff;
        this.maxBackoff = maxBackoff ?? DefaultMaxBackoff;
        if (this.initialBackoff <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(initialBackoff), "Initial backoff must be positive.");
        if (this.maxBackoff < this.initialBackoff)
            throw new ArgumentOutOfRangeException(nameof(maxBackoff), "Maximum backoff cannot be less than initial backoff.");
        this.connectAsync = connectAsync ?? throw new ArgumentNullException(nameof(connectAsync));
    }

    /// <summary>Raised whenever one or more watched MPD subsystems report a change.</summary>
    public event EventHandler<MpdSubsystemsChangedEventArgs>? SubsystemsChanged;

    /// <summary>Raised when a transient connection failure occurs and <see cref="MpdIdleWatcher"/> is preparing to reconnect.</summary>
    public event EventHandler<Exception>? ConnectionError;

    /// <summary>Raised when the watcher reconnects to MPD after an earlier transient disconnect.</summary>
    public event EventHandler? Reconnected;

    /// <summary>Starts watching in the background, delivering notifications via <see cref="SubsystemsChanged"/> until stopped or disposed.</summary>
    /// <exception cref="ObjectDisposedException">The watcher has been disposed.</exception>
    /// <exception cref="InvalidOperationException">A background watch loop is already running.</exception>
    public void Start()
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (backgroundTask is { IsCompleted: false })
                throw new InvalidOperationException("The idle watcher is already running.");
            backgroundStop?.Dispose();
            backgroundStop = new CancellationTokenSource();
            CancellationToken token = backgroundStop.Token;
            backgroundTask = WatchAsync(_ => Task.CompletedTask, token);
        }
    }

    /// <summary>Stops any background watch loop started via <see cref="Start"/> and waits for <c>noidle</c> shutdown to finish.</summary>
    /// <returns>A task that completes once the background loop has exited and closed its connection.</returns>
    public async Task StopAsync()
    {
        CancellationTokenSource? stop;
        Task? running;
        lock (sync)
        {
            stop = backgroundStop;
            running = backgroundTask;
            backgroundStop = null;
            backgroundTask = null;
        }
        if (stop is not null)
        {
            await stop.CancelAsync().ConfigureAwait(false);
            stop.Dispose();
        }
        if (running is not null)
        {
            try
            {
                await running.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    /// <inheritdoc />
    public Task WatchAsync(Func<IReadOnlyList<string>, Task> onChanged, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Task watch = WatchCoreAsync(onChanged, cancellationToken, disposeCts!.Token);
            activeWatches.Add(watch);
            _ = watch.ContinueWith(completed =>
            {
                lock (sync) activeWatches.Remove(completed);
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return watch;
        }
    }

    private async Task WatchCoreAsync(Func<IReadOnlyList<string>, Task> onChanged, CancellationToken cancellationToken, CancellationToken disposeToken)
    {
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, disposeToken);
        // Let the caller register this loop before it can finish or deliver events.
        await Task.Yield();
        CancellationToken token = linked.Token;
        TimeSpan delay = initialBackoff;
        bool hadConnection = false;

        while (!token.IsCancellationRequested)
        {
            MpdConnection? connection = null;
            try
            {
                connection = await connectAsync(endpoint, token).ConfigureAwait(false);
                if (hadConnection)
                    Reconnected?.Invoke(this, EventArgs.Empty);
                hadConnection = true;

                while (!token.IsCancellationRequested)
                {
                    IReadOnlyList<string> changed = await connection.IdleAsync(subsystems, token).ConfigureAwait(false);
                    if (changed.Count > 0)
                    {
                        delay = initialBackoff;
                        SubsystemsChanged?.Invoke(this, new MpdSubsystemsChangedEventArgs(changed));
                        await onChanged(changed).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception) when (autoReconnect && IsTransient(exception) && !token.IsCancellationRequested)
            {
                ConnectionError?.Invoke(this, exception);
                try
                {
                    await Task.Delay(delay, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                double nextMilliseconds = Math.Min(maxBackoff.TotalMilliseconds, delay.TotalMilliseconds * 2);
                delay = TimeSpan.FromMilliseconds(nextMilliseconds);
            }
            finally
            {
                if (connection is not null)
                    await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static bool IsTransient(Exception exception) =>
        exception is IOException or SocketException or EndOfStreamException
        || (exception is MpdProtocolException protocol && protocol.Code is not MpdProtocolException.Password and not MpdProtocolException.Permission);

    /// <summary>Cancels any active <c>idle</c> loop, awaits clean shutdown, and releases watcher resources.</summary>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous disposal.</returns>
    public async ValueTask DisposeAsync()
    {
        CancellationTokenSource? lifetime;
        Task[] watches;
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            lifetime = disposeCts;
            disposeCts = null;
            watches = [.. activeWatches];
        }

        if (lifetime is not null)
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
            try
            {
                await StopAsync().ConfigureAwait(false);
                await Task.WhenAll(watches).ConfigureAwait(false);
            }
            finally
            {
                lifetime.Dispose();
            }
        }
        else
        {
            await StopAsync().ConfigureAwait(false);
        }
    }
}
