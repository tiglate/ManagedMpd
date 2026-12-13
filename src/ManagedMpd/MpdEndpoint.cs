using System.Globalization;
using ManagedMpd.Config;

namespace ManagedMpd;

/// <summary>
/// Identifies where an MPD server listens: either a TCP host and port, or a local Unix domain socket path
/// (including Linux abstract namespace sockets prefixed with <c>@</c>).
/// </summary>
/// <param name="Host">
/// The hostname, IPv4/IPv6 address, filesystem Unix socket path (starting with <c>/</c>, <c>~/</c>, or a Windows drive letter),
/// or Linux abstract socket name (starting with <c>@</c>).
/// </param>
/// <param name="Port">The TCP port used when <see cref="IsLocalSocket"/> is <see langword="false"/>. Defaults to <see cref="DefaultPort"/> (<c>6600</c>).</param>
/// <param name="Password">An optional password sent immediately after reading the MPD greeting, or <see langword="null"/>.</param>
public sealed record MpdEndpoint(string Host, int Port = MpdEndpoint.DefaultPort, string? Password = null)
{
    /// <summary>The standard IANA/MPD TCP port (<c>6600</c>).</summary>
    public const int DefaultPort = 6600;

    /// <summary>
    /// Gets a value indicating whether <see cref="Host"/> designates a local Unix domain socket rather than a TCP host.
    /// </summary>
    public bool IsLocalSocket => IsLocalSocketPath(Host);

    /// <summary>Formats the endpoint for display (without exposing <see cref="Password"/>).</summary>
    /// <returns>The socket path when <see cref="IsLocalSocket"/> is <see langword="true"/>, <c>[IPv6]:Port</c> for bare IPv6 literals, or <c>Host:Port</c>.</returns>
    public override string ToString()
    {
        if (IsLocalSocket) return Host;
        string cleanHost = StripIpv6Brackets(Host);
        return cleanHost.Contains(':', StringComparison.Ordinal)
            ? string.Create(CultureInfo.InvariantCulture, $"[{cleanHost}]:{Port}")
            : string.Create(CultureInfo.InvariantCulture, $"{cleanHost}:{Port}");
    }

    /// <summary>
    /// Resolves the default MPD endpoint for the current user session using <c>MPD_HOST</c>, <c>MPD_PORT</c>, any local
    /// <c>mpd.conf</c>, <c>$XDG_RUNTIME_DIR/mpd/socket</c>, and finally <c>localhost:6600</c>.
    /// </summary>
    /// <returns>The resolved <see cref="MpdEndpoint"/>.</returns>
    public static MpdEndpoint Resolve()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        MpdConfigDocument? configuration = null;
        try
        {
            if (MpdConfigFile.FindExisting(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"), home) is { } path)
                configuration = MpdConfigFile.Load(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Ignore unreadable config files and continue to runtime socket / localhost defaults.
        }
        return Resolve(Environment.GetEnvironmentVariable, configuration, home, Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"), File.Exists);
    }

    /// <summary>
    /// Resolves an MPD endpoint using the same precedence rules as <c>libmpdclient</c> and local server configuration:
    /// <c>MPD_HOST</c> (including <c>password@host</c> and <c>password@@abstract</c>) and <c>MPD_PORT</c>, then <paramref name="configuration"/>,
    /// then <c>$XDG_RUNTIME_DIR/mpd/socket</c>, and finally <c>localhost:6600</c>.
    /// </summary>
    /// <param name="environment">A callback that looks up environment variables by name.</param>
    /// <param name="configuration">A parsed <see cref="MpdConfigDocument"/> when available, or <see langword="null"/>.</param>
    /// <param name="home">The user's home directory path, used to expand leading <c>~</c> paths.</param>
    /// <param name="runtimeDirectory">The runtime directory (such as <c>XDG_RUNTIME_DIR</c>), or <see langword="null"/>.</param>
    /// <param name="fileExists">A predicate testing whether a local socket path exists on disk.</param>
    /// <returns>The resolved <see cref="MpdEndpoint"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="environment"/> or <paramref name="fileExists"/> is <see langword="null"/>.</exception>
    public static MpdEndpoint Resolve(
        Func<string, string?> environment,
        MpdConfigDocument? configuration,
        string home,
        string? runtimeDirectory,
        Func<string, bool> fileExists)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(fileExists);
        string? envHost = environment("MPD_HOST");
        int? envPort = ParsePort(environment("MPD_PORT"));
        if (!string.IsNullOrWhiteSpace(envHost))
        {
            string? password = null;
            string host = envHost;
            if (!host.StartsWith('@'))
            {
                int abstractAt = host.LastIndexOf("@@", StringComparison.Ordinal);
                if (abstractAt > 0)
                {
                    password = host[..abstractAt];
                    host = host[(abstractAt + 1)..];
                }
                else
                {
                    int at = host.LastIndexOf('@');
                    if (at > 0)
                    {
                        password = host[..at];
                        host = host[(at + 1)..];
                    }
                }
            }
            string expanded = ExpandHome(host, home);
            if (!IsLocalSocketPath(expanded))
            {
                (string parsedHost, int? hostPort) = SplitHostPort(expanded);
                return new MpdEndpoint(parsedHost, envPort ?? hostPort ?? DefaultPort, password);
            }
            return new MpdEndpoint(expanded, envPort ?? DefaultPort, password);
        }

        int port = envPort ?? ParsePort(configuration?.Get("port")) ?? DefaultPort;
        if (configuration is not null)
        {
            IReadOnlyList<string> bindings = configuration.GetAll("bind_to_address");
            string? local = bindings.FirstOrDefault(item => IsLocalSocketPath(item) || item == "~");
            if (local is not null)
            {
                string expanded = ExpandHome(local, home);
                if (expanded.StartsWith('@') || fileExists(expanded))
                    return new MpdEndpoint(expanded, port);
            }
            string? address = bindings.FirstOrDefault(item => item is not "any" and not "" && !IsLocalSocketPath(item) && item != "~");
            if (address is not null)
            {
                (string host, int? hostPort) = SplitHostPort(address);
                return new MpdEndpoint(host, envPort ?? hostPort ?? port);
            }
        }

        if (!string.IsNullOrEmpty(runtimeDirectory))
        {
            string socket = Path.Combine(runtimeDirectory, "mpd", "socket");
            if (fileExists(socket))
                return new MpdEndpoint(socket, port);
        }

        return new MpdEndpoint("localhost", port);
    }

    internal static bool IsLocalSocketPath(string host) =>
        host.StartsWith('/')
        || host.StartsWith('@')
        || host.StartsWith("~/", StringComparison.Ordinal)
        || host.StartsWith("~\\", StringComparison.Ordinal)
        || (host.Length >= 3 && char.IsAsciiLetter(host[0]) && host[1] == ':' && (host[2] == '\\' || host[2] == '/'));

    internal static string ExpandHome(string path, string home)
    {
        if (path == "~") return string.IsNullOrEmpty(home) ? path : home;
        if ((path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal)) && !string.IsNullOrEmpty(home))
            return Path.Combine(home, path[2..]);
        return path;
    }

    internal static string StripIpv6Brackets(string host) =>
        host.Length >= 2 && host[0] == '[' && host[^1] == ']' ? host[1..^1] : host;

    /// <summary>Splits <c>host</c>, <c>host:port</c>, <c>[::1]</c>, and <c>[::1]:port</c>.</summary>
    internal static (string Host, int? Port) SplitHostPort(string address)
    {
        if (address.StartsWith('['))
        {
            int close = address.IndexOf(']', StringComparison.Ordinal);
            if (close > 0)
            {
                string host = address[1..close];
                string rest = address[(close + 1)..];
                return (host, rest.StartsWith(':') ? ParsePort(rest[1..]) : null);
            }
        }
        int colon = address.IndexOf(':', StringComparison.Ordinal);
        if (colon > 0 && colon == address.LastIndexOf(':'))
        {
            int? parsedPort = ParsePort(address[(colon + 1)..]);
            if (parsedPort is not null)
                return (address[..colon], parsedPort);
        }
        return (address, null);
    }

    private static int? ParsePort(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int port) && port is > 0 and <= 65535 ? port : null;
}
