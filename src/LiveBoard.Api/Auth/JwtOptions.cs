namespace LiveBoard.Api.Auth;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string SigningKey { get; init; } = "local-development-signing-key-32-bytes";

    public string Issuer { get; init; } = "LiveBoard";

    public string Audience { get; init; } = "LiveBoard";

    public int DemoTokenMinutes { get; init; } = 15;
}
