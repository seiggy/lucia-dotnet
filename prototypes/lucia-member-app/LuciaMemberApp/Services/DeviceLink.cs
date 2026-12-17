using System.Collections.Concurrent;
using System.Text.Json;
using Avalonia.Threading;
using LuciaMemberApp.Models;
using LuciaMemberApp.Services.DeviceTools;
using LuciaMemberApp.Services.DeviceTools.Web;
using LuciaMemberApp.ViewModels;

namespace LuciaMemberApp.Services;

/// <summary>
/// Keeps this device linked to the member's others through Lucia. It registers what this device
/// offers, then keeps asking for events: a chat that changed elsewhere, or a call for one of this
/// device's tools from a chat on another device. Those calls follow this device's policy, and when
/// one needs a yes, the member answers on the device they're chatting from.
/// </summary>
public sealed class DeviceLink(ShellViewModel shell)
{
    private const int WaitSeconds = 25;
    private static readonly TimeSpan RegisterEvery = TimeSpan.FromMinutes(5);
    private static readonly JsonElement NoArguments = JsonDocument.Parse("{}").RootElement;

    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _consents = new(StringComparer.Ordinal);
    private string? _registered;
    private DateTime _registeredAt;

    public void Start() => _ = Task.Run(LoopAsync);

    public void Stop()
    {
        _stop.Cancel();
        foreach (var waiting in _consents.Values)
        {
            waiting.TrySetResult(false);
        }
    }

    private async Task LoopAsync()
    {
        var backoff = TimeSpan.FromSeconds(2);
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await RegisterIfChangedAsync();
                var events = await shell.Client.WaitForDeviceEventsAsync(DeviceIdentity.Id, WaitSeconds, _stop.Token);
                if (events is null)
                {
                    _registered = null;
                    continue;
                }
                foreach (var linkEvent in events)
                {
                    Dispatcher.UIThread.Post(() => _ = HandleAsync(linkEvent));
                }
                backoff = TimeSpan.FromSeconds(2);
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                return;
            }
            catch (LuciaAuthException)
            {
                // The shell's own polling signs the member out.
                return;
            }
            catch (Exception ex) when (ex is LuciaApiException or HttpRequestException or TaskCanceledException or IOException)
            {
                // Offline, asleep, or the server is restarting: back off, then register again.
                _registered = null;
                try
                {
                    await Task.Delay(backoff, _stop.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                backoff = TimeSpan.FromSeconds(Math.Min(backoff.TotalSeconds * 2, 60));
            }
        }
    }

    private async Task RegisterIfChangedAsync()
    {
        var registration = await Dispatcher.UIThread.InvokeAsync(shell.LinkRegistration);
        var json = JsonSerializer.Serialize(registration);
        if (json == _registered && DateTime.UtcNow - _registeredAt < RegisterEvery)
        {
            return;
        }
        await shell.Client.RegisterDeviceAsync(DeviceIdentity.Id, registration, _stop.Token);
        _registered = json;
        _registeredAt = DateTime.UtcNow;
    }

    private async Task HandleAsync(DeviceLinkEvent linkEvent)
    {
        switch (linkEvent.Type)
        {
            case "session" when linkEvent.ConversationId is not null:
                await shell.RefreshSessionsAsync();
                break;
            case "consent_answer" when linkEvent.CallId is { } callId:
                if (_consents.TryRemove(callId, out var waiting))
                {
                    waiting.TrySetResult(linkEvent.Allow == true);
                }
                break;
            case "run" when linkEvent.RunId is { } runId:
                // A paused run this device started needs it again.
                if (shell.FindConversation(linkEvent.ConversationId) is { } paused)
                {
                    _ = paused.ResumeRunAsync(runId);
                }
                break;
            case "tool_call" when linkEvent is { RunId: not null, CallId: not null, Name: not null }:
                await RunAsync(linkEvent);
                break;
        }
    }

    // A call from a chat on another device: this device's policy, the member's yes when needed, then run and audit.
    private async Task RunAsync(DeviceLinkEvent call)
    {
        var memberId = shell.Member.Id;
        var arguments = call.Arguments ?? NoArguments;
        var from = call.From ?? "another device";
        var chat = shell.FindConversation(call.ConversationId);
        var tool = shell.DeviceTools.FirstOrDefault(t => t.Name == call.Name);
        if (tool is null || shell.DevicePolicy.RuleFor(memberId, call.Name!) == DeviceToolRule.Deny)
        {
            DeviceAudit.Write(memberId, call.ConversationId, call.Name!, arguments, "blocked", $"Device policy (asked from {from})");
            await PostAsync(call, DeviceToolResultStatus.Error, "This device's owner doesn't allow that tool.");
            return;
        }

        if (call.AllowedSites is { } sites && SiteRefusal(call, arguments, sites) is { } refusal)
        {
            DeviceAudit.Write(memberId, call.ConversationId, call.Name!, arguments, "blocked", $"Not on the sites {from} may use");
            await PostAsync(call, DeviceToolResultStatus.Error, refusal);
            return;
        }

        string action;
        try
        {
            action = tool.Describe(arguments);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            action = call.Name!;
        }

        var decision = $"auto from {from}";
        if (tool.NeedsConsent(arguments))
        {
            var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _consents[call.CallId!] = answer;
            try
            {
                await shell.Client.RequestRemoteConsentAsync(DeviceIdentity.Id, call.RunId!, call.CallId!, action, _stop.Token);
            }
            catch (Exception ex) when (ex is LuciaApiException or HttpRequestException or TaskCanceledException)
            {
                _consents.TryRemove(call.CallId!, out _);
                await PostAsync(call, DeviceToolResultStatus.Error, $"Couldn't ask the member: {ex.Message}");
                return;
            }
            if (!await answer.Task)
            {
                // The server already declined the call; only the record is left.
                DeviceAudit.Write(memberId, call.ConversationId, call.Name!, arguments, "declined", $"Declined on {from}");
                chat?.Note($"Declined on {from}: {action}", "tool-declined");
                return;
            }
            decision = $"allowed on {from}";
        }

        try
        {
            var output = await tool.RunAsync(arguments);
            // A page can redirect elsewhere; the automation doesn't get to read where it landed.
            if (call.AllowedSites is { } landedSites && call.Name == "OpenWebPage" && !SiteList.Allows(landedSites, shell.Web.Current))
            {
                output = $"That page went to {shell.Web.Current?.Host ?? "another site"}, which isn't one of this automation's sites.";
            }
            DeviceAudit.Write(memberId, call.ConversationId, call.Name!, arguments, decision, output);
            chat?.Note($"For {from}: {action}", "tool");
            shell.LastRemoteAction = $"{from} · {action}";
            await PostAsync(call, DeviceToolResultStatus.Ok, output);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Any tool failure goes back to the model as a result rather than ending the run.
            DeviceAudit.Write(memberId, call.ConversationId, call.Name!, arguments, decision, $"error: {ex.Message}");
            chat?.Note($"Couldn't, for {from}: {action}. {ex.Message}", "tool-failed");
            await PostAsync(call, DeviceToolResultStatus.Error, ex.Message);
        }
    }

    // An automation's browser stays on its sites: OpenWebPage by its address, the page tools by the open page.
    private string? SiteRefusal(DeviceLinkEvent call, JsonElement arguments, IReadOnlyList<string> sites)
    {
        var allowed = call.Name switch
        {
            "OpenWebPage" => arguments.TryGetProperty("url", out var url) && url.ValueKind == JsonValueKind.String && SiteList.Allows(sites, url.GetString()!),
            "ListPageTools" or "ReadPage" or "CallPageTool" => SiteList.Allows(sites, shell.Web.Current),
            _ => true,
        };
        return allowed ? null : $"This automation may only use {(sites.Count == 0 ? "no websites" : string.Join(", ", sites))}.";
    }

    private async Task PostAsync(DeviceLinkEvent call, string status, string output)
    {
        try
        {
            await shell.Client.PostRemoteResultAsync(DeviceIdentity.Id, call.RunId!, call.CallId!, status, output, _stop.Token);
        }
        catch (Exception ex) when (ex is LuciaApiException or HttpRequestException or TaskCanceledException)
        {
            // The run ended or the member stopped it; nothing is waiting for this result.
        }
    }
}
