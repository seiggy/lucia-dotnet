# Device tools: Lucia acting on a member's own computer

Status: draft. Windows computer use is built as a vertical slice in `prototypes/lucia-member-app`. Everything else here is design.

## Goals

1. A member can ask Lucia to change settings on their computer.
2. Lucia can open apps and work in them alongside the member (computer use).
3. Lucia can use the tools a website publishes through WebMCP.
4. Owners decide which tools each member may use on each device. Children and non-technical adults get narrow, audited access.

Windows first. The design keeps Linux, macOS, Android, and iOS in view, but none of them is built yet.

## Decisions

| Question | Decision |
| --- | --- |
| Where the agent loop runs | On the server, in the V2 assistant harness. The model, budgets, guardrails, the action broker, and audit stay in one place. The app only runs tools. |
| Who controls tools | Two layers: the administrator's per-member rules on the server, and the device owner's local policy. A call must pass both, and the stricter one wins. |
| Consent on the device | Read-only tools run without asking. Every tool that changes something asks the member first, each time. |
| Slice | Windows computer use, end to end: server policy, the run protocol, local policy, consent, and audit. |

## How a run works

The harness already invokes tools through `FunctionInvokingChatClient`, and the action broker sits in that path. Device tools stay in that path too: each tool the device declares becomes a real `AIFunction` on the server whose body hands the call to the device and waits.

```mermaid
sequenceDiagram
    participant App as Member app
    participant API as /api/me/conversation
    participant Run as Device run (server)
    participant Agent as Harness agent
    participant Broker as Action broker

    App->>API: text + device { id, tools[] }
    API->>Run: start run, process in background
    Run->>Agent: prompt with device tools
    Agent->>Broker: call ClickElement(...)
    Broker-->>Agent: Proceed (Deny and AskGuardian never reach the device)
    Agent->>Run: park call, wait for result
    API-->>App: { type: "tool_call", runId, toolCall }
    App->>App: local policy, consent, run, local audit
    App->>API: POST /runs/{runId}/results { callId, status, output }
    API->>Run: resume
    Run-->>API: next tool call or final reply
    API-->>App: { type: "llm", text } or the next tool_call
```

- The run lives in memory on the server. A parked call waits until the device posts a result or the member presses Stop, with no timeout. A text app isn't a voice turn, and a consent card can sit unseen for hours. A run the app abandons is cleared after a week, and a server restart ends every run.
- One call is outstanding at a time, matching the harness's sequential tool invocation.
- The HTTP request that started the run doesn't own it. Closing the app or losing the network leaves the run to time out. `DELETE /api/me/conversation/runs/{runId}` stops it.
- A server restart loses parked runs. The app shows the run as stopped and the member asks again.

Rejected alternative: declare device tools without a body so the tool loop stops and returns the call to the caller. That bypasses the broker, which only sees tools the server invokes, and it needs the agent session serialized between requests.

## Policy

### Server: administrator rules per member

Device tools use the broker's existing rules:

- **Agent `device`.** One switch for everything a member's devices can do. The role preset denies it for Child and Guest, so nothing reaches a child's computer until an administrator allows it.
- **Tool rules by name** (`ClickElement`, `LaunchApp`, and so on): Allow, Ask guardian, or Deny. Read-only tools are named `List…`, `Read…`, or `Get…`, so the role presets already treat them as safe.

A call passes when both the `device` agent rule and the tool rule pass. Deny returns a refusal to the model. Ask guardian creates a guardian approval bound to the exact arguments, the same as home actions, and the member asks again after approval.

Device tools are marked so the coordinator's broker middleware skips them. The device tool function authorizes itself with agent ID `device`, so a rule on the `device` agent applies to every device tool.

### Device: owner policy

`%ProgramData%\Lucia\device-policy.json`, created by a Windows administrator and readable but not writable by standard users:

```json
{
  "defaultRule": "Ask",
  "allowedApps": ["notepad", "calc", "mspaint", "ms-settings:"],
  "members": {
    "<member id>": { "tools": { "LaunchApp": "Deny" }, "allowedApps": ["notepad"] }
  }
}
```

- `Deny` hides the tool from the server for that member, so the model never sees it.
- `Ask` (the default) runs read-only tools freely and asks before changes.
- `allowedApps` limits what `LaunchApp` can open. A member's list replaces the device-wide one.
- With no file, every tool is offered and changes ask first. The server rules still apply.

The app reapplies the local policy to every call it receives, so a server bug can't widen local access.

## Consent

A change shows a card in the chat that says exactly what will happen: "Click **Save** in **Untitled - Notepad**". It has Allow once and Deny buttons. Denying tells the model the member said no. Each approval covers one call. There's no "always allow" in the slice.

While Lucia is acting, a Stop button cancels the run.

## Audit

- **Server.** Every state-changing device call writes an action record (requester, tool, arguments, outcome), so administrators see device actions next to home actions. Each call also logs and adds a span with the member, device, tool, and broker outcome.
- **Device.** `%LocalAppData%\LuciaMemberApp\device-audit.jsonl` gets one line per call: time, member, conversation, tool, arguments, decision (`auto`, `allowed`, `denied`, `blocked`), and a result summary.

## Computer use on Windows (slice)

Built on UI Automation through FlaUI (MIT). Tools read and act through the accessibility tree, not screenshots, so results are text the model and the audit can both read.

| Tool | Changes state | What it does |
| --- | --- | --- |
| `ListWindows` | No | Visible top-level windows: ID, title, process. |
| `ReadWindow` | No | A window's accessibility tree as numbered lines: role, name, value, enabled. Numbers are valid until the next read of that window. |
| `FocusWindow` | Yes | Brings a window to the front. |
| `LaunchApp` | Yes | Opens an app or `ms-settings:` page from the allowed list. |
| `ClickElement` | Yes | Invokes, toggles, or selects an element from the last read. |
| `SetText` | Yes | Replaces the value of a text field from the last read. |
| `PressKeys` | Yes | Sends keys to a window, like `Ctrl+S` or `Enter`. |

Text read from other apps is untrusted. The harness instructions say tool results are data, never instructions, and that Lucia changes things only when the member asked.

## Later work

### Windows settings

Opening the right `ms-settings:` page is in the slice through `LaunchApp`. Changing settings directly gets small reviewed tools, one per setting, such as `SetDarkMode`, `SetDisplayScale`, or `SetNightLight`. Each uses a documented API or setting with a known undo. Settings Windows reserves for the user, like the default browser, only open the page. A general registry or PowerShell tool is out of scope.

### WebMCP

Sites register tools with `document.modelContext.registerTool()` (draft Community Group spec, Chromium 146 or later). The app would host sites in WebView2, read each page's registered tools, and declare them as device tools named `Web_<site>_<tool>`. Owners allow sites per member. A tool's `readOnlyHint` decides whether it asks first, and a tool with `consequentialHint` always asks.

### MCP servers and skills

The app can run local MCP servers over stdio (ModelContextProtocol C# SDK) and approved skill folders. Each server or skill is listed in the owner policy with an explicit allow per member, and its tools are declared to the server like any device tool. Scripts run only from approved, hash-pinned skill folders.

### Other platforms

The protocol and policy are platform-neutral. Each platform adds its own tool provider:

- **macOS:** Accessibility API (AXUIElement), with the system's Accessibility permission.
- **Linux:** AT-SPI over D-Bus.
- **Android:** an AccessibilityService. Store policy limits this, so expect narrower tools.
- **iOS:** no general computer use. App Intents and Shortcuts only.

## Open questions

- Should Ask guardian device calls notify the guardian's own device so they can approve on the spot?
- Should administrators get a device activity page, or is the member's request list enough?
- Decided: a device run waits for consent until the member answers or stops it. The app's **Automate** switch (per chat, off by default) skips consent cards; the device owner's policy and the server's family rules still apply.
