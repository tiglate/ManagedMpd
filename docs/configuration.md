# Configuration guide

The `ManagedMpd.Config` namespace provides local mpd.conf discovery, a lossless syntax tree, setting and plugin catalogs, editor wrappers, atomic saving, binary capability discovery, and Linux user-service control. Refer to the [MPD user manual](https://mpd.readthedocs.io/en/latest/user.html) for daemon configuration semantics.

## Find and parse a file

```csharp
using ManagedMpd.Config;

string path = MpdConfigFile.FindExisting() ?? MpdConfigFile.DefaultNewPath();
MpdConfigDocument document = File.Exists(path)
    ? MpdConfigFile.Load(path)
    : MpdConfigDocument.CreateEmpty();
foreach (MpdConfigDiagnostic problem in document.Diagnostics)
    Console.WriteLine($"Line {problem.Line}: {problem.Message}");
```

Discovery checks the XDG configuration location, legacy home paths, then the platform fallback (`/etc/mpd.conf` on Unix, local application data on Windows). Pass an explicit path when the daemon was started with a custom configuration file. These are candidate locations; discovery does not inspect the running daemon's command line.

`Parse(string)` preserves comments, blank lines, unknown directives, escaped strings, mixed line endings, a UTF-8 BOM, and missing final newlines. An unedited document serializes identically. Malformed lines remain in the tree and produce diagnostics, including unclosed strings and blocks. Include directives are retained in place; included files are not loaded or edited automatically.

## Edit and validate

```csharp
document.Set("port", "6600");
document.SetAll("bind_to_address", ["127.0.0.1", "::1"]);
MpdConfigBlock output = document.AddBlock("audio_output");
output.Set("type", "null");
output.Set("name", "Silent output");

IReadOnlyList<MpdConfigDiagnostic> problems = document.Validate();
foreach (MpdConfigDiagnostic problem in problems)
    Console.WriteLine($"{problem.Severity}: {problem.Subject}: {problem.Message}");
if (!problems.Any(p => p.Severity == MpdConfigSeverity.Error))
    MpdConfigFile.Save(document, path);
```

Setting values are quoted automatically and reject line breaks and NUL. Existing setting alignment and trailing comments are retained when replacing values. `GetAll` and `SetAll` manage repeatable directives; `BlocksNamed` finds block instances. Unknown settings remain available for newer MPD releases. Validation checks known options and structural errors; it cannot prove that paths exist on the daemon host or that included files are valid.

`MpdSettingCatalog.Settings`, `FindSetting`, and `FindBlock` describe known directives, value kinds, defaults, bounds, and plugin fields. Catalog defaults are metadata; they are not inserted into documents automatically.

## Use the editor wrappers

```csharp
var editor = new MpdConfigEditor();
if (File.Exists(path)) editor.Load(path);
else editor.StartNew(path);

editor.SetText(editor.Text); // Raw text editing is also supported.
editor.SetLines("bind_to_address", ["127.0.0.1"]);
foreach (MpdFieldEditor field in editor.Fields(MpdSettingGroup.Network))
    Console.WriteLine(field.Name);

if (editor.IsDirty && editor.CanSave)
    Console.WriteLine(editor.Save() ?? "Created a new configuration.");
```

`MpdFieldEditor` and `MpdBlockEditor` wrap the syntax tree with validation and change events. `IsDirty` compares serialized contents against the last load/save baseline. `Problems` combines syntax and schema diagnostics; `CanSave` rejects errors. `IsReadOnly` reports the write probe at load time, while an actual save can still fail if permissions change. The wrappers use ordinary .NET events and have no UI framework dependency.

## Save atomically

`MpdConfigFile.CanWrite(path)` probes the existing file and its nearest existing parent directory. The probe creates and removes a uniquely named temporary file; it cannot guarantee that a subsequent save succeeds.

`Save` writes a temporary sibling, flushes it to disk, and replaces the target through a same-directory move. Existing files get timestamped backups (`mpd.conf.bak-yyyyMMdd-HHmmss`, with numeric collision suffixes), and Unix permission bits are preserved. New files and temporary files start with user-only read/write access on Unix. A UTF-8 BOM is preserved when present. Backups may contain passwords; manage their retention along with the configuration.

The low-level save rejects unclosed blocks but otherwise leaves validation to the caller. Use `document.Validate()` or the editor's `CanSave` before saving. Atomic replacement does not preserve file ownership, extended attributes, or Windows ACLs as an explicit API guarantee; saving a symlink path replaces that directory entry. Concurrent editors need application-level coordination to avoid overwriting one another's changes. Exceptions from filesystem operations propagate.

## Discover plugins and control the service

```csharp
MpdVersionInfo? version = await MpdVersionInfo.DiscoverAsync();
if (version is not null)
    Console.WriteLine($"MPD {version.Version}: ALSA = {version.Supports("audio_output", "alsa")}");

var service = new MpdServiceController();
if (await service.IsUserServiceAvailableAsync())
{
    // Invoke explicitly after a user-requested save and restart.
    string error = await service.RestartAsync();
    if (error.Length > 0) Console.Error.WriteLine(error);
}
```

`DiscoverAsync` executes `mpd --version` with a five-second default timeout. Supply a binary path or timeout when needed. Missing programs and discovery timeouts return null; caller cancellation propagates. `Parse` can inspect previously captured version output without starting a process. `Supports` returns true for unlisted plugin categories, because omission is not evidence that the plugin is unavailable.

`MpdServiceController` invokes only `systemctl --user` on Linux and has a 15-second default timeout. Availability returns false when systemd is unavailable. Restart returns an empty string on success or a diagnostic on failure or timeout. Caller cancellation terminates the spawned command and propagates. Other platforms receive an unsupported diagnostic. It does not control system-wide services, elevate privileges, or restart MPD merely because a file was saved.
