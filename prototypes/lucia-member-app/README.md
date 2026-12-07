# Lucia member app (prototype)

> **Prototype.** This is a throwaway spike to test Avalonia 12.2 on .NET 11 against the family member API. It has no tests, it isn't in `lucia-dotnet.slnx`, and none of it is meant to ship as is.

A desktop app for family members, built on the endpoints in [docs/member-app-api.md](../../docs/member-app-api.md):

| Screen | Endpoints |
| --- | --- |
| Sign in | `POST /api/pairing/redeem`, `GET /api/auth/oidc/app` with PKCE on a loopback redirect |
| Chat list (left rail) | `GET /api/me/sessions`, polled every 30 seconds |
| Chat | `POST /api/me/conversation` (JSON or event stream), `GET /api/me/sessions/{id}` |
| Approvals | `GET /api/me/approvals`, `POST /api/me/approvals/{id}/approve` and `/deny` |
| My requests | `GET /api/me/requests` |
| Knowledge | `GET /api/me/knowledge`, `DELETE /api/me/knowledge/{profileId}/{key}` |
| Usage | `GET /api/me/usage` |

The left rail works like the GitHub app or ChatGPT: **New chat** (Ctrl+N) at the top, the member pages, then recent chats by last activity. A chat row shows:

- A breathing amber dot and "Lucia is working…" while a reply is on its way.
- A solid amber dot and a bold title when there's a reply you haven't opened.
- "Waiting for your answer" when Lucia asked a question.

Unread is tracked on the device (`prototype-seen.json` in the app data folder). The server has no read state, so another device's reading doesn't clear it.

## Computer use (Windows)

On Windows the app offers Lucia computer-use tools over UI Automation (FlaUI): `ListWindows`, `ReadWindow`, `FocusWindow`, `LaunchApp`, `ClickElement`, `SetText`, and `PressKeys`. See [specs/007-device-tools/design.md](../../specs/007-device-tools/design.md) for the whole design.

- **Consent.** Reading runs without asking. Every change shows a card with what Lucia wants to do, and you choose **Allow once** or **Don't allow**. **Stop** ends the run.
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

## What it shows

- The Lucia Observatory design (tokens from `lucia-dashboard/src/index.css`, Outfit and DM Sans, Lucide icons) carries over to Avalonia, with System, Light, and Dark themes.
- The client is about 200 lines (`Services/LuciaClient.cs`) and handles both reply content types.
- The member API covers what a member app needs. Sessions and Knowledge were added to the server for this spike.

## Known gaps

- Desktop only. The view models and client don't depend on the desktop, so Android and iOS heads can be added later.
- Credentials are protected with DPAPI on Windows and saved as an owner-only file elsewhere. A real app would use the Keychain, Android Keystore, or libsecret.
- Single sign-on doesn't refresh tokens. When the token expires, the app asks you to sign in again.
- There's no `lucia://` protocol registration, push notifications for approvals, or offline state.
- Fonts are Outfit and DM Sans under the SIL Open Font License (see `Assets/Fonts`). Icons are from Lucide (ISC).
