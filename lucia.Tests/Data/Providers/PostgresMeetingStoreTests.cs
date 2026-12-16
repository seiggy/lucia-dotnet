using lucia.Agents.Abstractions;
using lucia.Data.PostgreSQL;

namespace lucia.Tests.Data.Providers;

[Collection(PostgresStoreCollection.Name)]
[Trait("Category", "Integration")]
public sealed class PostgresMeetingStoreTests(PostgresMigrationFixture fixture) : MeetingStoreContract
{
    protected override Task<StoreScope<IMeetingStore>> CreateAsync()
        => PostgresStoreEnvironment.CreateScopeAsync<IMeetingStore>(fixture, env => new PostgresMeetingStore(env.Config));
}
