namespace lucia.AgentHost.Extensions;

public static class DeploymentConfigurationExtensions
{
    /// <summary>
    /// Re-adds deployment-controlled sources after the database configuration provider.
    /// The config store overrides appsettings, while environment variables and command-line
    /// arguments remain available as deployment pins.
    /// </summary>
    public static IConfigurationBuilder AddDeploymentConfigurationOverrides(
        this IConfigurationBuilder builder,
        string[] args)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(args);

        builder.AddEnvironmentVariables();
        if (args.Length > 0)
        {
            builder.AddCommandLine(args);
        }

        return builder;
    }
}
