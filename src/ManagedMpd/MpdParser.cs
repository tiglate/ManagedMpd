using System.Globalization;

namespace ManagedMpd;

/// <summary>Parses MPD <c>key: value</c> response pairs into strongly typed protocol models.</summary>
public static class MpdParser
{
    private static readonly string[] NonTagKeys =
        ["file", "directory", "playlist", "Last-Modified", "Added", "Format", "duration", "Time", "Pos", "Id", "Range", "Prio"];

    /// <summary>Parses the response pairs of a <c>status</c> command into an <see cref="MpdStatus"/> snapshot.</summary>
    /// <param name="pairs">The <c>key: value</c> pairs returned by <c>status</c>.</param>
    /// <returns>The parsed <see cref="MpdStatus"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pairs"/> is <see langword="null"/>.</exception>
    public static MpdStatus ParseStatus(IReadOnlyList<KeyValuePair<string, string>> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        Dictionary<string, string> map = ToMap(pairs);
        int? volume = Integer(map, "volume");
        MpdConsumeMode consumeMode = map.GetValueOrDefault("consume") switch
        {
            "1" => MpdConsumeMode.On,
            "oneshot" => MpdConsumeMode.OneShot,
            _ => MpdConsumeMode.Off,
        };
        int? updatingJob = Integer(map, "updating_db");
        return new MpdStatus(
            volume is >= 0 ? volume : null,
            Flag(map, "repeat"),
            Flag(map, "random"),
            map.GetValueOrDefault("single") switch
            {
                "1" => MpdSingleMode.On,
                "oneshot" => MpdSingleMode.OneShot,
                _ => MpdSingleMode.Off,
            },
            consumeMode != MpdConsumeMode.Off,
            Integer(map, "playlist") ?? 0,
            Integer(map, "playlistlength") ?? 0,
            map.GetValueOrDefault("state") switch
            {
                "play" => MpdState.Playing,
                "pause" => MpdState.Paused,
                _ => MpdState.Stopped,
            },
            Integer(map, "song"),
            Integer(map, "songid"),
            Seconds(map, "elapsed"),
            Seconds(map, "duration"),
            Integer(map, "bitrate"),
            Seconds(map, "xfade"),
            map.GetValueOrDefault("audio"),
            map.GetValueOrDefault("error"),
            map.GetValueOrDefault("partition"),
            map.ContainsKey("updating_db"),
            consumeMode,
            Integer(map, "nextsong"),
            Integer(map, "nextsongid"),
            Real(map, "mixrampdb"),
            Seconds(map, "mixrampdelay"),
            updatingJob);
    }

    /// <summary>Parses the response pairs of a <c>stats</c> command into an <see cref="MpdStats"/> value.</summary>
    /// <param name="pairs">The <c>key: value</c> pairs returned by <c>stats</c>.</param>
    /// <returns>The parsed <see cref="MpdStats"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pairs"/> is <see langword="null"/>.</exception>
    public static MpdStats ParseStats(IReadOnlyList<KeyValuePair<string, string>> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        Dictionary<string, string> map = ToMap(pairs);
        long? update = Long(map, "db_update");
        return new MpdStats(
            Integer(map, "artists") ?? 0,
            Integer(map, "albums") ?? 0,
            Integer(map, "songs") ?? 0,
            Seconds(map, "uptime") ?? TimeSpan.Zero,
            Seconds(map, "db_playtime") ?? TimeSpan.Zero,
            update is >= -62135596800 and <= 253402300799 ? DateTimeOffset.FromUnixTimeSeconds(update.Value) : null,
            Seconds(map, "playtime") ?? TimeSpan.Zero);
    }

    /// <summary>Parses a sequence of song records delimited by <c>file:</c> lines.</summary>
    /// <param name="pairs">The <c>key: value</c> pairs returned by commands such as <c>playlistinfo</c>, <c>currentsong</c>, <c>find</c>, or <c>search</c>.</param>
    /// <returns>The parsed list of <see cref="MpdSong"/> instances.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pairs"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<MpdSong> ParseSongs(IReadOnlyList<KeyValuePair<string, string>> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        List<MpdSong> songs = [];
        foreach (IReadOnlyList<KeyValuePair<string, string>> group in Split(pairs, "file"))
            songs.Add(BuildSong(group));
        return songs;
    }

    /// <summary>Parses directory, song, and playlist items returned by <c>lsinfo</c>, preserving server order.</summary>
    /// <param name="pairs">The <c>key: value</c> pairs returned by <c>lsinfo</c>.</param>
    /// <returns>The parsed <see cref="MpdEntry"/> list.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pairs"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<MpdEntry> ParseEntries(IReadOnlyList<KeyValuePair<string, string>> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        List<MpdEntry> entries = [];
        foreach (IReadOnlyList<KeyValuePair<string, string>> group in Split(pairs, "file", "directory", "playlist"))
        {
            KeyValuePair<string, string> head = group[0];
            DateTimeOffset? modified = Date(group.FirstOrDefault(pair => pair.Key == "Last-Modified").Value);
            entries.Add(head.Key switch
            {
                "file" => new MpdEntry(MpdEntryKind.Song, head.Value, BuildSong(group), modified),
                "directory" => new MpdEntry(MpdEntryKind.Directory, head.Value, null, modified),
                _ => new MpdEntry(MpdEntryKind.Playlist, head.Value, null, modified),
            });
        }
        return entries;
    }

    /// <summary>Parses stored playlists returned by <c>listplaylists</c>.</summary>
    /// <param name="pairs">The <c>key: value</c> pairs returned by <c>listplaylists</c>.</param>
    /// <returns>The parsed <see cref="MpdStoredPlaylist"/> list.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pairs"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<MpdStoredPlaylist> ParsePlaylists(IReadOnlyList<KeyValuePair<string, string>> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        return
        [
            .. Split(pairs, "playlist")
                .Select(group => new MpdStoredPlaylist(
                    group[0].Value,
                    Date(group.FirstOrDefault(pair => pair.Key == "Last-Modified").Value))),
        ];
    }

    /// <summary>Parses audio output descriptors returned by <c>outputs</c>, including optional <c>attribute: key=value</c> pairs.</summary>
    /// <param name="pairs">The <c>key: value</c> pairs returned by <c>outputs</c>.</param>
    /// <returns>The parsed <see cref="MpdOutput"/> list.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pairs"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<MpdOutput> ParseOutputs(IReadOnlyList<KeyValuePair<string, string>> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        List<MpdOutput> outputs = [];
        foreach (IReadOnlyList<KeyValuePair<string, string>> group in Split(pairs, "outputid"))
        {
            Dictionary<string, string> map = ToMap(group);
            Dictionary<string, string>? attributes = null;
            foreach ((string key, string value) in group)
            {
                if (key != "attribute") continue;
                int eq = value.IndexOf('=', StringComparison.Ordinal);
                if (eq <= 0) continue;
                attributes ??= new Dictionary<string, string>(StringComparer.Ordinal);
                attributes[value[..eq]] = value[(eq + 1)..];
            }
            outputs.Add(new MpdOutput(
                Integer(map, "outputid") ?? 0,
                map.GetValueOrDefault("outputname") ?? string.Empty,
                Flag(map, "outputenabled"),
                map.GetValueOrDefault("plugin"),
                attributes));
        }
        return outputs;
    }

    /// <summary>Parses an ungrouped <c>count</c> response into an <see cref="MpdCount"/> value.</summary>
    /// <param name="pairs">The <c>key: value</c> pairs returned by <c>count</c>.</param>
    /// <returns>The parsed <see cref="MpdCount"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pairs"/> is <see langword="null"/>.</exception>
    public static MpdCount ParseCount(IReadOnlyList<KeyValuePair<string, string>> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        Dictionary<string, string> map = ToMap(pairs);
        return new MpdCount(
            Integer(map, "songs") ?? 0,
            Seconds(map, "playtime") ?? TimeSpan.Zero);
    }

    /// <summary>Parses a grouped <c>count ... group &lt;tag&gt;</c> response into <see cref="MpdGroupedCount"/> buckets.</summary>
    /// <param name="pairs">The <c>key: value</c> pairs returned by <c>count</c>.</param>
    /// <returns>The parsed <see cref="MpdGroupedCount"/> list.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pairs"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<MpdGroupedCount> ParseGroupedCounts(IReadOnlyList<KeyValuePair<string, string>> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        List<MpdGroupedCount> results = [];
        string? groupKey = pairs.FirstOrDefault(pair => pair.Key is not "songs" and not "playtime").Key;
        if (groupKey is null) return results;
        foreach (IReadOnlyList<KeyValuePair<string, string>> group in SplitCaseInsensitive(pairs, groupKey))
        {
            Dictionary<string, string> map = ToMap(group);
            results.Add(new MpdGroupedCount(
                group[0].Value,
                Integer(map, "songs") ?? 0,
                Seconds(map, "playtime") ?? TimeSpan.Zero));
        }
        return results;
    }

    /// <summary>Parses decoder plugin capabilities returned by <c>decoders</c>.</summary>
    /// <param name="pairs">The <c>key: value</c> pairs returned by <c>decoders</c>.</param>
    /// <returns>The parsed <see cref="MpdDecoderPlugin"/> list.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pairs"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<MpdDecoderPlugin> ParseDecoders(IReadOnlyList<KeyValuePair<string, string>> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        List<MpdDecoderPlugin> decoders = [];
        foreach (IReadOnlyList<KeyValuePair<string, string>> group in Split(pairs, "plugin"))
        {
            List<string> suffixes = [];
            List<string> mimeTypes = [];
            foreach ((string key, string value) in group.Skip(1))
            {
                if (key == "suffix") suffixes.Add(value);
                else if (key == "mime_type") mimeTypes.Add(value);
            }
            decoders.Add(new MpdDecoderPlugin(group[0].Value, suffixes, mimeTypes));
        }
        return decoders;
    }

    /// <summary>Parses a <c>sticker: name=value</c> payload value into a <c>(Name, Value)</c> pair.</summary>
    /// <param name="raw">The raw value following <c>sticker: </c>.</param>
    /// <param name="sticker">When this method returns <see langword="true"/>, the parsed key and value.</param>
    /// <returns><see langword="true"/> when <paramref name="raw"/> contains a non-empty sticker name and <c>=</c> separator; otherwise <see langword="false"/>.</returns>
    public static bool TryParseStickerPair(string? raw, out KeyValuePair<string, string> sticker)
    {
        if (!string.IsNullOrEmpty(raw))
        {
            int eq = raw.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0)
            {
                sticker = new KeyValuePair<string, string>(raw[..eq], raw[(eq + 1)..]);
                return true;
            }
        }
        sticker = default;
        return false;
    }

    /// <summary>Parses song sticker search results returned by <c>sticker find</c>.</summary>
    /// <param name="pairs">The <c>key: value</c> pairs returned by <c>sticker find</c>.</param>
    /// <returns>The parsed <see cref="MpdSongSticker"/> list.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pairs"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<MpdSongSticker> ParseSongStickers(IReadOnlyList<KeyValuePair<string, string>> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        List<MpdSongSticker> results = [];
        foreach (IReadOnlyList<KeyValuePair<string, string>> group in Split(pairs, "file"))
        {
            string uri = group[0].Value;
            foreach ((string key, string value) in group.Skip(1))
            {
                if (key == "sticker" && TryParseStickerPair(value, out KeyValuePair<string, string> parsed))
                    results.Add(new MpdSongSticker(uri, parsed.Key, parsed.Value));
            }
        }
        return results;
    }

    /// <summary>Parses a <c>replay_gain_status</c> response into an <see cref="MpdReplayGainMode"/> value.</summary>
    /// <param name="pairs">The <c>key: value</c> pairs returned by <c>replay_gain_status</c>.</param>
    /// <returns>The parsed <see cref="MpdReplayGainMode"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pairs"/> is <see langword="null"/>.</exception>
    public static MpdReplayGainMode ParseReplayGainMode(IReadOnlyList<KeyValuePair<string, string>> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        Dictionary<string, string> map = ToMap(pairs);
        return map.GetValueOrDefault("replay_gain_mode") switch
        {
            "track" => MpdReplayGainMode.Track,
            "album" => MpdReplayGainMode.Album,
            "auto" => MpdReplayGainMode.Auto,
            _ => MpdReplayGainMode.Off,
        };
    }

    private static MpdSong BuildSong(IReadOnlyList<KeyValuePair<string, string>> group)
    {
        Dictionary<string, List<string>> tags = new(StringComparer.OrdinalIgnoreCase);
        TimeSpan? duration = null;
        TimeSpan? whole = null;
        int? position = null;
        int? id = null;
        DateTimeOffset? modified = null;
        int? priority = null;
        string? audioFormat = null;
        foreach ((string key, string value) in group.Skip(1))
        {
            switch (key)
            {
                case "duration": duration = ParseSeconds(value); break;
                case "Time": whole = ParseSeconds(value); break;
                case "Pos": position = ParseInt(value); break;
                case "Id": id = ParseInt(value); break;
                case "Last-Modified": modified = Date(value); break;
                case "Prio": priority = ParseInt(value); break;
                case "Format": audioFormat = value; break;
                default:
                    if (NonTagKeys.Contains(key, StringComparer.Ordinal)) break;
                    if (!tags.TryGetValue(key, out List<string>? values)) tags[key] = values = [];
                    values.Add(value);
                    break;
            }
        }
        return new MpdSong(
            group[0].Value,
            tags.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<string>)pair.Value, StringComparer.OrdinalIgnoreCase),
            duration ?? whole,
            position,
            id,
            modified,
            priority,
            audioFormat);
    }

    private static IEnumerable<IReadOnlyList<KeyValuePair<string, string>>> Split(
        IReadOnlyList<KeyValuePair<string, string>> pairs,
        params string[] starts)
    {
        List<KeyValuePair<string, string>>? current = null;
        foreach (KeyValuePair<string, string> pair in pairs)
        {
            if (starts.Contains(pair.Key, StringComparer.Ordinal))
            {
                if (current is not null) yield return current;
                current = [];
            }
            current?.Add(pair);
        }
        if (current is not null) yield return current;
    }

    private static IEnumerable<IReadOnlyList<KeyValuePair<string, string>>> SplitCaseInsensitive(
        IReadOnlyList<KeyValuePair<string, string>> pairs,
        string startKey)
    {
        List<KeyValuePair<string, string>>? current = null;
        foreach (KeyValuePair<string, string> pair in pairs)
        {
            if (string.Equals(pair.Key, startKey, StringComparison.OrdinalIgnoreCase))
            {
                if (current is not null) yield return current;
                current = [];
            }
            current?.Add(pair);
        }
        if (current is not null) yield return current;
    }

    private static Dictionary<string, string> ToMap(IReadOnlyList<KeyValuePair<string, string>> pairs)
    {
        Dictionary<string, string> map = new(StringComparer.Ordinal);
        foreach ((string key, string value) in pairs) map[key] = value;
        return map;
    }

    private static int? ParseInt(string? text) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value) ? value : null;

    private static double? ParseReal(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : null;

    private static TimeSpan? ParseSeconds(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
        && double.IsFinite(seconds)
        && seconds >= 0
        && seconds < TimeSpan.MaxValue.TotalSeconds
            ? TimeSpan.FromSeconds(seconds)
            : null;

    private static int? Integer(Dictionary<string, string> map, string key) =>
        map.TryGetValue(key, out string? text) ? ParseInt(text) : null;

    private static long? Long(Dictionary<string, string> map, string key) =>
        map.TryGetValue(key, out string? text) && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long value) ? value : null;

    private static double? Real(Dictionary<string, string> map, string key) =>
        map.TryGetValue(key, out string? text) ? ParseReal(text) : null;

    private static TimeSpan? Seconds(Dictionary<string, string> map, string key) =>
        map.TryGetValue(key, out string? text) ? ParseSeconds(text) : null;

    private static bool Flag(Dictionary<string, string> map, string key) => map.GetValueOrDefault(key) == "1";

    private static DateTimeOffset? Date(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset value) ? value : null;
}
