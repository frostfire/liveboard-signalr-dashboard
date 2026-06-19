using System.Net.Http.Headers;
using System.Net.Http.Json;
using LiveBoard.Api.Auth;
using LiveBoard.Api.Services;
using LiveBoard.Contracts.Realtime;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LiveBoard.Api.Tests;

public sealed class CaseHubTests
{
    [Fact]
    public async Task JoinCaseRejectsDifferentOrgRoom()
    {
        await using var factory = CreateFactory();
        await using var connection = await CreateStartedConnection(factory, new DemoTokenRequest(UserId: "u1", OrgId: "org-a"));

        await Assert.ThrowsAsync<HubException>(() => connection.InvokeAsync("JoinCase", "org-b:case-1", null));
    }

    [Fact]
    public async Task CaseUpdatedReachesRoomMembers()
    {
        await using var factory = CreateFactory();
        await using var connection = await CreateStartedConnection(factory, new DemoTokenRequest(UserId: "u1", OrgId: "demo-org"));
        var updated = new TaskCompletionSource<CaseSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<CaseSnapshot>("CaseUpdated", snapshot => updated.TrySetResult(snapshot));

        await connection.InvokeAsync("JoinCase", "CASE-1001", null);
        await SimulateActivity(factory, "u1", "demo-org");

        var snapshot = await updated.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("CASE-1001", snapshot.CaseId);
        Assert.Equal("demo-org", snapshot.OrgId);
        Assert.False(string.IsNullOrWhiteSpace(snapshot.LastEventId));
    }

    [Fact]
    public async Task PresenceChangedBroadcastsViewers()
    {
        await using var factory = CreateFactory();
        await using var first = await CreateStartedConnection(factory, new DemoTokenRequest(UserId: "u1", OrgId: "demo-org", DisplayName: "Morgan"));
        await using var second = await CreateStartedConnection(factory, new DemoTokenRequest(UserId: "u2", OrgId: "demo-org", DisplayName: "Avery"));
        var changed = new TaskCompletionSource<PresenceChangedMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        second.On<PresenceChangedMessage>("PresenceChanged", message =>
        {
            if (message.Viewers.Count == 2)
            {
                changed.TrySetResult(message);
            }
        });

        await second.InvokeAsync("JoinPresence", "CASE-42");
        await first.InvokeAsync("JoinPresence", "CASE-42");

        var presence = await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains(presence.Viewers, viewer => viewer.UserId == "u1");
        Assert.Contains(presence.Viewers, viewer => viewer.UserId == "u2");
    }

    [Fact]
    public async Task CursorTooOldSendsFreshBaseline()
    {
        await using var factory = CreateFactory(services =>
        {
            services.RemoveAll<IRecoveryStore>();
            services.AddSingleton<IRecoveryStore>(_ => new InMemoryRecoveryStore(maxEvents: 1));
        });
        var consumer = factory.Services.GetRequiredService<ICaseEventConsumer>();
        var oldEvent = await consumer.PublishAsync(SourceEvent("Submitted", "InReview", "v2"), CancellationToken.None);
        var latestEvent = await consumer.PublishAsync(SourceEvent("InReview", "Approved", "v3"), CancellationToken.None);
        await using var connection = await CreateStartedConnection(factory, new DemoTokenRequest(UserId: "u1", OrgId: "demo-org"));
        var updated = new TaskCompletionSource<CaseSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var recovery = new TaskCompletionSource<IReadOnlyList<CaseRealtimeEvent>>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<CaseSnapshot>("CaseUpdated", snapshot => updated.TrySetResult(snapshot));
        connection.On<IReadOnlyList<CaseRealtimeEvent>>("RecoveryEvents", events => recovery.TrySetResult(events));

        await connection.InvokeAsync("JoinCase", "CASE-99", oldEvent.EventId);

        var snapshot = await updated.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Approved", snapshot.Status);
        Assert.Equal(latestEvent.EventId, snapshot.LastEventId);
        Assert.False(recovery.Task.IsCompleted);
    }

    private static CaseSourceEvent SourceEvent(string from, string to, string etag)
    {
        return new CaseSourceEvent(
            "demo-org",
            "CASE-99",
            "Case CASE-99",
            from,
            to,
            "u1",
            etag,
            [new FieldChange("status", from, to)],
            DateTimeOffset.UtcNow);
    }

    private static WebApplicationFactory<Program> CreateFactory(Action<IServiceCollection>? configureServices = null)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Jwt:SigningKey", "test-signing-key-with-at-least-32-bytes");
            builder.UseSetting("Jwt:Issuer", "LiveBoard.Tests");
            builder.UseSetting("Jwt:Audience", "LiveBoard.Tests");
            builder.UseSetting("CaseFlow:SourceMode", "Test");
            builder.ConfigureTestServices(services => configureServices?.Invoke(services));
        });
    }

    private static async Task<HubConnection> CreateStartedConnection(WebApplicationFactory<Program> factory, DemoTokenRequest request)
    {
        var token = await GetToken(factory, request);
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/cases"), options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();

        await connection.StartAsync();
        return connection;
    }

    private static async Task<string> GetToken(WebApplicationFactory<Program> factory, DemoTokenRequest request)
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/auth/demo-token", request);
        response.EnsureSuccessStatusCode();
        var token = await response.Content.ReadFromJsonAsync<DemoTokenResponse>();
        Assert.NotNull(token);
        return token.AccessToken;
    }

    private static async Task SimulateActivity(WebApplicationFactory<Program> factory, string userId, string orgId)
    {
        var client = factory.CreateClient();
        var token = await GetToken(factory, new DemoTokenRequest(userId, orgId));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.PostAsync("/cases/simulate", content: null);
        response.EnsureSuccessStatusCode();
    }
}
