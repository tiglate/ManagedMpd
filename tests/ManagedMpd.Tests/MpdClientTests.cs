using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ManagedMpd.Tests;

[TestFixture]
public sealed class MpdClientTests
{
    private static byte[] Ok(string body = "") => FakeMpdServer.Text(body + "OK\n");

    private static async Task<MpdClient> Connect(FakeMpdServer server, string? password = null) =>
        await MpdClient.ConnectAsync(new MpdEndpoint("127.0.0.1", server.Port, password));

    [Test]
    public async Task Connect_ReadsTheGreetingAndSendsThePassword()
    {
        await using FakeMpdServer server = new(line => line == "password \"s3cret\"" ? Ok() : FakeMpdServer.Text("ACK [4@0] {} no\n"));
        await using MpdClient client = await Connect(server, "s3cret");
        Assert.That(client.ProtocolVersion, Is.EqualTo("0.23.0"));
        Assert.That(client.Connection.IsConnected, Is.True);
        Assert.That(server.Received, Is.EqualTo(new[] { "password \"s3cret\"" }));
    }

    [Test]
    public async Task Connect_ReportsAWrongPasswordEmptyVersionAndAWrongServer()
    {
        await Assert.CatchAsync<MpdProtocolException>(async () =>
        {
            await using FakeMpdServer server = new(_ => FakeMpdServer.Text("ACK [3@0] {password} incorrect password\n"));
            await Connect(server, "bad");
        });
        MpdProtocolException? wrong = await Assert.CatchAsync<MpdProtocolException>(async () =>
        {
            await using FakeMpdServer server = new(_ => Ok(), "HTTP/1.1 400 Bad Request which is a rather long line indeed\n");
            await Connect(server);
        });
        Assert.That(wrong!.Message, Does.Contain("not an MPD server"));

        MpdProtocolException? emptyVersion = await Assert.CatchAsync<MpdProtocolException>(async () =>
        {
            await using FakeMpdServer server = new(_ => Ok(), "OK MPD   \n");
            await Connect(server);
        });
        Assert.That(emptyVersion!.Message, Does.Contain("empty protocol version"));
    }

    [Test]
    public async Task Status_ParsesEverythingAndTheCurrentSong()
    {
        await using FakeMpdServer server = new(line => line switch
        {
            "status" => Ok("volume: 70\nrepeat: 1\nrandom: 0\nsingle: oneshot\nconsume: oneshot\nplaylist: 12\nplaylistlength: 3\nstate: play\nsong: 1\nsongid: 9\nnextsong: 2\nnextsongid: 10\nelapsed: 12.5\nduration: 200.25\nbitrate: 320\nxfade: 4\nmixrampdb: -17.5\nmixrampdelay: 1.25\naudio: 44100:16:2\npartition: default\nupdating_db: 3\n"),
            "currentsong" => Ok("file: a/b.flac\nTitle: Song\nArtist: Band\nArtist: Guest\nAlbum: LP\nTime: 200\nduration: 200.250\nPos: 1\nId: 9\nPrio: 42\nFormat: 96000:24:2\nLast-Modified: 2024-05-01T12:00:00Z\n"),
            "stats" => Ok("artists: 4\nalbums: 5\nsongs: 6\nuptime: 70\ndb_playtime: 3600\ndb_update: 1700000000\nplaytime: 10\n"),
            _ => FakeMpdServer.Text("ACK [5@0] {} unknown\n"),
        });
        await using MpdClient client = await Connect(server);
        MpdStatus status = await client.GetStatusAsync();
        Assert.That(status.Volume, Is.EqualTo(70));
        Assert.That(status, Has.Property("Repeat").True.And.Property("Random").False.And.Property("Consume").True);
        Assert.That(status.ConsumeMode, Is.EqualTo(MpdConsumeMode.OneShot));
        Assert.That(status.SingleMode, Is.EqualTo(MpdSingleMode.OneShot));
        Assert.That(status.State, Is.EqualTo(MpdState.Playing));
        Assert.That(status.Song, Is.EqualTo(1));
        Assert.That(status.SongId, Is.EqualTo(9));
        Assert.That(status.NextSong, Is.EqualTo(2));
        Assert.That(status.NextSongId, Is.EqualTo(10));
        Assert.That(status.Elapsed, Is.EqualTo(TimeSpan.FromSeconds(12.5)));
        Assert.That(status.Duration, Is.EqualTo(TimeSpan.FromSeconds(200.25)));
        Assert.That(status.Crossfade, Is.EqualTo(TimeSpan.FromSeconds(4)));
        Assert.That(status.MixRampDb, Is.EqualTo(-17.5));
        Assert.That(status.MixRampDelay, Is.EqualTo(TimeSpan.FromSeconds(1.25)));
        Assert.That(status.Audio, Is.EqualTo("44100:16:2"));
        Assert.That(status.IsUpdatingDatabase, Is.True);
        Assert.That(status.UpdatingDatabaseJobId, Is.EqualTo(3));
        Assert.That(status.PlaylistVersion, Is.EqualTo(12));

        MpdSong song = (await client.GetCurrentSongAsync())!;
        Assert.That(song.Uri, Is.EqualTo("a/b.flac"));
        Assert.That(song.Title, Is.EqualTo("Song"));
        Assert.That(song.Tags["artist"], Is.EqualTo(new[] { "Band", "Guest" }));
        Assert.That(song.Album, Is.EqualTo("LP"));
        Assert.That(song.AlbumArtist, Is.Null);
        Assert.That(song.Duration, Is.EqualTo(TimeSpan.FromSeconds(200.25)));
        Assert.That(song.Position, Is.EqualTo(1));
        Assert.That(song.Id, Is.EqualTo(9));
        Assert.That(song.Priority, Is.EqualTo(42));
        Assert.That(song.AudioFormat, Is.EqualTo("96000:24:2"));
        Assert.That(song.LastModified, Is.EqualTo(new DateTimeOffset(2024, 5, 1, 12, 0, 0, TimeSpan.Zero)));

        MpdStats stats = await client.GetStatsAsync();
        Assert.That(stats.Songs, Is.EqualTo(6));
        Assert.That(stats.Uptime, Is.EqualTo(TimeSpan.FromSeconds(70)));
        Assert.That(stats.DatabaseUpdate, Is.EqualTo(DateTimeOffset.FromUnixTimeSeconds(1700000000)));
    }

    [Test]
    public async Task EmptyStatusAndNoCurrentSong_UseDefaults()
    {
        await using FakeMpdServer server = new(line => line == "status" ? Ok("volume: -1\nstate: stop\n") : Ok());
        await using MpdClient client = await Connect(server);
        MpdStatus status = await client.GetStatusAsync();
        Assert.That(status.Volume, Is.Null);
        Assert.That(status.State, Is.EqualTo(MpdState.Stopped));
        Assert.That(status.SingleMode, Is.EqualTo(MpdSingleMode.Off));
        Assert.That(status.ConsumeMode, Is.EqualTo(MpdConsumeMode.Off));
        Assert.That(status.Elapsed, Is.Null);
        Assert.That(await client.GetCurrentSongAsync(), Is.Null);
    }

    [Test]
    public async Task Commands_AreSentWithQuotedArguments()
    {
        await using FakeMpdServer server = new(_ => Ok("Id: 77\nupdating_db: 5\nreplay_gain_mode: album\n"));
        await using MpdClient client = await Connect(server);
        await client.PlayAsync();
        await client.PlayAsync(3);
        await client.PlayIdAsync(8);
        await client.PauseAsync(true);
        await client.StopAsync();
        await client.NextAsync();
        await client.PreviousAsync();
        await client.SeekAsync(TimeSpan.FromSeconds(61.5));
        await client.SeekRelativeAsync(TimeSpan.FromSeconds(5.25));
        await client.SeekRelativeAsync(TimeSpan.FromSeconds(-3.5));
        await client.SeekSongAsync(2, TimeSpan.FromSeconds(10.5));
        await client.SeekSongIdAsync(9, TimeSpan.FromSeconds(20));
        await client.SetVolumeAsync(250);
        await client.ChangeVolumeAsync(-10);
        await client.SetRepeatAsync(true);
        await client.SetRandomAsync(false);
        await client.SetConsumeAsync(true);
        await client.SetConsumeAsync(MpdConsumeMode.OneShot);
        await client.SetSingleAsync(MpdSingleMode.OneShot);
        await client.SetSingleAsync(MpdSingleMode.On);
        await client.SetSingleAsync(MpdSingleMode.Off);
        await client.SetCrossfadeAsync(-3);
        Assert.That(await client.GetReplayGainModeAsync(), Is.EqualTo(MpdReplayGainMode.Album));
        await client.SetReplayGainModeAsync(MpdReplayGainMode.Auto);
        await client.SetMixRampDbAsync(-17.0);
        await client.SetMixRampDelayAsync(TimeSpan.FromSeconds(2.5));
        await client.SetMixRampDelayAsync(null);
        await client.AddAsync("dir/a \"b\".mp3");
        int id = await client.AddIdAsync("x.mp3");
        int positioned = await client.AddIdAsync("y.mp3", 2);
        await client.DeleteAsync(4);
        await client.DeleteRangeAsync(new MpdRange(1, 4));
        await client.DeleteIdAsync(5);
        await client.ClearAsync();
        await client.MoveAsync(1, 2);
        await client.MoveRangeAsync(new MpdRange(0, 2), 5);
        await client.MoveIdAsync(7, 0);
        await client.SwapAsync(0, 3);
        await client.SwapIdAsync(10, 11);
        await client.ShuffleAsync();
        await client.ShuffleAsync(new MpdRange(2, 6));
        await client.SetPriorityAsync(999, new MpdRange(0, 3));
        await client.SetPriorityIdAsync(-5, 10);
        await client.LoadPlaylistAsync("mix");
        await client.LoadPlaylistAsync("mix", new MpdRange(0, 5));
        await client.SavePlaylistAsync("new");
        await client.DeletePlaylistAsync("old");
        await client.RenamePlaylistAsync("a", "b");
        await client.AddToPlaylistAsync("a", "u.mp3");
        await client.RemoveFromPlaylistAsync("a", 0);
        await client.ClearPlaylistAsync("a");
        await client.SetOutputEnabledAsync(1, true);
        await client.SetOutputEnabledAsync(2, false);
        await client.ToggleOutputAsync(1);
        await client.PingAsync();
        int job = await client.UpdateDatabaseAsync();
        int folderJob = await client.UpdateDatabaseAsync("rock");
        int rescanJob = await client.RescanDatabaseAsync("jazz");
        Assert.That(new[] { id, positioned, job, folderJob, rescanJob }, Is.EqualTo(new[] { 77, 77, 5, 5, 5 }));
        Assert.That(server.Received, Is.EqualTo(new[]
        {
            "play", "play 3", "playid 8", "pause 1", "stop", "next", "previous",
            "seekcur 61.5", "seekcur \"+5.25\"", "seekcur \"-3.5\"", "seek 2 10.5", "seekid 9 20",
            "setvol 100", "volume -10", "repeat 1", "random 0", "consume 1", "consume oneshot",
            "single oneshot", "single 1", "single 0", "crossfade 0",
            "replay_gain_status", "replay_gain_mode auto", "mixrampdb -17", "mixrampdelay 2.5", "mixrampdelay nan",
            "add \"dir/a \\\"b\\\".mp3\"", "addid \"x.mp3\"", "addid \"y.mp3\" 2",
            "delete 4", "delete 1:4", "deleteid 5", "clear",
            "move 1 2", "move 0:2 5", "moveid 7 0", "swap 0 3", "swapid 10 11",
            "shuffle", "shuffle 2:6", "prio 255 0:3", "prioid 0 10",
            "load \"mix\"", "load \"mix\" 0:5", "save \"new\"", "rm \"old\"", "rename \"a\" \"b\"",
            "playlistadd \"a\" \"u.mp3\"", "playlistdelete \"a\" 0", "playlistclear \"a\"",
            "enableoutput 1", "disableoutput 2", "toggleoutput 1", "ping",
            "update", "update \"rock\"", "rescan \"jazz\"",
        }));
    }

    [Test]
    public async Task Queue_PlaylistsFoldersOutputsAndQueries_AreParsed()
    {
        await using FakeMpdServer server = new(line => line switch
        {
            "playlistinfo" => Ok("file: a.mp3\nTitle: A\nPos: 0\nId: 1\nfile: b.mp3\nPos: 1\nId: 2\nTime: 61\n"),
            "playlistinfo 1:" => Ok("file: b.mp3\nPos: 1\nId: 2\n"),
            "listplaylists" => Ok("playlist: Mix\nLast-Modified: 2024-01-02T03:04:05Z\nplaylist: Plain\n"),
            "listplaylistinfo \"Mix\"" => Ok("file: a.mp3\nfile: b.mp3\n"),
            "lsinfo" => Ok("directory: Rock\nLast-Modified: 2024-01-02T03:04:05Z\nfile: top.mp3\nTitle: Top\nplaylist: list.m3u\n"),
            "lsinfo \"Rock/Sub\"" => Ok("file: Rock/Sub/x.flac\nTitle: X\n"),
            "outputs" => Ok("outputid: 0\noutputname: Speakers\nplugin: alsa\noutputenabled: 1\nattribute: dop=0\noutputid: 1\noutputname: Stream\nplugin: httpd\noutputenabled: 0\n"),
            "search \"(any contains 'it\\\\'s \\\\\\\\ here')\"" => Ok("file: found.mp3\nArtist: Z\n"),
            "search \"(file contains 'it\\\\'s \\\\\\\\ here')\"" => Ok("file: found.mp3\nfile: by-name.mp3\n"),
            "search \"(Artist contains 'z')\"" => Ok("file: z.mp3\n"),
            "find \"((Artist == 'Band') AND (base 'Rock'))\" \"sort\" \"-Date\" \"window\" 0:10" => Ok("file: Rock/one.flac\n"),
            "find \"(base 'Rock')\"" => Ok("file: Rock/one.flac\n"),
            "list \"artist\"" => Ok("Artist: One\nArtist: \nArtist: Two\n"),
            "list \"album\" \"(Artist == 'One')\"" => Ok("Album: First LP\n"),
            "count \"(Genre == 'Jazz')\"" => Ok("songs: 12\nplaytime: 3600\n"),
            "count \"(Genre == 'Jazz')\" \"group\" \"Artist\"" => Ok("Artist: Miles\nsongs: 7\nplaytime: 2100\nArtist: Coltrane\nsongs: 5\nplaytime: 1500\n"),
            _ => FakeMpdServer.Text("ACK [50@0] {} nothing\n"),
        });
        await using MpdClient client = await Connect(server);
        IReadOnlyList<MpdSong> queue = await client.GetQueueAsync();
        Assert.That(queue.Select(song => song.DisplayTitle), Is.EqualTo(new[] { "A", "b.mp3" }));
        Assert.That(queue[1].Duration, Is.EqualTo(TimeSpan.FromSeconds(61)));
        Assert.That((await client.GetQueueAsync(new MpdRange(1))).Single().Uri, Is.EqualTo("b.mp3"));

        IReadOnlyList<MpdStoredPlaylist> lists = await client.GetPlaylistsAsync();
        Assert.That(lists.Select(list => list.Name), Is.EqualTo(new[] { "Mix", "Plain" }));
        Assert.That(lists[0].LastModified, Is.Not.Null);
        Assert.That(lists[1].LastModified, Is.Null);
        Assert.That((await client.GetPlaylistSongsAsync("Mix")).Count, Is.EqualTo(2));

        IReadOnlyList<MpdEntry> top = await client.ListFolderAsync();
        Assert.That(top.Select(entry => entry.Kind), Is.EqualTo(new[] { MpdEntryKind.Directory, MpdEntryKind.Song, MpdEntryKind.Playlist }));
        Assert.That(top[0].Name, Is.EqualTo("Rock"));
        Assert.That(top[1].Song!.Title, Is.EqualTo("Top"));
        Assert.That((await client.ListFolderAsync("Rock/Sub"))[0].Name, Is.EqualTo("x.flac"));

        IReadOnlyList<MpdOutput> outputs = await client.GetOutputsAsync();
        Assert.That(outputs.Select(output => (output.Id, output.Name, output.Enabled, output.Plugin)),
            Is.EqualTo(new[] { (0, "Speakers", true, (string?)"alsa"), (1, "Stream", false, "httpd") }));
        Assert.That(outputs[0].Attributes!["dop"], Is.EqualTo("0"));
        Assert.That(outputs[1].Attributes, Is.Null);

        IReadOnlyList<MpdSong> merged = await client.SearchAsync("it's \\ here");
        Assert.That(merged.Select(song => song.Uri), Is.EqualTo(new[] { "found.mp3", "by-name.mp3" }));
        Assert.That(merged[0].Artist, Is.EqualTo("Z"));
        Assert.That((await client.SearchAsync("z", "Artist")).Single().Uri, Is.EqualTo("z.mp3"));

        MpdFilter combined = MpdFilter.Equals("Artist", "Band").And(MpdFilter.Base("Rock"));
        Assert.That((await client.FindAsync(combined, "-Date", MpdRange.FromCount(0, 10))).Single().Uri, Is.EqualTo("Rock/one.flac"));
        Assert.That((await client.ListSongsAsync("Rock")).Single().Uri, Is.EqualTo("Rock/one.flac"));

        Assert.That(await client.ListTagAsync("artist"), Is.EqualTo(new[] { "One", "Two" }));
        Assert.That(await client.ListTagAsync("album", MpdFilter.Equals("Artist", "One")), Is.EqualTo(new[] { "First LP" }));

        MpdCount count = await client.CountAsync(MpdFilter.Equals("Genre", "Jazz"));
        Assert.That((count.Songs, count.Playtime), Is.EqualTo((12, TimeSpan.FromSeconds(3600))));
        IReadOnlyList<MpdGroupedCount> grouped = await client.CountGroupedAsync(MpdFilter.Equals("Genre", "Jazz"), "Artist");
        Assert.That(grouped.Select(item => (item.GroupValue, item.Songs)), Is.EqualTo(new[] { ("Miles", 7), ("Coltrane", 5) }));

        MpdProtocolException? error = await Assert.ThrowsAsync<MpdProtocolException>(() => client.GetPlaylistSongsAsync("none"));
        Assert.That(error!.Code, Is.EqualTo(MpdProtocolException.NoExist));
    }

    [Test]
    public async Task StickersPartitionsAndCapabilities_AreSentAndParsed()
    {
        await using FakeMpdServer server = new(line => line switch
        {
            "sticker \"get\" \"song\" \"a.flac\" \"rating\"" => Ok("sticker: rating=5\n"),
            "sticker \"get\" \"song\" \"a.flac\" \"missing\"" => FakeMpdServer.Text("ACK [50@0] {sticker} no such sticker\n"),
            "sticker \"list\" \"song\" \"a.flac\"" => Ok("sticker: rating=5\nsticker: note=eq=val\n"),
            "sticker \"set\" \"song\" \"a.flac\" \"rating\" \"5\"" => Ok(),
            "sticker \"delete\" \"song\" \"a.flac\" \"rating\"" => Ok(),
            "sticker \"delete\" \"song\" \"a.flac\"" => Ok(),
            "sticker \"find\" \"song\" \"Rock\" \"rating\"" => Ok("file: Rock/a.flac\nsticker: rating=5\nfile: Rock/b.flac\nsticker: rating=4\n"),
            "listpartitions" => Ok("partition: default\npartition: kitchen\n"),
            "newpartition \"kitchen\"" => Ok(),
            "partition \"kitchen\"" => Ok(),
            "moveoutput \"Kitchen Speakers\"" => Ok(),
            "delpartition \"kitchen\"" => Ok(),
            "commands" => Ok("command: status\ncommand: play\n"),
            "notcommands" => Ok("command: kill\n"),
            "tagtypes" => Ok("tagtype: Artist\ntagtype: Album\n"),
            "urlhandlers" => Ok("handler: http://\nhandler: https://\n"),
            "decoders" => Ok("plugin: flac\nsuffix: flac\nmime_type: audio/flac\nplugin: vorbis\nsuffix: ogg\nsuffix: oga\n"),
            _ => FakeMpdServer.Text("ACK [5@0] {} unknown\n"),
        });
        await using MpdClient client = await Connect(server);
        await client.SetStickerAsync("a.flac", "rating", "5");
        Assert.That(await client.GetStickerAsync("a.flac", "rating"), Is.EqualTo("5"));
        Assert.That(await client.GetStickerAsync("a.flac", "missing"), Is.Null);
        IReadOnlyDictionary<string, string> stickers = await client.GetStickersAsync("a.flac");
        Assert.That(stickers["rating"], Is.EqualTo("5"));
        Assert.That(stickers["note"], Is.EqualTo("eq=val"));
        IReadOnlyList<MpdSongSticker> found = await client.FindStickersAsync("Rock", "rating");
        Assert.That(found.Select(item => (item.Uri, item.Value)), Is.EqualTo(new[] { ("Rock/a.flac", "5"), ("Rock/b.flac", "4") }));
        await client.DeleteStickerAsync("a.flac", "rating");
        await client.DeleteStickerAsync("a.flac");

        await client.NewPartitionAsync("kitchen");
        Assert.That(await client.GetPartitionsAsync(), Is.EqualTo(new[] { "default", "kitchen" }));
        await client.SwitchPartitionAsync("kitchen");
        await client.MoveOutputAsync("Kitchen Speakers");
        await client.DeletePartitionAsync("kitchen");

        Assert.That(await client.GetCommandsAsync(), Is.EqualTo(new[] { "status", "play" }));
        Assert.That(await client.GetNotCommandsAsync(), Is.EqualTo(new[] { "kill" }));
        Assert.That(await client.GetTagTypesAsync(), Is.EqualTo(new[] { "Artist", "Album" }));
        Assert.That(await client.GetUrlHandlersAsync(), Is.EqualTo(new[] { "http://", "https://" }));
        IReadOnlyList<MpdDecoderPlugin> decoders = await client.GetDecodersAsync();
        Assert.That(decoders.Select(item => item.Name), Is.EqualTo(new[] { "flac", "vorbis" }));
        Assert.That(decoders[0].MimeTypes, Is.EqualTo(new[] { "audio/flac" }));
        Assert.That(decoders[1].Suffixes, Is.EqualTo(new[] { "ogg", "oga" }));
    }

    [Test]
    public async Task CommandList_ExecutesBatchAndSplitsResponsesAtListOk()
    {
        await using FakeMpdServer server = new(line => line switch
        {
            "command_list_ok_begin" => Array.Empty<byte>(),
            "status" => Array.Empty<byte>(),
            "currentsong" => Array.Empty<byte>(),
            "command_list_end" => FakeMpdServer.Text("state: play\nvolume: 80\nlist_OK\nfile: song.flac\nTitle: Tune\nlist_OK\nOK\n"),
            _ => FakeMpdServer.Text("ACK [2@1] {bad} failed\n"),
        });
        await using MpdClient client = await Connect(server);
        Assert.That(await client.SendCommandListAsync([]), Is.Empty);
        IReadOnlyList<MpdResponse> responses = await client.SendCommandListAsync(["status", "currentsong"]);
        Assert.That(responses, Has.Count.EqualTo(2));
        Assert.That(MpdParser.ParseStatus(responses[0].Pairs).Volume, Is.EqualTo(80));
        Assert.That(MpdParser.ParseSongs(responses[1].Pairs).Single().Title, Is.EqualTo("Tune"));

        await Assert.ThrowsAsync<ArgumentException>(() => client.SendCommandListAsync(["idle"]));
        await Assert.ThrowsAsync<ArgumentException>(() => client.SendCommandListAsync(["command_list_begin"]));
        await Assert.ThrowsAsync<ArgumentException>(() => client.SendCommandListAsync(["idle\tplayer"]));
        await Assert.ThrowsAsync<ArgumentException>(() => client.SendCommandAsync("status\nping"));
    }

    [TestCase("OK\n")]
    [TestCase("list_OK\nlist_OK\nOK\n")]
    [TestCase("state: stop\nOK\n")]
    public async Task CommandList_RejectsMissingOrExtraResponseBoundaries(string reply)
    {
        await using FakeMpdServer server = new(line => line == "command_list_end"
            ? FakeMpdServer.Text(reply) : []);
        await using MpdClient client = await Connect(server);
        await Assert.ThrowsAsync<MpdProtocolException>(() => client.SendCommandListAsync(["status"]));
        Assert.That(client.Connection.IsConnected, Is.False);
    }

    [Test]
    public async Task CommandList_AckPreservesTheConnectionAndReportsTheFailingIndex()
    {
        await using FakeMpdServer server = new(line => line switch
        {
            "command_list_ok_begin" or "ping" or "bad" => [],
            "command_list_end" => FakeMpdServer.Text("list_OK\nACK [5@1] {bad} unknown command\n"),
            _ => Ok("state: stop\n"),
        });
        await using MpdClient client = await Connect(server);
        MpdProtocolException? error = await Assert.ThrowsAsync<MpdProtocolException>(
            () => client.SendCommandListAsync(["ping", "bad"]));
        Assert.That(error!.ListIndex, Is.EqualTo(1));
        Assert.That(client.Connection.IsConnected, Is.True);
        Assert.That((await client.GetStatusAsync()).State, Is.EqualTo(MpdState.Stopped));
    }

    [Test]
    public async Task Picture_PrefersReadPictureInChunksAndFallsBackToAlbumArt()
    {
        byte[] image = Enumerable.Range(0, 20).Select(value => (byte)value).ToArray();
        await using FakeMpdServer server = new(line => line switch
        {
            "readpicture \"cover.mp3\" 0" => Ok(),
            "albumart \"cover.mp3\" 0" => FakeMpdServer.Binary("size: 20\n", image[..8]),
            "albumart \"cover.mp3\" 8" => FakeMpdServer.Binary("size: 20\n", image[8..16]),
            "albumart \"cover.mp3\" 16" => FakeMpdServer.Binary("size: 20\n", image[16..]),
            "readpicture \"legacy.mp3\" 0" => FakeMpdServer.Text("ACK [5@0] {readpicture} unknown command\n"),
            "albumart \"legacy.mp3\" 0" => FakeMpdServer.Binary("size: 4\n", [9, 8, 7, 6]),
            "readpicture \"embedded.mp3\" 0" => FakeMpdServer.Binary("size: 3\ntype: image/png\n", [1, 2, 3]),
            "readpicture \"none.mp3\" 0" => Ok(),
            "albumart \"none.mp3\" 0" => FakeMpdServer.Text("ACK [50@0] {albumart} No file exists\n"),
            "readpicture \"huge.mp3\" 0" => FakeMpdServer.Binary("size: 99999999\n", [1]),
            "albumart \"huge.mp3\" 0" => FakeMpdServer.Text("ACK [50@0] {albumart} No file exists\n"),
            _ => FakeMpdServer.Text("ACK [50@0] {} nothing\n"),
        });
        await using MpdClient client = await Connect(server);
        Assert.That((await client.GetPictureAsync("cover.mp3"))!.Data, Is.EqualTo(image));
        Assert.That((await client.GetPictureAsync("legacy.mp3"))!.Data, Is.EqualTo(new byte[] { 9, 8, 7, 6 }));
        MpdPicture embedded = (await client.GetPictureAsync("embedded.mp3"))!;
        Assert.That(embedded.Data, Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That(embedded.MimeType, Is.EqualTo("image/png"));
        Assert.That(await client.GetPictureAsync("none.mp3"), Is.Null);
        Assert.That(await client.GetPictureAsync("huge.mp3"), Is.Null);
    }

    [Test]
    public async Task Picture_RejectsATransferThatStopsBeforeTheAdvertisedSize()
    {
        await using FakeMpdServer server = new(line => line.EndsWith(" 0", StringComparison.Ordinal)
            ? FakeMpdServer.Binary("size: 4\n", [1, 2]) : Ok());
        await using MpdClient client = await Connect(server);
        await Assert.ThrowsAsync<MpdProtocolException>(() => client.GetPictureAsync("partial.flac"));
        Assert.That(client.Connection.IsConnected, Is.True, "Each chunk response was fully consumed.");
    }

    [Test]
    public async Task TextCancellation_ClosesOnlyTheConnectionWithTheInFlightCommand()
    {
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using FakeMpdServer server = new(_ =>
        {
            entered.TrySetResult();
            return FakeMpdServer.Text("state: play\n"); // Incomplete response: no OK yet.
        });
        await using MpdClient client = await Connect(server);
        using CancellationTokenSource stop = new();
        Task<MpdStatus> first = client.GetStatusAsync(stop.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using CancellationTokenSource queuedStop = new();
        Task queued = client.PingAsync(queuedStop.Token);
        await queuedStop.CancelAsync();
        await Assert.CatchAsync<OperationCanceledException>(() => queued);
        Assert.That(client.Connection.IsConnected, Is.True);
        await stop.CancelAsync();
        await Assert.CatchAsync<OperationCanceledException>(() => first);
        Assert.That(client.Connection.IsConnected, Is.False);
        await Assert.ThrowsAsync<IOException>(() => client.PingAsync());
    }

    [TestCase("idle")]
    [TestCase("noidle")]
    [TestCase("command_list_begin")]
    [TestCase("command_list_ok_begin\t")]
    [TestCase("command_list_end")]
    public async Task SingleCommand_RejectsControlCommandsThatRequireDedicatedApis(string command)
    {
        await using FakeMpdServer server = new(_ => Ok());
        await using MpdClient client = await Connect(server);
        await Assert.ThrowsAsync<ArgumentException>(() => client.SendCommandAsync(command));
        Assert.That(server.Received, Is.Empty);
    }

    [Test]
    public async Task MidTransferCancellation_FaultsConnectionSoUnreadBytesNeverCorruptReuse()
    {
        TaskCompletionSource receivedChunkRequest = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        Task serverTask = Task.Run(async () =>
        {
            using TcpClient peer = await listener.AcceptTcpClientAsync();
            NetworkStream stream = peer.GetStream();
            await stream.WriteAsync(FakeMpdServer.Text("OK MPD 0.23.5\n"));
            using StreamReader reader = new(stream, new UTF8Encoding(false));
            _ = await reader.ReadLineAsync();
            // Send only half of the advertised 1024-byte binary block and stall.
            await stream.WriteAsync(FakeMpdServer.Text("size: 1024\nbinary: 1024\n"));
            await stream.WriteAsync(new byte[128]);
            await stream.FlushAsync();
            receivedChunkRequest.TrySetResult();
            await Task.Delay(500);
        });

        await using MpdConnection connection = await MpdConnection.ConnectAsync(new MpdEndpoint("127.0.0.1", port));
        using CancellationTokenSource cts = new();
        Task<MpdResponse> transfer = connection.SendAsync("albumart \"track.flac\" 0", cts.Token);
        await receivedChunkRequest.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cts.CancelAsync();

        await Assert.CatchAsync<OperationCanceledException>(() => transfer);
        Assert.That(connection.IsConnected, Is.False);
        await Assert.ThrowsAsync<IOException>(() => connection.SendAsync("status"));
        listener.Stop();
        try { await serverTask; } catch { }
    }

    [Test]
    public async Task Idle_ReturnsChangedSubsystemsEndsCleanlyWhenCancelledAndTimesOutOnHungServer()
    {
        TaskCompletionSource noidle = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using FakeMpdServer server = new(line =>
        {
            if (line == "idle \"player\" \"mixer\"") return FakeMpdServer.Text("changed: player\nchanged: mixer\nOK\n");
            if (line == "idle") return Array.Empty<byte>();
            if (line == "noidle") { noidle.TrySetResult(); return Ok(); }
            return Ok();
        });
        await using MpdConnection connection = await MpdConnection.ConnectAsync(new MpdEndpoint("127.0.0.1", server.Port));
        Assert.That(await connection.IdleAsync(["player", "mixer"]), Is.EqualTo(new[] { "player", "mixer" }));
        using CancellationTokenSource cancel = new();
        Task<IReadOnlyList<string>> waiting = connection.IdleAsync(null, cancel.Token);
        await Task.Delay(50);
        await cancel.CancelAsync();
        Assert.That(await waiting, Is.Empty);
        await noidle.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(connection.IsConnected, Is.True);
        await connection.SendAsync("ping");

        // Hung server that never responds to noidle: NoIdleTimeout aborts cleanly instead of hanging forever.
        await using FakeMpdServer hung = new(_ => Array.Empty<byte>());
        await using MpdConnection hungConnection = await MpdConnection.ConnectAsync(new MpdEndpoint("127.0.0.1", hung.Port));
        hungConnection.NoIdleTimeout = TimeSpan.FromMilliseconds(50);
        using CancellationTokenSource hungCancel = new(TimeSpan.FromMilliseconds(40));
        await Assert.CatchAsync<OperationCanceledException>(() => hungConnection.IdleAsync(null, hungCancel.Token));
        Assert.That(hungConnection.IsConnected, Is.False);
    }

    [Test]
    public async Task Connection_SerializesConcurrentCommandsSafely()
    {
        await using FakeMpdServer server = new(line => Ok($"echo: {line}\n"));
        await using MpdConnection connection = await MpdConnection.ConnectAsync(new MpdEndpoint("127.0.0.1", server.Port));
        MpdResponse[] results = await Task.WhenAll(
            Enumerable.Range(0, 12).Select(index => connection.SendAsync($"cmd_{index}")));
        Assert.That(results.Select(item => item.First("echo")), Is.EquivalentTo(Enumerable.Range(0, 12).Select(index => $"cmd_{index}")));
    }

    [Test]
    public async Task Connection_ReportsAClosedServerAndRejectsUseAfterDispose()
    {
        await using FakeMpdServer server = new(line => line == "close" ? null : Ok());
        MpdConnection connection = await MpdConnection.ConnectAsync(new MpdEndpoint("127.0.0.1", server.Port));
        await Assert.ThrowsAsync<EndOfStreamException>(() => connection.SendAsync("close"));
        await connection.DisposeAsync();
        await connection.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => connection.SendAsync("ping"));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => connection.IdleAsync());
        await Assert.ThrowsAsync<ArgumentException>(() => connection.SendAsync(""));
        Assert.Throws<ArgumentNullException>(() => new MpdClient(null!));
    }

    [Test]
    public async Task Connection_HandlesLongLinesAndMalformedBinary()
    {
        string longValue = new('x', 40000);
        await using FakeMpdServer server = new(line => line switch
        {
            "long" => Ok($"Title: {longValue}\n"),
            "badbinary" => FakeMpdServer.Text("binary: 2\nabXOK\n"),
            _ => Ok(),
        });
        await using MpdConnection connection = await MpdConnection.ConnectAsync(new MpdEndpoint("127.0.0.1", server.Port));
        Assert.That((await connection.SendAsync("long")).First("Title"), Has.Length.EqualTo(40000));
        await Assert.ThrowsAsync<MpdProtocolException>(() => connection.SendAsync("badbinary"));
    }

    [Test]
    public async Task Connection_RejectsOversizeBinaryAndLines()
    {
        await using FakeMpdServer big = new(_ => FakeMpdServer.Text("binary: 999999999\n"));
        await using MpdConnection one = await MpdConnection.ConnectAsync(new MpdEndpoint("127.0.0.1", big.Port));
        await Assert.ThrowsAsync<MpdProtocolException>(() => one.SendAsync("x"));

        await using FakeMpdServer overlong = new(_ => FakeMpdServer.Text(new string('y', 2_000_000)));
        await using MpdConnection two = await MpdConnection.ConnectAsync(new MpdEndpoint("127.0.0.1", overlong.Port));
        await Assert.ThrowsAsync<MpdProtocolException>(() => two.SendAsync("x"));

        await using FakeMpdServer noise = new(_ => FakeMpdServer.Text("weird line\nkey:\nlist_OK\nOK\n"));
        await using MpdConnection three = await MpdConnection.ConnectAsync(new MpdEndpoint("127.0.0.1", noise.Port));
        Assert.That((await three.SendAsync("x")).Pairs.Single().Key, Is.EqualTo("key"));
    }

    [Test]
    public async Task Connect_OverALocalSocket_Works()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("Unix socket path test uses POSIX temp paths.");
        string path = Path.Combine(Path.GetTempPath(), $"managedmpd-{Guid.NewGuid():N}.sock");
        using Socket listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen(1);
        try
        {
            Task serve = Task.Run(async () =>
            {
                using Socket peer = await listener.AcceptAsync();
                await peer.SendAsync(Encoding.UTF8.GetBytes("OK MPD 0.22.0\n"));
            });
            await using MpdClient client = await MpdClient.ConnectAsync(new MpdEndpoint(path));
            Assert.That(client.ProtocolVersion, Is.EqualTo("0.22.0"));
            await serve;
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task Connect_FailsWhenNothingListensOrPortOutOfRange()
    {
        TcpListener probe = new(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        await Assert.CatchAsync<SocketException>(() => MpdClient.ConnectAsync(new MpdEndpoint("127.0.0.1", port)));
        await Assert.ThrowsAsync<ArgumentNullException>(() => MpdConnection.ConnectAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => MpdConnection.ConnectAsync(new MpdEndpoint("127.0.0.1", 0)));
    }

    [Test]
    public void CommandFilterAndRange_QuoteValidateAndFormat()
    {
        Assert.That(
            MpdCommand.Format("x", 1, 2L, 1.5, true, TimeSpan.FromSeconds(2), new MpdRange(0, 5), MpdFilter.Base("Rock"), "a b", DayOfWeek.Monday),
            Is.EqualTo("x 1 2 1.5 1 2 0:5 \"(base 'Rock')\" \"a b\" \"Monday\""));
        Assert.That(MpdCommand.Quote("a\\b\"c"), Is.EqualTo("\"a\\\\b\\\"c\""));
        Assert.Throws<ArgumentException>(() => MpdCommand.Quote("a\nb"));
        Assert.Throws<ArgumentException>(() => MpdCommand.Quote("a\rb"));
        Assert.Throws<ArgumentException>(() => MpdCommand.Quote("a\0b"));
        Assert.Throws<ArgumentException>(() => MpdCommand.Format("x", new object?[] { null }));
        Assert.Throws<ArgumentException>(() => MpdCommand.Format("x", double.NaN));
        Assert.Throws<ArgumentException>(() => MpdCommand.Format(""));
        Assert.Throws<ArgumentException>(() => MpdCommand.Format("play\nstop"));
        Assert.Throws<ArgumentException>(() => MpdCommand.Format("play now"));
        Assert.Throws<ArgumentException>(() => MpdCommand.ContainsFilter("", "a"));
        Assert.Throws<ArgumentException>(() => MpdCommand.ContainsFilter("Artist) AND (file", "a"));
        Assert.That(MpdCommand.ContainsFilter("Artist", "a'b"), Is.EqualTo("(Artist contains 'a\\'b')"));
        Assert.That(MpdFilter.Equals("Artist", "foo'bar\"\\").ToString(), Is.EqualTo("(Artist == 'foo\\'bar\\\"\\\\')"));

        MpdFilter complex = MpdFilter.And(
            MpdFilter.Equals("Artist", "AC/DC"),
            MpdFilter.NotEquals("Genre", "Pop"),
            MpdFilter.StartsWith("Title", "Back"),
            MpdFilter.Regex("Album", "^19[78]"),
            MpdFilter.NotRegex("Comment", "demo"),
            MpdFilter.File("rock/back.flac").Negate(),
            MpdFilter.ModifiedSince(new DateTimeOffset(2025, 1, 2, 3, 4, 5, TimeSpan.Zero)));
        Assert.That(complex.ToString(), Does.Contain("(Artist == 'AC/DC')").And.Contain("(modified-since '2025-01-02T03:04:05Z')"));
        Assert.That(MpdFilter.Raw("(Genre == 'Jazz')"), Is.EqualTo(MpdFilter.Equals("Genre", "Jazz")));
        Assert.Throws<ArgumentException>(() => MpdFilter.Raw("   "));
        Assert.Throws<ArgumentException>(() => MpdFilter.Raw("(Genre == 'Jazz')\nping"));
        Assert.Throws<ArgumentException>(() => MpdFilter.And());

        Assert.That(new MpdRange(3).ToString(), Is.EqualTo("3:"));
        Assert.That(MpdRange.FromCount(2, 4).ToString(), Is.EqualTo("2:6"));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MpdRange(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MpdRange(5, 3));
    }

    [Test]
    public void Exception_ParsesAckLines()
    {
        MpdProtocolException error = MpdProtocolException.Parse("ACK [50@2] {play} song doesn't exist: \"10240\"\r\n");
        Assert.That((error.Code, error.ListIndex, error.Command, error.Message), Is.EqualTo((50, 2, "play", "song doesn't exist: \"10240\"")));
        Assert.That(MpdProtocolException.Parse("ACK [4@0] {} you don't have permission").Command, Is.Empty);
        Assert.That(MpdProtocolException.Parse("ACK [5@0] no command").Message, Is.EqualTo("no command"));
        Assert.That(MpdProtocolException.Parse("ACK [x@y] {a} b").Message, Is.EqualTo("[x@y] {a} b"));
        Assert.That(MpdProtocolException.Parse("garbage").Message, Is.EqualTo("garbage"));
        Assert.Throws<ArgumentNullException>(() => MpdProtocolException.Parse(null!));
        Assert.That(new MpdProtocolException().Message, Is.Not.Empty);
        Assert.That(new MpdProtocolException("m", new InvalidOperationException()).InnerException, Is.Not.Null);
    }

    [Test]
    public void Models_DescribeThemselves()
    {
        Assert.That(new MpdEntry(MpdEntryKind.Song, "a/b/c.mp3").Name, Is.EqualTo("c.mp3"));
        Assert.That(new MpdEntry(MpdEntryKind.Directory, "top").Name, Is.EqualTo("top"));
        MpdSong plain = new("dir\\file.ogg", new Dictionary<string, IReadOnlyList<string>>());
        Assert.That(plain.DisplayTitle, Is.EqualTo("file.ogg"));
        Assert.That(plain.Tag("x"), Is.Null);
        Assert.That(MpdResponse.Empty.First("x"), Is.Null);
    }

    [Test]
    public void Parser_RejectsNullAndToleratesGarbage()
    {
        Assert.That(MpdParser.ParseStats([new("db_update", long.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture))]).DatabaseUpdate,
            Is.Null);
        Assert.Throws<ArgumentNullException>(() => MpdParser.ParseStatus(null!));
        Assert.Throws<ArgumentNullException>(() => MpdParser.ParseStats(null!));
        Assert.Throws<ArgumentNullException>(() => MpdParser.ParseSongs(null!));
        Assert.Throws<ArgumentNullException>(() => MpdParser.ParseEntries(null!));
        Assert.Throws<ArgumentNullException>(() => MpdParser.ParsePlaylists(null!));
        Assert.Throws<ArgumentNullException>(() => MpdParser.ParseOutputs(null!));
        Assert.Throws<ArgumentNullException>(() => MpdParser.ParseCount(null!));
        Assert.Throws<ArgumentNullException>(() => MpdParser.ParseGroupedCounts(null!));
        Assert.Throws<ArgumentNullException>(() => MpdParser.ParseDecoders(null!));
        Assert.Throws<ArgumentNullException>(() => MpdParser.ParseSongStickers(null!));
        Assert.Throws<ArgumentNullException>(() => MpdParser.ParseReplayGainMode(null!));
        MpdStatus status = MpdParser.ParseStatus([new("volume", "abc"), new("elapsed", "-3"), new("song", "x")]);
        Assert.That((status.Volume, status.Elapsed, status.Song), Is.EqualTo(((int?)null, (TimeSpan?)null, (int?)null)));
        Assert.That(MpdParser.ParseStats([]).Songs, Is.Zero);
        Assert.That(MpdParser.ParseSongs([new("Title", "orphan")]), Is.Empty);
        Assert.That(MpdParser.TryParseStickerPair("=bad", out _), Is.False);
    }
}
