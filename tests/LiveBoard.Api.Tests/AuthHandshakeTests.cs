using System.Net;
using System.Net.Http.Json;
using LiveBoard.Api.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;

namespace LiveBoard.Api.Tests;

public sealed class AuthHandshakeTests
{
    [Fact]
    public async Task DemoTokenAllowsSignalRConnection()
    {
        await using var factory = CreateFactory();
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/auth/demo-token", new DemoTokenRequest());
        response.EnsureSuccessStatusCode();
        var token = await response.Content.ReadFromJsonAsync<DemoTokenResponse>();

        Assert.NotNull(token);

        await using var connection = CreateConnection(factory, token.AccessToken);
        await connection.StartAsync();

        Assert.Equal(HubConnectionState.Connected, connection.State);
    }

    [Fact]
    public async Task MissingTokenRejectsSignalRConnection()
    {
        await using var factory = CreateFactory();
        await using var connection = CreateConnection(factory, accessToken: null);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => connection.StartAsync());

        Assert.Equal(HttpStatusCode.Unauthorized, exception.StatusCode);
    }

    private static WebApplicationFactory<Program> CreateFactory()
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Jwt:SigningKey", "test-signing-key-with-at-least-32-bytes");
            builder.UseSetting("Jwt:Issuer", "LiveBoard.Tests");
            builder.UseSetting("Jwt:Audience", "LiveBoard.Tests");
        });
    }

    private static HubConnection CreateConnection(WebApplicationFactory<Program> factory, string? accessToken)
    {
        return new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/connection"), options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();

                if (accessToken is not null)
                {
                    options.AccessTokenProvider = () => Task.FromResult<string?>(accessToken);
                }
            })
            .Build();
    }
}
