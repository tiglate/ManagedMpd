using System.ComponentModel;
using System.Diagnostics;

namespace ManagedMpd.Config;

/// <summary>
/// Inspects <c>mpd --version</c> output to determine the installed MPD version and which compile-time plugins are available.
/// </summary>
public sealed class MpdVersionInfo
{
    private readonly Dictionary<string, HashSet<string>> sections;

    private MpdVersionInfo(string version, Dictionary<string, HashSet<string>> sections)
    {
        Version = version;
        this.sections = sections;
    }

    /// <summary>Gets the parsed MPD version string (for example <c>0.23.14</c>), or an empty string if absent.</summary>
    public string Version { get; }

    private static readonly Dictionary<string, string> BlockSections = new(StringComparer.Ordinal)
    {
        ["audio_output"] = "Output plugins",
        ["decoder"] = "Decoders plugins",
        ["database"] = "Database plugins",
        ["neighbors"] = "Neighbor plugins",
        ["input"] = "Input plugins",
        ["archive_plugin"] = "Archive plugins",
        ["playlist_plugin"] = "Playlist plugins",
        ["filter"] = "Filters",
        ["resampler"] = "Filters",
    };

    /// <summary>Parses the standard output of <c>mpd --version</c> into an <see cref="MpdVersionInfo"/> instance.</summary>
    /// <param name="text">The text printed by <c>mpd --version</c>.</param>
    /// <returns>The parsed <see cref="MpdVersionInfo"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public static MpdVersionInfo Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Dictionary<string, HashSet<string>> sections = new(StringComparer.Ordinal);
        string version = string.Empty;
        HashSet<string>? current = null;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (version.Length == 0 && line.StartsWith("Music Player Daemon ", StringComparison.Ordinal))
            {
                version = line["Music Player Daemon ".Length..].Split(' ')[0];
                continue;
            }
            if (line.Length > 0 && !char.IsWhiteSpace(line[0]) && line.EndsWith(':'))
            {
                current = new HashSet<string>(StringComparer.Ordinal);
                sections[line[..^1]] = current;
                continue;
            }
            if (current is null || line.Length == 0 || !char.IsWhiteSpace(line[0])) continue;
            foreach (string token in line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
            {
                string name = token.Trim('[', ']');
                if (name.Length > 0 && token.StartsWith('[') && token.EndsWith(']'))
                    current.Add(name);
                else if (!token.Contains("://", StringComparison.Ordinal) && !token.Contains('.', StringComparison.Ordinal) && !line.TrimStart().StartsWith('['))
                    current.Add(name);
            }
        }
        return new MpdVersionInfo(version, sections);
    }

    /// <summary>
    /// Invokes <c>mpd --version</c> and parses its output, returning <see langword="null"/> if the executable is not installed,
    /// fails to run, or does not respond within <paramref name="timeout"/>.
    /// </summary>
    /// <param name="program">The executable name or path (defaults to <c>"mpd"</c>).</param>
    /// <param name="cancellationToken">A token to cancel discovery.</param>
    /// <param name="timeout">An optional execution timeout (defaults to 5 seconds).</param>
    /// <returns>The discovered <see cref="MpdVersionInfo"/>, or <see langword="null"/> if unavailable.</returns>
    /// <exception cref="ArgumentException"><paramref name="program"/> is <see langword="null"/> or empty.</exception>
    public static async Task<MpdVersionInfo?> DiscoverAsync(
        string program = "mpd",
        CancellationToken cancellationToken = default,
        TimeSpan? timeout = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(program);
        cancellationToken.ThrowIfCancellationRequested();
        using Process process = new()
        {
            StartInfo = new ProcessStartInfo(program, "--version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            },
        };
        try
        {
            process.Start();
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(timeout ?? TimeSpan.FromSeconds(5));
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(deadline.Token);
            Task<string> stderrTask = process.StandardError.ReadToEndAsync(deadline.Token);
            await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
            string output = await stdoutTask.ConfigureAwait(false);
            _ = await stderrTask.ConfigureAwait(false);
            if (process.ExitCode != 0 && string.IsNullOrWhiteSpace(output))
                return null;
            return Parse(output);
        }
        catch (Exception exception) when (
            exception is Win32Exception or InvalidOperationException or IOException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            KillProcessSafely(process);
            return null;
        }
        catch
        {
            KillProcessSafely(process);
            throw;
        }
    }

    private static void KillProcessSafely(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Process never started or already exited.
        }
    }

    /// <summary>
    /// Determines whether <paramref name="plugin"/> is compiled into MPD for <paramref name="block"/>, returning <see langword="true"/>
    /// when listed (or when <c>mpd --version</c> does not enumerate that plugin category).
    /// </summary>
    /// <param name="block">The <c>mpd.conf</c> block name (such as <c>audio_output</c> or <c>decoder</c>).</param>
    /// <param name="plugin">The plugin name (such as <c>alsa</c>, <c>pipewire</c>, or <c>flac</c>).</param>
    /// <returns><see langword="true"/> if supported or not ruled out; otherwise <see langword="false"/>.</returns>
    public bool Supports(string block, string plugin)
    {
        if (block == "resampler" && plugin == "internal") return true;
        if (!BlockSections.TryGetValue(block, out string? section)
            || !sections.TryGetValue(section, out HashSet<string>? names)
            || names.Count == 0)
        {
            return true;
        }
        return names.Contains(plugin);
    }
}
