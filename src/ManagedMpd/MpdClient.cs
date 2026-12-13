using System.Globalization;

namespace ManagedMpd;

/// <summary>
/// Provides strongly typed asynchronous commands for controlling and querying a Music Player Daemon (MPD) server
/// over an <see cref="MpdConnection"/>.
/// </summary>
public sealed class MpdClient : IMpdClient
{
    private const int MaximumPictureBytes = 16 << 20;

    private readonly MpdConnection connection;

    /// <summary>Initializes a new instance of the <see cref="MpdClient"/> class wrapping an open <see cref="MpdConnection"/>.</summary>
    /// <param name="connection">The underlying protocol connection owned by this client.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    public MpdClient(MpdConnection connection) =>
        this.connection = connection ?? throw new ArgumentNullException(nameof(connection));

    /// <summary>Connects to <paramref name="endpoint"/>, reads the MPD greeting, authenticates if configured, and returns a ready <see cref="MpdClient"/>.</summary>
    /// <param name="endpoint">The TCP or Unix domain socket endpoint to connect to.</param>
    /// <param name="cancellationToken">A token to cancel connecting or authenticating.</param>
    /// <returns>A connected <see cref="MpdClient"/>.</returns>
    public static async Task<MpdClient> ConnectAsync(MpdEndpoint endpoint, CancellationToken cancellationToken = default) =>
        new(await MpdConnection.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false));

    /// <summary>Gets the underlying <see cref="MpdConnection"/>.</summary>
    public MpdConnection Connection => connection;

    /// <inheritdoc />
    public string ProtocolVersion => connection.ProtocolVersion;

    /// <inheritdoc />
    public Task<MpdResponse> SendCommandAsync(string command, CancellationToken cancellationToken = default) =>
        connection.SendAsync(command, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<MpdResponse>> SendCommandListAsync(
        IReadOnlyList<string> commands,
        CancellationToken cancellationToken = default) =>
        connection.SendCommandListAsync(commands, cancellationToken);

    private Task<MpdResponse> Run(string name, CancellationToken cancellationToken, params object?[] arguments) =>
        connection.SendAsync(MpdCommand.Format(name, arguments), cancellationToken);

    /// <inheritdoc />
    public async Task<MpdStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
        MpdParser.ParseStatus((await Run("status", cancellationToken).ConfigureAwait(false)).Pairs);

    /// <inheritdoc />
    public async Task<MpdStats> GetStatsAsync(CancellationToken cancellationToken = default) =>
        MpdParser.ParseStats((await Run("stats", cancellationToken).ConfigureAwait(false)).Pairs);

    /// <inheritdoc />
    public async Task<MpdSong?> GetCurrentSongAsync(CancellationToken cancellationToken = default) =>
        MpdParser.ParseSongs((await Run("currentsong", cancellationToken).ConfigureAwait(false)).Pairs) is { Count: > 0 } songs
            ? songs[0]
            : null;

    /// <inheritdoc />
    public Task PingAsync(CancellationToken cancellationToken = default) => Run("ping", cancellationToken);

    // Playback & Audio Options

    /// <inheritdoc />
    public Task PlayAsync(int? position = null, CancellationToken cancellationToken = default) =>
        position is { } index ? Run("play", cancellationToken, index) : Run("play", cancellationToken);

    /// <inheritdoc />
    public Task PlayIdAsync(int id, CancellationToken cancellationToken = default) => Run("playid", cancellationToken, id);

    /// <inheritdoc />
    public Task PauseAsync(bool pause, CancellationToken cancellationToken = default) => Run("pause", cancellationToken, pause);

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken = default) => Run("stop", cancellationToken);

    /// <inheritdoc />
    public Task NextAsync(CancellationToken cancellationToken = default) => Run("next", cancellationToken);

    /// <inheritdoc />
    public Task PreviousAsync(CancellationToken cancellationToken = default) => Run("previous", cancellationToken);

    /// <inheritdoc />
    public Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default)
    {
        if (position < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(position), "Absolute seek position cannot be negative.");
        return Run("seekcur", cancellationToken, position);
    }

    /// <inheritdoc />
    public Task SeekRelativeAsync(TimeSpan offset, CancellationToken cancellationToken = default)
    {
        double seconds = offset.TotalSeconds;
        string token = seconds >= 0
            ? "+" + seconds.ToString("0.###", CultureInfo.InvariantCulture)
            : seconds.ToString("0.###", CultureInfo.InvariantCulture);
        return Run("seekcur", cancellationToken, token);
    }

    /// <inheritdoc />
    public Task SeekSongAsync(int songPosition, TimeSpan position, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(songPosition);
        if (position < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(position), "Seek position cannot be negative.");
        return Run("seek", cancellationToken, songPosition, position);
    }

    /// <inheritdoc />
    public Task SeekSongIdAsync(int songId, TimeSpan position, CancellationToken cancellationToken = default)
    {
        if (position < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(position), "Seek position cannot be negative.");
        return Run("seekid", cancellationToken, songId, position);
    }

    /// <inheritdoc />
    public Task SetVolumeAsync(int volume, CancellationToken cancellationToken = default) =>
        Run("setvol", cancellationToken, Math.Clamp(volume, 0, 100));

    /// <inheritdoc />
    public Task ChangeVolumeAsync(int delta, CancellationToken cancellationToken = default) =>
        Run("volume", cancellationToken, Math.Clamp(delta, -100, 100));

    /// <inheritdoc />
    public Task SetRepeatAsync(bool enabled, CancellationToken cancellationToken = default) =>
        Run("repeat", cancellationToken, enabled);

    /// <inheritdoc />
    public Task SetRandomAsync(bool enabled, CancellationToken cancellationToken = default) =>
        Run("random", cancellationToken, enabled);

    /// <inheritdoc />
    public Task SetConsumeAsync(bool enabled, CancellationToken cancellationToken = default) =>
        Run("consume", cancellationToken, enabled);

    /// <inheritdoc />
    public Task SetConsumeAsync(MpdConsumeMode mode, CancellationToken cancellationToken = default) =>
        connection.SendAsync(
            $"consume {(mode switch { MpdConsumeMode.On => "1", MpdConsumeMode.OneShot => "oneshot", _ => "0" })}",
            cancellationToken);

    /// <inheritdoc />
    public Task SetSingleAsync(MpdSingleMode mode, CancellationToken cancellationToken = default) =>
        connection.SendAsync(
            $"single {(mode switch { MpdSingleMode.On => "1", MpdSingleMode.OneShot => "oneshot", _ => "0" })}",
            cancellationToken);

    /// <inheritdoc />
    public Task SetCrossfadeAsync(int seconds, CancellationToken cancellationToken = default) =>
        Run("crossfade", cancellationToken, Math.Max(0, seconds));

    /// <inheritdoc />
    public async Task<MpdReplayGainMode> GetReplayGainModeAsync(CancellationToken cancellationToken = default) =>
        MpdParser.ParseReplayGainMode((await Run("replay_gain_status", cancellationToken).ConfigureAwait(false)).Pairs);

    /// <inheritdoc />
    public Task SetReplayGainModeAsync(MpdReplayGainMode mode, CancellationToken cancellationToken = default)
    {
        string value = mode switch
        {
            MpdReplayGainMode.Track => "track",
            MpdReplayGainMode.Album => "album",
            MpdReplayGainMode.Auto => "auto",
            _ => "off",
        };
        return connection.SendAsync($"replay_gain_mode {value}", cancellationToken);
    }

    /// <inheritdoc />
    public Task SetMixRampDbAsync(double decibels, CancellationToken cancellationToken = default) =>
        Run("mixrampdb", cancellationToken, decibels);

    /// <inheritdoc />
    public Task SetMixRampDelayAsync(TimeSpan? delay, CancellationToken cancellationToken = default)
    {
        if (delay is null)
            return connection.SendAsync("mixrampdelay nan", cancellationToken);
        if (delay.Value < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(delay), "MixRamp delay cannot be negative.");
        return Run("mixrampdelay", cancellationToken, delay.Value);
    }

    // Queue

    /// <inheritdoc />
    public async Task<IReadOnlyList<MpdSong>> GetQueueAsync(CancellationToken cancellationToken = default) =>
        MpdParser.ParseSongs((await Run("playlistinfo", cancellationToken).ConfigureAwait(false)).Pairs);

    /// <inheritdoc />
    public async Task<IReadOnlyList<MpdSong>> GetQueueAsync(MpdRange range, CancellationToken cancellationToken = default) =>
        MpdParser.ParseSongs((await Run("playlistinfo", cancellationToken, range).ConfigureAwait(false)).Pairs);

    /// <inheritdoc />
    public Task AddAsync(string uri, CancellationToken cancellationToken = default) => Run("add", cancellationToken, uri);

    /// <inheritdoc />
    public async Task<int> AddIdAsync(string uri, int? position = null, CancellationToken cancellationToken = default)
    {
        MpdResponse response = position is { } index
            ? await Run("addid", cancellationToken, uri, index).ConfigureAwait(false)
            : await Run("addid", cancellationToken, uri).ConfigureAwait(false);
        return int.TryParse(response.First("Id"), NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? id : 0;
    }

    /// <inheritdoc />
    public Task DeleteAsync(int position, CancellationToken cancellationToken = default) =>
        Run("delete", cancellationToken, position);

    /// <inheritdoc />
    public Task DeleteRangeAsync(MpdRange range, CancellationToken cancellationToken = default) =>
        Run("delete", cancellationToken, range);

    /// <inheritdoc />
    public Task DeleteIdAsync(int id, CancellationToken cancellationToken = default) =>
        Run("deleteid", cancellationToken, id);

    /// <inheritdoc />
    public Task ClearAsync(CancellationToken cancellationToken = default) => Run("clear", cancellationToken);

    /// <inheritdoc />
    public Task MoveAsync(int from, int destination, CancellationToken cancellationToken = default) =>
        Run("move", cancellationToken, from, destination);

    /// <inheritdoc />
    public Task MoveRangeAsync(MpdRange range, int destination, CancellationToken cancellationToken = default) =>
        Run("move", cancellationToken, range, destination);

    /// <inheritdoc />
    public Task MoveIdAsync(int id, int destination, CancellationToken cancellationToken = default) =>
        Run("moveid", cancellationToken, id, destination);

    /// <inheritdoc />
    public Task SwapAsync(int firstPosition, int secondPosition, CancellationToken cancellationToken = default) =>
        Run("swap", cancellationToken, firstPosition, secondPosition);

    /// <inheritdoc />
    public Task SwapIdAsync(int firstId, int secondId, CancellationToken cancellationToken = default) =>
        Run("swapid", cancellationToken, firstId, secondId);

    /// <inheritdoc />
    public Task ShuffleAsync(MpdRange? range = null, CancellationToken cancellationToken = default) =>
        range is { } slice ? Run("shuffle", cancellationToken, slice) : Run("shuffle", cancellationToken);

    /// <inheritdoc />
    public Task SetPriorityAsync(int priority, MpdRange range, CancellationToken cancellationToken = default) =>
        Run("prio", cancellationToken, Math.Clamp(priority, 0, 255), range);

    /// <inheritdoc />
    public Task SetPriorityIdAsync(int priority, int id, CancellationToken cancellationToken = default) =>
        Run("prioid", cancellationToken, Math.Clamp(priority, 0, 255), id);

    // Stored playlists

    /// <inheritdoc />
    public async Task<IReadOnlyList<MpdStoredPlaylist>> GetPlaylistsAsync(CancellationToken cancellationToken = default) =>
        MpdParser.ParsePlaylists((await Run("listplaylists", cancellationToken).ConfigureAwait(false)).Pairs);

    /// <inheritdoc />
    public async Task<IReadOnlyList<MpdSong>> GetPlaylistSongsAsync(string name, CancellationToken cancellationToken = default) =>
        MpdParser.ParseSongs((await Run("listplaylistinfo", cancellationToken, name).ConfigureAwait(false)).Pairs);

    /// <inheritdoc />
    public Task LoadPlaylistAsync(string name, MpdRange? range = null, CancellationToken cancellationToken = default) =>
        range is { } slice ? Run("load", cancellationToken, name, slice) : Run("load", cancellationToken, name);

    /// <inheritdoc />
    public Task SavePlaylistAsync(string name, CancellationToken cancellationToken = default) =>
        Run("save", cancellationToken, name);

    /// <inheritdoc />
    public Task DeletePlaylistAsync(string name, CancellationToken cancellationToken = default) =>
        Run("rm", cancellationToken, name);

    /// <inheritdoc />
    public Task RenamePlaylistAsync(string name, string newName, CancellationToken cancellationToken = default) =>
        Run("rename", cancellationToken, name, newName);

    /// <inheritdoc />
    public Task AddToPlaylistAsync(string name, string uri, CancellationToken cancellationToken = default) =>
        Run("playlistadd", cancellationToken, name, uri);

    /// <inheritdoc />
    public Task RemoveFromPlaylistAsync(string name, int position, CancellationToken cancellationToken = default) =>
        Run("playlistdelete", cancellationToken, name, position);

    /// <inheritdoc />
    public Task ClearPlaylistAsync(string name, CancellationToken cancellationToken = default) =>
        Run("playlistclear", cancellationToken, name);

    // Database

    /// <inheritdoc />
    public async Task<IReadOnlyList<MpdEntry>> ListFolderAsync(string path = "", CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        MpdResponse response = await (path.Length == 0 ? Run("lsinfo", cancellationToken) : Run("lsinfo", cancellationToken, path))
            .ConfigureAwait(false);
        return MpdParser.ParseEntries(response.Pairs);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MpdSong>> SearchAsync(
        string text,
        string tag = "any",
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<MpdSong> found = MpdParser.ParseSongs(
            (await Run("search", cancellationToken, MpdFilter.Contains(tag, text)).ConfigureAwait(false)).Pairs);
        if (tag != "any") return found;
        IReadOnlyList<MpdSong> byName = MpdParser.ParseSongs(
            (await Run("search", cancellationToken, MpdFilter.Contains("file", text)).ConfigureAwait(false)).Pairs);
        HashSet<string> seen = [.. found.Select(song => song.Uri)];
        return [.. found, .. byName.Where(song => seen.Add(song.Uri))];
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MpdSong>> SearchAsync(
        MpdFilter filter,
        string? sort = null,
        MpdRange? window = null,
        CancellationToken cancellationToken = default) =>
        QuerySongsAsync("search", filter, sort, window, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<MpdSong>> FindAsync(
        MpdFilter filter,
        string? sort = null,
        MpdRange? window = null,
        CancellationToken cancellationToken = default) =>
        QuerySongsAsync("find", filter, sort, window, cancellationToken);

    private async Task<IReadOnlyList<MpdSong>> QuerySongsAsync(
        string command,
        MpdFilter filter,
        string? sort,
        MpdRange? window,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        List<object?> arguments = [filter];
        if (!string.IsNullOrEmpty(sort))
        {
            arguments.Add("sort");
            arguments.Add(sort);
        }
        if (window is { } slice)
        {
            arguments.Add("window");
            arguments.Add(slice);
        }
        MpdResponse response = await Run(command, cancellationToken, [.. arguments]).ConfigureAwait(false);
        return MpdParser.ParseSongs(response.Pairs);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MpdSong>> ListSongsAsync(string folder = "", CancellationToken cancellationToken = default) =>
        MpdParser.ParseSongs((await Run("find", cancellationToken, MpdFilter.Base(folder)).ConfigureAwait(false)).Pairs);

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListTagAsync(
        string tag,
        MpdFilter? filter = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(tag);
        MpdResponse response = filter is null
            ? await Run("list", cancellationToken, tag).ConfigureAwait(false)
            : await Run("list", cancellationToken, tag, filter).ConfigureAwait(false);
        return [.. response.Pairs.Where(pair => pair.Value.Length > 0).Select(pair => pair.Value)];
    }

    /// <inheritdoc />
    public async Task<MpdCount> CountAsync(MpdFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        MpdResponse response = await Run("count", cancellationToken, filter).ConfigureAwait(false);
        return MpdParser.ParseCount(response.Pairs);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MpdGroupedCount>> CountGroupedAsync(
        MpdFilter filter,
        string groupTag,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentException.ThrowIfNullOrEmpty(groupTag);
        MpdResponse response = await Run("count", cancellationToken, filter, "group", groupTag).ConfigureAwait(false);
        return MpdParser.ParseGroupedCounts(response.Pairs);
    }

    /// <inheritdoc />
    public async Task<int> UpdateDatabaseAsync(string path = "", CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        MpdResponse response = await (path.Length == 0 ? Run("update", cancellationToken) : Run("update", cancellationToken, path))
            .ConfigureAwait(false);
        return int.TryParse(response.First("updating_db"), NumberStyles.None, CultureInfo.InvariantCulture, out int job) ? job : 0;
    }

    /// <inheritdoc />
    public async Task<int> RescanDatabaseAsync(string path = "", CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        MpdResponse response = await (path.Length == 0 ? Run("rescan", cancellationToken) : Run("rescan", cancellationToken, path))
            .ConfigureAwait(false);
        return int.TryParse(response.First("updating_db"), NumberStyles.None, CultureInfo.InvariantCulture, out int job) ? job : 0;
    }

    // Outputs

    /// <inheritdoc />
    public async Task<IReadOnlyList<MpdOutput>> GetOutputsAsync(CancellationToken cancellationToken = default) =>
        MpdParser.ParseOutputs((await Run("outputs", cancellationToken).ConfigureAwait(false)).Pairs);

    /// <inheritdoc />
    public Task SetOutputEnabledAsync(int id, bool enabled, CancellationToken cancellationToken = default) =>
        Run(enabled ? "enableoutput" : "disableoutput", cancellationToken, id);

    /// <inheritdoc />
    public Task ToggleOutputAsync(int id, CancellationToken cancellationToken = default) =>
        Run("toggleoutput", cancellationToken, id);

    // Pictures

    /// <inheritdoc />
    public async Task<MpdPicture?> GetPictureAsync(string uri, CancellationToken cancellationToken = default) =>
        await GetEmbeddedPictureAsync(uri, cancellationToken).ConfigureAwait(false)
        ?? await GetAlbumArtAsync(uri, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public Task<MpdPicture?> GetEmbeddedPictureAsync(string uri, CancellationToken cancellationToken = default) =>
        ReadPictureCommandAsync("readpicture", uri, cancellationToken);

    /// <inheritdoc />
    public Task<MpdPicture?> GetAlbumArtAsync(string uri, CancellationToken cancellationToken = default) =>
        ReadPictureCommandAsync("albumart", uri, cancellationToken);

    private async Task<MpdPicture?> ReadPictureCommandAsync(string command, string uri, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(uri);
        try
        {
            using MemoryStream data = new();
            string? type = null;
            while (true)
            {
                MpdResponse response = await Run(command, cancellationToken, uri, (int)data.Length).ConfigureAwait(false);
                if (response.Binary is not { Length: > 0 } chunk)
                {
                    if (data.Length > 0)
                        throw new MpdProtocolException("MPD returned an incomplete picture.");
                    return null;
                }
                type ??= response.First("type");
                long size = long.TryParse(response.First("size"), NumberStyles.None, CultureInfo.InvariantCulture, out long total)
                    ? total
                    : data.Length + chunk.Length;
                if (size < 0 || size > MaximumPictureBytes || data.Length + chunk.Length > MaximumPictureBytes)
                    return null;
                data.Write(chunk);
                if (data.Length >= size)
                    return new MpdPicture(data.ToArray(), type);
            }
        }
        catch (MpdProtocolException exception) when (exception.Code is MpdProtocolException.NoExist or MpdProtocolException.Unknown)
        {
            return null;
        }
    }

    // Stickers

    /// <inheritdoc />
    public async Task<string?> GetStickerAsync(string uri, string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(uri);
        ArgumentException.ThrowIfNullOrEmpty(name);
        try
        {
            MpdResponse response = await Run("sticker", cancellationToken, "get", "song", uri, name).ConfigureAwait(false);
            return MpdParser.TryParseStickerPair(response.First("sticker"), out KeyValuePair<string, string> pair)
                ? pair.Value
                : null;
        }
        catch (MpdProtocolException exception) when (exception.Code == MpdProtocolException.NoExist)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, string>> GetStickersAsync(string uri, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(uri);
        MpdResponse response = await Run("sticker", cancellationToken, "list", "song", uri).ConfigureAwait(false);
        Dictionary<string, string> stickers = new(StringComparer.Ordinal);
        foreach ((string key, string value) in response.Pairs)
        {
            if (key == "sticker" && MpdParser.TryParseStickerPair(value, out KeyValuePair<string, string> parsed))
                stickers[parsed.Key] = parsed.Value;
        }
        return stickers;
    }

    /// <inheritdoc />
    public Task SetStickerAsync(string uri, string name, string value, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(uri);
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(value);
        return Run("sticker", cancellationToken, "set", "song", uri, name, value);
    }

    /// <inheritdoc />
    public Task DeleteStickerAsync(string uri, string? name = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(uri);
        return string.IsNullOrEmpty(name)
            ? Run("sticker", cancellationToken, "delete", "song", uri)
            : Run("sticker", cancellationToken, "delete", "song", uri, name);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MpdSongSticker>> FindStickersAsync(
        string folder,
        string name,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentException.ThrowIfNullOrEmpty(name);
        MpdResponse response = await Run("sticker", cancellationToken, "find", "song", folder, name).ConfigureAwait(false);
        return MpdParser.ParseSongStickers(response.Pairs);
    }

    // Partitions

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetPartitionsAsync(CancellationToken cancellationToken = default) =>
        ValuesOfKey((await Run("listpartitions", cancellationToken).ConfigureAwait(false)).Pairs, "partition");

    /// <inheritdoc />
    public Task SwitchPartitionAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return Run("partition", cancellationToken, name);
    }

    /// <inheritdoc />
    public Task NewPartitionAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return Run("newpartition", cancellationToken, name);
    }

    /// <inheritdoc />
    public Task DeletePartitionAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return Run("delpartition", cancellationToken, name);
    }

    /// <inheritdoc />
    public Task MoveOutputAsync(string outputName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(outputName);
        return Run("moveoutput", cancellationToken, outputName);
    }

    // Reflection & Capabilities

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetCommandsAsync(CancellationToken cancellationToken = default) =>
        ValuesOfKey((await Run("commands", cancellationToken).ConfigureAwait(false)).Pairs, "command");

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetNotCommandsAsync(CancellationToken cancellationToken = default) =>
        ValuesOfKey((await Run("notcommands", cancellationToken).ConfigureAwait(false)).Pairs, "command");

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetTagTypesAsync(CancellationToken cancellationToken = default) =>
        ValuesOfKey((await Run("tagtypes", cancellationToken).ConfigureAwait(false)).Pairs, "tagtype");

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetUrlHandlersAsync(CancellationToken cancellationToken = default) =>
        ValuesOfKey((await Run("urlhandlers", cancellationToken).ConfigureAwait(false)).Pairs, "handler");

    /// <inheritdoc />
    public async Task<IReadOnlyList<MpdDecoderPlugin>> GetDecodersAsync(CancellationToken cancellationToken = default) =>
        MpdParser.ParseDecoders((await Run("decoders", cancellationToken).ConfigureAwait(false)).Pairs);

    private static IReadOnlyList<string> ValuesOfKey(IReadOnlyList<KeyValuePair<string, string>> pairs, string key) =>
        [.. pairs.Where(pair => pair.Key == key && pair.Value.Length > 0).Select(pair => pair.Value)];

    /// <summary>Asynchronously disposes the underlying <see cref="MpdConnection"/>.</summary>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous disposal.</returns>
    public ValueTask DisposeAsync() => connection.DisposeAsync();
}
