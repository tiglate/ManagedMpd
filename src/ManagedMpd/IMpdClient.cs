namespace ManagedMpd;

/// <summary>
/// Defines strongly typed asynchronous operations for controlling and querying a Music Player Daemon (MPD) server.
/// </summary>
public interface IMpdClient : IAsyncDisposable
{
    /// <summary>Gets the MPD protocol version announced by the server in its greeting (for example <c>0.23.5</c>).</summary>
    string ProtocolVersion { get; }

    /// <summary>Sends a raw single-line MPD command and returns the parsed key-value and binary response.</summary>
    /// <param name="command">A formatted MPD command line (see <see cref="MpdCommand.Format"/>).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The server's <see cref="MpdResponse"/>.</returns>
    /// <exception cref="ArgumentException">The command contains framing characters or is an idle or command-list control command.</exception>
    Task<MpdResponse> SendCommandAsync(string command, CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes multiple formatted MPD commands in a single <c>command_list_ok_begin</c> / <c>command_list_end</c> batch.
    /// </summary>
    /// <remarks>A failed command stops the batch without rolling back earlier commands.</remarks>
    /// <param name="commands">The single-line commands to execute in order.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>One <see cref="MpdResponse"/> per command in <paramref name="commands"/>.</returns>
    Task<IReadOnlyList<MpdResponse>> SendCommandListAsync(IReadOnlyList<string> commands, CancellationToken cancellationToken = default);

    /// <summary>Queries the server's current player, mixer, and queue status (<c>status</c>).</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The current <see cref="MpdStatus"/>.</returns>
    Task<MpdStatus> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Queries server uptime and database statistics (<c>stats</c>).</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The server's <see cref="MpdStats"/>.</returns>
    Task<MpdStats> GetStatsAsync(CancellationToken cancellationToken = default);

    /// <summary>Queries the currently playing or paused song (<c>currentsong</c>), or <see langword="null"/> when stopped with no active song.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The active <see cref="MpdSong"/>, or <see langword="null"/>.</returns>
    Task<MpdSong?> GetCurrentSongAsync(CancellationToken cancellationToken = default);

    /// <summary>Sends a keepalive <c>ping</c> command to the server.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task PingAsync(CancellationToken cancellationToken = default);

    /// <summary>Starts playback, optionally jumping to the 0-based queue <paramref name="position"/> (<c>play</c>).</summary>
    /// <param name="position">An optional 0-based queue index to play, or <see langword="null"/> to resume/start from the current position.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task PlayAsync(int? position = null, CancellationToken cancellationToken = default);

    /// <summary>Starts playback of the song with queue identifier <paramref name="id"/> (<c>playid</c>).</summary>
    /// <param name="id">The persistent queue song ID.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task PlayIdAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>Sets the explicit paused state (<c>pause 1</c> or <c>pause 0</c>).</summary>
    /// <param name="pause"><see langword="true"/> to pause playback; <see langword="false"/> to resume playback.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task PauseAsync(bool pause, CancellationToken cancellationToken = default);

    /// <summary>Stops playback (<c>stop</c>).</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task StopAsync(CancellationToken cancellationToken = default);

    /// <summary>Advances to the next song in the queue (<c>next</c>).</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task NextAsync(CancellationToken cancellationToken = default);

    /// <summary>Returns to the previous song in the queue (<c>previous</c>).</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task PreviousAsync(CancellationToken cancellationToken = default);

    /// <summary>Seeks to an absolute fractional-second <paramref name="position"/> within the current song (<c>seekcur</c>).</summary>
    /// <param name="position">The non-negative target position within the current song.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default);

    /// <summary>Seeks forward or backward relative to the current playback position (<c>seekcur +t</c> / <c>seekcur -t</c>).</summary>
    /// <param name="offset">A positive or negative offset relative to the current elapsed time.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SeekRelativeAsync(TimeSpan offset, CancellationToken cancellationToken = default);

    /// <summary>Seeks to <paramref name="position"/> in the song at 0-based queue index <paramref name="songPosition"/> (<c>seek</c>).</summary>
    /// <param name="songPosition">The 0-based queue position of the target song.</param>
    /// <param name="position">The non-negative target position within the song.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SeekSongAsync(int songPosition, TimeSpan position, CancellationToken cancellationToken = default);

    /// <summary>Seeks to <paramref name="position"/> in the song with queue identifier <paramref name="songId"/> (<c>seekid</c>).</summary>
    /// <param name="songId">The persistent queue song ID.</param>
    /// <param name="position">The non-negative target position within the song.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SeekSongIdAsync(int songId, TimeSpan position, CancellationToken cancellationToken = default);

    /// <summary>Sets the mixer volume percentage, clamped to <c>0</c>–<c>100</c> (<c>setvol</c>).</summary>
    /// <param name="volume">The target volume percentage.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SetVolumeAsync(int volume, CancellationToken cancellationToken = default);

    /// <summary>Adjusts the mixer volume by a relative signed delta, clamped to <c>-100</c>–<c>100</c> (<c>volume</c>).</summary>
    /// <param name="delta">The relative percentage adjustment.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task ChangeVolumeAsync(int delta, CancellationToken cancellationToken = default);

    /// <summary>Enables or disables repeat mode (<c>repeat</c>).</summary>
    /// <param name="enabled"><see langword="true"/> to enable repeat; <see langword="false"/> to disable.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SetRepeatAsync(bool enabled, CancellationToken cancellationToken = default);

    /// <summary>Enables or disables random playback mode (<c>random</c>).</summary>
    /// <param name="enabled"><see langword="true"/> to enable random order; <see langword="false"/> to disable.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SetRandomAsync(bool enabled, CancellationToken cancellationToken = default);

    /// <summary>Enables or disables queue consume mode (<c>consume 1</c> / <c>consume 0</c>).</summary>
    /// <param name="enabled"><see langword="true"/> to remove songs after playback; <see langword="false"/> to retain them.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SetConsumeAsync(bool enabled, CancellationToken cancellationToken = default);

    /// <summary>Sets the three-state queue consume mode (<c>consume 0</c>, <c>1</c>, or <c>oneshot</c>).</summary>
    /// <param name="mode">The desired <see cref="MpdConsumeMode"/>.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SetConsumeAsync(MpdConsumeMode mode, CancellationToken cancellationToken = default);

    /// <summary>Sets single-track playback mode (<c>single 0</c>, <c>1</c>, or <c>oneshot</c>).</summary>
    /// <param name="mode">The desired <see cref="MpdSingleMode"/>.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SetSingleAsync(MpdSingleMode mode, CancellationToken cancellationToken = default);

    /// <summary>Sets crossfade duration in whole seconds (<c>crossfade</c>).</summary>
    /// <param name="seconds">The crossfade duration in seconds (values below <c>0</c> are clamped to <c>0</c>).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SetCrossfadeAsync(int seconds, CancellationToken cancellationToken = default);

    /// <summary>Gets the active ReplayGain mode (<c>replay_gain_status</c>).</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The server's current <see cref="MpdReplayGainMode"/>.</returns>
    Task<MpdReplayGainMode> GetReplayGainModeAsync(CancellationToken cancellationToken = default);

    /// <summary>Sets the ReplayGain processing mode (<c>replay_gain_mode</c>).</summary>
    /// <param name="mode">The desired <see cref="MpdReplayGainMode"/>.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SetReplayGainModeAsync(MpdReplayGainMode mode, CancellationToken cancellationToken = default);

    /// <summary>Sets the MixRamp threshold in decibels (<c>mixrampdb</c>).</summary>
    /// <param name="decibels">The threshold in decibels (typically negative, such as <c>-17.0</c>).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SetMixRampDbAsync(double decibels, CancellationToken cancellationToken = default);

    /// <summary>Sets the MixRamp delay, or disables MixRamp when <paramref name="delay"/> is <see langword="null"/> (<c>mixrampdelay</c>).</summary>
    /// <param name="delay">The non-negative MixRamp delay, or <see langword="null"/> to send <c>nan</c> (disabling MixRamp).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SetMixRampDelayAsync(TimeSpan? delay, CancellationToken cancellationToken = default);

    /// <summary>Lists all songs currently in the active queue (<c>playlistinfo</c>).</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The songs in the queue, in playback order.</returns>
    Task<IReadOnlyList<MpdSong>> GetQueueAsync(CancellationToken cancellationToken = default);

    /// <summary>Lists a slice of songs in the active queue (<c>playlistinfo START:END</c>).</summary>
    /// <param name="range">The 0-based half-open range of queue positions to retrieve.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The songs within <paramref name="range"/>.</returns>
    Task<IReadOnlyList<MpdSong>> GetQueueAsync(MpdRange range, CancellationToken cancellationToken = default);

    /// <summary>Appends a database file, directory, or stream URL to the end of the queue (<c>add</c>).</summary>
    /// <param name="uri">The song/folder URI relative to the music directory, or a stream URL.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task AddAsync(string uri, CancellationToken cancellationToken = default);

    /// <summary>Adds a single song to the queue (optionally at <paramref name="position"/>) and returns its persistent song ID (<c>addid</c>).</summary>
    /// <param name="uri">The song URI or stream URL.</param>
    /// <param name="position">An optional 0-based target queue index, or <see langword="null"/> to append.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The assigned queue song ID.</returns>
    Task<int> AddIdAsync(string uri, int? position = null, CancellationToken cancellationToken = default);

    /// <summary>Removes the song at 0-based queue <paramref name="position"/> (<c>delete</c>).</summary>
    /// <param name="position">The 0-based queue index to remove.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task DeleteAsync(int position, CancellationToken cancellationToken = default);

    /// <summary>Removes a range of songs from the queue (<c>delete START:END</c>).</summary>
    /// <param name="range">The 0-based half-open queue range to remove.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task DeleteRangeAsync(MpdRange range, CancellationToken cancellationToken = default);

    /// <summary>Removes the song with queue identifier <paramref name="id"/> (<c>deleteid</c>).</summary>
    /// <param name="id">The persistent queue song ID to remove.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task DeleteIdAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>Removes all songs from the active queue (<c>clear</c>).</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task ClearAsync(CancellationToken cancellationToken = default);

    /// <summary>Moves the song at 0-based queue position <paramref name="from"/> to <paramref name="destination"/> (<c>move</c>).</summary>
    /// <param name="from">The current 0-based queue position.</param>
    /// <param name="destination">The target 0-based queue position.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task MoveAsync(int from, int destination, CancellationToken cancellationToken = default);

    /// <summary>Moves a contiguous <paramref name="range"/> of queue songs to <paramref name="destination"/> (<c>move START:END TO</c>).</summary>
    /// <param name="range">The 0-based half-open range of songs to move.</param>
    /// <param name="destination">The target 0-based queue position.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task MoveRangeAsync(MpdRange range, int destination, CancellationToken cancellationToken = default);

    /// <summary>Moves the song with queue identifier <paramref name="id"/> to <paramref name="destination"/> (<c>moveid</c>).</summary>
    /// <param name="id">The persistent queue song ID.</param>
    /// <param name="destination">The target 0-based queue position.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task MoveIdAsync(int id, int destination, CancellationToken cancellationToken = default);

    /// <summary>Swaps the queue positions of two songs by 0-based index (<c>swap</c>).</summary>
    /// <param name="firstPosition">The 0-based position of the first song.</param>
    /// <param name="secondPosition">The 0-based position of the second song.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SwapAsync(int firstPosition, int secondPosition, CancellationToken cancellationToken = default);

    /// <summary>Swaps the queue positions of two songs by queue identifier (<c>swapid</c>).</summary>
    /// <param name="firstId">The persistent queue ID of the first song.</param>
    /// <param name="secondId">The persistent queue ID of the second song.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SwapIdAsync(int firstId, int secondId, CancellationToken cancellationToken = default);

    /// <summary>Shuffles the active queue, or only the specified <paramref name="range"/> (<c>shuffle</c>).</summary>
    /// <param name="range">An optional 0-based half-open queue range to shuffle, or <see langword="null"/> for the entire queue.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task ShuffleAsync(MpdRange? range = null, CancellationToken cancellationToken = default);

    /// <summary>Sets random-playback priority (<c>0</c>–<c>255</c>) for songs in <paramref name="range"/> (<c>prio</c>).</summary>
    /// <param name="priority">The priority value, clamped to <c>0</c>–<c>255</c>.</param>
    /// <param name="range">The 0-based half-open queue range to update.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SetPriorityAsync(int priority, MpdRange range, CancellationToken cancellationToken = default);

    /// <summary>Sets random-playback priority (<c>0</c>–<c>255</c>) for the song with queue identifier <paramref name="id"/> (<c>prioid</c>).</summary>
    /// <param name="priority">The priority value, clamped to <c>0</c>–<c>255</c>.</param>
    /// <param name="id">The persistent queue song ID.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SetPriorityIdAsync(int priority, int id, CancellationToken cancellationToken = default);

    /// <summary>Lists all stored playlists in MPD's playlist directory (<c>listplaylists</c>).</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The stored playlists reported by MPD.</returns>
    Task<IReadOnlyList<MpdStoredPlaylist>> GetPlaylistsAsync(CancellationToken cancellationToken = default);

    /// <summary>Lists all songs with metadata in a stored playlist (<c>listplaylistinfo</c>).</summary>
    /// <param name="name">The stored playlist name.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The songs in <paramref name="name"/>.</returns>
    Task<IReadOnlyList<MpdSong>> GetPlaylistSongsAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Appends a stored playlist (or slice of one) to the active queue (<c>load</c>).</summary>
    /// <param name="name">The stored playlist name.</param>
    /// <param name="range">An optional 0-based half-open range of playlist entries to load, or <see langword="null"/> for all entries.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task LoadPlaylistAsync(string name, MpdRange? range = null, CancellationToken cancellationToken = default);

    /// <summary>Saves the active queue as a stored playlist (<c>save</c>).</summary>
    /// <param name="name">The stored playlist name.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SavePlaylistAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Deletes a stored playlist (<c>rm</c>).</summary>
    /// <param name="name">The stored playlist name.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task DeletePlaylistAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Renames a stored playlist (<c>rename</c>).</summary>
    /// <param name="name">The existing stored playlist name.</param>
    /// <param name="newName">The new stored playlist name.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task RenamePlaylistAsync(string name, string newName, CancellationToken cancellationToken = default);

    /// <summary>Appends <paramref name="uri"/> to a stored playlist (<c>playlistadd</c>).</summary>
    /// <param name="name">The stored playlist name.</param>
    /// <param name="uri">The song or directory URI to append.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task AddToPlaylistAsync(string name, string uri, CancellationToken cancellationToken = default);

    /// <summary>Removes the song at 0-based <paramref name="position"/> from a stored playlist (<c>playlistdelete</c>).</summary>
    /// <param name="name">The stored playlist name.</param>
    /// <param name="position">The 0-based song index to remove.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task RemoveFromPlaylistAsync(string name, int position, CancellationToken cancellationToken = default);

    /// <summary>Clears all entries from a stored playlist while keeping the playlist itself (<c>playlistclear</c>).</summary>
    /// <param name="name">The stored playlist name.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task ClearPlaylistAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Lists directories, songs, and playlists immediately inside <paramref name="path"/> (<c>lsinfo</c>).</summary>
    /// <param name="path">The folder path relative to MPD's music directory, or an empty string for the root.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The entries inside <paramref name="path"/>.</returns>
    Task<IReadOnlyList<MpdEntry>> ListFolderAsync(string path = "", CancellationToken cancellationToken = default);

    /// <summary>
    /// Searches the database case-insensitively for songs whose <paramref name="tag"/> contains <paramref name="text"/>.
    /// When <paramref name="tag"/> is <c>any</c>, file paths are also searched and deduplicated so untagged files are included.
    /// </summary>
    /// <param name="text">The substring to match.</param>
    /// <param name="tag">The tag name to search, or <c>any</c> (default).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The matching <see cref="MpdSong"/> list.</returns>
    Task<IReadOnlyList<MpdSong>> SearchAsync(string text, string tag = "any", CancellationToken cancellationToken = default);

    /// <summary>Executes a case-insensitive <c>search</c> query using a structured <see cref="MpdFilter"/>, optional sort tag, and optional window.</summary>
    /// <param name="filter">The structured MPD filter expression.</param>
    /// <param name="sort">An optional tag name (prefix with <c>-</c> for descending) or <c>Last-Modified</c> to sort by.</param>
    /// <param name="window">An optional 0-based result slice (<c>window START:END</c>).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The matching <see cref="MpdSong"/> list.</returns>
    Task<IReadOnlyList<MpdSong>> SearchAsync(
        MpdFilter filter,
        string? sort = null,
        MpdRange? window = null,
        CancellationToken cancellationToken = default);

    /// <summary>Executes a case-sensitive <c>find</c> query using a structured <see cref="MpdFilter"/>, optional sort tag, and optional window.</summary>
    /// <param name="filter">The structured MPD filter expression.</param>
    /// <param name="sort">An optional tag name (prefix with <c>-</c> for descending) or <c>Last-Modified</c> to sort by.</param>
    /// <param name="window">An optional 0-based result slice (<c>window START:END</c>).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The matching <see cref="MpdSong"/> list.</returns>
    Task<IReadOnlyList<MpdSong>> FindAsync(
        MpdFilter filter,
        string? sort = null,
        MpdRange? window = null,
        CancellationToken cancellationToken = default);

    /// <summary>Lists every song recursively under <paramref name="folder"/> (or the entire library when <paramref name="folder"/> is empty).</summary>
    /// <param name="folder">The directory path relative to MPD's music directory, or empty for the whole database.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>All songs under <paramref name="folder"/>.</returns>
    Task<IReadOnlyList<MpdSong>> ListSongsAsync(string folder = "", CancellationToken cancellationToken = default);

    /// <summary>Lists distinct non-empty values of <paramref name="tag"/> across the database, optionally restricted by <paramref name="filter"/> (<c>list</c>).</summary>
    /// <param name="tag">The tag name to enumerate, such as <c>Artist</c>, <c>Album</c>, or <c>Genre</c>.</param>
    /// <param name="filter">An optional filter restricting which songs contribute values.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The distinct values reported by MPD.</returns>
    Task<IReadOnlyList<string>> ListTagAsync(string tag, MpdFilter? filter = null, CancellationToken cancellationToken = default);

    /// <summary>Counts songs and sums playtime matching <paramref name="filter"/> (<c>count</c>).</summary>
    /// <param name="filter">The filter expression selecting songs to count.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The aggregate <see cref="MpdCount"/>.</returns>
    Task<MpdCount> CountAsync(MpdFilter filter, CancellationToken cancellationToken = default);

    /// <summary>Counts songs and sums playtime matching <paramref name="filter"/>, grouped by <paramref name="groupTag"/> (<c>count ... group</c>).</summary>
    /// <param name="filter">The filter expression selecting songs to count.</param>
    /// <param name="groupTag">The tag name to group results by (for example <c>Artist</c> or <c>Genre</c>).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The grouped <see cref="MpdGroupedCount"/> buckets.</returns>
    Task<IReadOnlyList<MpdGroupedCount>> CountGroupedAsync(
        MpdFilter filter,
        string groupTag,
        CancellationToken cancellationToken = default);

    /// <summary>Starts an incremental database update for <paramref name="path"/> (or the whole music directory) and returns the job ID (<c>update</c>).</summary>
    /// <param name="path">An optional relative folder or file path, or empty for the entire database.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The positive update job identifier reported by MPD.</returns>
    Task<int> UpdateDatabaseAsync(string path = "", CancellationToken cancellationToken = default);

    /// <summary>Starts a full database rescan (including unmodified files) and returns the job ID (<c>rescan</c>).</summary>
    /// <param name="path">An optional relative folder or file path, or empty for the entire database.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The positive update job identifier reported by MPD.</returns>
    Task<int> RescanDatabaseAsync(string path = "", CancellationToken cancellationToken = default);

    /// <summary>Lists all audio outputs configured in the current partition (<c>outputs</c>).</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The configured <see cref="MpdOutput"/> descriptors.</returns>
    Task<IReadOnlyList<MpdOutput>> GetOutputsAsync(CancellationToken cancellationToken = default);

    /// <summary>Enables or disables an audio output by identifier (<c>enableoutput</c> / <c>disableoutput</c>).</summary>
    /// <param name="id">The numeric output identifier.</param>
    /// <param name="enabled"><see langword="true"/> to enable the output; <see langword="false"/> to disable it.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SetOutputEnabledAsync(int id, bool enabled, CancellationToken cancellationToken = default);

    /// <summary>Toggles an audio output's enabled state by identifier (<c>toggleoutput</c>).</summary>
    /// <param name="id">The numeric output identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task ToggleOutputAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves cover art for <paramref name="uri"/>, trying embedded track artwork (<c>readpicture</c>) first and
    /// falling back to directory cover files (<c>albumart</c>) when no embedded picture is present or the server predates <c>readpicture</c>.
    /// </summary>
    /// <param name="uri">The song URI relative to MPD's music directory.</param>
    /// <param name="cancellationToken">A token to cancel the transfer.</param>
    /// <returns>The assembled <see cref="MpdPicture"/>, or <see langword="null"/> if no artwork is available.</returns>
    Task<MpdPicture?> GetPictureAsync(string uri, CancellationToken cancellationToken = default);

    /// <summary>Retrieves embedded artwork from a song file via <c>readpicture</c>, or <see langword="null"/> when none exists.</summary>
    /// <param name="uri">The song URI relative to MPD's music directory.</param>
    /// <param name="cancellationToken">A token to cancel the transfer.</param>
    /// <returns>The embedded <see cref="MpdPicture"/>, or <see langword="null"/>.</returns>
    Task<MpdPicture?> GetEmbeddedPictureAsync(string uri, CancellationToken cancellationToken = default);

    /// <summary>Retrieves directory-level cover artwork for <paramref name="uri"/> via <c>albumart</c>, or <see langword="null"/> when none exists.</summary>
    /// <param name="uri">The song or folder URI relative to MPD's music directory.</param>
    /// <param name="cancellationToken">A token to cancel the transfer.</param>
    /// <returns>The directory <see cref="MpdPicture"/>, or <see langword="null"/>.</returns>
    Task<MpdPicture?> GetAlbumArtAsync(string uri, CancellationToken cancellationToken = default);

    /// <summary>Gets a single sticker value attached to song <paramref name="uri"/>, or <see langword="null"/> when absent (<c>sticker get</c>).</summary>
    /// <param name="uri">The song URI relative to MPD's music directory.</param>
    /// <param name="name">The sticker key name.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The sticker value, or <see langword="null"/> when the sticker does not exist.</returns>
    Task<string?> GetStickerAsync(string uri, string name, CancellationToken cancellationToken = default);

    /// <summary>Lists all stickers attached to song <paramref name="uri"/> (<c>sticker list</c>).</summary>
    /// <param name="uri">The song URI relative to MPD's music directory.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A dictionary of sticker names and values for <paramref name="uri"/>.</returns>
    Task<IReadOnlyDictionary<string, string>> GetStickersAsync(string uri, CancellationToken cancellationToken = default);

    /// <summary>Sets a sticker key-value pair on song <paramref name="uri"/> (<c>sticker set</c>).</summary>
    /// <param name="uri">The song URI relative to MPD's music directory.</param>
    /// <param name="name">The sticker key name.</param>
    /// <param name="value">The sticker value.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SetStickerAsync(string uri, string name, string value, CancellationToken cancellationToken = default);

    /// <summary>Deletes a specific sticker (or all stickers when <paramref name="name"/> is <see langword="null"/>) from song <paramref name="uri"/> (<c>sticker delete</c>).</summary>
    /// <param name="uri">The song URI relative to MPD's music directory.</param>
    /// <param name="name">The sticker key name to remove, or <see langword="null"/> to remove every sticker on the song.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task DeleteStickerAsync(string uri, string? name = null, CancellationToken cancellationToken = default);

    /// <summary>Finds all songs under <paramref name="folder"/> that carry sticker <paramref name="name"/> (<c>sticker find</c>).</summary>
    /// <param name="folder">The directory path relative to MPD's music directory, or empty for the whole library.</param>
    /// <param name="name">The sticker key name to search for.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The matching <see cref="MpdSongSticker"/> entries.</returns>
    Task<IReadOnlyList<MpdSongSticker>> FindStickersAsync(string folder, string name, CancellationToken cancellationToken = default);

    /// <summary>Lists all partitions on the MPD server (<c>listpartitions</c>).</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The partition names.</returns>
    Task<IReadOnlyList<string>> GetPartitionsAsync(CancellationToken cancellationToken = default);

    /// <summary>Switches this client connection to partition <paramref name="name"/> (<c>partition</c>).</summary>
    /// <param name="name">The target partition name.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task SwitchPartitionAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Creates a new partition named <paramref name="name"/> (<c>newpartition</c>).</summary>
    /// <param name="name">The name of the partition to create.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task NewPartitionAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Deletes partition <paramref name="name"/> (<c>delpartition</c>).</summary>
    /// <param name="name">The name of the partition to delete.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task DeletePartitionAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Moves audio output <paramref name="outputName"/> into the client's current partition (<c>moveoutput</c>).</summary>
    /// <param name="outputName">The configured name of the output to move.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous command.</returns>
    Task MoveOutputAsync(string outputName, CancellationToken cancellationToken = default);

    /// <summary>Lists commands permitted for the current client session (<c>commands</c>).</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The allowed command names.</returns>
    Task<IReadOnlyList<string>> GetCommandsAsync(CancellationToken cancellationToken = default);

    /// <summary>Lists commands disallowed for the current client session (<c>notcommands</c>).</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The disallowed command names.</returns>
    Task<IReadOnlyList<string>> GetNotCommandsAsync(CancellationToken cancellationToken = default);

    /// <summary>Lists enabled metadata tag types (<c>tagtypes</c>).</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The enabled tag type names.</returns>
    Task<IReadOnlyList<string>> GetTagTypesAsync(CancellationToken cancellationToken = default);

    /// <summary>Lists supported URI schemes (<c>urlhandlers</c>).</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The supported URL scheme prefixes (for example <c>http://</c>).</returns>
    Task<IReadOnlyList<string>> GetUrlHandlersAsync(CancellationToken cancellationToken = default);

    /// <summary>Lists enabled decoder plugins together with their file suffixes and MIME types (<c>decoders</c>).</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The server's <see cref="MpdDecoderPlugin"/> capabilities.</returns>
    Task<IReadOnlyList<MpdDecoderPlugin>> GetDecodersAsync(CancellationToken cancellationToken = default);
}
