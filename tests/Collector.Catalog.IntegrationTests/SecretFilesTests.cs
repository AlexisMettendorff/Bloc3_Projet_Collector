using System.Net;
using System.Net.Http.Json;
using Collector.ServiceDefaults.Security;
using Collector.Testing;
using Microsoft.AspNetCore.Hosting;
using Npgsql;

namespace Collector.Catalog.IntegrationTests;

/// <summary>
/// Secrets montés en fichiers (R-12, docs/08) : l'API se connecte avec une chaîne SANS identifiants, et une
/// rotation du mot de passe est prise en compte sans redémarrage.
/// </summary>
public sealed class SecretFilesTests(CatalogApiFixture fixture) : CatalogApiTestBase(fixture), IDisposable
{
    private const string Role = "catalog_app"; // compte de CatalogApiFactory
    private const string OriginalPassword = "test-only-pwd";
    private const string RotatedPassword = "rotated-test-only-pwd";
    // ALTER ROLE n'accepte pas de paramètre : requêtes constantes
    private const string RotateSql = "ALTER ROLE " + Role + " PASSWORD '" + RotatedPassword + "'";
    private const string RestoreSql = "ALTER ROLE " + Role + " PASSWORD '" + OriginalPassword + "'";
    private readonly DirectoryInfo _secrets = Directory.CreateTempSubdirectory("collector-secrets-");

    [Fact]
    public async Task Password_rotation_is_picked_up_without_restart()
    {
        var full = new NpgsqlConnectionStringBuilder(Api.DatabaseConnectionString);
        // Sans pool : chaque requête ouvre une connexion physique, comme le pool quand il en ajoute une
        var withoutCredentials = new NpgsqlConnectionStringBuilder(full.ConnectionString) { Username = null, Password = null, Pooling = false };
        Assert.Equal(Role, full.Username);
        await WriteSecretsAsync(OriginalPassword);

        await using var api = Api.WithWebHostBuilder(b => b
            .UseSetting("ConnectionStrings:Catalog", withoutCredentials.ConnectionString)
            .UseSetting(SecretFiles.DirectoryKey, _secrets.FullName));
        using var seller = TestAuthentication.Authorize(api.CreateClient(), TestUsers.Alice);

        try
        {
            using (var created = await seller.PostAsJsonAsync("/api/items", ItemRequests.Valid()))
            {
                Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            }

            // Rotation côté base (ce que fait CNPG quand le Secret change)
            await ExecuteAsync(full.ConnectionString, RotateSql);

            // Contrôle négatif : tant que le fichier n'est pas à jour, les nouvelles connexions sont refusées,
            // ce qui prouve que le mot de passe vient bien du fichier
            using (var refused = await seller.GetAsync(new Uri("/api/items", UriKind.Relative)))
            {
                Assert.False(refused.IsSuccessStatusCode, $"réponse inattendue : {refused.StatusCode}");
            }

            // Le kubelet met à jour le fichier monté : la connexion suivante relit le nouveau mot de passe
            await WriteSecretsAsync(RotatedPassword);
            using var afterRotation = await seller.PostAsJsonAsync("/api/items", ItemRequests.Valid());
            Assert.Equal(HttpStatusCode.Created, afterRotation.StatusCode);
        }
        finally
        {
            // Les autres tests de la collection utilisent le mot de passe d'origine
            var rotated = new NpgsqlConnectionStringBuilder(full.ConnectionString) { Password = RotatedPassword };
            await ExecuteAsync(rotated.ConnectionString, RestoreSql);
        }
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        // Connexion hors pool : elle ne doit pas survivre au changement de mot de passe
        var builder = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false };
        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task WriteSecretsAsync(string password)
    {
        // Comme un volume Secret : contenu brut, avec ou sans fin de ligne
        await File.WriteAllTextAsync(Path.Combine(_secrets.FullName, SecretFiles.DatabaseUsername), Role);
        await File.WriteAllTextAsync(Path.Combine(_secrets.FullName, SecretFiles.DatabasePassword), password + "\n");
    }

    public void Dispose() => _secrets.Delete(recursive: true);
}
