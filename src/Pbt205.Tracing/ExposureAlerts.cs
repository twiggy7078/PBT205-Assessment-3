namespace Pbt205.Tracing;

/// <summary>
/// FR-05: turns an infected person's contact history into exposure alerts.
///
/// Rules (docs/message-contracts.md v2, "Alert"):
/// * One alert per distinct person in the history, however many times they met (TC-05).
/// * Each alert carries the most recent contact (when and where) and how many contacts there were.
/// * Alerts are not transitive: only the infected person's own contacts are alerted.
/// * A contact whose client id is unknown cannot be routed, so it is skipped.
/// </summary>
public static class ExposureAlerts
{
    /// <param name="flag">The flag being acted on.</param>
    /// <param name="infectedPerson">The infected person's resolved name, as the tracker knows it.</param>
    /// <param name="history">The infected person's contacts, in any order.</param>
    /// <param name="clientIdFor">Looks up the client id for a resolved name, or null when unknown.</param>
    /// <param name="alertedAt">The time stamped on every alert.</param>
    /// <returns>Alerts ordered by most recent contact first, then by name.</returns>
    public static IReadOnlyList<ExposureAlert> Build(
        InfectionFlag flag,
        string infectedPerson,
        IEnumerable<Contact> history,
        Func<string, Guid?> clientIdFor,
        DateTimeOffset alertedAt)
    {
        ArgumentNullException.ThrowIfNull(flag);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(clientIdFor);

        var alerts = new List<ExposureAlert>();
        IEnumerable<IGrouping<string, Contact>> byPerson = history
            .Where(c => !string.IsNullOrWhiteSpace(c.Person))
            .Where(c => !string.Equals(c.Person, infectedPerson, StringComparison.OrdinalIgnoreCase))
            .GroupBy(c => c.Person, StringComparer.OrdinalIgnoreCase);

        foreach (IGrouping<string, Contact> group in byPerson)
        {
            Contact latest = group.MaxBy(c => c.MetAt)!;
            if (clientIdFor(latest.Person) is not Guid clientId)
            {
                continue;
            }

            alerts.Add(new ExposureAlert(
                AlertId: Guid.NewGuid(),
                FlagId: flag.FlagId,
                ClientId: clientId,
                Person: latest.Person,
                InfectedPerson: infectedPerson,
                LastContactAt: latest.MetAt,
                X: latest.X,
                Y: latest.Y,
                ContactCount: group.Count(),
                AlertedAt: alertedAt));
        }

        return alerts
            .OrderByDescending(a => a.LastContactAt)
            .ThenBy(a => a.Person, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
