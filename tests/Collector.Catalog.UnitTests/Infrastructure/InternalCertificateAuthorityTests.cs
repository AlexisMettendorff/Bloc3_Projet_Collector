using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Collector.ServiceDefaults.Security;
using Microsoft.Extensions.Configuration;

namespace Collector.Catalog.UnitTests.Infrastructure;

/// <summary>Flux internes (R-06) : seuls les certificats émis par l'AC interne, au bon nom, sont acceptés.</summary>
public sealed class InternalCertificateAuthorityTests : IDisposable
{
    private readonly X509Certificate2 _authority = CreateAuthority("Collector sandbox CA");
    private readonly X509Certificate2 _otherAuthority = CreateAuthority("Autre AC");

    [Fact]
    public void Certificate_issued_by_the_internal_authority_is_trusted()
    {
        using var server = Issue(_authority, "keycloak.identity.svc");

        Assert.True(InternalCertificateAuthority.IsTrusted(_authority, server, SslPolicyErrors.RemoteCertificateChainErrors));
    }

    [Fact]
    public void Certificate_issued_by_another_authority_is_rejected()
    {
        using var impostor = Issue(_otherAuthority, "keycloak.identity.svc");

        Assert.False(InternalCertificateAuthority.IsTrusted(_authority, impostor, SslPolicyErrors.RemoteCertificateChainErrors));
    }

    [Theory]
    [InlineData(SslPolicyErrors.RemoteCertificateNameMismatch)]
    [InlineData(SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateChainErrors)]
    [InlineData(SslPolicyErrors.RemoteCertificateNotAvailable)]
    public void Wrong_or_missing_server_name_is_rejected_even_with_a_trusted_chain(SslPolicyErrors errors)
    {
        using var server = Issue(_authority, "rabbitmq.messaging.svc");

        Assert.False(InternalCertificateAuthority.IsTrusted(_authority, server, errors));
    }

    [Fact]
    public void Missing_certificate_is_rejected() =>
        Assert.False(InternalCertificateAuthority.IsTrusted(_authority, null, SslPolicyErrors.None));

    [Fact]
    public void No_validator_without_configured_authority()
    {
        var configuration = new ConfigurationBuilder().Build();

        Assert.Null(InternalCertificateAuthority.CreateValidator(configuration));
    }

    [Fact]
    public void Validator_loads_the_authority_from_a_pem_file()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, _authority.ExportCertificatePem());
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection([new(InternalCertificateAuthority.ConfigurationKey, path)])
                .Build();
            using var server = Issue(_authority, "pg-rw.data.svc");

            var validator = InternalCertificateAuthority.CreateValidator(configuration);

            Assert.NotNull(validator);
            Assert.True(validator(this, server, null, SslPolicyErrors.RemoteCertificateChainErrors));
        }
        finally
        {
            File.Delete(path);
        }
    }

    public void Dispose()
    {
        _authority.Dispose();
        _otherAuthority.Dispose();
    }

    private static X509Certificate2 CreateAuthority(string name)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
    }

    private static X509Certificate2 Issue(X509Certificate2 authority, string dnsName)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={dnsName}", key, HashAlgorithmName.SHA256);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(dnsName);
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        return request.Create(authority, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30), RandomNumberGenerator.GetBytes(8));
    }
}
