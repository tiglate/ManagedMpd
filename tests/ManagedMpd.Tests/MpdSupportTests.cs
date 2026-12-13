using System.ComponentModel;
using ManagedMpd.Config;

namespace ManagedMpd.Tests;

[TestFixture]
public sealed class MpdSupportTests
{
    private const string VersionText = """
        Music Player Daemon 0.23.14 (0.23.14)
        Copyright 2003-2007 Warren Dukes <warren.dukes@gmail.com>

        Decoders plugins:
         [vorbis] ogg oga
         [flac] flac
         [ffmpeg] aac ac3 rtp:// rtsp://
         [pcm]

        Filters:
         libsamplerate soxr

        Output plugins:
         shout null fifo alsa pipewire pulse httpd

        Encoder plugins:
         null vorbis opus

        Playlist plugins:
         extm3u m3u pls

        Protocols:
         file:// http://
        """;

    [Test]
    public void VersionInfo_ReadsTheVersionAndWhichPluginsExist()
    {
        MpdVersionInfo info = MpdVersionInfo.Parse(VersionText);
        Assert.That(info.Version, Is.EqualTo("0.23.14"));
        Assert.That(info.Supports("audio_output", "alsa"), Is.True);
        Assert.That(info.Supports("audio_output", "jack"), Is.False);
        Assert.That(info.Supports("playlist_plugin", "m3u"), Is.True);
        Assert.That(info.Supports("playlist_plugin", "xspf"), Is.False);
        Assert.That(info.Supports("resampler", "soxr"), Is.True);
        Assert.That(info.Supports("resampler", "internal"), Is.True, "the internal resampler is always built in");
        Assert.That(info.Supports("decoder", "flac"), Is.True);
        Assert.That(info.Supports("decoder", "wavpack"), Is.False);
        Assert.That(info.Supports("database", "simple"), Is.True, "kinds the program does not list are never ruled out");
    }

    [Test]
    public void VersionInfo_ListsDecodersByTheirBracketedNames()
    {
        MpdVersionInfo info = MpdVersionInfo.Parse("Music Player Daemon 0.23.0\n\nDecoders plugins:\n [vorbis] ogg oga\n [pcm]\n [ffmpeg] aac rtp://\n");
        Assert.That(info.Supports("decoder", "vorbis"), Is.True);
        Assert.That(info.Supports("decoder", "mad"), Is.False);
        Assert.That(MpdVersionInfo.Parse("").Version, Is.Empty);
        Assert.That(MpdVersionInfo.Parse("").Supports("audio_output", "alsa"), Is.True);
        Assert.Throws<ArgumentNullException>(() => MpdVersionInfo.Parse(null!));
    }

    [Test]
    public async Task VersionInfo_Discover_ReturnsNullWhenTheProgramIsMissing() =>
        Assert.That(await MpdVersionInfo.DiscoverAsync("/nonexistent/managedmpd"), Is.Null);

    [Test]
    public void ConnectionSettingsAndConnector_RoundTripAndLocateEndpoints()
    {
        string directory = Directory.CreateTempSubdirectory("managedmpd-settings-").FullName;
        try
        {
            string path = Path.Combine(directory, "sub", "mpd-connection.json");
            Assert.That(MpdConnectionSettings.Load(path), Is.EqualTo(MpdConnectionSettings.Default));
            MpdConnectionSettings custom = new(false, "music.lan", 6601);
            custom.Save(path);
            Assert.That(MpdConnectionSettings.Load(path), Is.EqualTo(custom));
            File.WriteAllText(path, "{ not json");
            Assert.That(MpdConnectionSettings.Load(path), Is.EqualTo(MpdConnectionSettings.Default));
            File.WriteAllText(path, "{\"Automatic\":false,\"Host\":\"\",\"Port\":0}");
            Assert.That(MpdConnectionSettings.Load(path), Is.EqualTo(MpdConnectionSettings.Default));
            File.WriteAllText(path, "null");
            Assert.That(MpdConnectionSettings.Load(path), Is.EqualTo(MpdConnectionSettings.Default));

            MpdConnector connector = new();
            Assert.That(connector.Locate(custom, "pw"), Is.EqualTo(new MpdEndpoint("music.lan", 6601, "pw")));
            Assert.That(connector.Locate(MpdConnectionSettings.Default, "pw").Password, Is.EqualTo("pw"));
            Assert.That(connector.CreateChangeSource(new MpdEndpoint("localhost")), Is.InstanceOf<MpdIdleWatcher>());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task ServiceController_ChecksAndRestartsOnlyThroughTheRunner()
    {
        List<string> calls = [];
        int exit = 0;
        string output = "";
        MpdServiceController controller = new((arguments, _) =>
        {
            calls.Add(string.Join(' ', arguments));
            return Task.FromResult(new MpdProcessResult(exit, output));
        });
        if (OperatingSystem.IsLinux()) Assert.That(await controller.IsUserServiceAvailableAsync(), Is.True);
        Assert.That(await controller.RestartAsync(), Is.Empty);
        exit = 5;
        output = "Failed to restart mpd.service\n";
        Assert.That(await controller.RestartAsync(), Is.EqualTo("Failed to restart mpd.service"));
        output = "";
        Assert.That(await controller.RestartAsync(), Does.Contain("code 5"));
        if (OperatingSystem.IsLinux()) Assert.That(await controller.IsUserServiceAvailableAsync(), Is.False);
        Assert.That(calls, Does.Contain("--user restart mpd.service"));

        MpdServiceController failing = new((_, _) => throw new Win32Exception("no systemctl"));
        Assert.That(await failing.IsUserServiceAvailableAsync(), Is.False);
        Assert.That(await failing.RestartAsync(), Does.Contain("no systemctl"));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MpdServiceController(timeout: TimeSpan.Zero));
    }

    [Test]
    public async Task IdleWatcher_ReportsChangesReconnectsWithBackoffAndDisposesCleanly()
    {
        int idleCalls = 0;
        TaskCompletionSource reconnected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<IReadOnlyList<string>> secondNotification = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<Exception> errors = [];

        await using FakeMpdServer server = new(
            line =>
            {
                if (line.StartsWith("idle", StringComparison.Ordinal))
                {
                    int current = Interlocked.Increment(ref idleCalls);
                    if (current == 1)
                        return FakeMpdServer.Text("changed: player\nOK\n");
                    if (current == 2)
                        return null; // Simulate daemon restart / dropped idle socket.
                    if (current == 3)
                        return FakeMpdServer.Text("changed: playlist\nOK\n");
                    return Array.Empty<byte>();
                }
                return FakeMpdServer.Text("OK\n");
            },
            acceptMultipleClients: true);

        await using MpdIdleWatcher watcher = new(
            new MpdEndpoint("127.0.0.1", server.Port),
            subsystems: ["player", "playlist"],
            autoReconnect: true,
            initialBackoff: TimeSpan.FromMilliseconds(20),
            maxBackoff: TimeSpan.FromMilliseconds(80));

        watcher.ConnectionError += (_, ex) => errors.Add(ex);
        watcher.Reconnected += (_, _) => reconnected.TrySetResult();
        watcher.SubsystemsChanged += (_, args) =>
        {
            if (args.Subsystems.Contains("playlist"))
                secondNotification.TrySetResult(args.Subsystems);
        };

        watcher.Start();
        Assert.Throws<InvalidOperationException>(() => watcher.Start());

        await reconnected.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(await secondNotification.Task.WaitAsync(TimeSpan.FromSeconds(5)), Is.EqualTo(new[] { "playlist" }));
        Assert.That(errors, Is.Not.Empty);
        Assert.That(server.AcceptedConnections, Is.GreaterThanOrEqualTo(2));

        await watcher.DisposeAsync();
        Assert.Throws<ObjectDisposedException>(() => watcher.Start());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => watcher.WatchAsync(_ => Task.CompletedTask));
    }

    [Test]
    public async Task IdleWatcher_DisposeWaitsForADirectWatchToCloseItsConnection()
    {
        TaskCompletionSource enteredIdle = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using FakeMpdServer server = new(line =>
        {
            if (line == "idle")
            {
                enteredIdle.TrySetResult();
                return [];
            }
            return FakeMpdServer.Text("OK\n");
        });
        MpdIdleWatcher watcher = new(new MpdEndpoint("127.0.0.1", server.Port));
        Task watch = watcher.WatchAsync(_ => Task.CompletedTask);
        await enteredIdle.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await watcher.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(watch.IsCompletedSuccessfully, Is.True);
        Assert.That(server.Received, Does.Contain("noidle"));
    }

    [Test]
    public async Task IdleWatcher_PropagatesAuthenticationFailureImmediately()
    {
        await using FakeMpdServer server = new(_ => FakeMpdServer.Text("ACK [3@0] {password} incorrect password\n"));
        await using MpdIdleWatcher watcher = new(new MpdEndpoint("127.0.0.1", server.Port, "wrong"));
        MpdProtocolException? ex = await Assert.ThrowsAsync<MpdProtocolException>(
            () => watcher.WatchAsync(_ => Task.CompletedTask));
        Assert.That(ex!.Code, Is.EqualTo(MpdProtocolException.Password));
        await Assert.ThrowsAsync<ArgumentNullException>(() => watcher.WatchAsync(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MpdIdleWatcher(new MpdEndpoint("localhost"), initialBackoff: TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MpdIdleWatcher(new MpdEndpoint("localhost"), initialBackoff: TimeSpan.FromSeconds(2), maxBackoff: TimeSpan.FromSeconds(1)));
    }
}
