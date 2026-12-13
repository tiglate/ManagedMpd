using System.Globalization;

namespace ManagedMpd;

/// <summary>Represents the transport playback state of an MPD server.</summary>
public enum MpdState
{
    /// <summary>Playback is stopped.</summary>
    Stopped,

    /// <summary>A song is actively playing.</summary>
    Playing,

    /// <summary>Playback is paused.</summary>
    Paused,
}

/// <summary>Represents MPD's single-track playback mode.</summary>
public enum MpdSingleMode
{
    /// <summary>Single mode is disabled; playback continues through the queue.</summary>
    Off,

    /// <summary>Playback stops after the current song (or repeats it when repeat is enabled).</summary>
    On,

    /// <summary>Playback stops after the current song and automatically resets single mode to <see cref="Off"/>.</summary>
    OneShot,
}

/// <summary>Represents MPD's queue consume mode.</summary>
public enum MpdConsumeMode
{
    /// <summary>Played songs remain in the queue.</summary>
    Off,

    /// <summary>Played songs are automatically removed from the queue.</summary>
    On,

    /// <summary>The current song is removed after finishing, then consume mode resets to <see cref="Off"/> (MPD 0.24+).</summary>
    OneShot,
}

/// <summary>Represents MPD's ReplayGain processing mode.</summary>
public enum MpdReplayGainMode
{
    /// <summary>ReplayGain adjustment is disabled.</summary>
    Off,

    /// <summary>Per-track ReplayGain tags are applied.</summary>
    Track,

    /// <summary>Per-album ReplayGain tags are applied.</summary>
    Album,

    /// <summary>Track gain is used when random playback is active, and album gain otherwise.</summary>
    Auto,
}

/// <summary>Represents a half-open 0-based index range <c>[Start, End)</c> used in MPD queue and database window commands.</summary>
/// <remarks>
/// MPD ranges are 0-based and exclude <see cref="End"/>. Omitting <see cref="End"/> addresses all items from <see cref="Start"/>
/// to the end of the collection (<c>START:</c>).
/// </remarks>
public readonly record struct MpdRange
{
    /// <summary>Initializes a new <see cref="MpdRange"/> starting at <paramref name="start"/> and optionally ending before <paramref name="end"/>.</summary>
    /// <param name="start">The 0-based inclusive start index.</param>
    /// <param name="end">The 0-based exclusive end index, or <see langword="null"/> for an open-ended range (<c>START:</c>).</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="start"/> is negative, or <paramref name="end"/> is less than <paramref name="start"/>.</exception>
    public MpdRange(int start, int? end = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        if (end is { } stop && stop < start)
            throw new ArgumentOutOfRangeException(nameof(end), "The range end index cannot be less than the start index.");
        Start = start;
        End = end;
    }

    /// <summary>Gets the 0-based inclusive start index.</summary>
    public int Start { get; }

    /// <summary>Gets the 0-based exclusive end index, or <see langword="null"/> for an open-ended range.</summary>
    public int? End { get; }

    /// <summary>Creates a range starting at <paramref name="start"/> with <paramref name="count"/> items.</summary>
    /// <param name="start">The 0-based inclusive start index.</param>
    /// <param name="count">The non-negative number of items in the slice.</param>
    /// <returns>An <see cref="MpdRange"/> covering <c>[start, start + count)</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="start"/> or <paramref name="count"/> is negative.</exception>
    public static MpdRange FromCount(int start, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return new MpdRange(start, checked(start + count));
    }

    /// <summary>Formats the range in MPD wire syntax (<c>START:END</c> or <c>START:</c>).</summary>
    /// <returns>The MPD range token.</returns>
    public override string ToString() =>
        End is { } end
            ? string.Create(CultureInfo.InvariantCulture, $"{Start}:{end}")
            : string.Create(CultureInfo.InvariantCulture, $"{Start}:");
}

/// <summary>Represents a song entry returned by MPD from the database, a stored playlist, or the active queue.</summary>
/// <param name="Uri">The song URI relative to MPD's music directory, or a remote stream URL.</param>
/// <param name="Tags">All metadata tags reported for the song, keyed case-insensitively by tag name.</param>
/// <param name="Duration">The song duration when known, or <see langword="null"/>.</param>
/// <param name="Position">The 0-based position in the active queue when applicable, or <see langword="null"/>.</param>
/// <param name="Id">The persistent song identifier in the active queue when applicable, or <see langword="null"/>.</param>
/// <param name="LastModified">The last-modified timestamp of the underlying file when reported, or <see langword="null"/>.</param>
/// <param name="Priority">The queue priority (<c>0</c>–<c>255</c>) for random playback when reported, or <see langword="null"/>.</param>
/// <param name="AudioFormat">The source audio format string (<c>samplerate:bits:channels</c>) when reported, or <see langword="null"/>.</param>
public sealed record MpdSong(
    string Uri,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Tags,
    TimeSpan? Duration = null,
    int? Position = null,
    int? Id = null,
    DateTimeOffset? LastModified = null,
    int? Priority = null,
    string? AudioFormat = null)
{
    /// <summary>Gets the first value of the specified metadata tag (case-insensitive), or <see langword="null"/> if absent.</summary>
    /// <param name="name">The MPD tag name, such as <c>Title</c>, <c>Artist</c>, or <c>Genre</c>.</param>
    /// <returns>The first tag value, or <see langword="null"/>.</returns>
    public string? Tag(string name) =>
        Tags.TryGetValue(name, out IReadOnlyList<string>? values) && values.Count > 0 ? values[0] : null;

    /// <summary>Gets the song's <c>Title</c> tag, or <see langword="null"/> if absent.</summary>
    public string? Title => Tag("Title");

    /// <summary>Gets the song's first <c>Artist</c> tag, or <see langword="null"/> if absent.</summary>
    public string? Artist => Tag("Artist");

    /// <summary>Gets the song's <c>Album</c> tag, or <see langword="null"/> if absent.</summary>
    public string? Album => Tag("Album");

    /// <summary>Gets the song's <c>AlbumArtist</c> tag, or <see langword="null"/> if absent.</summary>
    public string? AlbumArtist => Tag("AlbumArtist");

    /// <summary>Gets the song's <see cref="Title"/> when present, falling back to the trailing filename segment of <see cref="Uri"/>.</summary>
    public string DisplayTitle => Title ?? Uri[(Uri.LastIndexOfAny(['/', '\\']) + 1)..];
}

/// <summary>Represents a snapshot of MPD's player, mixer, and queue status returned by the <c>status</c> command.</summary>
/// <param name="Volume">The mixer volume percentage (<c>0</c>–<c>100</c>), or <see langword="null"/> when no mixer is available.</param>
/// <param name="Repeat">Whether repeat mode is enabled.</param>
/// <param name="Random">Whether random playback mode is enabled.</param>
/// <param name="SingleMode">The active single-track playback mode.</param>
/// <param name="Consume">Whether consume mode is active (<see cref="MpdConsumeMode.On"/> or <see cref="MpdConsumeMode.OneShot"/>).</param>
/// <param name="PlaylistVersion">The unsigned 31-bit queue version counter incremented on every queue modification.</param>
/// <param name="PlaylistLength">The number of songs currently in the queue.</param>
/// <param name="State">The current playback transport state.</param>
/// <param name="Song">The 0-based queue index of the active or selected song, or <see langword="null"/>.</param>
/// <param name="SongId">The queue song ID of the active or selected song, or <see langword="null"/>.</param>
/// <param name="Elapsed">The elapsed playback position within the current song, or <see langword="null"/>.</param>
/// <param name="Duration">The total duration of the current song, or <see langword="null"/>.</param>
/// <param name="Bitrate">The instantaneous audio bitrate in kilobits per second, or <see langword="null"/>.</param>
/// <param name="Crossfade">The crossfade duration when crossfading is active, or <see langword="null"/>.</param>
/// <param name="Audio">The active output audio format (<c>samplerate:bits:channels</c>), or <see langword="null"/>.</param>
/// <param name="Error">The current playback error message reported by MPD, or <see langword="null"/>.</param>
/// <param name="Partition">The name of the partition this connection is attached to, or <see langword="null"/>.</param>
/// <param name="IsUpdatingDatabase">Whether a database update or rescan job is currently running.</param>
/// <param name="ConsumeMode">The detailed three-state consume mode (<c>off</c>, <c>on</c>, or <c>oneshot</c>).</param>
/// <param name="NextSong">The 0-based queue index of the next song scheduled to play, or <see langword="null"/>.</param>
/// <param name="NextSongId">The queue song ID of the next song scheduled to play, or <see langword="null"/>.</param>
/// <param name="MixRampDb">The MixRamp threshold in decibels, or <see langword="null"/>.</param>
/// <param name="MixRampDelay">The MixRamp extra delay when enabled, or <see langword="null"/>.</param>
/// <param name="UpdatingDatabaseJobId">The active database update job ID when <see cref="IsUpdatingDatabase"/> is <see langword="true"/>, or <see langword="null"/>.</param>
public sealed record MpdStatus(
    int? Volume,
    bool Repeat,
    bool Random,
    MpdSingleMode SingleMode,
    bool Consume,
    int PlaylistVersion,
    int PlaylistLength,
    MpdState State,
    int? Song,
    int? SongId,
    TimeSpan? Elapsed,
    TimeSpan? Duration,
    int? Bitrate,
    TimeSpan? Crossfade,
    string? Audio,
    string? Error,
    string? Partition,
    bool IsUpdatingDatabase,
    MpdConsumeMode ConsumeMode = MpdConsumeMode.Off,
    int? NextSong = null,
    int? NextSongId = null,
    double? MixRampDb = null,
    TimeSpan? MixRampDelay = null,
    int? UpdatingDatabaseJobId = null);

/// <summary>Represents server and database statistics returned by MPD's <c>stats</c> command.</summary>
/// <param name="Artists">The number of distinct artists in the database.</param>
/// <param name="Albums">The number of distinct albums in the database.</param>
/// <param name="Songs">The total number of songs in the database.</param>
/// <param name="Uptime">How long the MPD daemon has been running.</param>
/// <param name="DatabasePlaytime">The sum of all song durations in the database.</param>
/// <param name="DatabaseUpdate">The timestamp of the last completed database update, or <see langword="null"/>.</param>
/// <param name="Playtime">The cumulative duration of audio played since the daemon started.</param>
public sealed record MpdStats(
    int Artists,
    int Albums,
    int Songs,
    TimeSpan Uptime,
    TimeSpan DatabasePlaytime,
    DateTimeOffset? DatabaseUpdate,
    TimeSpan Playtime);

/// <summary>Represents an audio output configured on the MPD server.</summary>
/// <param name="Id">The numeric output identifier used with <c>enableoutput</c>, <c>disableoutput</c>, and <c>toggleoutput</c>.</param>
/// <param name="Name">The configured display name of the output.</param>
/// <param name="Enabled">Whether the output is currently enabled.</param>
/// <param name="Plugin">The output plugin name (for example <c>alsa</c>, <c>pipewire</c>, or <c>httpd</c>), or <see langword="null"/>.</param>
/// <param name="Attributes">Plugin-specific runtime attributes reported for the output, or <see langword="null"/> when none were reported.</param>
public sealed record MpdOutput(
    int Id,
    string Name,
    bool Enabled,
    string? Plugin,
    IReadOnlyDictionary<string, string>? Attributes = null);

/// <summary>Represents a stored playlist managed by MPD.</summary>
/// <param name="Name">The playlist name (without file extension).</param>
/// <param name="LastModified">The last-modified timestamp of the playlist, or <see langword="null"/>.</param>
public sealed record MpdStoredPlaylist(string Name, DateTimeOffset? LastModified);

/// <summary>Identifies the kind of item returned when listing a directory in MPD's music database.</summary>
public enum MpdEntryKind
{
    /// <summary>A subdirectory inside the music directory.</summary>
    Directory,

    /// <summary>An individual playable song file.</summary>
    Song,

    /// <summary>A playlist file inside the music directory.</summary>
    Playlist,
}

/// <summary>Represents a directory, song, or playlist entry returned by MPD's <c>lsinfo</c> command.</summary>
/// <param name="Kind">The kind of filesystem/database entry.</param>
/// <param name="Path">The relative path from the root of MPD's music directory.</param>
/// <param name="Song">The parsed song metadata when <paramref name="Kind"/> is <see cref="MpdEntryKind.Song"/>; otherwise <see langword="null"/>.</param>
/// <param name="LastModified">The entry's last-modified timestamp when reported, or <see langword="null"/>.</param>
public sealed record MpdEntry(MpdEntryKind Kind, string Path, MpdSong? Song = null, DateTimeOffset? LastModified = null)
{
    /// <summary>Gets the trailing path component (filename or directory name) of <see cref="Path"/>.</summary>
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];
}

/// <summary>Represents binary cover art returned by MPD's <c>readpicture</c> or <c>albumart</c> command.</summary>
/// <param name="Data">The raw encoded image bytes.</param>
/// <param name="MimeType">The image MIME type (for example <c>image/jpeg</c> or <c>image/png</c>) when reported by MPD, or <see langword="null"/>.</param>
public sealed record MpdPicture(byte[] Data, string? MimeType);

/// <summary>Represents aggregate song count and total duration returned by MPD's <c>count</c> command.</summary>
/// <param name="Songs">The number of matching songs.</param>
/// <param name="Playtime">The total duration of all matching songs.</param>
public sealed record MpdCount(int Songs, TimeSpan Playtime);

/// <summary>Represents a grouped aggregate returned by MPD's <c>count ... group &lt;tag&gt;</c> command.</summary>
/// <param name="GroupValue">The value of the grouping tag for this bucket.</param>
/// <param name="Songs">The number of matching songs in this group.</param>
/// <param name="Playtime">The total duration of matching songs in this group.</param>
public sealed record MpdGroupedCount(string GroupValue, int Songs, TimeSpan Playtime);

/// <summary>Represents a decoder plugin and its supported file suffixes and MIME types as reported by MPD's <c>decoders</c> command.</summary>
/// <param name="Name">The decoder plugin identifier (for example <c>flac</c> or <c>ffmpeg</c>).</param>
/// <param name="Suffixes">File extensions handled by this decoder.</param>
/// <param name="MimeTypes">MIME types handled by this decoder.</param>
public sealed record MpdDecoderPlugin(string Name, IReadOnlyList<string> Suffixes, IReadOnlyList<string> MimeTypes);

/// <summary>Represents a key-value sticker attached to a song URI in MPD's sticker database.</summary>
/// <param name="Uri">The song URI to which the sticker belongs.</param>
/// <param name="Name">The sticker key name.</param>
/// <param name="Value">The sticker value.</param>
public sealed record MpdSongSticker(string Uri, string Name, string Value);
