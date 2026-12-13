using System.ComponentModel;
using System.Diagnostics;

namespace ManagedMpd.Config;

/// <summary>Captures the exit code and combined output of an external service-control command.</summary>
/// <param name="ExitCode">The process exit code (<c>0</c> on success).</param>
/// <param name="Output">The combined standard output and standard error text.</param>
public sealed record MpdProcessResult(int ExitCode, string Output);

/// <summary>
/// Inspects and restarts MPD when managed as a Linux <c>systemd</c> user service (<c>mpd.service</c>).
/// </summary>
/// <remarks>
/// <see cref="MpdServiceController"/> never signals or restarts a daemon implicitly; callers invoke <see cref="RestartAsync"/>
/// explicitly after saving configuration changes. On non-Linux operating systems or hosts without <c>systemctl</c>, operations
/// fail safely without throwing unhandled process-launch exceptions.
/// </remarks>
public sealed class MpdServiceController
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    private readonly Func<IReadOnlyList<string>, CancellationToken, Task<MpdProcessResult>> run;

    /// <summary>
    /// Initializes a new instance of the <see cref="MpdServiceController"/> class using an optional custom process <paramref name="runner"/>.
    /// </summary>
    /// <param name="runner">
    /// An optional delegate that executes <c>systemctl</c> arguments, or <see langword="null"/> to invoke the system <c>systemctl</c> binary.
    /// </param>
    /// <param name="timeout">The maximum duration to wait for <c>systemctl</c> when using the default runner (defaults to 15 seconds).</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is not positive.</exception>
    public MpdServiceController(
        Func<IReadOnlyList<string>, CancellationToken, Task<MpdProcessResult>>? runner = null,
        TimeSpan? timeout = null)
    {
        TimeSpan effectiveTimeout = timeout ?? DefaultTimeout;
        if (effectiveTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout), "Process timeout must be positive.");
        run = runner ?? ((arguments, token) => RunSystemctlAsync(arguments, effectiveTimeout, token));
    }

    /// <summary>Determines whether a Linux <c>systemd</c> user unit named <c>mpd.service</c> is installed and queryable.</summary>
    /// <param name="cancellationToken">A token to cancel the check.</param>
    /// <returns><see langword="true"/> on Linux when <c>systemctl --user cat mpd.service</c> succeeds; otherwise <see langword="false"/>.</returns>
    public async Task<bool> IsUserServiceAvailableAsync(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsLinux()) return false;
        try
        {
            return (await run(["--user", "cat", "mpd.service"], cancellationToken).ConfigureAwait(false)).ExitCode == 0;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }

    /// <summary>Restarts the <c>mpd.service</c> user unit via <c>systemctl --user restart mpd.service</c>.</summary>
    /// <param name="cancellationToken">A token to cancel waiting for the restart command.</param>
    /// <returns>An empty string when the service restarted cleanly; otherwise a diagnostic error message.</returns>
    public async Task<string> RestartAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            MpdProcessResult result = await run(["--user", "restart", "mpd.service"], cancellationToken).ConfigureAwait(false);
            if (result.ExitCode == 0) return string.Empty;
            string trimmed = result.Output.Trim();
            return trimmed.Length > 0 ? trimmed : $"systemctl exited with code {result.ExitCode}.";
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException)
        {
            return exception.Message;
        }
    }

    private static async Task<MpdProcessResult> RunSystemctlAsync(
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux())
            return new MpdProcessResult(-1, "systemd user services are only supported on Linux.");

        using Process process = new()
        {
            StartInfo = new ProcessStartInfo("systemctl", arguments)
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
            deadline.CancelAfter(timeout);
            Task<string> output = process.StandardOutput.ReadToEndAsync(deadline.Token);
            Task<string> error = process.StandardError.ReadToEndAsync(deadline.Token);
            await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
            return new MpdProcessResult(process.ExitCode, await output.ConfigureAwait(false) + await error.ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            KillProcessSafely(process);
            return new MpdProcessResult(-1, "systemctl timed out.");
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
}
