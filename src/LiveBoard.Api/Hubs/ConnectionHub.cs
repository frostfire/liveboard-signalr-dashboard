using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace LiveBoard.Api.Hubs;

[Authorize]
public sealed class ConnectionHub : Hub
{
}
