using DeployForge.Infrastructure.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DeployForge.UnitTests;

public class RuntimeTests
{
    [Fact]
    public void MountedSecrets_ShouldOverrideDefaultsAndAllowCertificateRotation()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var secrets = root.CreateSubdirectory("secrets");
            var keys = root.CreateSubdirectory("keys");
            File.WriteAllText(Path.Combine(secrets.FullName, "Jwt__SigningKey"), "mounted");
            string Certificate(string name)
            {
                using var key = RSA.Create(2048);
                var request = new CertificateRequest("CN=" + name, key, HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pkcs1);
                using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),
                    DateTimeOffset.UtcNow.AddDays(7));
                var path = Path.Combine(root.FullName, name + ".pem");
                File.WriteAllText(path, cert.ExportCertificatePem() + "\n" + key.ExportPkcs8PrivateKeyPem());
                return path;
            }

            IHost Build(string current, string? previous = null)
            {
                var builder = Host.CreateEmptyApplicationBuilder(null);
                builder.Configuration["DEPLOYFORGE_SECRETS_PATH"] = secrets.FullName;
                builder.Configuration["KeyCertificate"] = current;
                builder.Configuration["PreviousKeyCertificate"] = previous;
                builder.ConfigureRuntime();
                Assert.Equal("mounted", builder.Configuration["Jwt:SigningKey"]);
                builder.Services.AddDeployForgeDataProtection(keys.FullName);
                return builder.Build();
            }

            var old = Certificate("old");
            using var first = Build(old);
            var encrypted = first.Services.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("test").Protect("secret");
            Assert.Contains("encryptedSecret", File.ReadAllText(keys.GetFiles("*.xml").Single().FullName));
            using var second = Build(Certificate("new"), old);
            Assert.Equal("secret", second.Services.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("test").Unprotect(encrypted));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
