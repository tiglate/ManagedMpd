# MPD client guide

All protocol APIs live in `ManagedMpd`. Commands, filters, and ranges follow the [MPD protocol reference](https://mpd.readthedocs.io/en/latest/protocol.html). Feature availability depends on the connected server; `ProtocolVersion` is the announced protocol version, while `GetCommandsAsync()` reports commands permitted for the authenticated client.

## Connect and authenticate

```csharp
using ManagedMpd;

using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
await using var client = await MpdClient.ConnectAsync(
    new MpdEndpoint("music.example.net", 6600, "your-password"), deadline.Token);
Console.WriteLine(client.ProtocolVersion);
```

TCP endpoints accept hostnames, IPv4, and IPv6 addresses (including bracketed IPv6). Unix sockets use an absolute path such as `new MpdEndpoint("/run/mpd/socket")` or a home-relative path such as `"~/.mpd/socket"`. Use `new MpdEndpoint("@mpd")` for a Linux abstract socket. Unix sockets require OS support; abstract sockets are Linux-specific. Windows drive-qualified socket paths are recognized too.

`MpdEndpoint.Resolve()` checks `MPD_HOST` and `MPD_PORT`, an optional local configuration, the runtime socket, then localhost. `MPD_HOST` can include `password@host`, `password@/socket/path`, `password@@abstract`, and `[::1]:6600`. Explicit `MPD_PORT` overrides an embedded port. `MpdConnector` combines endpoint discovery with optional persisted `MpdConnectionSettings`; keep passwords outside the settings file.

The protocol transport is plain TCP or a local socket. For remote networks that require encryption, connect through a trusted tunnel. Pass a cancellation token to bound connection establishment, greeting, and authentication.

## Playback, queue, and stored playlists

```csharp
await client.AddAsync("Albums/Example");
int id = await client.AddIdAsync("Albums/Example/song.flac");
await client.PlayIdAsync(id);
await client.PauseAsync(true);
await client.SeekAsync(TimeSpan.FromSeconds(12.25));
await client.SeekRelativeAsync(TimeSpan.FromSeconds(-0.5));
await client.SeekSongIdAsync(id, TimeSpan.FromSeconds(2.5));
await client.SetRepeatAsync(true);
await client.SetReplayGainModeAsync(MpdReplayGainMode.Album);
await client.SetVolumeAsync(65);

IReadOnlyList<MpdSong> page = await client.GetQueueAsync(new MpdRange(0, 20));
await client.SwapAsync(0, 1);
await client.ShuffleAsync(new MpdRange(0, 20));
await client.SetPriorityIdAsync(10, id);
await client.SavePlaylistAsync("Favorites");
await client.ClearAsync();
await client.LoadPlaylistAsync("Favorites");
```

Song positions are zero-based and can change as the queue changes. IDs identify queued songs until removed. `MpdRange` excludes its end; `new MpdRange(5)` means from position five through the end. Queue deletion, moves, and stored playlist operations have separate APIs. URIs and library paths are relative to the server's music directory, rather than the client filesystem.

`SetMixRampDbAsync` and `SetMixRampDelayAsync` configure overlap; a null delay disables MixRamp overlap. `GetOutputsAsync`, `SetOutputEnabledAsync`, and `ToggleOutputAsync` control daemon audio outputs.

## Browse and search the library

```csharp
IReadOnlyList<MpdEntry> entries = await client.ListFolderAsync();
MpdFilter filter = MpdFilter.And(
    MpdFilter.Equals("Genre", "Jazz"),
    MpdFilter.Base("Albums"));
IReadOnlyList<MpdSong> songs = await client.FindAsync(
    filter, sort: "Artist", window: new MpdRange(0, 50));
MpdCount count = await client.CountAsync(filter);
IReadOnlyList<string> artists = await client.ListTagAsync("Artist", filter);
```

`FindAsync` matches case sensitively; `SearchAsync(MpdFilter, ...)` uses MPD's case-insensitive search behavior. The convenience `SearchAsync(string)` searches tags and song URIs and removes duplicate URIs. `MpdFilter` escapes both the filter expression and its enclosing command argument. Raw expressions remain available through `MpdFilter.Raw`; the caller supplies valid filter syntax. Regex filters use the server's Perl-compatible regular expressions.

`ListSongsAsync` recursively lists songs. `UpdateDatabaseAsync` and `RescanDatabaseAsync` return update job IDs; wait until `GetStatusAsync().IsUpdatingDatabase` is false before using freshly indexed files. Capability methods expose tag types, URL handlers, decoders, allowed and forbidden commands. Sticker methods store song metadata; partition methods select or manage independent playback partitions.

## Read album art

```csharp
MpdPicture? picture = await client.GetPictureAsync("Albums/Example/song.flac");
if (picture is not null)
    await File.WriteAllBytesAsync("cover.bin", picture.Data);
```

`GetPictureAsync` first tries embedded `readpicture`, then directory `albumart` when art is missing or the command is unsupported. `GetEmbeddedPictureAsync` and `GetAlbumArtAsync` select one source. Binary chunks are assembled by offset, including the protocol's trailing newline framing. The MIME type may be absent. Pictures are limited to 16 MiB and individual chunks to 16 MiB; absent, unsupported, or oversized art returns null.

## Synchronize through idle

```csharp
var endpoint = new MpdEndpoint("localhost");
await using var client = await MpdClient.ConnectAsync(endpoint);
await using var watcher = new MpdIdleWatcher(endpoint, ["player", "playlist", "mixer"]);
using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
watcher.ConnectionError += (_, error) => Console.Error.WriteLine(error.Message);
watcher.Reconnected += (_, _) => Console.WriteLine("Reload the complete server snapshot.");
await watcher.WatchAsync(async changed =>
{
    MpdStatus status = await client.GetStatusAsync();
    Console.WriteLine($"{string.Join(", ", changed)}: {status.State}");
}, stop.Token);
```

Read the initial snapshot after starting a watcher, and reload it after reconnection. Notifications identify subsystems to refresh; they are not a history of individual changes. Callbacks run sequentially and should finish promptly. Use a separate client for refresh commands. The watcher retries transport failures with exponential backoff (250 ms to 10 seconds by default), while authentication and permission failures propagate. Callback failures propagate unless classified as transient I/O errors.

For event-based applications, subscribe to `SubsystemsChanged`, call `Start()`, and await `StopAsync()`. `DisposeAsync()` cancels and awaits active watch loops. Avoid awaiting watcher disposal from inside its own callback; return from the callback and dispose from the owning scope.

`MpdConnection.IdleAsync` supports a reusable dedicated connection. Cancellation sends `noidle`, drains the idle response, and returns an empty or concurrently changed subsystem list. If the server fails to acknowledge within `NoIdleTimeout` (five seconds), the transport closes.

## Errors, batches, and lifetime

```csharp
try
{
    IReadOnlyList<MpdResponse> results = await client.SendCommandListAsync([
        MpdCommand.Format("add", "Albums/Example/song.flac"),
        "status",
    ]);
    MpdStatus status = MpdParser.ParseStatus(results[1].Pairs);
}
catch (MpdProtocolException error)
{
    Console.Error.WriteLine($"{error.Code} at {error.ListIndex} ({error.Command}): {error.Message}");
}
```

Command lists preserve response boundaries with `list_OK`. An error stops the list and reports its zero-based command index; earlier effects remain applied. `idle`, `noidle`, and nested command-list markers are rejected in a batch. For commands without a typed wrapper, use `SendCommandAsync(MpdCommand.Format(...))`.

Each connection serializes commands. Cancellation while waiting for the command gate does not disturb an in-flight command. Cancellation during command I/O, invalid framing, or unexpected EOF faults and closes the connection, preventing unread bytes from corrupting subsequent responses. A normal ACK consumes the complete response and keeps the connection usable. Check `Connection.IsConnected` after a transport failure and create a new client; regular clients do not reconnect automatically.

`await using` disposes the owned connection. Constructing `MpdClient` with a connection transfers disposal responsibility to that client. Disposing a connection interrupts outstanding transport reads. Use cancellation tokens to bound ordinary operations; there is no implicit command timeout.
