using System.Security.Claims;
using LiveBoard.Api.Services;
using LiveBoard.Contracts.Realtime;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace LiveBoard.Api.Hubs;

[Authorize]
public sealed class CaseHub(
    ICaseAccessService caseAccess,
    IPresenceTracker presence,
    IRecoveryStore recovery,
    ICaseSnapshotStore snapshots) : Hub<ICaseClient>
{
    public override async Task OnConnectedAsync()
    {
        var user = CurrentUser();
        await presence.TrackConnectionAsync(Context.ConnectionId, user, Context.ConnectionAborted);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var changedRooms = await presence.RemoveConnectionAsync(Context.ConnectionId, CancellationToken.None);

        foreach (var room in changedRooms)
        {
            await BroadcastPresenceAsync(room.OrgId, room.CaseId, CancellationToken.None);
        }

        await base.OnDisconnectedAsync(exception);
    }

    public async Task JoinCase(string caseId, string? lastEventId)
    {
        var user = CurrentUser();
        await EnsureCanAccessCase(user.OrgId, caseId);

        var groupName = RealtimeGroups.Case(user.OrgId, caseId);
        await Groups.AddToGroupAsync(Context.ConnectionId, groupName, Context.ConnectionAborted);
        await presence.JoinCaseAsync(Context.ConnectionId, user, caseId, Context.ConnectionAborted);
        await BroadcastPresenceAsync(user.OrgId, caseId, Context.ConnectionAborted);

        if (!string.IsNullOrWhiteSpace(lastEventId))
        {
            await SendCatchUpAsync(user.OrgId, caseId, lastEventId, Context.ConnectionAborted);
        }
        else if (await snapshots.GetAsync(user.OrgId, caseId, Context.ConnectionAborted) is { } snapshot)
        {
            await Clients.Caller.CaseUpdated(snapshot);
        }
    }

    public async Task LeaveCase(string caseId)
    {
        var user = CurrentUser();
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, RealtimeGroups.Case(user.OrgId, caseId), Context.ConnectionAborted);
        await presence.LeaveCaseAsync(Context.ConnectionId, user.OrgId, caseId, Context.ConnectionAborted);
        await BroadcastPresenceAsync(user.OrgId, caseId, Context.ConnectionAborted);
    }

    public async Task CatchUp(string caseId, string lastEventId)
    {
        var user = CurrentUser();
        await EnsureCanAccessCase(user.OrgId, caseId);
        await SendCatchUpAsync(user.OrgId, caseId, lastEventId, Context.ConnectionAborted);
    }

    public async Task JoinPresence(string caseId)
    {
        var user = CurrentUser();
        await EnsureCanAccessCase(user.OrgId, caseId);
        await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Case(user.OrgId, caseId), Context.ConnectionAborted);
        await presence.JoinCaseAsync(Context.ConnectionId, user, caseId, Context.ConnectionAborted);
        await BroadcastPresenceAsync(user.OrgId, caseId, Context.ConnectionAborted);
    }

    public Task LeavePresence(string caseId) => LeaveCase(caseId);

    public async Task EditingHeartbeat(string caseId)
    {
        var user = CurrentUser();
        await EnsureCanAccessCase(user.OrgId, caseId);
        await presence.MarkEditingAsync(Context.ConnectionId, user, caseId, Context.ConnectionAborted);
        await BroadcastPresenceAsync(user.OrgId, caseId, Context.ConnectionAborted);
    }

    public async Task StopEditing(string caseId)
    {
        var user = CurrentUser();
        await presence.StopEditingAsync(Context.ConnectionId, user.OrgId, caseId, Context.ConnectionAborted);
        await BroadcastPresenceAsync(user.OrgId, caseId, Context.ConnectionAborted);
    }

    private async Task SendCatchUpAsync(string orgId, string caseId, string lastEventId, CancellationToken cancellationToken)
    {
        var result = await recovery.ReadAfterAsync(orgId, caseId, lastEventId, cancellationToken);
        if (result.CursorTooOld)
        {
            if (await snapshots.GetAsync(orgId, caseId, cancellationToken) is { } snapshot)
            {
                await Clients.Caller.CaseUpdated(snapshot);
            }

            return;
        }

        await Clients.Caller.RecoveryEvents(result.Events);
    }

    private async Task BroadcastPresenceAsync(string orgId, string caseId, CancellationToken cancellationToken)
    {
        var viewers = await presence.GetViewersAsync(orgId, caseId, cancellationToken);
        await Clients.Group(RealtimeGroups.Case(orgId, caseId)).PresenceChanged(
            new PresenceChangedMessage(caseId, orgId, viewers, DateTimeOffset.UtcNow));
    }

    private async Task EnsureCanAccessCase(string orgId, string caseId)
    {
        if (!await caseAccess.CanAccessCaseAsync(orgId, caseId, Context.ConnectionAborted))
        {
            throw new HubException("Case room access denied.");
        }
    }

    private LiveBoardUser CurrentUser()
    {
        var principal = Context.User ?? throw new HubException("Missing authenticated user.");
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? principal.FindFirstValue("sub")
            ?? throw new HubException("Missing user id claim.");
        var orgId = principal.FindFirstValue("org") ?? throw new HubException("Missing org claim.");
        var displayName = principal.FindFirstValue(ClaimTypes.Name) ?? userId;

        return new LiveBoardUser(userId, orgId, displayName);
    }
}
