namespace LiveBoard.Contracts.Realtime;

public interface ICaseClient
{
    Task CaseUpdated(CaseSnapshot message);

    Task CaseTransitioned(CaseTransitionedMessage message);

    Task PresenceChanged(PresenceChangedMessage message);

    Task EditConflict(EditConflictMessage message);

    Task RecoveryEvents(IReadOnlyList<CaseRealtimeEvent> events);
}

public sealed record CaseSnapshot(
    string CaseId,
    string OrgId,
    string Status,
    string Etag,
    string Title,
    DateTimeOffset UpdatedAt,
    string UpdatedByUserId,
    string LastEventId);

public sealed record CaseTransitionedMessage(
    string EventId,
    string CaseId,
    string OrgId,
    string FromStatus,
    string ToStatus,
    string ByUserId,
    DateTimeOffset OccurredAt);

public sealed record PresenceChangedMessage(
    string CaseId,
    string OrgId,
    IReadOnlyList<PresenceUser> Viewers,
    DateTimeOffset OccurredAt);

public sealed record PresenceUser(
    string UserId,
    string DisplayName,
    bool IsEditing,
    int ConnectionCount);

public sealed record EditConflictMessage(
    string EventId,
    string CaseId,
    string OrgId,
    string CurrentEtag,
    string ChangedByUserId,
    IReadOnlyList<FieldChange> Changes,
    DateTimeOffset OccurredAt);

public sealed record FieldChange(string Field, string? Before, string? After);

public sealed record CaseRealtimeEvent(
    string EventId,
    string CaseId,
    string OrgId,
    string Type,
    DateTimeOffset OccurredAt,
    CaseSnapshot? Snapshot = null,
    CaseTransitionedMessage? Transitioned = null,
    PresenceChangedMessage? Presence = null,
    EditConflictMessage? Conflict = null);
