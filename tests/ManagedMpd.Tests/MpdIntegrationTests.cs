using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using ManagedMpd.Config;

namespace ManagedMpd.Tests;

/// <summary>
/// Spawns an isolated <c>mpd --no-daemon</c> instance on an ephemeral loopback port with a temporary configuration
/// written by <see cref="MpdConfigDocument"/> and <see cref="MpdConfigFile"/>. Skips automatically only when the
/// <c>mpd</c> executable is not available in <c>PATH</c>.
/// </summary>
[TestFixture]
[Category("Daemon")]
[NonParallelizable]
public sealed class MpdIntegrationTests
{
    private string directory = string.Empty;
    private Process? server;
    private int port;
    private string mpdProgram = string.Empty;

    [SetUp]
    public async Task StartMpd()
    {
        string binaryName = OperatingSystem.IsWindows() ? "mpd.exe" : "mpd";
        string? program = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(folder => Path.Combine(folder, binaryName))
            .FirstOrDefault(File.Exists);
        if (program is null)
            Assert.Ignore("The mpd executable is not installed in PATH.");
        mpdProgram = program;

        directory = Directory.CreateTempSubdirectory("managedmpd-it-").FullName;
        string music = Path.Combine(directory, "music");
        Directory.CreateDirectory(Path.Combine(music, "Album"));
        Directory.CreateDirectory(Path.Combine(directory, "playlists"));
        File.WriteAllBytes(Path.Combine(music, "Album", "silence.wav"), Silence(1));
        File.WriteAllBytes(Path.Combine(music, "second.wav"), Silence(2));

        TcpListener probe = new(IPAddress.Loopback, 0);
        probe.Start();
        port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        MpdConfigDocument config = MpdConfigDocument.CreateEmpty();
        config.Set("music_directory", music);
        config.Set("playlist_directory", Path.Combine(directory, "playlists"));
        config.Set("db_file", Path.Combine(directory, "database"));
        config.Set("sticker_file", Path.Combine(directory, "sticker.sql"));
        config.Set("log_file", Path.Combine(directory, "log"));
        config.Set("bind_to_address", "127.0.0.1");
        config.Set("port", port.ToString(CultureInfo.InvariantCulture));
        config.Set("zeroconf_enabled", "no");
        MpdConfigBlock output = config.AddBlock("audio_output");
        output.Set("type", "null");
        output.Set("name", "Test output");
        Assert.That(config.Validate(), Is.Empty);
        string path = Path.Combine(directory, "mpd.conf");
        MpdConfigFile.Save(config, path);

        server = Process.Start(new ProcessStartInfo(program, ["--no-daemon", "--stderr", path])
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        for (int attempt = 0; attempt < 100; attempt++)
        {
            if (server.HasExited)
                Assert.Fail("MPD exited: " + await server.StandardError.ReadToEndAsync());
            try
            {
                using TcpClient client = new();
                await client.ConnectAsync(IPAddress.Loopback, port);
                return;
            }
            catch (SocketException)
            {
                await Task.Delay(100);
            }
        }
        Assert.Fail("MPD did not start listening.");
    }

    [TearDown]
    public void StopMpd()
    {
        if (server is { HasExited: false })
        {
            server.Kill(entireProcessTree: true);
            server.WaitForExit();
        }
        server?.Dispose();
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    private static byte[] Silence(int seconds)
    {
        int bytes = 44100 * 2 * seconds;
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        writer.Write("RIFF"u8.ToArray());
        writer.Write(36 + bytes);
        writer.Write("WAVEfmt "u8.ToArray());
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(44100);
        writer.Write(44100 * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8.ToArray());
        writer.Write(bytes);
        writer.Write(new byte[bytes]);
        return stream.ToArray();
    }

    [Test]
    public async Task TheClientDrivesARealServer()
    {
        MpdVersionInfo? version = await MpdVersionInfo.DiscoverAsync(mpdProgram);
        Assert.That(version, Is.Not.Null);
        Assert.That(version!.Version, Is.Not.Empty);

        await using MpdClient client = await MpdClient.ConnectAsync(new MpdEndpoint("127.0.0.1", port));
        await client.UpdateDatabaseAsync();
        for (int attempt = 0; attempt < 100 && (await client.GetStatusAsync()).IsUpdatingDatabase; attempt++)
            await Task.Delay(100);

        IReadOnlyList<MpdEntry> top = await client.ListFolderAsync();
        Assert.That(top.Select(entry => entry.Name), Is.EquivalentTo(new[] { "Album", "second.wav" }));
        Assert.That((await client.ListFolderAsync("Album")).Single().Kind, Is.EqualTo(MpdEntryKind.Song));
        Assert.That((await client.SearchAsync("silence")).Single().Uri, Is.EqualTo("Album/silence.wav"));
        Assert.That((await client.ListSongsAsync()).Select(song => song.Uri), Is.EquivalentTo(new[] { "Album/silence.wav", "second.wav" }));
        Assert.That((await client.ListSongsAsync("Album")).Single().Uri, Is.EqualTo("Album/silence.wav"));
        Assert.That((await client.CountAsync(MpdFilter.Base("Album"))).Songs, Is.EqualTo(1));

        await client.ClearAsync();
        await client.AddAsync("Album");
        int id = await client.AddIdAsync("second.wav");
        IReadOnlyList<MpdSong> queue = await client.GetQueueAsync();
        Assert.That(queue.Select(song => song.Uri), Is.EqualTo(new[] { "Album/silence.wav", "second.wav" }));
        Assert.That(queue[1].Id, Is.EqualTo(id));
        Assert.That((await client.GetQueueAsync(new MpdRange(1, 2))).Single().Uri, Is.EqualTo("second.wav"));

        await client.SwapAsync(0, 1);
        Assert.That((await client.GetQueueAsync())[0].Uri, Is.EqualTo("second.wav"));
        await client.SwapAsync(0, 1);
        await client.SetPriorityIdAsync(10, id);

        await client.SetRepeatAsync(true);
        await client.SetRandomAsync(true);
        await client.SetSingleAsync(MpdSingleMode.On);
        await client.SetConsumeAsync(true);
        await client.SetCrossfadeAsync(2);
        await client.SetReplayGainModeAsync(MpdReplayGainMode.Track);
        Assert.That(await client.GetReplayGainModeAsync(), Is.EqualTo(MpdReplayGainMode.Track));

        IReadOnlyList<MpdResponse> batch = await client.SendCommandListAsync(["status", "stats"]);
        Assert.That(batch, Has.Count.EqualTo(2));
        MpdStatus status = MpdParser.ParseStatus(batch[0].Pairs);
        Assert.That((status.Repeat, status.Random, status.SingleMode, status.Consume, status.Crossfade),
            Is.EqualTo((true, true, MpdSingleMode.On, true, (TimeSpan?)TimeSpan.FromSeconds(2))));

        await client.SetRepeatAsync(false);
        await client.SetRandomAsync(false);
        await client.SetSingleAsync(MpdSingleMode.Off);
        await client.SetConsumeAsync(false);

        await client.PlayIdAsync(id);
        Assert.That((await client.GetStatusAsync()).State, Is.EqualTo(MpdState.Playing));
        Assert.That((await client.GetCurrentSongAsync())!.Uri, Is.EqualTo("second.wav"));
        await client.PauseAsync(true);
        Assert.That((await client.GetStatusAsync()).State, Is.EqualTo(MpdState.Paused));
        await client.SeekAsync(TimeSpan.FromSeconds(1));
        await client.SeekRelativeAsync(TimeSpan.FromSeconds(-0.5));
        await client.StopAsync();
        Assert.That((await client.GetStatusAsync()).State, Is.EqualTo(MpdState.Stopped));

        IReadOnlyList<MpdOutput> outputs = await client.GetOutputsAsync();
        Assert.That(outputs.Single().Name, Is.EqualTo("Test output"));
        await client.SetOutputEnabledAsync(outputs[0].Id, false);
        Assert.That((await client.GetOutputsAsync()).Single().Enabled, Is.False);
        await client.ToggleOutputAsync(outputs[0].Id);
        Assert.That((await client.GetOutputsAsync()).Single().Enabled, Is.True);

        await client.SavePlaylistAsync("kept");
        Assert.That((await client.GetPlaylistsAsync()).Select(list => list.Name), Is.EqualTo(new[] { "kept" }));
        Assert.That((await client.GetPlaylistSongsAsync("kept")).Count, Is.EqualTo(2));
        await client.RenamePlaylistAsync("kept", "renamed");
        await client.RemoveFromPlaylistAsync("renamed", 0);
        await client.AddToPlaylistAsync("renamed", "Album/silence.wav");
        await client.ClearAsync();
        await client.LoadPlaylistAsync("renamed");
        Assert.That((await client.GetQueueAsync()).Count, Is.EqualTo(2));
        await client.DeletePlaylistAsync("renamed");
        Assert.That(await client.GetPlaylistsAsync(), Is.Empty);

        // Stickers when SQLite sticker support is compiled into MPD
        IReadOnlyList<string> commands = await client.GetCommandsAsync();
        Assert.That(commands, Does.Contain("status"));
        if (commands.Contains("sticker"))
        {
            await client.SetStickerAsync("second.wav", "rating", "9");
            Assert.That(await client.GetStickerAsync("second.wav", "rating"), Is.EqualTo("9"));
            Assert.That((await client.FindStickersAsync("", "rating")).Single().Uri, Is.EqualTo("second.wav"));
            await client.DeleteStickerAsync("second.wav", "rating");
            Assert.That(await client.GetStickerAsync("second.wav", "rating"), Is.Null);
        }

        Assert.That(await client.GetTagTypesAsync(), Is.Not.Empty);
        Assert.That(await client.GetDecodersAsync(), Is.Not.Empty);
        Assert.That(await client.GetPartitionsAsync(), Does.Contain("default"));
        Assert.That(await client.ListTagAsync("album"), Is.Empty);
        Assert.That((await client.GetStatsAsync()).Songs, Is.EqualTo(2));
        Assert.That(await client.GetPictureAsync("second.wav"), Is.Null);
        MpdProtocolException? missing = await Assert.ThrowsAsync<MpdProtocolException>(() => client.GetPlaylistSongsAsync("nope"));
        Assert.That(missing!.Code, Is.EqualTo(MpdProtocolException.NoExist));
    }

    [Test]
    public async Task IdleReportsChangesFromAnotherConnection()
    {
        await using MpdClient client = await MpdClient.ConnectAsync(new MpdEndpoint("127.0.0.1", port));
        await client.UpdateDatabaseAsync();
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(10));
        while ((await client.GetStatusAsync(deadline.Token)).IsUpdatingDatabase)
            await Task.Delay(20, deadline.Token);
        await using MpdConnection watcher = await MpdConnection.ConnectAsync(new MpdEndpoint("127.0.0.1", port));
        Task<IReadOnlyList<string>> waiting = watcher.IdleAsync(["playlist"]);
        await client.ClearAsync();
        await client.AddAsync("second.wav");
        Assert.That(await waiting.WaitAsync(TimeSpan.FromSeconds(10)), Is.EqualTo(new[] { "playlist" }));
    }
}
