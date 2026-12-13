using System.Globalization;
using System.Text;

namespace ManagedMpd.Config;

/// <summary>
/// Locates, loads, permission-checks, and atomically saves <c>mpd.conf</c> files with timestamped backups.
/// </summary>
public static class MpdConfigFile
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Gets the ordered candidate <c>mpd.conf</c> paths for the current user and platform.</summary>
    /// <returns>The candidate configuration paths in MPD's search precedence order.</returns>
    public static IReadOnlyList<string> Candidates() =>
        Candidates(
            Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>
    /// Returns the candidate locations MPD searches for <c>mpd.conf</c> when started without an explicit configuration path,
    /// in precedence order.
    /// </summary>
    /// <param name="configHome"><c>XDG_CONFIG_HOME</c>, or <see langword="null"/>/empty to fall back to <c>~/.config</c>.</param>
    /// <param name="home">The user's home directory path.</param>
    /// <returns>The ordered list of candidate file paths.</returns>
    public static IReadOnlyList<string> Candidates(string? configHome, string home)
    {
        List<string> paths = [];
        if (!string.IsNullOrEmpty(configHome))
            paths.Add(Path.Combine(configHome, "mpd", "mpd.conf"));
        else if (!string.IsNullOrEmpty(home))
            paths.Add(Path.Combine(home, ".config", "mpd", "mpd.conf"));

        if (!string.IsNullOrEmpty(home))
        {
            paths.Add(Path.Combine(home, ".mpdconf"));
            paths.Add(Path.Combine(home, ".mpd", "mpd.conf"));
        }

        if (OperatingSystem.IsWindows())
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(appData))
                paths.Add(Path.Combine(appData, "mpd", "mpd.conf"));
        }
        else
        {
            paths.Add("/etc/mpd.conf");
        }
        return paths;
    }

    /// <summary>Finds the first existing <c>mpd.conf</c> file for the current user session, or <see langword="null"/> if none exists.</summary>
    /// <returns>The path to the active <c>mpd.conf</c>, or <see langword="null"/>.</returns>
    public static string? FindExisting() =>
        FindExisting(
            Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>Finds the first existing candidate configuration file, or <see langword="null"/> if none exists.</summary>
    /// <param name="configHome"><c>XDG_CONFIG_HOME</c>, or <see langword="null"/>.</param>
    /// <param name="home">The user's home directory path.</param>
    /// <returns>The first candidate path that exists on disk, or <see langword="null"/>.</returns>
    public static string? FindExisting(string? configHome, string home) =>
        Candidates(configHome, home).FirstOrDefault(File.Exists);

    /// <summary>Returns the recommended per-user path for creating a new <c>mpd.conf</c> in the current session.</summary>
    /// <returns>The primary per-user <c>mpd.conf</c> path.</returns>
    public static string DefaultNewPath() =>
        DefaultNewPath(
            Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>Returns the primary per-user path for creating a new <c>mpd.conf</c>.</summary>
    /// <param name="configHome"><c>XDG_CONFIG_HOME</c>, or <see langword="null"/>.</param>
    /// <param name="home">The user's home directory path.</param>
    /// <returns>The first candidate path returned by <see cref="Candidates(string?, string)"/>.</returns>
    public static string DefaultNewPath(string? configHome, string home) => Candidates(configHome, home)[0];

    /// <summary>Reads and parses an <c>mpd.conf</c> file from disk using UTF-8.</summary>
    /// <param name="path">The file path to load.</param>
    /// <returns>The parsed <see cref="MpdConfigDocument"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is <see langword="null"/> or empty.</exception>
    public static MpdConfigDocument Load(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return MpdConfigDocument.Parse(Utf8NoBom.GetString(File.ReadAllBytes(path)));
    }

    /// <summary>
    /// Probes whether the current user can atomically write <paramref name="path"/> (checking both the file, if present,
    /// and write access to its nearest existing parent directory).
    /// </summary>
    /// <param name="path">The target file path.</param>
    /// <returns><see langword="true"/> if <paramref name="path"/> can be created or replaced; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is <see langword="null"/> or empty.</exception>
    public static bool CanWrite(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        try
        {
            string full = Path.GetFullPath(path);
            if (File.Exists(full))
            {
                using FileStream stream = new(full, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
                return CanCreateIn(Path.GetDirectoryName(full));
            }
            return CanCreateIn(Path.GetDirectoryName(full));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool CanCreateIn(string? directory)
    {
        if (string.IsNullOrEmpty(directory)) return false;
        string probe = directory;
        while (!Directory.Exists(probe))
        {
            string? parent = Path.GetDirectoryName(probe);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, probe, StringComparison.Ordinal))
                return false;
            probe = parent;
        }
        string file = Path.Combine(probe, $".managedmpd-write-{Guid.NewGuid():N}");
        try
        {
            using (new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Atomically saves <paramref name="document"/> to <paramref name="path"/>. When <paramref name="path"/> already exists,
    /// a sibling backup named <c>&lt;file&gt;.bak-yyyyMMdd-HHmmss</c> is created first and Unix file permissions are preserved.
    /// </summary>
    /// <param name="document">The configuration document to write.</param>
    /// <param name="path">The destination file path.</param>
    /// <param name="now">An optional timestamp override used to format the backup filename suffix.</param>
    /// <returns>The path of the created backup file, or <see langword="null"/> when creating a new file.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is <see langword="null"/> or empty.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="document"/> contains an unclosed block.</exception>
    public static string? Save(MpdConfigDocument document, string path, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (document.Blocks.Any(block => !block.IsClosed))
            throw new InvalidOperationException("A block has no closing brace; fix the text before saving.");

        string full = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(directory);

        string? backup = null;
        UnixFileMode? mode = null;
        if (File.Exists(full))
        {
            string stamp = (now ?? DateTimeOffset.Now).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            backup = $"{full}.bak-{stamp}";
            for (int attempt = 2; File.Exists(backup); attempt++)
                backup = $"{full}.bak-{stamp}-{attempt}";
            File.Copy(full, backup);
            if (!OperatingSystem.IsWindows())
                mode = File.GetUnixFileMode(full);
        }

        string temporary = Path.Combine(directory, $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
        try
        {
            byte[] encoded = Utf8NoBom.GetBytes(document.Serialize());
            FileStreamOptions options = new()
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
            };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (FileStream stream = new(temporary, options))
            {
                stream.Write(encoded);
                stream.Flush(flushToDisk: true);
            }
            if (mode is { } keep && !OperatingSystem.IsWindows())
                File.SetUnixFileMode(temporary, keep);
            File.Move(temporary, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
        return backup;
    }
}
