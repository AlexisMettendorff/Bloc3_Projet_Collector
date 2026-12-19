using System.Diagnostics;
using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Collector.ServiceDefaults.Observability;

public static class ObservabilityExtensions
{
    /// <summary>
    /// OpenTelemetry : traces (HTTP entrant et sortant, PostgreSQL, RabbitMQ, code applicatif) et métriques
    /// (runtime .NET, HTTP, Npgsql, métriques métier). Export OTLP vers l'OpenTelemetry Collector du cluster,
    /// qui alimente Prometheus (métriques) et Jaeger (traces).
    /// </summary>
    /// <remarks>
    /// L'export n'est activé que si <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> est défini (Kubernetes) :
    /// en développement et en test, l'instrumentation est en place mais rien n'est envoyé.
    /// Le nom du service vient de <c>OTEL_SERVICE_NAME</c> s'il est défini, sinon du nom de l'application.
    /// </remarks>
    public static IHostApplicationBuilder AddCollectorObservability(
        this IHostApplicationBuilder builder, string activitySourceName, string meterName)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var version = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        // AddService écraserait OTEL_SERVICE_NAME (lu par le détecteur d'environnement) : on le relit explicitement
        var serviceName = builder.Configuration["OTEL_SERVICE_NAME"] is { Length: > 0 } configured
            ? configured
            : builder.Environment.ApplicationName;

        var otel = builder.Services.AddOpenTelemetry()
            .ConfigureResource(r => r
                .AddService(serviceName, serviceVersion: version)
                .AddAttributes([new("deployment.environment.name", builder.Environment.EnvironmentName)]))
            .WithTracing(t => t
                .AddSource(activitySourceName)
                // Activités natives du client RabbitMQ 7 (publication, réception) : propagation W3C dans les en-têtes AMQP
                .AddSource("RabbitMQ.Client.*")
                .AddAspNetCoreInstrumentation(o =>
                    // Les sondes Kubernetes (toutes les 10 s) ne sont pas tracées : bruit sans valeur
                    o.Filter = ctx => !ctx.Request.Path.StartsWithSegments(new PathString("/health")))
                .AddHttpClientInstrumentation()
                .AddNpgsql())
            .WithMetrics(m => m
                .AddMeter(meterName)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddMeter("Npgsql"));

        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            otel.UseOtlpExporter();
        }

        return builder;
    }

    /// <summary>
    /// Contexte de trace courant au format W3C (<c>traceparent</c>), pour le conserver avec un message
    /// différé (outbox) et rattacher sa publication à la requête d'origine.
    /// </summary>
    public static string? CurrentTraceParent() =>
        Activity.Current is { IdFormat: ActivityIdFormat.W3C } current ? current.Id : null;

    /// <summary>Reconstitue un contexte parent à partir d'un <c>traceparent</c> conservé.</summary>
    public static ActivityContext ParentFrom(string? traceParent) =>
        ActivityContext.TryParse(traceParent, null, out var context) ? context : default;
}
