using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Collector.Testing;

/// <summary>Utilisateur de test, équivalent d'un compte du realm Keycloak.</summary>
public sealed record TestUser(string Id, string Username, params string[] Roles);

public static class TestUsers
{
    public static readonly TestUser Alice = new("4f6c3a9e-1111-4a5b-9c1d-000000000001", "alice", "seller", "buyer");
    public static readonly TestUser Bob = new("4f6c3a9e-2222-4a5b-9c1d-000000000002", "bob", "seller");
    public static readonly TestUser Claire = new("4f6c3a9e-3333-4a5b-9c1d-000000000003", "claire", "buyer");
    public static readonly TestUser David = new("4f6c3a9e-4444-4a5b-9c1d-000000000004", "david", "buyer");
    public static readonly TestUser Emma = new("4f6c3a9e-5555-4a5b-9c1d-000000000005", "emma", "buyer");

    public static TestUser ByName(string username) => username switch
    {
        "alice" => Alice,
        "bob" => Bob,
        "claire" => Claire,
        "david" => David,
        "emma" => Emma,
        _ => new TestUser($"4f6c3a9e-9999-4a5b-9c1d-{Math.Abs(username.GetHashCode(StringComparison.Ordinal)):D12}", username, "seller"),
    };
}

/// <summary>
/// Émet des jetons JWT de même forme que ceux de Keycloak (sub, preferred_username, roles, aud),
/// signés par une clé RSA de test. L'API les valide avec son vrai pipeline JwtBearer.
/// </summary>
public static class TestTokens
{
    public const string Issuer = "https://auth.collector.test/realms/collector";
    public const string Audience = "collector-api";

    private static readonly RSA Rsa = RSA.Create(2048);

    public static readonly RsaSecurityKey SigningKey = new(Rsa) { KeyId = "collector-test-key" };

    public static string Create(TestUser user, string audience = Audience, TimeSpan? lifetime = null)
    {
        ArgumentNullException.ThrowIfNull(user);
        var now = DateTime.UtcNow;
        var expires = now + (lifetime ?? TimeSpan.FromMinutes(5));
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audience,
            IssuedAt = lifetime is { } l && l < TimeSpan.Zero ? expires.AddMinutes(-5) : now,
            NotBefore = lifetime is { } l2 && l2 < TimeSpan.Zero ? expires.AddMinutes(-5) : now,
            Expires = expires,
            Claims = new Dictionary<string, object>
            {
                ["sub"] = user.Id,
                ["preferred_username"] = user.Username,
                ["roles"] = user.Roles,
            },
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.RsaSha256),
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
