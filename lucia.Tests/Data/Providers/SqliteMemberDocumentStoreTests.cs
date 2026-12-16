using lucia.Agents.Abstractions;
using lucia.Data.Sqlite;

namespace lucia.Tests.Data.Providers;

public sealed class SqliteMemberDocumentStoreTests : MemberDocumentStoreContract
{
    protected override Task<StoreScope<IMemberDocumentStore>> CreateAsync()
        => SqliteStoreEnvironment.CreateScopeAsync<IMemberDocumentStore>(env => new SqliteMemberDocumentStore(env.Config));
}
