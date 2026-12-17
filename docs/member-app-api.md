# Family member app API

This guide is for building the Lucia mobile and desktop apps that family members use. These apps talk to the endpoints under `/api/me` and to `POST /api/pairing/redeem`. Everything else under `/api` is the administration API used by the web portal; a family member's credentials cannot reach it.

> **Status: experimental.** The member API, the action broker, and the V2 assistant are new and may change before they are declared stable.

## Concepts

- **Family member.** A person in the household, with a role: `Administrator`, `Adult`, `Child`, or `Guest`. An administrator creates members in the portal under **Family**.
- **Credentials.** A member signs in with a device key from QR pairing, or with an OpenID Connect token when single sign-on is configured. Both resolve to the same member. A device key belongs to one device; removing it in the portal stops that device immediately.
- **Permissions.** Each request runs as the member. Lucia checks every agent and tool the request uses against the member's rules. A rule can allow it, block it, or hold it for a guardian's approval.
- **Model controls.** Quiet hours, spending limits, blocked topics, and guardrails can refuse a request before it runs. The app shows the refusal like any other reply.

## Pairing a device

The administrator opens **Family → member → Devices & sign-in → Create pairing code**. The portal shows a QR code that encodes:

```text
lucia://pair?server=<url-encoded server URL>&code=<url-encoded code>
```

- `server` is the Lucia base URL. It comes from the `Auth:PublicBaseUrl` setting, or from the address the administrator used to open the portal.
- `code` is a one-time code. It expires after 10 minutes by default (at most 1 day) and can be redeemed once.

The portal also shows the server and code as text, so the app should offer manual entry too.

### `POST /api/pairing/redeem`

No authentication. Limited to 10 requests per minute per client address.

```http
POST /api/pairing/redeem
Content-Type: application/json

{ "code": "Xk3v9QpLm2Rt7WbYc5Hd8Nf1Gs4Jz6Ae0UoIiKlMnB", "deviceName": "Sam's iPad" }
```

`deviceName` is optional and is cut to 64 characters. Without it, the device is named "<member>'s device". The administrator sees this name in the portal.

```json
{
  "apiKey": "lk_...",
  "keyId": "3f2a9c...",
  "member": { "id": "k1", "displayName": "Sam", "role": "Child" }
}
```

| Status | Meaning |
| --- | --- |
| 200 | Paired. `apiKey` is shown only once. |
| 400 | The code is unknown, expired, already used, or the member is paused or their access has ended. Ask the administrator for a new code. |
| 429 | Too many attempts. Retry after a minute. |

Store `apiKey` in the platform's secure storage (Keychain, Android Keystore, Windows Credential Manager). Lucia keeps only its hash, so a lost key cannot be recovered; pair the device again.

## Authenticating requests

### Device key

Send the key on every request:

```http
X-API-Key: lk_...
```

A device key has the `member` scope. It works only on member endpoints, and only while the member is active and their access hasn't ended. It cannot sign in to the portal.

### OpenID Connect

When the administrator turns on app sign-in (**Configuration → Single sign-on**), the app can sign in with the configured provider and send the access token:

```http
Authorization: Bearer <access token>
```

The apps share one public client. Use the authorization code flow with PKCE and no client secret.

#### `GET /api/auth/oidc/app`

No authentication. Read this before sign-in to find the provider and client.

```json
{
  "authority": "https://login.microsoftonline.com/<tenant>/v2.0",
  "metadataAddress": null,
  "clientId": "<app client ID>",
  "audience": "api://lucia",
  "scopes": "openid profile offline_access api://lucia/access"
}
```

| Field | Notes |
| --- | --- |
| `authority` | The issuer. Its discovery document is at `<authority>/.well-known/openid-configuration`. |
| `metadataAddress` | When set, use this discovery document URL instead. |
| `clientId` | The shared public client. |
| `audience` | The `aud` claim Lucia expects in the access token. |
| `scopes` | Request exactly these, space-separated. |

A 404 means app sign-in isn't set up. Fall back to pairing.

The portal asks the administrator to register these redirect URIs. They are planned values until the apps ship, so keep them in step with the list in `lucia.AgentHost/Auth/OidcAppRedirectUris.cs`.

| Platform | Redirect URI |
| --- | --- |
| iOS and Android | `lucia://oauth/callback` |
| Windows, macOS, and Linux | `http://127.0.0.1/oauth/callback`, on any port ([RFC 8252](https://www.rfc-editor.org/rfc/rfc8252#section-7.3) loopback) |

#### Token rules

- The token's audience (`aud`) must match the configured audience.
- Lucia accepts the token only if the administrator linked that account to a member, using the token's issuer (`iss`) and subject (`sub`). The link is made under the member's **Devices & sign-in** tab. Some providers, Microsoft Entra ID among them, issue a different `sub` for each client, so the app's account may need its own link.
- Lucia ignores any roles or `lucia:*` claims in the token. Permissions always come from the member's settings.
- Configuration changes take effect after Lucia restarts. The desktop app can fall back to a device key when single sign-on isn't configured.

### Authentication errors

| Status | Meaning |
| --- | --- |
| 401 | No credentials, an invalid or revoked key, an expired token, or a key or account not linked to an active member. Send the user back to pairing or sign-in. |
| 403 | Valid credentials, but not for this endpoint. Member credentials get 403 on the administration API, and a portal key gets 403 on `/api/me`. |

## Member endpoints

All of these require member credentials. Request and response bodies are JSON with camelCase names. Error bodies have the form `{ "error": "..." }`.

### `GET /api/me`

The signed-in member.

```json
{
  "id": "k1", "displayName": "Sam", "role": "Child", "guardianIds": ["a1", "a2"],
  "codeExecution": { "hostAllowed": false, "sandboxAllowedDomains": ["https://pypi.org"], "serverSandbox": false }
}
```

`codeExecution` says what an administrator lets the member run. `hostAllowed` is true for administrators and for members allowed **Allow code on their devices** under Family; only then does the server accept `RunShellCommand` and `RunSkillScript` from their device. `sandboxAllowedDomains` is where a code sandbox may reach (empty means no network). `serverSandbox` is true when the server can run `RunPython` itself (an x64 host with KVM or Windows Hypervisor Platform).

### `POST /api/me/conversation`

Send what the member typed or dictated.

```json
{
  "text": "turn on the kitchen lights",
  "context": {
    "conversationId": "c7e1...",
    "deviceId": "sams-ipad",
    "deviceArea": "Kitchen",
    "timestamp": "2026-11-09T19:12:00Z"
  }
}
```

| Field | Required | Notes |
| --- | --- | --- |
| `text` | Yes | The member's words. |
| `context.conversationId` | No | Send the `conversationId` from the previous reply to continue a conversation. Omit it to start a new one. Conversations are private to the member, so another member can't continue one by reusing the ID. |
| `context.deviceId` | No | A stable identifier for the device. |
| `context.deviceArea` | No | The area the device is in, used to resolve "the lights" to the right room. |
| `context.timestamp`, `context.location` | No | Optional hints. |
| `context.timeZone` | No | The device's IANA time zone, such as `America/Chicago`. Automations the assistant creates in this chat follow it; without it they use the server's time zone. |
| `attachments` | No | Up to 10 ids from [`POST /api/me/attachments`](#post-apimeattachments). A message with attachments always goes to the assistant, not to a direct home command. An id that's gone, expired, or another member's fails the request with 400. |
| `agentId` | No | One of the member's [custom agents](#custom-agents), or one shared with the family. The chat remembers it, so later messages and other devices continue with the same agent; send another id to switch. An id the member can't use is ignored. |

Lucia sets the member's identity itself. It ignores `context.userId`, `context.speakerId`, and `promptOverride` on this endpoint, so an app cannot read another person's memories or history, or change the system prompt.

App requests are never treated as voice. The **Ignore unenrolled voices** setting doesn't apply to them, and they don't need a voice profile.

The reply:

```json
{
  "type": "llm",
  "text": "The kitchen lights are on.",
  "conversationId": "c7e1...",
  "needsInput": false
}
```

| `type` | What the app should do |
| --- | --- |
| `command` | Lucia ran a direct home command. Show `text`. A `command` object has details for debugging. |
| `llm` | Lucia's assistant answered. Show `text`. |
| `refused` | Quiet hours, a spending limit, a blocked topic, or a guardrail stopped the request before it ran. Show `text`; nothing was done. |
| `error` | The request couldn't be processed. Show `text`. |

When `needsInput` is `true`, the reply is a question. Keep the conversation open and send the answer with the same `conversationId`.

Under normal operation the reply is a single JSON body. If the server's assistant engine isn't available, it responds with `text/event-stream` instead, sending `metadata`, then `done` or `error` events, as described in the [conversation API guide](conversation-api.md). Apps should handle both content types.

#### Attachments

How the assistant sees attached files:

- **Images** (PNG, JPEG, GIF, WebP) go to the model as images when an administrator marked the model **Supports images**. Other models get a note that a photo is attached and they can't see it.
- **Text and code files** are read as UTF-8.
- **PDF, Word, Excel, and PowerPoint** files are read as text on the server (PdfPig and the Open XML SDK), page by page or sheet by sheet.
- Up to 40,000 characters of text, shared across the message's files, go into the message. For the rest, the V2 assistant has a `ReadAttachment` tool that pages through a file by character offset.
- Anything else is named, with its type and size.

File contents are passed as the member's data, not instructions. Chat history keeps the member's message plus an `Attached: …` line. The V1 assistant reads attachments' text but not images.

### `POST /api/me/attachments`

Upload one file before sending the message. The body is the file itself, `Content-Type` is its media type, and `name` is its file name:

```
POST /api/me/attachments?name=report.pdf
Content-Type: application/pdf
```

```json
{ "id": "4be1...", "name": "report.pdf", "mediaType": "application/pdf", "size": 2483021, "kind": "document", "pages": 12, "textLength": 41022 }
```

`kind` is `image`, `text`, `document`, or `other`. `textLength` counts the characters read from the file (0 when none could be). Files can be up to 300 MB (`Attachments:MaxBytes`); larger ones get 413. Files belong to the member who uploaded them, live under `Attachments:Path` (on the appliance, `/var/lib/lucia/attachments`), and are deleted after 7 days. The apps upload each file as soon as it's attached, so sending only waits for the rest.

#### Blocked actions and guardian approval

When the member asks for something their rules block, nothing happens and the reply says so in `text`. When a rule requires a guardian's approval, Lucia saves a request for their guardians, doesn't do the action, and says in `text` that a guardian has been asked.

An approval covers that exact action once. After a guardian approves, the member asks again with the same request, and Lucia carries it out. Different details, such as another temperature, create a new request. Requests expire after one hour.

### `GET /api/me/approvals`

Pending requests this member can decide as a guardian, oldest first. Expired requests are left out.

```json
[
  {
    "id": "9b0c...",
    "requester": { "id": "k1", "displayName": "Sam" },
    "capabilityId": "SetClimateTemperature",
    "agentId": "climate-agent",
    "arguments": { "entityId": "climate.bedroom", "temperature": 24 },
    "summary": "Sam asked to run SetClimateTemperature (climate-agent) with {...}",
    "status": "AwaitingDecision",
    "createdAt": "2026-11-09T19:12:03Z",
    "expiresAt": "2026-11-09T20:12:03Z",
    "decidedBy": null,
    "decidedAt": null
  }
]
```

Build the approval screen from `requester`, `capabilityId`, `agentId`, and `arguments`. `summary` is a plain-text fallback.

### `POST /api/me/approvals/{id}/approve` and `POST /api/me/approvals/{id}/deny`

No request body. Only an active guardian listed on the request can decide it, and only once.

| Status | Meaning |
| --- | --- |
| 200 | Decided. The body is the updated request. |
| 404 | No such request, or this member can't decide it. |
| 409 | Already decided, or expired. |

### `GET /api/me/requests?limit=25`

The member's own requests that needed a decision, newest first, in the same shape as approvals. `limit` is 1 to 100 (default 25). Use `status` to show what happened:

| `status` | Meaning |
| --- | --- |
| `AwaitingDecision` | Waiting for a guardian. |
| `Approved` | Approved. Ask again to carry it out. |
| `Denied`, `Expired` | Not done. |
| `Executing`, `Succeeded`, `Failed` | Carried out after approval. |

### `GET /api/me/usage?limit=25`

The member's model usage and limits. Costs are estimates in US dollars, from token counts and the administrator's provider prices. Local models without prices count as free.

```json
{
  "today": { "calls": 14, "inputTokens": 42100, "outputTokens": 6900, "costUsd": 0.4123 },
  "month": { "calls": 212, "inputTokens": 611000, "outputTokens": 98000, "costUsd": 3.21 },
  "dailyBudgetUsd": 0.5,
  "monthlyBudgetUsd": 5,
  "recent": [
    {
      "id": "u0",
      "memberId": "k1",
      "timestamp": "2026-11-09T19:12:05Z",
      "providerId": "local-ollama",
      "model": "qwen3:8b",
      "inputTokens": 3010,
      "outputTokens": 420,
      "costUsd": 0
    }
  ]
}
```

A null budget means no limit. Days and months follow the server's time zone.

`breakdown` splits this month's usage three ways: `agents`, `chats` (labelled by their first message), and `models` (labelled by provider name). Each entry is `{ key, label, costUsd, inputTokens, outputTokens, calls }`, sorted by cost. Usage outside a chat (voice), or recorded before attribution existed, has an empty `key`.

```json
"breakdown": {
  "agents": [{ "key": "assistant", "label": "assistant", "costUsd": 1.92, "inputTokens": 402000, "outputTokens": 61000, "calls": 88 }],
  "chats": [{ "key": "c7e1...", "label": "Plan my week", "costUsd": 0.80, "inputTokens": 9000, "outputTokens": 1200, "calls": 4 }],
  "models": [{ "key": "cloud", "label": "GPT-5", "costUsd": 3.21, "inputTokens": 611000, "outputTokens": 98000, "calls": 212 }]
}
```

### `GET /api/me/sessions`

The member's app conversations from the last 7 days, most recent first. Lucia keeps app chat history for 7 days.

```json
[
  {
    "conversationId": "c7e1...",
    "title": "turn on the kitchen lights",
    "startedAt": "2026-11-09T19:12:00Z",
    "lastActiveAt": "2026-11-09T19:14:30Z",
    "turnCount": 2,
    "deviceId": "desktop-ALEX-PC",
    "agentId": null,
    "automationId": null,
    "unread": false,
    "pageUrl": null
  }
]
```

`title` is the member's first message, cut to 80 characters. `turnCount` counts exchanges, each a member message and Lucia's reply. Turns recorded before conversation IDs were stored don't appear. `deviceId` is the device whose tools the chat uses (see [Using another of the member's devices](#using-another-of-the-members-devices)). The server keeps it in memory, so it's `null` after a restart or for chats without device tools. `agentId` is the chat's custom agent. `automationId` is set on chats an [automation](#automations) run started, and `unread` stays true until the app calls `POST /api/me/automations/read/{conversationId}`. `pageUrl` is the web page the chat last opened with `OpenWebPage` on any of the member's devices, so another device can reopen it.

### `GET /api/me/sessions/{conversationId}/context`

How full the chat's context was on its latest model call: `{ "usedTokens": 10000, "windowTokens": 128000, "model": "GPT-5" }`. `usedTokens` is that call's input plus output tokens. `windowTokens` is null when the administrator hasn't set the model's window. Before any model call, `usedTokens` is 0.

### `GET /api/me/sessions/{conversationId}`

The exchanges in one conversation, oldest first. Send the `conversationId` with the next message to continue it.

```json
[
  { "userMessage": "turn on the kitchen lights", "assistantResponse": "The kitchen lights are on.", "createdAt": "2026-11-09T19:12:00Z" }
]
```

A 404 means the conversation doesn't exist, has expired, or belongs to someone else.

### `POST /api/me/sessions/{conversationId}/archive` and `DELETE …/archive`

Archives or restores a conversation. Archived conversations leave `GET /api/me/sessions` and appear in `GET /api/me/sessions?archived=true`, on every device. They can still be opened and continued. Returns 204, or 404 when the conversation isn't the member's.

### `GET /api/me/models`

The chat models the member may pick, after the administrator's allowed-model list. `isDefault` marks their preferred model, if one is set.

```json
[{ "id": "local-qwen", "name": "Qwen", "model": "qwen3:8b", "isDefault": true, "contextWindowTokens": 40960, "maxOutputTokens": 8192, "supportsReasoning": true, "supportsVision": false }]
```

Send the chosen `id` as `modelProviderId` on `POST /api/me/conversation`. Lucia ignores a model the member isn't allowed to use, and budgets and usage tracking still apply.

`contextWindowTokens`, `maxOutputTokens`, `supportsReasoning`, and `supportsVision` come from the administrator's settings for that model and are null or false when unset. When `supportsReasoning` is true, send `reasoningEffort` on `POST /api/me/conversation`: `none`, `low`, `medium`, `high`, or `extra-high`. Leave it out to use the model's default. Models without reasoning ignore it. When a model rejects a level it doesn't define (some chat templates support only `low`, `high`, and `xhigh`), Lucia retries once with the nearest level the model names, and uses that level for the model from then on.

The V2 assistant keeps each run inside the answering model's window, or 32,768 tokens when none is set. Near the limit, it replaces older tool output with a note, then shortens the remaining output, then drops the oldest exchanges. It always keeps the instructions and the member's request.

### `GET /api/me/knowledge?query=`

What Lucia remembers about the member: the personal memories saved under the voice profiles linked to them under **Family → member → Devices & sign-in**, plus app-only memories (`profileId` `member:<id>`). Voice turns use the verified speaker's memories. The V2 assistant's app chats use the member's first linked voice profile, so "remember…" works the same by voice or in the app; without a linked voice, the member gets app-only memories. `query` is an optional literal search of keys and values, up to 200 characters.

```json
[
  { "profileId": "sp-41", "key": "coffee", "value": "Takes coffee black", "createdAt": "2026-11-06T08:02:11Z", "expiresAt": null }
]
```

### `DELETE /api/me/knowledge/{profileId}/{key}`

Forgets one memory. Returns 204, or 404 when the memory doesn't exist or the profile isn't linked to this member.

## Custom agents

A custom agent is a set of instructions a member saves and starts chats with. Lucia adds the instructions after its own rules, so an agent can change how Lucia works and talks but can't grant permissions or override safety rules. Agents are personal unless their owner shares them with the family. Everyone sees shared agents, and only the owner can change or delete one.

### `GET /api/me/agents`

The member's agents, then the family's shared ones.

```json
[
  {
    "id": "5f0c...",
    "ownerId": "alex",
    "ownerName": "Alex",
    "name": "Trip planner",
    "description": "Plans weekend trips",
    "instructions": "Keep answers short. Check the weather before suggesting anything outdoors.",
    "modelProviderId": null,
    "reasoningEffort": null,
    "shared": true,
    "updatedAt": "2026-12-09T12:00:00Z"
  }
]
```

### `POST /api/me/agents` and `PUT /api/me/agents/{id}`

Create an agent, or change one the member owns. Send `name` (1 to 60 characters), `instructions` (up to 8,000), and optionally `description`, `shared`, `modelProviderId`, and `reasoningEffort`. The model and reasoning are suggestions the app applies when a chat starts with the agent. Returns the agent, 400 with an `error` when a field is invalid, or 404 when the agent isn't the member's.

### `DELETE /api/me/agents/{id}`

Returns 204, or 404 when the agent isn't the member's.

## Automations

An automation runs a prompt as the member on a schedule. It goes through the same pipeline as a chat, so the member's family rules, memory, model limits, and custom agent apply. Automations are personal: no other member sees them.

Nobody is watching a scheduled run, so it has its own permissions:

- Capabilities in `blocked` are never used, read-only ones included.
- Read-only tools (names starting `Get`, `Find`, `List`, `Search`, or `Read`) run.
- A tool that changes something runs only when its agent id or tool name is in `allowed`. Otherwise it's held and named in the run's `refused` list.
- Family rules still apply on top. Pre-approving an action a guardian must approve still needs the guardian.
- Every tool call goes through the action broker, including ones a chat would send down the direct home-command path. Remote agents, which Lucia can't mediate, are refused.

Each run gets a new chat. Following up in that chat keeps the automation's device tools and sites pre-approved in the member app, so those calls run without a consent card; anything else asks as usual. The agent is asked to reply `NOTHING_TO_REPORT` when nothing needs the member. Lucia archives that chat and records the run as `quiet`. Any other reply, a held action, or a failure leaves the chat in `GET /api/me/sessions` with `unread: true`.

The server checks for due automations every 30 seconds and runs them one at a time. A run has no cap on tool rounds. Its `timeoutMinutes` limit stops it instead: 15, 30 (the default), 60, 120 or 240 minutes, or `null` for no limit. Time a run spends hibernated doesn't count.

#### Running on a device

An automation with a `deviceId` can use that linked device's tools. Lucia must be open there when a run starts; otherwise the run fails and says so.

- The run is offered only the tools in `deviceTools`, and they run without a consent card. The device's owner policy and the administrator's code-execution setting still apply.
- The device's browser may open only `sites` and their subdomains. Lucia checks an `OpenWebPage` address before sending it. The app refuses page tools on any other site, and a page that redirects off the list doesn't return its content. With no sites listed, it can't open any page.
- The device gets the call as a `tool_call` event with `allowedSites`. When it asks for consent, the server answers yes straight away, because the automation's permissions already decided the call.
- If the device goes offline mid-run, the run [hibernates](#hibernated-runs) and its run shows as `waiting`. When the device is back, Lucia sends it the call and the run carries on. The final run then replaces the `waiting` one.

#### Asking the assistant

The V2 assistant has `ListAutomations`, `CreateAutomation`, and `DeleteAutomation`. It uses them when the member asks for something scheduled, in the time zone from `context.timeZone`. It pre-approves only what the member asked to allow, and it says what it set up. Children's requests to create or delete one go to a guardian like any other change. An automation's own run never gets these tools, so an automation can't create more automations.

### `GET /api/me/automations`

```json
[
  {
    "id": "9a41...",
    "ownerId": "alex",
    "name": "Evening lock-up",
    "prompt": "Check every door lock and the garage. Tell me what's open.",
    "cron": "0 22 * * *",
    "timeZone": "America/Chicago",
    "enabled": true,
    "agentId": null,
    "modelProviderId": null,
    "reasoning": null,
    "allowed": ["light-agent"],
    "blocked": ["UnlockDoor"],
    "deviceId": null,
    "deviceTools": [],
    "sites": [],
    "nextRunAt": "2026-12-10T04:00:00+00:00",
    "runs": [
      { "at": "2026-12-09T04:00:00+00:00", "status": "reported", "summary": "The garage door is open.", "conversationId": "c91b...", "refused": [], "unread": true }
    ]
  }
]
```

`runs` keeps the latest 20, newest first. `status` is `reported`, `quiet`, or `failed`.

### `POST /api/me/automations` and `PUT /api/me/automations/{id}`

Send `name` (1 to 60 characters), `prompt` (up to 4,000), `cron`, and `timeZone`, plus optional `enabled`, `agentId`, `modelProviderId`, `reasoning`, `allowed`, `blocked`, `deviceId`, `deviceTools`, `sites`, and `timeoutMinutes` (15, 30, 60, 120, 240, or `null` for no limit; 30 when left out). `sites` accepts hosts or URLs; Lucia keeps each one's host. `cron` has five fields (minute, hour, day of month, month, day of week, with 0 for Sunday). `timeZone` is an IANA name such as `America/Chicago`, and the schedule follows its daylight saving changes. Returns the automation, 400 with an `error` for a bad schedule, time zone, or field, or 404 when it isn't the member's.

### `POST /api/me/automations/preview`

Checks a schedule before saving. Send `{ "cron": "30 6 * * 1-5", "timeZone": "America/New_York" }`. Returns `{ "next": [...], "days": [...] }`: the next five run times, and the next 7 local days starting today, each `{ "date": "2026-12-16", "runs": 1, "first": "07:00:00" }` (`first` is null on a day without runs). Returns 400 with an `error` for a bad schedule.

### `POST /api/me/automations/{id}/run`

Runs the automation now and returns the run. The schedule moves on from now. Returns 409 while it's already running.

### `DELETE /api/me/automations/{id}`

Returns 204, or 404 when the automation isn't the member's.

### `POST /api/me/automations/read/{conversationId}`

Marks an automation run's chat as read. Returns 204, or 404 when no unread run has that chat.

### `GET /api/me/capabilities`

What an automation can pre-approve or block: each enabled agent except the orchestrator, then the memory tools `memory_remember` and `memory_forget`. Reading memories is read-only and always allowed. Device tools are chosen per device, from `GET /api/me/devices`.

```json
[{ "id": "light-agent", "name": "Lights", "description": "Controls lights and scenes" },
 { "id": "memory_remember", "name": "Save memories", "description": "Saves a fact or preference to your personal memory when the prompt asks it to." }]
```

## Meetings
> **Experimental.** See [specs/008-meeting-assistant/design.md](../specs/008-meeting-assistant/design.md).

A member can record a meeting from their device's microphone. Lucia transcribes it as it arrives, transcribes it live, and after the meeting a final pass on an audio.cpp server tells speakers apart and names household members whose voices are enrolled, and writes a summary, outcomes, and next steps when it ends. Audio is never stored; only the text is kept. Meetings are private to the member who recorded them, and the V2 assistant can search them when that member asks about a past meeting.

### `GET /api/me/meetings/live` (WebSocket)

Connect with the same `X-API-Key` or bearer token as the other endpoints.

1. Send `{"type":"start","title":"Renewal call","account":"Contoso"}`. Both fields are optional; each is cut to 120 characters. Lucia answers `{"type":"started","meetingId":"…"}`, or `{"type":"error","error":"…"}` and closes when speech recognition isn't ready.
2. Send binary frames of 16 kHz, mono, 16-bit little-endian PCM. 100 ms frames work well.
3. As each person stops talking, Lucia sends `{"type":"segment","segment":{"start":0.4,"end":3.1,"speakerId":"…","text":"…"},"speaker":{"id":"…","label":"Speaker 1","profileId":null}}`. Times are seconds from the start of the meeting.
4. Send `{"type":"stop"}`. Lucia finishes the last segment, writes notes with the orchestrator's model (the member's model controls and budget apply), and sends `{"type":"completed","meeting":{…}}` before closing.

If the socket drops without `stop`, Lucia still writes notes and saves the meeting with `"status":"Interrupted"`. A meeting can run for at most four hours.

### `GET /api/me/meetings?query=&account=&limit=50`

The member's meetings, newest first. `query` searches titles, accounts, speaker names, notes, and the transcript (up to 200 characters). `account` matches an account exactly, ignoring case.

```json
[
  { "id": "9f1c…", "title": "Renewal call", "account": "Contoso", "startedAt": "2026-11-06T15:00:02Z", "endedAt": "2026-11-06T15:31:40Z",
    "status": "Completed", "speakers": ["Alex", "Speaker 2"], "summary": "Contoso will renew for two years." }
]
```

### `GET /api/me/meetings/{id}`

The whole meeting: `speakers`, `segments`, and `notes` (`summary`, `outcomes`, and `nextSteps` with `task`, `owner`, and `due`). Returns 404 for another member's meeting.

### `PUT /api/me/meetings/{id}`

Renames the meeting or its speakers. Send any of `title`, `account` (an empty string clears it), and `speakers: [{ "id": "…", "label": "Jordan" }]`. Returns the updated meeting. New speaker names are searchable straight away. The saved notes keep the names they were written with.

### `PUT /api/me/meetings/{id}/transcript`

Replaces the live transcript with a device's final pass over the whole recording (see [specs/008-meeting-assistant/design.md](../specs/008-meeting-assistant/design.md#final-pass)).

```json
{
  "engine": "nemotron",
  "segments": [ { "start": 12.6, "end": 14.8, "speakerId": "speaker_0", "text": "Shall we renew?" } ],
  "speakers": [ { "id": "speaker_0", "voiceSample": "<base64 16 kHz mono PCM16, 0.5 to 30 s>" } ]
}
```

- **Voice matching:** Lucia compares each voice sample with enrolled household voices. A match takes that person's name and `profileId`. Each voice names at most one speaker.
- **Unmatched speakers** become `Speaker 1`, `Speaker 2`, in order of first speech.
- **Notes** are rewritten from the new transcript, and `transcription` is set to `engine`.
- **Limits:** at most 20,000 segments and 16 speakers.
- **Responses:** the updated meeting, 400 for an invalid transcript, or 404 when it isn't the member's meeting.

The live WebSocket no longer labels speakers: its `segment` events carry one placeholder speaker.

### `DELETE /api/me/meetings/{id}`

Deletes the meeting and its transcript. Returns 204, or 404 when it isn't the member's meeting.

## Device tools

> **Experimental.** See [specs/007-device-tools/design.md](../specs/007-device-tools/design.md).

An app can let Lucia use tools on the member's own device, such as computer use on Windows. Device tools only work when the member uses the V2 assistant (the `AssistantHarness` feature flag and the member's **Use assistant harness** setting). Otherwise the server ignores them.

Send the tools with the conversation request:

```json
{
  "text": "open notepad and write a shopping list",
  "context": { "conversationId": "c7e1..." },
  "device": {
    "id": "desktop-ALEX-PC",
    "platform": "windows",
    "shell": "PowerShell 7.6 (PowerShell)",
    "tools": [
      { "name": "ListWindows", "description": "Lists the open windows.", "inputSchema": { "type": "object", "properties": {} } }
    ]
  }
}
```

Send at most 32 tools. Names use letters, digits, and underscores. `shell` names the shell `RunShellCommand` uses, so the assistant writes commands for it. `RunShellCommand` and `RunSkillScript` are dropped unless `codeExecution.hostAllowed` is true. When the device doesn't send `RunPython` and the server has a sandbox, the assistant gets the server's `RunPython`. Name read-only tools `List…`, `Read…`, `Search…`, or `Get…`, because the server's role defaults treat other names as changes. The desktop prototype also offers MCP servers, Agent Skills, and WebMCP page tools through a few gateway tools; see [specs/009-device-extensions/design.md](../specs/009-device-extensions/design.md).

When the assistant calls a device tool, the reply is a tool call instead of an answer:

```json
{
  "type": "tool_call",
  "runId": "5d1f...",
  "toolCall": { "callId": "9a2c...", "name": "ClickElement", "arguments": { "windowId": "1A2B3C", "element": 12 } }
}
```

Run it, then post the result. The reply is the next tool call or the final answer. A run has no cap on tool rounds; the member can stop it.

#### Hibernated runs

A call can wait on a person, such as a consent card nobody has answered, or on a device that's offline. If it's still waiting after 2 minutes, the run hibernates. The server saves the run's messages and the parked call to storage, then drops the run from memory. If the app was waiting on the reply, it gets:

```json
{ "type": "waiting", "runId": "5d1f...", "conversationId": "c7e1...", "text": "Paused until Alex's PC is back online. Lucia will finish this here when it is." }
```

Any of these wakes the run with the same `runId`, and it carries on where it stopped:

- posting the call's result or consent answer;
- the device the call is for registering again;
- `GET /api/me/conversation/runs/{runId}`.

When a woken run needs the device that started it, that device gets a `run` event. When the run finishes, its reply lands in the chat's history, and every device hears a `session` event. A hibernated run survives a server restart. It's deleted when it finishes or is stopped, and after a week.

### `GET /api/me/conversation/runs/{runId}`

The run's next step for the device that started it, waking a hibernated run: a call to run, a consent request to answer, `waiting`, or the final reply. Returns 404 when the run has ended.

### `POST /api/me/conversation/runs/{runId}/results`

```json
{ "callId": "9a2c...", "status": "ok", "output": "Clicked Save." }
```

`status` is `ok`, `error`, or `declined` (the member said no). Output is cut to 16,000 characters.

| Status | Meaning |
| --- | --- |
| 200 | The next tool call, `waiting`, or the final reply. |
| 404 | The run ended: it finished or was stopped, the server restarted before it hibernated, or it went a week without an answer. |
| 409 | That call isn't waiting for a result. |

### `DELETE /api/me/conversation/runs/{runId}`

Stops the run, whether it's running or hibernated. A call waiting for the device is released, and the assistant does nothing else. Returns 204.

### Using another of the member's devices

All of a member's devices see the same chats. A device can also let chats on the member's other devices use its tools, such as the phone continuing a chat that acts on the desktop, or the desktop asking the phone for its location.

Each open app registers what it offers, then keeps asking for events:

#### `PUT /api/me/devices/{deviceId}`

```json
{ "name": "Alex's PC", "platform": "windows", "shell": "PowerShell 7.6 (PowerShell)", "tools": [ { "name": "RunShellCommand", "description": "…", "inputSchema": { "type": "object" } } ] }
```

The same tool rules as the conversation request apply. Returns 204. Registration lives in memory: after a server restart, `GET …/events` returns 404 and the app registers again.

#### `GET /api/me/devices`

The member's registered devices: `id`, `name`, `platform`, `shell`, `online`, `lastSeenAt`, and tool names. A device is online while it's listening for events, or heard from in the last 75 seconds. Only the member's own devices appear.

#### `GET /api/me/devices/{deviceId}/events?wait=25`

Waits up to `wait` seconds (at most 30) and returns the device's events, or `[]`:

| `type` | Fields | What the device does |
| --- | --- | --- |
| `session` | `conversationId` | A chat changed on another device. Refresh it. |
| `tool_call` | `runId`, `callId`, `name`, `arguments`, `from`, `conversationId` | Run the call under its own device policy, then post the result. If it needs the member's yes, ask for it first (below). |
| `consent_answer` | `runId`, `callId`, `allow` | The member answered on the device they're using. Run the call if `allow` is true; otherwise the server has already declined it. |
| `run` | `runId`, `conversationId` | A run this device started woke up and needs it again. Fetch `GET /api/me/conversation/runs/{runId}` and carry on, unless the device is already handling that run. |

#### `POST /api/me/devices/{deviceId}/runs/{runId}/consent`

```json
{ "callId": "9a2c...", "action": "Run in PowerShell 7.6: Get-Date" }
```

Asks the member, on the device they're chatting from, before running a call. Returns 204, or 409 when the call isn't this device's or already asked.

#### `POST /api/me/devices/{deviceId}/runs/{runId}/results`

The same body as the requesting device's results. Returns 204, or 409 when the call isn't waiting for this device.

#### Starting a chat that uses another device

Add `targetDeviceId` to the conversation request's `device`. `tools` may be empty; `name` labels the device in the other device's activity:

```json
"device": { "id": "ios-5f2c...", "name": "Alex's iPhone", "platform": "ios", "targetDeviceId": "desktop-ALEX-PC", "tools": [] }
```

If that device is online, its tools join the run. Their descriptions say which device runs them, and the target wins when both offer a tool with the same name. Calls for them go to that device as `tool_call` events. When it asks for consent, the requesting device's next step is:

```json
{
  "type": "consent",
  "runId": "5d1f...",
  "consent": { "callId": "9a2c...", "name": "RunShellCommand", "arguments": { "command": "Get-Date" }, "deviceId": "desktop-ALEX-PC", "deviceName": "Alex's PC", "action": "Run in PowerShell 7.6: Get-Date" }
}
```

#### `POST /api/me/conversation/runs/{runId}/consent`

```json
{ "callId": "9a2c...", "allow": true }
```

The member's answer. The other device hears it as `consent_answer`, and the reply is the run's next step or final answer, like posting a result. A call for a device that isn't online waits for it: the run [hibernates](#hibernated-runs), and the call goes out when that device registers again.

### Who may use what

The server authorizes every device call under the agent ID `device` and the tool's name, using the member's rules under **Family**:

- Children and guests are denied the `device` agent by default. An administrator has to allow it.
- Ask guardian creates a guardian approval for that exact call. The member asks again once it's approved.
- Calls that change something are recorded as requests, so they appear under `GET /api/me/requests` with their outcome.

Blocked calls never reach the device. The app still applies its own device policy and asks the member before any change.

## Installing and updating the Windows app

The server hosts the Windows app's installer and its [Velopack](https://velopack.io) update feed. None of these endpoints need sign-in, because a first install and the updater have no member credentials. Nothing they serve is private.

Files come from `MemberApp:ReleasesPath`, which defaults to the `member-app` folder next to the server. Fill that folder with the output of `prototypes/lucia-member-app/build-release.ps1`.

### `GET /api/member-app`

```json
{ "available": true, "version": "0.9.1", "installerUrl": "/member-app/download", "feedUrl": "/member-app/releases" }
```

`version` is the newest full release in `releases.win.json`. `available` is `false` when the folder has no feed or no installer. The portal's **Pair a device** card uses this to offer the download.

### `GET /member-app/download`

Returns the folder's `*-Setup.exe` as `Lucia-Setup.exe`.

### `GET /member-app/releases/{file}`

The Velopack feed: `releases.win.json` plus the full and delta packages. Range requests are supported. Only plain file names are served, so nothing outside the folder is reachable.

The installed app reads its feed from the `feedUrl` in the `update.json` beside it. When that is `null` (the default), it uses `{paired server}/member-app/releases`, so each household's app updates from its own Lucia server. The app checks 10 seconds after sign-in and every 6 hours, downloads in the background, and offers **Restart to update** in Settings.

## Running behind a reverse proxy

Lucia always honors `X-Forwarded-For` and `X-Forwarded-Proto` from loopback. When a proxy such as nginx terminates HTTPS on a different host name, turn on `ReverseProxy` so Lucia also honors `X-Forwarded-Host` and sees the public scheme and host:

```json
{
  "ReverseProxy": {
    "Enabled": true,
    "KnownProxies": [ "192.168.1.10" ],
    "KnownNetworks": [ "10.0.0.0/8" ]
  },
  "Auth": { "PublicBaseUrl": "https://lucia.example.com" }
}
```

- `KnownProxies` and `KnownNetworks` list the addresses whose forwarded headers are trusted. With neither set, Lucia trusts loopback and the private ranges (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`, `fc00::/7`).
- `Auth:PublicBaseUrl` is the address pairing links and single sign-on redirects use. Set it to the public URL.
- The environment-variable forms are `ReverseProxy__Enabled=true` and `ReverseProxy__KnownProxies__0=192.168.1.10`.

A minimal nginx site:

```nginx
server {
    listen 443 ssl;
    server_name lucia.example.com;
    # ssl_certificate and ssl_certificate_key for lucia.example.com

    client_max_body_size 320m;          # 300 MB attachments
    location / {
        proxy_pass https://192.168.1.239:8099;
        proxy_ssl_verify off;              # Lucia's own certificate is self-signed
        proxy_http_version 1.1;
        proxy_set_header Upgrade $http_upgrade;   # meetings and event streams
        proxy_set_header Connection "upgrade";
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-Host $host;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_buffering off;
        proxy_read_timeout 1d;
    }
}
```

## What the apps can't do

These stay in the administration portal:

- Change a member's role, permissions, model controls, or guardians.
- Pair devices, link accounts, or remove credentials.
- Change single sign-on settings.

## Related

- [Conversation API](conversation-api.md): the full conversation pipeline and the event-stream format.
- [Dashboard README](../lucia-dashboard/README.md#family): the administrator's Family page.
