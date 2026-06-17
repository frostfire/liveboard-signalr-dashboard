namespace LiveBoard.Api.Auth;

public sealed record DemoTokenRequest(
    string UserId = "demo-user",
    string OrgId = "demo-org",
    string DisplayName = "Demo User");
