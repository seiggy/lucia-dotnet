using lucia.Agents.Abstractions;
using lucia.Data.Sqlite;

namespace lucia.Tests.Data.Providers;

public sealed class SqliteMeetingStoreTests : MeetingStoreContract
{
    protected override Task<StoreScope<IMeetingStore>> CreateAsync()
        => SqliteStoreEnvironment.CreateScopeAsync<IMeetingStore>(env => new SqliteMeetingStore(env.Config));
}
