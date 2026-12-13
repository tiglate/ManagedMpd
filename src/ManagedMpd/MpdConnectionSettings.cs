using System.Text.Json;

namespace ManagedMpd;

/// <summary>
/// Stores client connection preferences for locating an MPD server, persisted as JSON without storing credentials.
/// </summary>
/// <param name="Automatic">
/// When <see langword="true"/>, resolve the server endpoint automatically from environment variables, local <c>mpd.conf</c>,
/// and runtime sockets; when <see langword="false"/>, connect explicitly to <paramref name="Host"/> and <paramref name="Port"/>.
/// </param>
/// <param name="Host">The explicit TCP host or Unix domain socket path used when <paramref name="Automatic"/> is <see langword="false"/>.</param>
/// <param name="Port">The explicit TCP port (<c>1</c>–<c>65535</c>) used when <paramref name="Automatic"/> is <see langword="false"/>.</param>
public sealed record MpdConnectionSettings(bool Automatic = true, string Host = "localhost", int Port = MpdEndpoint.DefaultPort)
{
    /// <summary>Gets the default connection settings (<see cref="Automatic"/> enabled, <c>localhost:6600</c>).</summary>
    public static MpdConnectionSettings Default { get; } = new();

    /// <summary>
    /// Loads <see cref="MpdConnectionSettings"/> from a JSON file, returning <see cref="Default"/> if the file is missing,
    /// unreadable, malformed, or contains an invalid host or port.
    /// </summary>
    /// <param name="path">The path to the JSON settings file.</param>
    /// <returns>The loaded <see cref="MpdConnectionSettings"/>, or <see cref="Default"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is <see langword="null"/> or empty.</exception>
    public static MpdConnectionSettings Load(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        try
        {
            if (!File.Exists(path)) return Default;
            MpdConnectionSettings? loaded = JsonSerializer.Deserialize<MpdConnectionSettings>(File.ReadAllText(path));
            return loaded is { Host.Length: > 0, Port: > 0 and <= 65535 } ? loaded : Default;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return Default;
        }
    }

    /// <summary>Atomically writes these settings as JSON to <paramref name="path"/>, creating parent directories as needed.</summary>
    /// <param name="path">The target file path.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is <see langword="null"/> or empty.</exception>
    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        string full = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this));
            File.Move(temporary, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
