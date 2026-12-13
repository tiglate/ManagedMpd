namespace ManagedMpd;

/// <summary>
/// Abstracts endpoint resolution, client connection creation, and <see cref="IMpdChangeSource"/> instantiation so callers
/// can substitute test doubles without requiring a live socket.
/// </summary>
public interface IMpdConnector
{
    /// <summary>Opens a new authenticated <see cref="IMpdClient"/> to <paramref name="endpoint"/>.</summary>
    /// <param name="endpoint">The target MPD server endpoint.</param>
    /// <param name="cancellationToken">A token to cancel connecting or authenticating.</param>
    /// <returns>An open <see cref="IMpdClient"/>.</returns>
    Task<IMpdClient> ConnectAsync(MpdEndpoint endpoint, CancellationToken cancellationToken = default);

    /// <summary>Creates a real-time <see cref="IMpdChangeSource"/> watching <paramref name="endpoint"/>.</summary>
    /// <param name="endpoint">The target MPD server endpoint.</param>
    /// <returns>A new <see cref="IMpdChangeSource"/>.</returns>
    IMpdChangeSource CreateChangeSource(MpdEndpoint endpoint);

    /// <summary>Resolves the effective <see cref="MpdEndpoint"/> for <paramref name="settings"/> and an optional <paramref name="password"/>.</summary>
    /// <param name="settings">The persisted or default connection settings.</param>
    /// <param name="password">An optional session password, or <see langword="null"/>.</param>
    /// <returns>The resolved <see cref="MpdEndpoint"/>.</returns>
    MpdEndpoint Locate(MpdConnectionSettings settings, string? password = null);
}

/// <summary>
/// Default <see cref="IMpdConnector"/> implementation backed by TCP or Unix domain sockets, <see cref="MpdIdleWatcher"/>,
/// and automatic environment/<c>mpd.conf</c> endpoint discovery.
/// </summary>
public sealed class MpdConnector : IMpdConnector
{
    /// <inheritdoc />
    public async Task<IMpdClient> ConnectAsync(MpdEndpoint endpoint, CancellationToken cancellationToken = default) =>
        await MpdClient.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public IMpdChangeSource CreateChangeSource(MpdEndpoint endpoint) => new MpdIdleWatcher(endpoint);

    /// <inheritdoc />
    public MpdEndpoint Locate(MpdConnectionSettings settings, string? password = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string? pass = string.IsNullOrEmpty(password) ? null : password;
        if (!settings.Automatic) return new MpdEndpoint(settings.Host, settings.Port, pass);
        MpdEndpoint found = MpdEndpoint.Resolve();
        return pass is null ? found : found with { Password = pass };
    }
}
