using FakeItEasy;
using lucia.Data.PostgreSQL;
using lucia.Tests.Data.Providers;
using Microsoft.Extensions.Logging;

namespace lucia.Tests.Data;

[Collection(PostgresStoreCollection.Name)]
[Trait("Category", "Integration")]
public sealed class PostgresConfigurationProviderTests(PostgresMigrationFixture fixture)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Load_CompletesWithoutErrors_WhenReadingConfiguration(bool hasEntries)
    {
        await using var environment = await PostgresStoreEnvironment.CreateAsync(fixture);
        if (hasEntries)
        {
            var writer = new PostgresConfigStoreWriter(environment.Config);
            await writer.SetAsync("Feature:Flag", "enabled");
            await writer.SetAsync("Feature:Optional", null);
        }

        var logger = A.Fake<ILogger>();
        var loggerFactory = A.Fake<ILoggerFactory>();
        A.CallTo(() => loggerFactory.CreateLogger(A<string>._)).Returns(logger);
        using var provider = new PostgresConfigurationProvider(
            environment.Config,
            loggerFactory,
            Timeout.InfiniteTimeSpan);

        provider.Load();
        provider.Load();

        Assert.DoesNotContain(Fake.GetCalls(logger), call => call.Method.Name == nameof(ILogger.Log));
        Assert.Equal(hasEntries, provider.TryGet("feature:flag", out var value));
        Assert.Equal(hasEntries ? "enabled" : null, value);
        Assert.Equal(hasEntries, provider.TryGet("Feature:Optional", out var optionalValue));
        Assert.Null(optionalValue);
    }
}
