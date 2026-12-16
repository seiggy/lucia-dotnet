namespace LuciaMemberApp.Models;

/// <summary>Where a chat's device actions run: this device (null Id) or another of the member's devices.</summary>
public sealed record DeviceTargetOption(string? Id, string Label, string Platform, bool Online)
{
    public string Detail => Id is null ? "This device" : Online ? Platform : $"{Platform} · offline";

    public override string ToString() => Label;
}
