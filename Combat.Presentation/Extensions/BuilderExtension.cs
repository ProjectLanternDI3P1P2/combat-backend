using Combat.Application.Models;
using Combat.Presentation.BackgroundServices;
using Combat.Presentation.Extensions.LogExtension;
using Combat.Presentation.Grpc.Interceptors;
using Combat.Presentation.Middleware;
using Serilog;
using Serilog.Templates;
using StackExchange.Redis;

namespace Combat.Presentation.Extensions;

public static class BuilderExtension
{
    private const string ConsoleJsonTemplate =
        """
            { {
                timestamp: @t,
                level: level,
                service: 'combat-backend',
                origin: 'backend',
                message: @m,
                properties: Rest(),
                exception: if @x is not null then {
                    type: TypeOf(@x),
                    message: Inspect(@x).Message,
                    stack: Inspect(@x).StackTrace
                } else undefined()
            } }
            """ + "\n";

    public const string LocalFrontendsCorsPolicy = "LocalFrontends";

    public static WebApplicationBuilder ConfigureApi(this WebApplicationBuilder builder)
    {
        string[] allowedOrigins = builder
            .Configuration.GetSection("Cors:AllowedOrigins")
            .Get<string[]>()
            ?? [];
        builder.Services.AddCors(options =>
            options.AddPolicy(LocalFrontendsCorsPolicy, policy =>
                policy
                    .WithOrigins(allowedOrigins)
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    .WithExposedHeaders("X-Correlation-Id")
            )
        );

        builder.Services.AddControllers();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddOpenApi();
        builder.Services.AddHealthChecks();
        var signalR = builder.Services.AddSignalR();
        string? redisConnectionString = builder.Configuration.GetConnectionString("Redis");
        if (!string.IsNullOrWhiteSpace(redisConnectionString))
        {
            signalR.AddStackExchangeRedis(redisConnectionString, options =>
                options.Configuration.ChannelPrefix = RedisChannel.Literal("lantern:combat:signalr")
            );
        }
        builder.Services.AddHostedService<PendingCombatReportsWorker>();
        // Bound here as well as by the Options pattern: the worker is only added when it is on.
        if (
            builder
                .Configuration.GetSection(CombatOptions.SectionName)
                .Get<CombatOptions>()
                ?.ActiveTimerEnabled
            ?? true
        )
            builder.Services.AddHostedService<ActiveTurnTimerWorker>();
        builder.Services.AddGrpc(options =>
        {
            options.Interceptors.Add<CorrelationIdInterceptor>();
            options.Interceptors.Add<GrpcExceptionInterceptor>();
        });

        ConfigureLogger(builder);

        builder.Services.AddTransient<ExceptionHandlingMiddleware>();
        builder.Services.AddTransient<CorrelationIdInterceptor>();
        builder.Services.AddTransient<GrpcExceptionInterceptor>();
        builder.Services.AddHttpClient();

        return builder;
    }

    public static void EnsureRedisBackplaneConfigured(this WebApplication app)
    {
        if (
            app.Environment.IsProduction()
            && string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString("Redis"))
        )
        {
            throw new InvalidOperationException(
                "ConnectionStrings:Redis is required in Production for the SignalR backplane."
            );
        }
    }

    private static void ConfigureLogger(WebApplicationBuilder builder)
    {
        builder.Host.UseSerilog(
            (context, loggerConfiguration) =>
            {
                loggerConfiguration
                    .ReadFrom.Configuration(context.Configuration)
                    .Enrich.FromLogContext()
                    .Enrich.With<LowercaseLevelEnricher>()
                    .Enrich.With<SensitiveDataEnricher>()
                    .Destructure.With<IgnoreLoggingDestructuringPolicy>()
                    .WriteTo.Console(new ExpressionTemplate(ConsoleJsonTemplate));
            },
            preserveStaticLogger: true
        );
    }
}
