# ManagedMpd

**Control Music Player Daemon and edit mpd.conf from .NET.**

![.NET 10](https://img.shields.io/badge/.NET-10-512bd4?logo=dotnet) ![TCP and Unix sockets](https://img.shields.io/badge/transport-TCP%20%7C%20Unix%20sockets-0891b2) [![MIT license](https://img.shields.io/badge/license-MIT-0891b2)](LICENSE)

[Quick start](#quick-start) · [Client guide](docs/client.md) · [Configuration guide](docs/configuration.md) · [Build and test](#build-and-test) · [Publishing](docs/publishing.md)

ManagedMpd is a standalone, fully managed .NET 10 library extracted from the Aibell music player. It has no managed runtime package dependencies. Connect to an existing MPD server from Linux, macOS, or Windows; the client does not require a local MPD installation. Configuration discovery and service control operate on the local machine.

| Choose | When you need |
| --- | --- |
| `MpdClient` / `IMpdClient` | Playback, queue ranges, stored playlists, library filters, album art, outputs, stickers, partitions, and capability discovery |
| `MpdConnection` | Serialized commands, structured ACK errors, binary framing, and command lists |
| `MpdIdleWatcher` | Real-time subsystem notifications with reconnect backoff and asynchronous shutdown |
| `MpdConfigDocument` / `MpdConfigEditor` | Lossless mpd.conf parsing, validation, structured editing, and atomic saves with backups |
| `MpdSettingCatalog` / `MpdVersionInfo` | Known settings, plugin fields, and capabilities of an installed MPD binary |
| `MpdServiceController` | Explicit checks and restarts of the Linux systemd user service |

## Quick start

Build with the [.NET 10 SDK](https://dotnet.microsoft.com/download). Install the package in a .NET 10 console application:

```bash
dotnet package add ManagedMpd
```

For a local checkout, add a project reference instead:

```xml
<ItemGroup>
  <ProjectReference Include="../ManagedMpd/src/ManagedMpd/ManagedMpd.csproj" />
</ItemGroup>
```

This app inspects the server and queue, then starts playback if the queue has songs:

```csharp
using ManagedMpd;

await using var client = await MpdClient.ConnectAsync(new MpdEndpoint("localhost", 6600));
MpdStatus status = await client.GetStatusAsync();
Console.WriteLine($"{status.State}, volume {status.Volume}");

IReadOnlyList<MpdSong> queue = await client.GetQueueAsync();
foreach (MpdSong song in queue)
    Console.WriteLine($"{song.Position}: {song.Title ?? song.Uri}");

if (queue.Count > 0)
{
    await client.PlayAsync();
    await client.SeekAsync(TimeSpan.FromSeconds(0.5));
}
```

Arguments are quoted and escaped automatically. Calls on one connection are serialized. A cancelled command that may have left unread bytes closes its connection; reconnect before sending another command. MPD features depend on the server version, plugins, and client permissions. See the [client guide](docs/client.md) for connection options and error handling.

## Watch real-time changes

Use a dedicated idle connection and fetch fresh state through the regular client when notified:

```csharp
using ManagedMpd;

var endpoint = new MpdEndpoint("localhost");
await using var client = await MpdClient.ConnectAsync(endpoint);
await using var watcher = new MpdIdleWatcher(endpoint, ["player", "playlist", "mixer"]);
using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
await watcher.WatchAsync(async changed =>
{
    MpdStatus status = await client.GetStatusAsync();
    Console.WriteLine($"{string.Join(", ", changed)}: {status.State}");
}, stop.Token);
```

`Start()` and the `SubsystemsChanged` event are available for background watching. Handle `ConnectionError` to report reconnect attempts and `Reconnected` to reload a complete snapshot.

## Edit mpd.conf

This example updates a local file while preserving unrelated settings and comments. Saving creates a timestamped backup when the destination already exists.

```csharp
using ManagedMpd.Config;

string path = MpdConfigFile.FindExisting() ?? MpdConfigFile.DefaultNewPath();
MpdConfigDocument document = File.Exists(path)
    ? MpdConfigFile.Load(path)
    : MpdConfigDocument.CreateEmpty();
document.Set("port", "6600");

IReadOnlyList<MpdConfigDiagnostic> problems = document.Validate();
foreach (MpdConfigDiagnostic problem in problems)
    Console.WriteLine($"{problem.Line}: {problem.Message}");

if (!problems.Any(p => p.Severity == MpdConfigSeverity.Error))
    Console.WriteLine($"Backup: {MpdConfigFile.Save(document, path) ?? "(new file)"}");
```

Saving does not restart MPD. See the [configuration guide](docs/configuration.md) for editor wrappers, plugin validation, permissions, and service control.

## Build and test

```bash
./make.sh build
./make.sh test --filter 'TestCategory!=Daemon'
./make.sh test
./make.sh format --verify-no-changes
dotnet restore ManagedMpd.slnx --locked-mode
make pack CONFIGURATION=Release
```

The same actions are available in `make.ps1` and `Makefile`. Builds default to Debug. The NUnit suite runs fixtures in parallel. Unit tests use a scripted loopback server and temporary files. `Daemon` tests start isolated `mpd --no-daemon` instances with a null audio output and skip automatically only when the executable is absent from `PATH`; no physical audio device is needed.

Collect library line and branch coverage:

```bash
./make.sh test --collect 'XPlat Code Coverage' --results-directory TestResults/coverage
```

Open the generated `coverage.cobertura.xml` under `TestResults/coverage/`. Both projects commit their NuGet lock files. The library package contains the XML API documentation, README, and MIT license. See [publishing](docs/publishing.md) for the GitHub Release and NuGet Trusted Publishing setup.

## License

ManagedMpd is [MIT licensed](LICENSE).
