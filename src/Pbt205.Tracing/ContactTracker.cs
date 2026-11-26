namespace Pbt205.Tracing;

public sealed class ContactTracker {
    // Client identity resolution state
    private readonly Dictionary<Guid, string> _assignedNames = new();
    private readonly Dictionary<string, List<Contact>> _contactHistory = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(int X, int Y), HashSet<string>> _gridOccupancy = new();

    private readonly Dictionary<string, (int X, int Y)> _personPositions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Guid, DateTimeOffset> _lastSeen = new(); // those currently on the board
    private readonly HashSet<Guid> _removed = []; // those taken off the board

    public bool TryUpdatePosition(
        Guid clientId,
        string requestedPerson,
        int x,
        int y,
        DateTimeOffset movedAt,
        out string resolvedName,
        out IReadOnlyList<Contact> contactsMade) {
        AssignName(clientId, requestedPerson, out resolvedName); // changed from original to new helper

        // reject any in the _removed list
        if (_removed.Contains(clientId)) {
            contactsMade = []; // needs to be set
            return false;
        }
        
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
        _lastSeen[clientId] = now;

        AssignName(clientId, requestedName, out assignedName);
    }

    public void Touch(Guid clientId, string personId, DateTimeOffset now) {
        if (!_lastSeen.ContainsKey(clientId)) {
            Join(clientId, personId, now, out _);
            return;
        }

        _lastSeen[clientId] = now;
    }

    public bool TryRemove(Guid clientId, out string person) {
        if (_removed.Contains(clientId) || !_assignedNames.TryGetValue(clientId, out person!)) {
            person = "";
            return false;
        }

        // take them off their square, if they have one yet
        if (_personPositions.Remove(person, out var position) &&
            _gridOccupancy.TryGetValue(position, out var occupants)) {
            occupants.Remove(person);
            if (occupants.Count == 0) _gridOccupancy.Remove(position);
        }

        _lastSeen.Remove(clientId);
        _removed.Add(clientId);
        return true;
    }

    public IReadOnlyList<(Guid ClientId, string Person)> RemoveExpired(DateTimeOffset now, TimeSpan maxAge) {
        var maxPast = now - maxAge;
        var list = new List<(Guid ClientId, string Person)>();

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

    private string GetNextAvailableName(string baseName) {
        var takenNames = new HashSet<string>(_assignedNames.Values, StringComparer.OrdinalIgnoreCase);
        if (!takenNames.Contains(baseName))
            return baseName;

        var suffix = 2;
        while (takenNames.Contains($"{baseName}-{suffix}")) suffix++;

        return $"{baseName}-{suffix}";
    }

    /// <summary>
    /// Helper that assigns appropriate name string to person
    /// </summary>
    /// <param name="clientId"></param>
    /// <param name="resolvedName"></param>
    private void AssignName(Guid clientId, string requestedName, out string resolvedName) {
        // check if clientId already recorded
        if (_assignedNames.TryGetValue(clientId, out resolvedName!)) return; // otherwise get new name
        resolvedName = GetNextAvailableName(requestedName);
        _assignedNames[clientId] = resolvedName;
        HistoryRevision++;
    }

    #endregion
}