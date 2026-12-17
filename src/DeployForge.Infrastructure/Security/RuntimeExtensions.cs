using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace DeployForge.Infrastructure.Security;

public static class RuntimeExtensions
{
    public static readonly ActivitySource Activities = new("DeployForge");
    private static readonly Meter Meter = new("DeployForge");
    public static readonly Counter<long> Deliveries = Meter.CreateCounter<long>("deployforge.deliveries");

    public static void ConfigureRuntime(this IHostApplicationBuilder builder)
    {
        var config = builder.Configuration;
        if (config["DEPLOYFORGE_SECRETS_PATH"] is { } directory)
            config.AddKeyPerFile(directory, optional: false);

        if (config["KeyCertificate"] is { } current)
        {
            var protection = builder.Services.AddDataProtection()
                .ProtectKeysWithCertificate(X509Certificate2.CreateFromPemFile(current));
            if (config["PreviousKeyCertificate"] is { } previous)
                protection.UnprotectKeysWithAnyCertificate(
                    X509Certificate2.CreateFromPemFile(current),
                    X509Certificate2.CreateFromPemFile(previous));
        }

        var export = !string.IsNullOrWhiteSpace(config["OTEL_EXPORTER_OTLP_ENDPOINT"]);
        builder.Services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(builder.Environment.ApplicationName))
            .WithMetrics(m =>
            {
                m.AddMeter("DeployForge").AddAspNetCoreInstrumentation();
                if (export) m.AddOtlpExporter();
            })
            .WithTracing(t =>
            {
                t.AddSource("DeployForge").AddAspNetCoreInstrumentation();
                if (export) t.AddOtlpExporter();
            });
    }
}
