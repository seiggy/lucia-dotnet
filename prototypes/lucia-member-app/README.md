# Lucia member app (prototype)

> **Prototype.** This is a throwaway spike to test Avalonia 12.2 on .NET 11 against the family member API. It has no tests, it isn't in `lucia-dotnet.slnx`, and none of it is meant to ship as is.

A desktop and iPhone app for family members, built on the endpoints in [docs/member-app-api.md](../../docs/member-app-api.md):

| Screen | Endpoints |
| --- | --- |
| Sign in | `POST /api/pairing/redeem`, `GET /api/auth/oidc/app` with PKCE on a loopback redirect |
| Chat list (left rail) | `GET /api/me/sessions`, polled every 30 seconds |
| Chat | `POST /api/me/conversation` (JSON or event stream), `GET /api/me/sessions/{id}` |
| Approvals | `GET /api/me/approvals`, `POST /api/me/approvals/{id}/approve` and `/deny` |
| Meetings | `GET /api/me/meetings/live` (WebSocket), `GET`, `PUT`, and `DELETE /api/me/meetings` |
| Tools | MCP servers, skills, and the browser panel (all on this computer; no new endpoints) |
| Settings | Theme, shell, and sign-out (on this computer) |
| My requests | `GET /api/me/requests` |
| Knowledge | `GET /api/me/knowledge`, `DELETE /api/me/knowledge/{profileId}/{key}` |
| Usage | `GET /api/me/usage` (budgets, plus this month by agent, chat, and model) |
| Devices | `PUT /api/me/devices/{id}`, `GET /api/me/devices`, `GET /api/me/devices/{id}/events` (see [Your devices](#your-devices)) |
| Composer | `GET /api/me/models`, `reasoningEffort` on `POST /api/me/conversation`, `GET /api/me/sessions/{id}/context` |

The left rail works like the GitHub app or ChatGPT: **New chat** (Ctrl+N) at the top, the member pages, then recent chats by last activity. A chat row shows:

- A breathing amber dot and "Lucia is working…" while a reply is on its way.
- A solid amber dot and a bold title when there's a reply you haven't opened.
- "Waiting for your answer" when Lucia asked a question.

Unread is tracked on the device (`prototype-seen.json` in the app data folder). The server has no read state, so another device's reading doesn't clear it.

## Your devices

Every device a member signs in on sees the same chats, and each open app keeps a link to Lucia so the others can use it:

- A chat started on a device acts on that device's tools. Opened on another device, it keeps acting there: a desktop chat continued on the phone still runs commands on the desktop.
- The composer's device menu (shown once you have two devices open) picks where a new chat acts.
- When another device needs a yes, the consent card appears on the device you're chatting from. **Automate** answers yes for that chat. The device that acts still applies its own device policy and audit log, and shows what it did in its chat and in an amber note.
- Chats refresh as soon as another device changes them.
- A run waiting on you or on another device for more than two minutes pauses: Lucia saves where it was and frees the server. It carries on from the same spot when you answer or that device is back, even after the server restarts. A chat waiting on an offline device shows **Paused**, and the reply appears when the run finishes.

A device that isn't open can't be used. The assistant says so instead of waiting. An iPhone only listens while Lucia is open.

**Settings › This device** names the device for the others.

## iPhone

The same project builds an iPhone app (`net11.0-ios`), designed for the iPhone 16 Pro: a **Devices** home with each device's chats, **Chats**, **Approvals**, and **Settings** tabs, and one chat pushed over them. The paperclip attaches photos from the library, a new photo from the camera, or files from Files; HEIC photos are converted to JPEG. Pair it by scanning the portal's QR code with the Camera app (it opens `lucia://pair?...`) or by pasting the link. Single sign-on isn't offered on iPhone yet.

Use the .NET 11 SDK on a Mac with [the matching Xcode version](https://aka.ms/xcode-requirement). The default iOS workload for SDK 11.0.101 requires Xcode 27.2. For Xcode 27.3, run `dotnet workload install ios --version 11.0.101.2` from `prototypes/lucia-member-app` before building.

```bash
cd prototypes/lucia-member-app
bash build-ios.sh                  # iPhone 16 Pro simulator
bash build-ios.sh device           # a connected iPhone
```

For a device, use an app id your Apple team can sign (`LUCIA_APP_ID=com.you.lucia`) and set `CODESIGN_KEY`, plus `CODESIGN_PROVISION` unless Xcode manages the profile. Timers use the Time Sensitive Notifications capability in `Platforms/iOS/Entitlements.plist`; remove that key if your team can't sign it.

The iPhone offers Lucia these tools. Location, activity, and Reminders ask first; timers and alerts only schedule a notification on the phone, so they don't:

| Tool | What it does |
| --- | --- |
| `PhoneGetLocation` | Coordinates, accuracy, and street address |
| `PhoneSetTimer`, `PhoneScheduleAlert`, `PhoneNotify` | Time Sensitive local notifications that fire with the app closed |
| `PhoneAlertAtPlace` | An alert when you arrive at or leave coordinates |
| `PhoneListAlerts`, `PhoneCancelAlert` | Lucia's scheduled timers and alerts |
| `PhoneAddReminder` | A reminder in the Reminders app |
| `PhoneGetStatus` | Battery, Low Power Mode, thermal state, and time zone |
| `PhoneGetActivity` | Today's steps, distance, and floors, and current motion |

Credentials are kept in the Keychain (this device only). Desktop tools (shells, sandboxes, MCP, skills, computer use, meetings, and updates) aren't on iPhone.

On Windows, `LuciaMemberApp.exe --phone` opens the iPhone layout at 402 × 874 as its own device ("iPhone (preview)") with no tools, which is enough to try the layout and cross-device chats.

## Meetings (Windows)

**Meetings** records from the default microphone (NAudio, 16 kHz mono) and streams it to Lucia over a WebSocket for a live transcript. The app also keeps the recording on this computer. When you stop, and **Settings → Meeting transcription** names an audio.cpp server (`http://localhost:8080` on a capable machine, or a GPU server elsewhere), the app runs a final pass. Nemotron 3 Diarization and Nemotron ASR by default, or VibeVoice-ASR, tell speakers apart across the whole recording. Lucia names enrolled household voices; everyone else is `Speaker N`.

The meeting then shows a Teams-style track list: a lane per speaker with colored bars where they talk, and one playhead. Click a lane, the scrubber, or a transcript line to listen, then name speakers with **Edit**. **Done naming** deletes the recording; the transcript and notes stay. Recording and playback are Windows-only in this prototype.

## Composer

You write in Markdown, which the model reads as is. Enter sends and Shift+Enter starts a new line. The toolbar above the message, and Ctrl+B, Ctrl+I, Ctrl+E, and Ctrl+K, add bold, italic, code, code blocks, lists, quotes, and links around the selection.

Attach files with the paperclip, by dropping them on the chat, or by pasting (Ctrl+V pastes files and screenshots). Each one starts uploading straight away and shows its progress; sending waits for any still uploading. You can attach up to 10 files of up to 300 MB each. Photos larger than 2048 px or 4 MB are scaled down before uploading, so every vision model accepts them. See [Attachments](../../docs/member-app-api.md#attachments) for what the assistant receives.
Under the message box, a row of chips: the chat's agent (when you have any), its model, a reasoning level (only for models your administrator marked as supporting it: model default, think less, think more, think hard, think hardest), **Automate**, the device Lucia acts on, and, once the chat has opened a web page on any of your devices, that page: click it to reopen the page in this computer's browser panel. Each chip opens a short menu. When there isn't room for every label, chips shrink to their icons one at a time, least important first (Automate, reasoning, page, device, model, then agent), and the labels come back as the window widens. A context meter sits at the end of the row. The meter shows how full the model's window was on the chat's last call, with the window size. It turns red at 80%, and its tooltip explains that Lucia trims older tool output as the window fills. The model and reasoning belong to the chat: changing them in one chat doesn't change the others.

## Agents and automations (Windows)

**Agents** saves instructions as a reusable agent: a meal planner, a homework coach, a terse ops assistant. Lucia adds them to its own instructions; they can't turn on anything your permissions don't allow. An agent can suggest a model and reasoning level, which a new chat started with it takes. **Share with the family** lets everyone start chats with it, and only you can change it. **Chat** opens a new chat with the agent; the agent chip under the message box switches it in any chat, on Windows or iPhone.

**Automations** runs a prompt on a schedule. Pick minutes, hourly, daily, weekly (with days), monthly, or type a cron expression; the editor shows the schedule in words and its next three runs. Times follow this computer's time zone. Under **Runs on**, pick a linked device when the run needs its tools, turn on the ones it may use (they run without asking), and list the sites its browser may open. Lucia has to be open on that device when a run starts. If it closes mid-run, the run pauses and carries on when Lucia is open there again. **Time limit** under **Runs as** stops a run that works too long: 15 minutes to 4 hours, or no limit. Time paused doesn't count. Under **What it may do**, each of Lucia's agents, plus **Save memories** and **Forget memories**, is **Look** (read only, the default), **Allow** (may change things without asking), or **Block** (never used). Reading your memories always works. Family rules still apply. A run with nothing to report is archived quietly. Anything else, including an action it held for lack of permission, appears in your chats as unread with a calendar icon. **Run now** runs it straight away and opens the report. You can also ask Lucia in a chat ("every weekday at 7, tell me if it'll rain"); it sets the automation up in your time zone and tells you what it may do.

## Settings

The gear at the bottom of the rail (Ctrl+,) opens **Settings**: the theme, the model and reasoning new chats start with (**New chats**, offered when you may pick from more than one model; a saved model you can no longer use falls back to the server's default), this device's name, **Keep Lucia in the system tray** (minimizing or closing the window keeps Lucia running in the tray so automations and your other devices can still use this computer; click the tray icon to open it, or right-click it to quit), the shell Lucia may use, updates, and the account this device is signed in with, including **Sign out**. Settings are saved in `%APPDATA%\LuciaMemberApp\settings.json`.

Only one copy of Lucia runs at a time. Launching it again, or opening a `lucia://pair` link, brings the open window forward (out of the tray if it's there) and hands it the link. The phone preview (`--phone`) and a build from a different folder count as separate apps.

**Shell** lists every shell the app finds. On Windows that's each PowerShell 7+ install, Windows PowerShell, Command Prompt, WSL, and Git Bash, and the newest PowerShell is the default. On macOS and Linux it's the shells in `/etc/shells`, with bash as the default. Lucia runs commands there with `RunShellCommand`. Every command shows on a consent card first, gets two minutes, and runs as you. Skill scripts follow the choice: `.ps1` runs in the chosen PowerShell and `.sh` in the chosen bash, WSL, or Git Bash, falling back to the best detected shell. **No shell** removes the tool. The Shell setting is locked unless you're an administrator or an administrator turned on **Allow code on their devices** for you under Family.

**Code sandbox** picks where Lucia runs Python with `RunPython`: Hyperlight in the app (needs Windows Hypervisor Platform, KVM, or an Apple silicon Mac), Hyperlight in a Docker or Podman container (needs `/dev/kvm` passthrough, which Docker Desktop provides), mcp-server-hyperlight (needs uv and hluk; has numpy and pandas), or the Lucia server when it supports it. Sandboxed code can't see this computer's files, reaches only the domains your administrator allowed, and runs without asking. **Test the sandbox** runs a one-line program. See [specs/009-device-extensions/design.md](../../specs/009-device-extensions/design.md).

## MCP, skills, and WebMCP (Windows)

The **Tools** page shows what else Lucia can use on this computer. See [specs/009-device-extensions/design.md](../../specs/009-device-extensions/design.md).

- **MCP servers** are imported from VS Code, Claude Desktop, and Copilot CLI, or added to Lucia's own `%APPDATA%\LuciaMemberApp\mcp.json` (VS Code's format). Each starts off; turn on the ones you trust. Lucia finds tools with `SearchMcpTools` and calls them with `CallMcpTool`. Calls ask first unless the server marks the tool read-only.
- **Skills** are Agent Skills folders in `%USERPROFILE%\.lucia\skills` or `%USERPROFILE%\.claude\skills`. Lucia reads a skill when your request fits it. Running a skill's script always asks first.
- **Web pages**: Lucia can open a page in the browser panel on the right (drag its left edge to resize it, or use the arrow keys on that edge; double-click resets it, and the width is remembered) and use the tools it registers with WebMCP (`document.modelContext`). Opening a page and calling a page tool always ask. https://docs.mcp-b.ai/ registers a `get_docs_info` tool you can try.

## Computer use (Windows)

On Windows the app offers Lucia computer-use tools over UI Automation (FlaUI): `ListWindows`, `ReadWindow`, `FocusWindow`, `LaunchApp`, `ClickElement`, `SetText`, and `PressKeys`. See [specs/007-device-tools/design.md](../../specs/007-device-tools/design.md) for the whole design.

- **Consent.** Reading runs without asking. Every change shows a card with what Lucia wants to do, and you choose **Allow once**, **Don't allow**, or **Allow all in this chat**. Lucia waits as long as you need, even hours; after two minutes the run pauses on the server and picks up again when you answer. **Stop** ends the run.
- **Automate.** The **Automate** switch under the message box lets Lucia act without asking, for that chat only, and it's off for every new chat. Each action still shows in the chat and is audited as `automated`. The device owner's policy, your administrator's code-execution setting, and guardian approvals still apply.
- **Owner policy.** `%ProgramData%\Lucia\device-policy.json` can deny tools per member and limit which apps `LaunchApp` opens. The default list is Notepad, Calculator, Paint, and `ms-settings:` pages. A Windows administrator should create the file so standard users can't edit it.
- **Audit.** Every call is appended to `%LocalAppData%\LuciaMemberApp\device-audit.jsonl`. The server records changes as requests too.
- **Server rules.** Children and guests get no device tools until an administrator allows the `device` agent for them under Family.

Lucia never lists or acts on its own window.

Replies go through the V2 assistant harness only when the member has **Use assistant harness** turned on and the server's `AssistantHarness` feature flag is on. Otherwise they come from the V1 orchestrator.

## Run

You need the .NET 11 SDK. This folder has its own `global.json`, `Directory.Build.props`, and `Directory.Packages.props`, so the repository's .NET 10 settings don't apply.

```powershell
cd prototypes\lucia-member-app
dotnet run --project LuciaMemberApp
```

Paste the `lucia://pair?...` link from the portal into **Pairing code** and the server address fills itself in. You can also pass the link as the first argument.

## Install and update

Members install the app from the portal's **Pair a device** page. Installed copies update themselves with [Velopack](https://velopack.io) from the Lucia server they're paired with. **Settings → About and updates** shows the version and the feed, and offers **Restart to update** once an update has downloaded. Copies run with `dotnet run` don't update.

To ship a release (Windows only, needs the .NET 11 SDK):

```powershell
cd prototypes\lucia-member-app
.\build-release.ps1 -Version 0.9.2            # optional: -FeedUrl https://lucia.example.com/member-app/releases
```

Copy everything in `Releases\` into the server's `member-app` folder (`MemberApp:ReleasesPath`). Keep the previous release's full package in `Releases\` before packing, so Velopack can build a small delta. The script then keeps only the newest full package. `-FeedUrl` writes the packaged `update.json`. Without it, the app uses `{paired server}/member-app/releases`. See [Installing and updating the Windows app](../../docs/member-app-api.md#installing-and-updating-the-windows-app).

## What it shows

- The Lucia Observatory design (tokens from `lucia-dashboard/src/index.css`, Outfit and DM Sans, Lucide icons) carries over to Avalonia, with System, Light, and Dark themes.
- The client is about 200 lines (`Services/LuciaClient.cs`) and handles both reply content types.
- The member API covers what a member app needs. Sessions and Knowledge were added to the server for this spike.

## Known gaps

- No Android app yet. The view models and client are shared, so an Android head would reuse them like the iPhone one does.
- Credentials use the Keychain on iPhone, DPAPI on Windows, and an owner-only file elsewhere. A real desktop app would use the Keychain or libsecret.
- Single sign-on doesn't refresh tokens. When the token expires, the app asks you to sign in again.
- The iPhone opens `lucia://` links; the desktop doesn't register the scheme. There are no push notifications (an iPhone hears other devices only while Lucia is open) and no offline state.
- Fonts are Outfit and DM Sans under the SIL Open Font License (see `Assets/Fonts`). Icons are from Lucide (ISC).
