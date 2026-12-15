using System.Net;
using Combat.Presentation.Extensions;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.StackExchangeRedis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Combat.Test.Presentation.Extensions;

public sealed class BuilderExtensionTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task EnsureRedisBackplaneConfigured_ProductionWithoutRedis_RefusesApiStartup(
        string? connectionString
    )
    {
        WebApplicationBuilder builder = CreateBuilder(Environments.Production, connectionString);
        builder.ConfigureApi();
        await using WebApplication app = builder.Build();

        Action validate = () => app.EnsureRedisBackplaneConfigured();

        validate
            .Should()
            .Throw<InvalidOperationException>()
            .WithMessage("ConnectionStrings:Redis is required in Production*");
    }

    [Fact]
    public async Task ConfigureApi_ProductionWithRedis_RegistersTheCombatBackplane()
    {
        WebApplicationBuilder builder = CreateBuilder(
            Environments.Production,
            "redis:6379,abortConnect=false"
        );
        builder.ConfigureApi();
        await using WebApplication app = builder.Build();

        app.EnsureRedisBackplaneConfigured();

        GetHubLifetimeManagerType(builder).Should().Be(typeof(RedisHubLifetimeManager<>));
        ConfigurationOptions redis = app
            .Services.GetRequiredService<IOptions<RedisOptions>>()
            .Value.Configuration;
        redis.ChannelPrefix.Should().Be(RedisChannel.Literal("lantern:combat:signalr"));
        redis.EndPoints.Should().ContainSingle().Which.Should().Be(new DnsEndPoint("redis", 6379));
        redis.AbortOnConnectFail.Should().BeFalse();
    }

    [Fact]
    public async Task ConfigureApi_DevelopmentWithoutRedis_UsesTheInProcessHubLifetimeManager()
    {
        WebApplicationBuilder builder = CreateBuilder(Environments.Development, null);
        builder.ConfigureApi();
        await using WebApplication app = builder.Build();

        app.EnsureRedisBackplaneConfigured();

        GetHubLifetimeManagerType(builder).Should().Be(typeof(DefaultHubLifetimeManager<>));
    }

    private static Type? GetHubLifetimeManagerType(WebApplicationBuilder builder) =>
        builder
            .Services.Last(service => service.ServiceType == typeof(HubLifetimeManager<>))
            .ImplementationType;

    private static WebApplicationBuilder CreateBuilder(string environment, string? connectionString)
    {
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { EnvironmentName = environment }
        );
        builder.Configuration["ConnectionStrings:Redis"] = connectionString;
        return builder;
    }
}
