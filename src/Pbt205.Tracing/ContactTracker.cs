namespace Pbt205.Tracing;

public sealed class ContactTracker {
    // Client identity resolution state
    private readonly Dictionary<Guid, string> _assignedNames = new();
    private readonly Dictionary<string, List<Contact>> _contactHistory = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(int X, int Y), HashSet<string>> _gridOccupancy = new();

    private readonly Dictionary<string, (int X, int Y)> _personPositions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Guid, DateTimeOffset> _lastSeen = new(); // those currently on the board
    private readonly HashSet<Guid> _removed = []; // those taken off the board
    private readonly HashSet<Guid> _heardOnPresence = []; // present clients that sent Joined/Heartbeat to this tracker
    private readonly List<(Guid ClientId, string Person)> _replacedOnBoard = []; // announced by the next RemoveExpired

    /// <summary>How long the tracker keeps someone with no heartbeat: three missed 2 s heartbeats.</summary>
    public static readonly TimeSpan DefaultPresenceTimeout = TimeSpan.FromSeconds(6);

    public ContactTracker(TimeSpan? presenceTimeout = null) {
        PresenceTimeout = presenceTimeout ?? DefaultPresenceTimeout;
    }

    /// <summary>The expiry time. Also used to spot an old client's positions replayed after a restart.</summary>
    public TimeSpan PresenceTimeout { get; }

    public bool TryUpdatePosition(
        Guid clientId,
        string requestedPerson,
        int x,
        int y,
        DateTimeOffset movedAt,
        out string resolvedName,
        out IReadOnlyList<Contact> contactsMade) {
        // reject any in the _removed list, before naming, so a late position from a removed or
        // replaced client can't claim a name
        if (_removed.Contains(clientId)) {
            resolvedName = _assignedNames.TryGetValue(clientId, out var oldName) ? oldName : requestedPerson;
            contactsMade = []; // needs to be set
            return false;
        }

        AssignName(clientId, requestedPerson, movedAt, out resolvedName);

        // client never before seen should implicitly join
        _lastSeen.TryAdd(clientId, movedAt);

        var pos = (x, y);
        var contacts = new List<Contact>();

        // check if person first exists
        if (_personPositions.TryGetValue(resolvedName, out var oldPos)) { // then check if staying still
            if (pos == oldPos) {
                contactsMade = contacts;
                return false;
            }

            // remove person from previous square
            if (_gridOccupancy.TryGetValue(oldPos, out var occupants)) {
                occupants.Remove(resolvedName);
                if (occupants.Count == 0) _gridOccupancy.Remove(oldPos);
            }
        }

        // then place them on new one
        _personPositions[resolvedName] = pos;
        if (!_gridOccupancy.TryGetValue(pos, out var currentOccupants)) {
            currentOccupants = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _gridOccupancy[pos] = currentOccupants;
        }

        // record contacts with anyone already here
        foreach (var other in currentOccupants) {
            if (string.Equals(other, resolvedName, StringComparison.OrdinalIgnoreCase)) continue;

            var contactForPerson = new Contact(other, pos.Item1, pos.Item2, movedAt);
            var contactForOther = new Contact(resolvedName, pos.Item1, pos.Item2, movedAt);

            RecordContact(resolvedName, contactForPerson);
            RecordContact(other, contactForOther);

            contacts.Add(contactForPerson);
        }

        currentOccupants.Add(resolvedName);
        contactsMade = contacts;
        return true;
    }


    public IReadOnlyList<Contact> GetContacts(string person) {
        return _contactHistory.TryGetValue(person, out var history)
            ? history.OrderByDescending(c => c.MetAt).ToList()
            : [];
    }

    /// <summary>
    ///     FR-05: builds the exposure alerts for a flag, one per distinct contact of the flagged person.
    ///     Returns false when the tracker has never seen that name, so the caller can log a warning
    ///     and send nothing. A known person with no contacts returns true and no alerts.
    ///     Names are matched ignoring case.
    /// </summary>
    /// <param name="infectedPerson">The flagged person's name as the tracker resolved it.</param>
    public bool TryCreateAlerts(
        InfectionFlag flag,
        DateTimeOffset alertedAt,
        out string infectedPerson,
        out IReadOnlyList<ExposureAlert> alerts) {
        ArgumentNullException.ThrowIfNull(flag);

        var known = _assignedNames.Values
            .FirstOrDefault(name => string.Equals(name, flag.Person?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (known is null) {
            infectedPerson = flag.Person ?? string.Empty;
            alerts = [];
            return false;
        }

        infectedPerson = known;
        alerts = ExposureAlerts.Build(flag, known, GetContacts(known),
            name => TryGetClientIdFor(name, out var id) ? id : null, alertedAt);
        return true;
    }

    #region PRESENCE METHODS

    public void Join(Guid clientId, string requestedName, DateTimeOffset now, out string assignedName) {
        _removed.Remove(clientId); // remove if found
        AssignName(clientId, requestedName, now, out assignedName); // before it counts as present itself

        _lastSeen[clientId] = now;
        _heardOnPresence.Add(clientId);
    }

    public void Touch(Guid clientId, string personId, DateTimeOffset now) {
        if (!_lastSeen.ContainsKey(clientId)) {
            Join(clientId, personId, now, out _);
            return;
        }

        _lastSeen[clientId] = now;
        _heardOnPresence.Add(clientId);
    }

    public bool TryRemove(Guid clientId, out string person) {
        if (_removed.Contains(clientId) || !_assignedNames.TryGetValue(clientId, out person!)) {
            person = "";
            return false;
        }

        TakeOffBoard(clientId, person);
        return true;
    }

    /// <summary>
    ///     Removes everyone not seen for <paramref name="maxAge" />. Also returns any stale client that
    ///     was taken off the board because someone rejoined with its name, so the caller announces it.
    /// </summary>
    public IReadOnlyList<(Guid ClientId, string Person)> RemoveExpired(DateTimeOffset now, TimeSpan maxAge) {
        var maxPast = now - maxAge;
        var list = new List<(Guid ClientId, string Person)>(_replacedOnBoard);
        _replacedOnBoard.Clear();

        _lastSeen.Where(c => c.Value <= maxPast).ToList().ForEach(c => {
            if (TryRemove(c.Key, out var name)) list.Add((c.Key, name)); // name comes straight from TryRemove
        });

        return list;
    }

    #endregion

    #region PERSISTENCE (FR-08, TR-06)

    /// <summary>
    ///     Goes up by one whenever something that is saved changes: a new contact, or a new client id
    ///     given a name. The tracker saves when it differs from the revision it last saved.
    /// </summary>
    public long HistoryRevision { get; private set; }

    /// <summary>
    ///     A copy of what survives a restart: the names given to client ids (so queries, alerts and
    ///     renaming keep working for people no longer on the board) and every contact.
    ///     Who is on the board, and where, is not included.
    /// </summary>
    public ContactHistorySnapshot ExportHistory(DateTimeOffset savedAt) {
        var people = _assignedNames
            .Select(p => new KnownPerson(p.Key, p.Value))
            .OrderBy(p => p.Person, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var contacts = _contactHistory.ToDictionary(
            p => p.Key,
            p => (IReadOnlyList<Contact>)p.Value.OrderByDescending(c => c.MetAt).ToList(),
            StringComparer.OrdinalIgnoreCase);
        return new ContactHistorySnapshot(ContactHistorySnapshot.CurrentVersion, savedAt, people, contacts);
    }

    /// <summary>
    ///     Loads a saved history into a tracker that has not been used yet. Nobody is put on the board:
    ///     people re-join through presence. Entries with a missing name are skipped.
    /// </summary>
    /// <exception cref="InvalidOperationException">The tracker already has names or contacts.</exception>
    public void RestoreHistory(ContactHistorySnapshot snapshot) {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (_assignedNames.Count > 0 || _contactHistory.Count > 0)
            throw new InvalidOperationException("History can only be restored into a new tracker.");

        foreach (var known in snapshot.People ?? [])
            if (known is not null && !string.IsNullOrWhiteSpace(known.Person))
                _assignedNames[known.ClientId] = known.Person;

        foreach (var (person, contacts) in snapshot.Contacts ?? new Dictionary<string, IReadOnlyList<Contact>>()) {
            if (string.IsNullOrWhiteSpace(person)) continue;
            foreach (var contact in contacts ?? [])
                if (contact is not null && !string.IsNullOrWhiteSpace(contact.Person))
                    AddToHistory(person, contact);
        }
    }

    /// <summary>How many people have a contact history, and how many contact records there are in total.</summary>
    public (int People, int Records) HistoryCounts => (_contactHistory.Count, _contactHistory.Values.Sum(l => l.Count));

    /// <summary>How many client ids the tracker has given a name.</summary>
    public int KnownNameCount => _assignedNames.Count;

    #endregion

    #region PUBLIC HELPERS

    public bool IsGuidOnBoard(Guid id) => _assignedNames.TryGetValue(id, out var name) && // never joined
                                          _personPositions.TryGetValue(name, out _); // pos not tracked

    public bool IsPersonIdOnBoard(string personId) =>
        TryGetClientIdFor(personId, out var clientId) && IsGuidOnBoard(clientId);
    
    public bool IsPresent(Guid clientId) => _lastSeen.ContainsKey(clientId);

    #endregion

    #region PRIVATE HELPERS

    /// <summary>The client id the tracker gave a resolved name for, or null if the name is unknown.</summary>
    private bool TryGetClientIdFor(string person, out Guid guid) {
        guid = Guid.Empty;
        foreach (var (clientId, name) in _assignedNames)
            if (string.Equals(name, person, StringComparison.OrdinalIgnoreCase)) {
                guid = clientId;
                return true;
            }

        return false;
    }

    private void RecordContact(string person, Contact contact) {
        AddToHistory(person, contact);
        HistoryRevision++;
    }

    private void AddToHistory(string person, Contact contact) {
        if (!_contactHistory.TryGetValue(person, out var list)) {
            list = [];
            _contactHistory[person] = list;
        }

        list.Add(contact);
    }

    private void TakeOffBoard(Guid clientId, string person) {
        // take them off their square, if they have one yet
        if (_personPositions.Remove(person, out var position) &&
            _gridOccupancy.TryGetValue(position, out var occupants)) {
            occupants.Remove(person);
            if (occupants.Count == 0) _gridOccupancy.Remove(position);
        }

        _lastSeen.Remove(clientId);
        _heardOnPresence.Remove(clientId);
        _removed.Add(clientId);
    }

    /// <summary>
    ///     True when the client holding a name is on the board now, so nobody else may have that name.
    ///     A holder that is not present does not count. Nor does one that is present only because of
    ///     positions (no Joined or Heartbeat reached this tracker yet) last seen more than
    ///     <see cref="PresenceTimeout" /> before <paramref name="at" />: that is an old client's
    ///     position replayed from the durable queue after a restart, and it would expire anyway.
    /// </summary>
    private bool HolderBlocksName(Guid holder, DateTimeOffset at) {
        if (!_lastSeen.TryGetValue(holder, out var lastSeen)) return false;
        return _heardOnPresence.Contains(holder) || lastSeen > at - PresenceTimeout;
    }

    /// <summary>
    ///     Gives a client id a name. A client that already has one keeps it. Otherwise the requested
    ///     name is tried, then Name-2, Name-3 and so on: a name is taken only while the client holding
    ///     it is on the board. A name held by a client that is not (it left, expired, or nobody is on
    ///     the board yet after a restart) passes to the new client, with its contact history, and the
    ///     old client id is marked removed so its late positions are ignored.
    /// </summary>
    private void AssignName(Guid clientId, string requestedName, DateTimeOffset at, out string resolvedName) {
        if (_assignedNames.TryGetValue(clientId, out resolvedName!)) return;

        for (var suffix = 1; ; suffix++) {
            string candidate = suffix == 1 ? requestedName : $"{requestedName}-{suffix}";
            var holders = _assignedNames
                .Where(p => string.Equals(p.Value, candidate, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (holders.Any(h => HolderBlocksName(h.Key, at))) continue;

            foreach (var (holder, heldName) in holders) {
                // a stale holder still on the board is taken off it, and announced as expired
                if (_lastSeen.ContainsKey(holder)) _replacedOnBoard.Add((holder, heldName));
                TakeOffBoard(holder, heldName);
                _assignedNames.Remove(holder);
            }

            // keep the spelling the history already uses when taking a name over
            resolvedName = holders.Count > 0 ? holders[0].Value : candidate;
            _assignedNames[clientId] = resolvedName;
            HistoryRevision++;
            return;
        }
    }

    #endregion
}