using lucia.AgentHost.Extensions;
using lucia.Data.Sqlite;
using lucia.Tests.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;

namespace lucia.Tests.Configuration;

public sealed class DeploymentConfigurationOverridesTests
{
    [Fact]
    public void DeploymentOverrides_WinOverConfigStore_WhileStoreStillOverridesJson()
    {
        var prefix = $"LuciaPrecedenceTest{Guid.NewGuid():N}";
        var environmentKey = $"{prefix}:Environment";
        var commandLineKey = $"{prefix}:CommandLine";
        var storeOnlyKey = $"{prefix}:StoreOnly";
        var environmentVariableName = environmentKey.Replace(":", "__", StringComparison.Ordinal);
        var commandLineEnvironmentVariableName = commandLineKey.Replace(":", "__", StringComparison.Ordinal);
        var args = new[] { $"--{commandLineKey}=command-line" };

        using var database = new SqliteTestHelper();
        InsertConfiguration(database.ConnectionFactory, environmentKey, "database");
        InsertConfiguration(database.ConnectionFactory, commandLineKey, "database");
        InsertConfiguration(database.ConnectionFactory, storeOnlyKey, "database");

        Environment.SetEnvironmentVariable(environmentVariableName, "environment");
        Environment.SetEnvironmentVariable(commandLineEnvironmentVariableName, "environment");
        try
        {
            var builder = WebApplication.CreateBuilder(args);
            using var configuration = builder.Configuration;
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [storeOnlyKey] = "json"
            });
            configuration.AddSqliteConfiguration(database.ConnectionFactory, Timeout.InfiniteTimeSpan);
            configuration.AddDeploymentConfigurationOverrides(args);

            Assert.Equal("environment", configuration[environmentKey]);
            Assert.Equal("command-line", configuration[commandLineKey]);
            Assert.Equal("database", configuration[storeOnlyKey]);
        }
        finally
        {
            Environment.SetEnvironmentVariable(environmentVariableName, null);
            Environment.SetEnvironmentVariable(commandLineEnvironmentVariableName, null);
        }
    }

    private static void InsertConfiguration(SqliteConnectionFactory connectionFactory, string key, string value)
    {
        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO configuration (key, value, section) VALUES (@key, @value, @section);";
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@value", value);
        command.Parameters.AddWithValue("@section", key[..key.LastIndexOf(':')]);
        command.ExecuteNonQuery();
    }
}
