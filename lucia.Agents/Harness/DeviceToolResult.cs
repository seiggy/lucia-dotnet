namespace lucia.Agents.Harness;

/// <summary>
/// What the device reports for a call: it ran ("ok"), it failed ("error"), or the member said no ("declined").
/// </summary>
public sealed record DeviceToolResult(string Status, string Output)
{
    public const string OkStatus = "ok";

    public const string ErrorStatus = "error";

    public const string DeclinedStatus = "declined";

    /// <summary>Not a device answer: the run hibernated while the call waited on a person or an offline device.</summary>
    public const string HibernatedStatus = "hibernated";

    public bool Succeeded => Status == OkStatus;

    public static DeviceToolResult Ok(string output) => new(OkStatus, output);

    public static DeviceToolResult Error(string output) => new(ErrorStatus, output);

    public static DeviceToolResult Declined() => new(DeclinedStatus, "The member declined.");

    public static DeviceToolResult Hibernated() => new(HibernatedStatus, "Paused until the member or device answers.");
}
