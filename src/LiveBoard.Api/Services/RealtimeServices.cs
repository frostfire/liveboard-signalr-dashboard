using System.Collections.Concurrent;
using System.Text.Json;
using LiveBoard.Api.Hubs;
using LiveBoard.Contracts.Realtime;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace LiveBoard.Api.Services;

public sealed record LiveBoardUser(string UserId, string OrgId, string DisplayName);

public sealed record CaseRoom(string OrgId, string CaseId);

public static class RealtimeGroups
{
    public static string Case(string orgId, string caseId) => $"org-{orgId}:case-{caseId}";
}

public interface ICaseAccessService
{
    Task<bool> CanAccessCaseAsync(string orgId, string caseId, CancellationToken cancellationToken);
}

public sealed class CaseAccessService : ICaseAccessService
{
    public Task<bool> CanAccessCaseAsync(string orgId, string caseId, CancellationToken cancellationToken)
    {
        if (caseId.StartsWith("blocked", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(false);
        }

        if (caseId.Contains(':', StringComparison.Ordinal) &&
            !caseId.StartsWith($"{orgId}:", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(false);
        }

        return Task.FromResult(true);
    }
}

public interface IPresenceTracker
{
    Task TrackConnectionAsync(string connectionId, LiveBoardUser user, CancellationToken cancellationToken);

    Task<IReadOnlyList<CaseRoom>> RemoveConnectionAsync(string connectionId, CancellationToken cancellationToken);

    Task JoinCaseAsync(string connectionId, LiveBoardUser user, string caseId, CancellationToken cancellationToken);

    Task LeaveCaseAsync(string connectionId, string orgId, string caseId, CancellationToken cancellationToken);

    Task MarkEditingAsync(string connectionId, LiveBoardUser user, string caseId, CancellationToken cancellationToken);

    Task StopEditingAsync(string connectionId, string orgId, string caseId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PresenceUser>> GetViewersAsync(string orgId, string caseId, CancellationToken cancellationToken);
}

public interface IRecoveryStore
{
    Task<string> AppendAsync(CaseRealtimeEvent realtimeEvent, CancellationToken cancellationToken);

    Task<RecoveryReadResult> ReadAfterAsync(string orgId, string caseId, string lastEventId, CancellationToken cancellationToken);
}

public sealed record RecoveryReadResult(IReadOnlyList<CaseRealtimeEvent> Events, bool CursorTooOld);

public interface ICaseSnapshotStore
{
    Task<CaseSnapshot?> GetAsync(string orgId, string caseId, CancellationToken cancellationToken);

    Task SetAsync(CaseSnapshot snapshot, CancellationToken cancellationToken);
}

public sealed class InMemoryCaseSnapshotStore : ICaseSnapshotStore
{
    private readonly ConcurrentDictionary<string, CaseSnapshot> snapshots = new();

    public Task<CaseSnapshot?> GetAsync(string orgId, string caseId, CancellationToken cancellationToken)
    {
        snapshots.TryGetValue($"{orgId}:{caseId}", out var snapshot);
        return Task.FromResult(snapshot);
    }

    public Task SetAsync(CaseSnapshot snapshot, CancellationToken cancellationToken)
    {
        snapshots[$"{snapshot.OrgId}:{snapshot.CaseId}"] = snapshot;
        return Task.CompletedTask;
    }
}

public sealed class InMemoryRecoveryStore(int maxEvents = 500) : IRecoveryStore
{
    private readonly ConcurrentDictionary<string, List<CaseRealtimeEvent>> streams = new();
    private long sequence;

    public Task<string> AppendAsync(CaseRealtimeEvent realtimeEvent, CancellationToken cancellationToken)
    {
        // Zero-pad the sequence so ordinal string comparison matches chronological order
        // even for multiple events within the same millisecond (e.g. "-09" sorts before "-10").
        var eventId = $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{Interlocked.Increment(ref sequence):D19}";
        var stored = realtimeEvent with
        {
            EventId = eventId,
            Snapshot = realtimeEvent.Snapshot is null ? null : realtimeEvent.Snapshot with { LastEventId = eventId },
            Transitioned = realtimeEvent.Transitioned is null ? null : realtimeEvent.Transitioned with { EventId = eventId },
            Conflict = realtimeEvent.Conflict is null ? null : realtimeEvent.Conflict with { EventId = eventId }
        };
        var list = streams.GetOrAdd(Key(realtimeEvent.OrgId, realtimeEvent.CaseId), _ => []);

        lock (list)
        {
            list.Add(stored);
            if (list.Count > maxEvents)
            {
                list.RemoveRange(0, list.Count - maxEvents);
            }
        }

        return Task.FromResult(eventId);
    }

    public Task<RecoveryReadResult> ReadAfterAsync(string orgId, string caseId, string lastEventId, CancellationToken cancellationToken)
    {
        if (!streams.TryGetValue(Key(orgId, caseId), out var list))
        {
            return Task.FromResult(new RecoveryReadResult([], CursorTooOld: false));
        }

        lock (list)
        {
            if (list.Count > 0 && string.CompareOrdinal(lastEventId, list[0].EventId) < 0)
            {
                return Task.FromResult(new RecoveryReadResult([], CursorTooOld: true));
            }

            var events = list
                .Where(item => string.CompareOrdinal(item.EventId, lastEventId) > 0)
                .ToArray();
            return Task.FromResult(new RecoveryReadResult(events, CursorTooOld: false));
        }
    }

    private static string Key(string orgId, string caseId) => $"{orgId}:{caseId}";
}

public sealed class InMemoryPresenceTracker : IPresenceTracker
{
    private readonly ConcurrentDictionary<string, ConnectionState> connections = new();
    private readonly ConcurrentDictionary<string, byte> editing = new();

    public Task TrackConnectionAsync(string connectionId, LiveBoardUser user, CancellationToken cancellationToken)
    {
        connections[connectionId] = new ConnectionState(user);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<CaseRoom>> RemoveConnectionAsync(string connectionId, CancellationToken cancellationToken)
    {
        if (!connections.TryRemove(connectionId, out var state))
        {
            return Task.FromResult<IReadOnlyList<CaseRoom>>([]);
        }

        foreach (var caseId in state.CaseIds)
        {
            editing.TryRemove(EditKey(state.User.OrgId, caseId, state.User.UserId), out _);
        }

        return Task.FromResult<IReadOnlyList<CaseRoom>>(state.CaseIds.Select(caseId => new CaseRoom(state.User.OrgId, caseId)).ToArray());
    }

    public Task JoinCaseAsync(string connectionId, LiveBoardUser user, string caseId, CancellationToken cancellationToken)
    {
        var state = connections.GetOrAdd(connectionId, _ => new ConnectionState(user));
        lock (state.CaseIds)
        {
            state.CaseIds.Add(caseId);
        }

        return Task.CompletedTask;
    }

    public Task LeaveCaseAsync(string connectionId, string orgId, string caseId, CancellationToken cancellationToken)
    {
        if (connections.TryGetValue(connectionId, out var state))
        {
            lock (state.CaseIds)
            {
                state.CaseIds.Remove(caseId);
            }

            editing.TryRemove(EditKey(orgId, caseId, state.User.UserId), out _);
        }

        return Task.CompletedTask;
    }

    public Task MarkEditingAsync(string connectionId, LiveBoardUser user, string caseId, CancellationToken cancellationToken)
    {
        editing[EditKey(user.OrgId, caseId, user.UserId)] = 0;
        return JoinCaseAsync(connectionId, user, caseId, cancellationToken);
    }

    public Task StopEditingAsync(string connectionId, string orgId, string caseId, CancellationToken cancellationToken)
    {
        if (connections.TryGetValue(connectionId, out var state))
        {
            editing.TryRemove(EditKey(orgId, caseId, state.User.UserId), out _);
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<PresenceUser>> GetViewersAsync(string orgId, string caseId, CancellationToken cancellationToken)
    {
        var viewers = connections.Values
            .Where(state =>
            {
                lock (state.CaseIds)
                {
                    return state.User.OrgId == orgId && state.CaseIds.Contains(caseId);
                }
            })
            .GroupBy(state => state.User.UserId)
            .Select(group =>
            {
                var user = group.First().User;
                return new PresenceUser(
                    user.UserId,
                    user.DisplayName,
                    editing.ContainsKey(EditKey(orgId, caseId, user.UserId)),
                    group.Count());
            })
            .OrderBy(user => user.DisplayName, StringComparer.Ordinal)
            .ToArray();

        return Task.FromResult<IReadOnlyList<PresenceUser>>(viewers);
    }

    private static string EditKey(string orgId, string caseId, string userId) => $"{orgId}:{caseId}:{userId}";

    private sealed class ConnectionState(LiveBoardUser user)
    {
        public LiveBoardUser User { get; } = user;

        public HashSet<string> CaseIds { get; } = [];
    }
}

public sealed class RedisOptions
{
    public const string SectionName = "Redis";

    public string ConnectionString { get; set; } = string.Empty;
}

public sealed class CaseFlowOptions
{
    public const string SectionName = "CaseFlow";

    public string SourceMode { get; set; } = "Fake";

    public string BaseUrl { get; set; } = string.Empty;
}

public interface ICaseEventSource
{
    Task<CaseSourceEvent> SimulateActivityAsync(CancellationToken cancellationToken);
}

public sealed record CaseSourceEvent(
    string OrgId,
    string CaseId,
    string Title,
    string FromStatus,
    string ToStatus,
    string ByUserId,
    string Etag,
    IReadOnlyList<FieldChange> Changes,
    DateTimeOffset OccurredAt);

public sealed class FakeCaseEventSource : ICaseEventSource
{
    private readonly string[] statuses = ["Submitted", "InReview", "Approved", "Closed"];
    private int index;

    public Task<CaseSourceEvent> SimulateActivityAsync(CancellationToken cancellationToken)
    {
        var next = Interlocked.Increment(ref index);
        var from = statuses[(next - 1) % statuses.Length];
        var to = statuses[next % statuses.Length];
        var caseId = $"CASE-{1000 + (next % 3)}";

        return Task.FromResult(new CaseSourceEvent(
            "demo-org",
            caseId,
            $"Case {caseId}",
            from,
            to,
            next % 2 == 0 ? "avery" : "morgan",
            $"v{next + 1}",
            [new FieldChange("status", from, to)],
            DateTimeOffset.UtcNow));
    }
}

public sealed class HttpCaseEventSource(HttpClient httpClient) : ICaseEventSource
{
    public Task<CaseSourceEvent> SimulateActivityAsync(CancellationToken cancellationToken)
    {
        _ = httpClient;
        throw new InvalidOperationException("HTTP CaseFlow polling is configured for hosted use and is not available in local simulation.");
    }
}

public interface ICaseEventConsumer
{
    Task<CaseRealtimeEvent> PublishAsync(CaseSourceEvent sourceEvent, CancellationToken cancellationToken);
}

public sealed class CaseEventConsumer(
    IRecoveryStore recovery,
    ICaseSnapshotStore snapshots,
    IHubContext<CaseHub, ICaseClient> hubContext) : ICaseEventConsumer
{
    public async Task<CaseRealtimeEvent> PublishAsync(CaseSourceEvent sourceEvent, CancellationToken cancellationToken)
    {
        var placeholderId = "0-0";
        var transitioned = new CaseTransitionedMessage(
            placeholderId,
            sourceEvent.CaseId,
            sourceEvent.OrgId,
            sourceEvent.FromStatus,
            sourceEvent.ToStatus,
            sourceEvent.ByUserId,
            sourceEvent.OccurredAt);
        var snapshot = new CaseSnapshot(
            sourceEvent.CaseId,
            sourceEvent.OrgId,
            sourceEvent.ToStatus,
            sourceEvent.Etag,
            sourceEvent.Title,
            sourceEvent.OccurredAt,
            sourceEvent.ByUserId,
            placeholderId);
        var conflict = new EditConflictMessage(
            placeholderId,
            sourceEvent.CaseId,
            sourceEvent.OrgId,
            sourceEvent.Etag,
            sourceEvent.ByUserId,
            sourceEvent.Changes,
            sourceEvent.OccurredAt);
        var realtimeEvent = new CaseRealtimeEvent(
            placeholderId,
            sourceEvent.CaseId,
            sourceEvent.OrgId,
            "case.transitioned",
            sourceEvent.OccurredAt,
            snapshot,
            transitioned,
            Conflict: conflict);
        var eventId = await recovery.AppendAsync(realtimeEvent, cancellationToken);
        var storedSnapshot = snapshot with { LastEventId = eventId };
        var storedTransition = transitioned with { EventId = eventId };
        var storedConflict = conflict with { EventId = eventId };
        var storedEvent = realtimeEvent with
        {
            EventId = eventId,
            Snapshot = storedSnapshot,
            Transitioned = storedTransition,
            Conflict = storedConflict
        };

        await snapshots.SetAsync(storedSnapshot, cancellationToken);
        var group = RealtimeGroups.Case(sourceEvent.OrgId, sourceEvent.CaseId);
        await hubContext.Clients.Group(group).CaseTransitioned(storedTransition);
        await hubContext.Clients.Group(group).CaseUpdated(storedSnapshot);
        await hubContext.Clients.Group(group).EditConflict(storedConflict);

        return storedEvent;
    }
}

public sealed class FakeCaseEventHostedService(
    ICaseEventSource source,
    ICaseEventConsumer consumer,
    IOptions<CaseFlowOptions> options,
    ILogger<FakeCaseEventHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!string.Equals(options.Value.SourceMode, "Fake", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(8));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var sourceEvent = await source.SimulateActivityAsync(stoppingToken);
                await consumer.PublishAsync(sourceEvent, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Fake case event generation failed.");
            }
        }
    }
}

public sealed class RedisCaseSnapshotStore(IConnectionMultiplexer redis) : ICaseSnapshotStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IDatabase database = redis.GetDatabase();

    public async Task<CaseSnapshot?> GetAsync(string orgId, string caseId, CancellationToken cancellationToken)
    {
        var value = await database.StringGetAsync(Key(orgId, caseId));
        return value.HasValue ? JsonSerializer.Deserialize<CaseSnapshot>(value.ToString(), JsonOptions) : null;
    }

    public async Task SetAsync(CaseSnapshot snapshot, CancellationToken cancellationToken)
    {
        await database.StringSetAsync(Key(snapshot.OrgId, snapshot.CaseId), JsonSerializer.Serialize(snapshot, JsonOptions), TimeSpan.FromHours(24));
    }

    private static string Key(string orgId, string caseId) => $"liveboard:org:{orgId}:case:{caseId}:snapshot";
}

public sealed class RedisRecoveryStore(IConnectionMultiplexer redis) : IRecoveryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IDatabase database = redis.GetDatabase();

    public async Task<string> AppendAsync(CaseRealtimeEvent realtimeEvent, CancellationToken cancellationToken)
    {
        var values = new NameValueEntry[]
        {
            new("payload", JsonSerializer.Serialize(realtimeEvent, JsonOptions))
        };
        var key = Key(realtimeEvent.OrgId, realtimeEvent.CaseId);
        var eventId = await database.StreamAddAsync(key, values, maxLength: 500, useApproximateMaxLength: true);
        await database.KeyExpireAsync(key, TimeSpan.FromHours(24));
        return eventId!;
    }

    public async Task<RecoveryReadResult> ReadAfterAsync(string orgId, string caseId, string lastEventId, CancellationToken cancellationToken)
    {
        var key = Key(orgId, caseId);
        var first = await database.StreamRangeAsync(key, "-", "+", count: 1);
        if (first.Length > 0 && string.CompareOrdinal(lastEventId, first[0].Id!) < 0)
        {
            return new RecoveryReadResult([], CursorTooOld: true);
        }

        var entries = await database.StreamReadAsync(key, lastEventId);
        var events = entries
            .Select(entry =>
            {
                var payload = entry.Values.First(value => value.Name == "payload").Value.ToString();
                var item = JsonSerializer.Deserialize<CaseRealtimeEvent>(payload, JsonOptions)!;
                var eventId = entry.Id.ToString();
                return item with
                {
                    EventId = eventId,
                    Snapshot = item.Snapshot is null ? null : item.Snapshot with { LastEventId = eventId },
                    Transitioned = item.Transitioned is null ? null : item.Transitioned with { EventId = eventId },
                    Conflict = item.Conflict is null ? null : item.Conflict with { EventId = eventId }
                };
            })
            .ToArray();
        return new RecoveryReadResult(events, CursorTooOld: false);
    }

    private static string Key(string orgId, string caseId) => $"liveboard:org:{orgId}:case:{caseId}:events";
}

public sealed class RedisPresenceTracker(IConnectionMultiplexer redis) : IPresenceTracker
{
    private static readonly TimeSpan PresenceTtl = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan EditingTtl = TimeSpan.FromSeconds(15);
    private readonly IDatabase database = redis.GetDatabase();

    public async Task TrackConnectionAsync(string connectionId, LiveBoardUser user, CancellationToken cancellationToken)
    {
        await database.HashSetAsync(ConnKey(connectionId),
        [
            new HashEntry("userId", user.UserId),
            new HashEntry("orgId", user.OrgId),
            new HashEntry("displayName", user.DisplayName)
        ]);
        await database.KeyExpireAsync(ConnKey(connectionId), PresenceTtl);
    }

    public async Task<IReadOnlyList<CaseRoom>> RemoveConnectionAsync(string connectionId, CancellationToken cancellationToken)
    {
        var hash = await database.HashGetAllAsync(ConnKey(connectionId));
        if (hash.Length == 0)
        {
            return [];
        }

        var orgId = hash.First(entry => entry.Name == "orgId").Value.ToString();
        var userId = hash.First(entry => entry.Name == "userId").Value.ToString();
        var cases = await database.SetMembersAsync(ConnCasesKey(connectionId));
        var rooms = new List<CaseRoom>();

        foreach (var caseIdValue in cases)
        {
            var caseId = caseIdValue.ToString();
            await LeaveCaseKeysAsync(connectionId, orgId, userId, caseId);
            rooms.Add(new CaseRoom(orgId, caseId));
        }

        await database.KeyDeleteAsync([ConnKey(connectionId), ConnCasesKey(connectionId)]);
        return rooms;
    }

    public async Task JoinCaseAsync(string connectionId, LiveBoardUser user, string caseId, CancellationToken cancellationToken)
    {
        await RefreshConnectionAsync(connectionId);
        await database.SetAddAsync(ConnCasesKey(connectionId), caseId);
        await database.SetAddAsync(ViewersKey(user.OrgId, caseId), user.UserId);
        await database.SetAddAsync(ViewerConnectionsKey(user.OrgId, caseId, user.UserId), connectionId);
        await ExpirePresenceKeys(connectionId, user.OrgId, caseId, user.UserId);
    }

    public async Task LeaveCaseAsync(string connectionId, string orgId, string caseId, CancellationToken cancellationToken)
    {
        var userId = (await database.HashGetAsync(ConnKey(connectionId), "userId")).ToString();
        if (!string.IsNullOrWhiteSpace(userId))
        {
            await LeaveCaseKeysAsync(connectionId, orgId, userId, caseId);
        }
    }

    public async Task MarkEditingAsync(string connectionId, LiveBoardUser user, string caseId, CancellationToken cancellationToken)
    {
        await JoinCaseAsync(connectionId, user, caseId, cancellationToken);
        await database.StringSetAsync(EditingKey(user.OrgId, caseId, user.UserId), user.DisplayName, EditingTtl);
    }

    public async Task StopEditingAsync(string connectionId, string orgId, string caseId, CancellationToken cancellationToken)
    {
        var userId = (await database.HashGetAsync(ConnKey(connectionId), "userId")).ToString();
        if (!string.IsNullOrWhiteSpace(userId))
        {
            await database.KeyDeleteAsync(EditingKey(orgId, caseId, userId));
        }
    }

    public async Task<IReadOnlyList<PresenceUser>> GetViewersAsync(string orgId, string caseId, CancellationToken cancellationToken)
    {
        var userIds = await database.SetMembersAsync(ViewersKey(orgId, caseId));
        var viewers = new List<PresenceUser>();

        foreach (var userIdValue in userIds)
        {
            var userId = userIdValue.ToString();
            var connections = await database.SetMembersAsync(ViewerConnectionsKey(orgId, caseId, userId));
            if (connections.Length == 0)
            {
                await database.SetRemoveAsync(ViewersKey(orgId, caseId), userId);
                continue;
            }

            var displayName = userId;
            foreach (var connection in connections)
            {
                var name = await database.HashGetAsync(ConnKey(connection!), "displayName");
                if (name.HasValue)
                {
                    displayName = name.ToString();
                    break;
                }
            }

            viewers.Add(new PresenceUser(
                userId,
                displayName,
                await database.KeyExistsAsync(EditingKey(orgId, caseId, userId)),
                connections.Length));
        }

        return viewers.OrderBy(user => user.DisplayName, StringComparer.Ordinal).ToArray();
    }

    private async Task LeaveCaseKeysAsync(string connectionId, string orgId, string userId, string caseId)
    {
        await database.SetRemoveAsync(ConnCasesKey(connectionId), caseId);
        await database.SetRemoveAsync(ViewerConnectionsKey(orgId, caseId, userId), connectionId);
        if (await database.SetLengthAsync(ViewerConnectionsKey(orgId, caseId, userId)) == 0)
        {
            await database.SetRemoveAsync(ViewersKey(orgId, caseId), userId);
            await database.KeyDeleteAsync([ViewerConnectionsKey(orgId, caseId, userId), EditingKey(orgId, caseId, userId)]);
        }
    }

    private async Task RefreshConnectionAsync(string connectionId)
    {
        await database.KeyExpireAsync(ConnKey(connectionId), PresenceTtl);
        await database.KeyExpireAsync(ConnCasesKey(connectionId), PresenceTtl);
    }

    private async Task ExpirePresenceKeys(string connectionId, string orgId, string caseId, string userId)
    {
        await RefreshConnectionAsync(connectionId);
        await database.KeyExpireAsync(ViewersKey(orgId, caseId), PresenceTtl);
        await database.KeyExpireAsync(ViewerConnectionsKey(orgId, caseId, userId), PresenceTtl);
    }

    private static string ConnKey(string connectionId) => $"liveboard:conn:{connectionId}";

    private static string ConnCasesKey(string connectionId) => $"liveboard:conn:{connectionId}:cases";

    private static string ViewersKey(string orgId, string caseId) => $"liveboard:org:{orgId}:case:{caseId}:viewers";

    private static string ViewerConnectionsKey(string orgId, string caseId, string userId) => $"liveboard:org:{orgId}:case:{caseId}:viewer:{userId}:connections";

    private static string EditingKey(string orgId, string caseId, string userId) => $"liveboard:org:{orgId}:case:{caseId}:editing:{userId}";
}
