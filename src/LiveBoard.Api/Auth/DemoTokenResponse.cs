namespace LiveBoard.Api.Auth;

public sealed record DemoTokenResponse(string AccessToken, DateTimeOffset ExpiresAt);
