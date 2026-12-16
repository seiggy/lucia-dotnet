using lucia.Agents.Abstractions;
using lucia.Data.PostgreSQL;

namespace lucia.Tests.Data.Providers;

[Collection(PostgresStoreCollection.Name)]
[Trait("Category", "Integration")]
public sealed class PostgresMemberDocumentStoreTests(PostgresMigrationFixture fixture) : MemberDocumentStoreContract
{
    protected override Task<StoreScope<IMemberDocumentStore>> CreateAsync()
        => PostgresStoreEnvironment.CreateScopeAsync<IMemberDocumentStore>(fixture, env => new PostgresMemberDocumentStore(env.Config));
}
