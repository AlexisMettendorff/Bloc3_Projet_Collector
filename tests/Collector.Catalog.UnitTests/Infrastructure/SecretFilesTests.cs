using Collector.ServiceDefaults.Security;
using Microsoft.Extensions.Configuration;
using Npgsql;
using RabbitMQ.Client;

namespace Collector.Catalog.UnitTests.Infrastructure;

/// <summary>Lecture des identifiants montés en fichiers (R-12). La rotation est testée en intégration.</summary>
public sealed class SecretFilesTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("collector-secrets-");

    private IConfiguration Configuration(bool withDirectory = true) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(withDirectory ? [new(SecretFiles.DirectoryKey, _directory.FullName)] : [])
            .Build();

    private void Write(string name, string content) =>
        File.WriteAllText(Path.Combine(_directory.FullName, name), content);

    [Fact]
    public void Disabled_without_directory_setting()
    {
        Assert.Null(SecretFiles.FromConfiguration(Configuration(withDirectory: false)));
    }

    [Fact]
    public async Task Reads_trimmed_content()
    {
        Write("db-password", "s3cret\n");
        var secrets = SecretFiles.FromConfiguration(Configuration())!;

        Assert.Equal("s3cret", secrets.Read("db-password"));
        Assert.Equal("s3cret", await secrets.ReadAsync("db-password", CancellationToken.None));
    }

    [Theory]
    [InlineData("../db-password")]
    [InlineData("sub/db-password")]
    [InlineData("")]
    public void Refuses_names_outside_the_directory(string name)
    {
        var secrets = SecretFiles.FromConfiguration(Configuration())!;

        Assert.Throws<ArgumentException>(() => secrets.Read(name));
    }

    [Fact]
    public void Missing_file_fails_loudly()
    {
        var secrets = SecretFiles.FromConfiguration(Configuration())!;

        Assert.Throws<FileNotFoundException>(() => secrets.Read(SecretFiles.DatabasePassword));
    }

    [Fact]
    public void Npgsql_username_comes_from_file()
    {
        Write(SecretFiles.DatabaseUsername, "catalog_app");
        var builder = new NpgsqlDataSourceBuilder("Host=pg;Database=catalog");

        builder.UseCollectorSecretFiles(Configuration());

        Assert.Equal("catalog_app", builder.ConnectionStringBuilder.Username);
        Assert.Null(builder.ConnectionStringBuilder.Password);
        using var dataSource = builder.Build(); // fournisseur de mot de passe accepté (aucun mot de passe en clair)
    }

    [Fact]
    public void Npgsql_unchanged_without_directory_setting()
    {
        var builder = new NpgsqlDataSourceBuilder("Host=pg;Database=catalog;Username=dev;Password=dev-only");

        builder.UseCollectorSecretFiles(Configuration(withDirectory: false));

        Assert.Equal("dev", builder.ConnectionStringBuilder.Username);
        Assert.Equal("dev-only", builder.ConnectionStringBuilder.Password);
    }

    [Fact]
    public async Task Amqp_credentials_are_read_at_each_connection()
    {
        Write(SecretFiles.AmqpUsername, "catalog");
        Write(SecretFiles.AmqpPassword, "first");
        var factory = new ConnectionFactory().UseCollectorSecretFiles(Configuration());

        var first = await factory.CredentialsProvider!.GetCredentialsAsync();
        Write(SecretFiles.AmqpPassword, "rotated");
        var second = await factory.CredentialsProvider.GetCredentialsAsync();

        Assert.Equal("catalog", first.UserName);
        Assert.Equal("first", first.Password);
        Assert.Equal("rotated", second.Password);
    }

    public void Dispose() => _directory.Delete(recursive: true);
}
