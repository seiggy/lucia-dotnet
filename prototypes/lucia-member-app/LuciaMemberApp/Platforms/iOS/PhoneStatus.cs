using CoreMotion;
using Foundation;
using UIKit;

namespace LuciaMemberApp.Platforms.iOS;

/// <summary>What the phone can say about itself and its owner's day: battery, power, and motion.</summary>
public static class PhoneStatus
{
    private static CMPedometer? s_pedometer;
    private static CMMotionActivityManager? s_activity;

    public static string Describe()
    {
        var device = UIDevice.CurrentDevice;
        device.BatteryMonitoringEnabled = true;
        var battery = device.BatteryLevel < 0 ? "unknown" : $"{device.BatteryLevel * 100:0}%";
        var charging = device.BatteryState switch
        {
            UIDeviceBatteryState.Charging => "charging",
            UIDeviceBatteryState.Full => "full, on power",
            UIDeviceBatteryState.Unplugged => "on battery",
            _ => "unknown",
        };
        var info = NSProcessInfo.ProcessInfo;
        return string.Join('\n',
            $"Battery: {battery}, {charging}",
            $"Low Power Mode: {(info.LowPowerModeEnabled ? "on" : "off")}",
            $"Thermal state: {info.ThermalState}",
            $"Device: {device.Model}, iOS {device.SystemVersion}",
            $"Local time: {DateTimeOffset.Now:yyyy-MM-dd HH:mm zzz} ({TimeZoneInfo.Local.Id})");
    }

    public static async Task<string> ActivityTodayAsync()
    {
        var start = (NSDate)DateTime.Today.ToUniversalTime();
        var now = (NSDate)DateTime.UtcNow;
        var lines = new List<string>();
        if (CMPedometer.IsStepCountingAvailable)
        {
            var data = await (s_pedometer ??= new CMPedometer()).QueryPedometerDataAsync(start, now);
            var distance = data.Distance is { } meters ? $", {meters.DoubleValue / 1000:0.0} km" : string.Empty;
            var floors = data.FloorsAscended is { } up ? $", {up.Int32Value} floors climbed" : string.Empty;
            lines.Add($"Today: {data.NumberOfSteps.Int32Value:N0} steps{distance}{floors}.");
        }
        else
        {
            lines.Add("This iPhone doesn't count steps.");
        }

        if (CMMotionActivityManager.IsActivityAvailable)
        {
            var recent = await (s_activity ??= new CMMotionActivityManager())
                .QueryActivityAsync((NSDate)DateTime.UtcNow.AddMinutes(-30), now, NSOperationQueue.MainQueue);
            if (recent.LastOrDefault() is { } latest)
            {
                var doing = latest.Automotive ? "in a vehicle" : latest.Cycling ? "cycling" : latest.Running ? "running"
                    : latest.Walking ? "walking" : latest.Stationary ? "still" : "unknown";
                lines.Add($"Right now: {doing} (confidence {latest.Confidence}).");
            }
        }
        return string.Join('\n', lines);
    }
}
