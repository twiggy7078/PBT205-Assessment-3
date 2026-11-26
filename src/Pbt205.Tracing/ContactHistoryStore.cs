using System.Text.Json;
using Pbt205.Messaging;

namespace Pbt205.Tracing;

/// <summary>FR-08: a client id and the name the tracker gave it (for example "Jane-2").</summary>
public sealed record KnownPerson(Guid ClientId, string Person);

/// <summary>
///     FR-08, TR-06: what the tracker saves to its history file. Contacts are keyed by resolved name,
///     newest first, and each contact is stored for both people, as the tracker records it.
/// </summary>
/// <param name="Version">The file format version, <see cref="CurrentVersion" />.</param>
public sealed record ContactHistorySnapshot(
    int Version,
    DateTimeOffset SavedAt,
    IReadOnlyList<KnownPerson> People,
    IReadOnlyDictionary<string, IReadOnlyList<Contact>> Contacts) {
    public const int CurrentVersion = 1;
}

/// <summary>What <see cref="ContactHistoryStore.Load" /> found.</summary>
/// <param name="Snapshot">The saved history, or null when there was none (or it could not be read).</param>
/// <param name="Warning">Set when the file was unreadable and moved aside. Null otherwise.</param>
public sealed record HistoryLoadResult(ContactHistorySnapshot? Snapshot, string? Warning);

/// <summary>
///     FR-08, TR-06: keeps the tracker's contact history in a JSON file so it survives a restart.
///     <list type="bullet">
///         <item>Saving writes a temp file next to the history file, then moves it over the old one, so a
///         crash mid-save leaves the old file whole.</item>
///         <item>A missing file means a first run: start empty, no warning.</item>
///         <item>A file that is not valid history JSON is renamed to <c>&lt;file&gt;.bad</c> (kept for a
///         look later) and the tracker starts empty with a warning.</item>
///     </list>
///     Not thread safe: the tracker calls it inside its state lock.
/// </summary>
public sealed class ContactHistoryStore {
    /// <summary>The file used when the tracker is not given <c>--history</c>, in the working directory.</summary>
    public const string DefaultFileName = "tracker-history.json";

    private static readonly JsonSerializerOptions FileOptions = new(JsonMessageSerializer.Options) {
        WriteIndented = true
    };

    private long _savedRevision;

    public ContactHistoryStore(string path) {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = System.IO.Path.GetFullPath(path);
    }

    /// <summary>The full path of the history file.</summary>
    public string Path { get; }

    /// <summary>Where an unreadable history file is moved.</summary>
    public string BadPath => Path + ".bad";

    /// <summary>
    ///     Reads the history file. Missing: no snapshot, no warning. Unreadable: moved to
    ///     <see cref="BadPath" />, no snapshot, a warning. Other I/O errors (for example no permission)
    ///     are thrown, so the tracker does not start and later overwrite a file it could not read.
    /// </summary>
    public HistoryLoadResult Load() {
        if (!File.Exists(Path)) return new HistoryLoadResult(null, null);

        string? problem;
        try {
            var snapshot = JsonSerializer.Deserialize<ContactHistorySnapshot>(File.ReadAllBytes(Path), FileOptions);
            problem = snapshot switch {
                null => "the file is empty or null",
                { Version: not ContactHistorySnapshot.CurrentVersion } =>
                    $"unknown format version {snapshot.Version} (expected {ContactHistorySnapshot.CurrentVersion})",
                _ => null
            };
            if (problem is null) return new HistoryLoadResult(snapshot, null);
        }
        catch (JsonException ex) {
            problem = ex.Message;
        }

        File.Move(Path, BadPath, overwrite: true);
        return new HistoryLoadResult(null,
            $"Could not read the history file {Path} ({problem}). Moved it to {BadPath} and started with an empty history.");
    }

    /// <summary>Writes <paramref name="snapshot" /> to the history file atomically (temp file, then move).</summary>
    public void Save(ContactHistorySnapshot snapshot) {
        ArgumentNullException.ThrowIfNull(snapshot);

        var directory = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var temp = Path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None)) {
            JsonSerializer.Serialize(stream, snapshot, FileOptions);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temp, Path, overwrite: true);
    }

    /// <summary>
    ///     Saves <paramref name="tracker" />'s history if it changed since the last save (or since it was
    ///     loaded). Returns true when it wrote the file.
    /// </summary>
    public bool SaveIfChanged(ContactTracker tracker, DateTimeOffset now) {
        ArgumentNullException.ThrowIfNull(tracker);
        if (tracker.HistoryRevision == _savedRevision) return false;

        Save(tracker.ExportHistory(now));
        _savedRevision = tracker.HistoryRevision;
        return true;
    }
}
