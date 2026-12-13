# Repository Guidelines

## Project Structure

`ManagedMpd.slnx` opens the library in `src/ManagedMpd/` and its NUnit suite in `tests/ManagedMpd.Tests/`. Protocol client types (`MpdClient`, `MpdConnection`, `MpdIdleWatcher`, `MpdCommand`, `MpdFilter`, `MpdParser`, and protocol models) live in the root `ManagedMpd` namespace under `src/ManagedMpd/`. Lossless `mpd.conf` parsing, validation, editing, option catalogs, binary capability discovery, and service control live in `ManagedMpd.Config` under `src/ManagedMpd/Config/`.

## Build and Development

Use the .NET 10 SDK from the repository root.

- `make build` builds the library and test projects.
- `make test` runs the full suite, including live `mpd --no-daemon` integration tests when `mpd` is installed in `PATH`. To run only daemon-independent unit tests, use `./make.sh test --filter 'TestCategory!=Daemon'`.
- `./make.sh format --verify-no-changes` checks C# whitespace without editing files.
- `make pack CONFIGURATION=Release` creates a local NuGet package. `make clean` clears build outputs.

The same actions are available through `./make.ps1` in PowerShell. For runnable client and configuration examples, see [README.md](README.md).

## Coding Style

Use four spaces for indentation, file-scoped namespaces, PascalCase for public types and members, and camelCase for locals and private fields. Add XML documentation comments to all public APIs. The library build treats missing or malformed public XML documentation as an error. Keep `MpdConnection` serialized per socket and ensure cancelled commands never leave unread framing bytes on an open stream.

## Testing

Name fixtures after the component they cover, such as `MpdClientTests` or `MpdConfigDocumentTests`, and name test methods for the behavior they verify. Keep unit tests fast, deterministic, cross-platform, and independent of an installed `mpd` binary by scripting protocol exchanges with `FakeMpdServer`. Put tests that spawn a real `mpd` process in the NUnit `Daemon` category; those tests launch an isolated `mpd --no-daemon` instance on a temporary loopback port and skip automatically only when `mpd` is absent from `PATH`.

## Commits and Pull Requests

Use short, descriptive commit subjects in the imperative mood, such as “Extract standalone ManagedMpd library from Aibell”. Run pre-commit secret scanning before committing. In pull requests, explain the behavior change, link the relevant issue when available, and report which tests ran, including whether the live `Daemon` tests ran.
