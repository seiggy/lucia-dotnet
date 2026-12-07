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
{ "id": "k1", "displayName": "Sam", "role": "Child", "guardianIds": ["a1", "a2"] }
```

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

### `GET /api/me/sessions`

The member's app conversations from the last 7 days, most recent first. Lucia keeps app chat history for 7 days.

```json
[
  {
    "conversationId": "c7e1...",
    "title": "turn on the kitchen lights",
    "startedAt": "2026-11-09T19:12:00Z",
    "lastActiveAt": "2026-11-09T19:14:30Z",
    "turnCount": 2
  }
]
```

`title` is the member's first message, cut to 80 characters. `turnCount` counts exchanges, each a member message and Lucia's reply. Turns recorded before conversation IDs were stored don't appear.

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
[{ "id": "local-qwen", "name": "Qwen", "model": "qwen3:8b", "isDefault": true }]
```

Send the chosen `id` as `modelProviderId` on `POST /api/me/conversation`. Lucia ignores a model the member isn't allowed to use, and budgets and usage tracking still apply.

### `GET /api/me/knowledge?query=`

What Lucia remembers about the member: the personal memories saved under the voice profiles linked to them under **Family → member → Devices & sign-in**. Lucia saves personal memories only for verified voice speakers, so a member without a linked voice profile has none. `query` is an optional literal search of keys and values, up to 200 characters.

```json
[
  { "profileId": "sp-41", "key": "coffee", "value": "Takes coffee black", "createdAt": "2026-11-06T08:02:11Z", "expiresAt": null }
]
```

### `DELETE /api/me/knowledge/{profileId}/{key}`

Forgets one memory. Returns 204, or 404 when the memory doesn't exist or the profile isn't linked to this member.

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
    "tools": [
      { "name": "ListWindows", "description": "Lists the open windows.", "inputSchema": { "type": "object", "properties": {} } }
    ]
  }
}
```

Send at most 32 tools. Names use letters, digits, and underscores. Name read-only tools `List…`, `Read…`, or `Get…`, because the server's role defaults treat other names as changes.

When the assistant calls a device tool, the reply is a tool call instead of an answer:

```json
{
  "type": "tool_call",
  "runId": "5d1f...",
  "toolCall": { "callId": "9a2c...", "name": "ClickElement", "arguments": { "windowId": "1A2B3C", "element": 12 } }
}
```

Run it, then post the result. The reply is the next tool call or the final answer.

### `POST /api/me/conversation/runs/{runId}/results`

```json
{ "callId": "9a2c...", "status": "ok", "output": "Clicked Save." }
```

`status` is `ok`, `error`, or `declined` (the member said no). Output is cut to 16,000 characters.

| Status | Meaning |
| --- | --- |
| 200 | The next tool call or the final reply. |
| 404 | The run ended: it finished, was stopped, or passed its 10-minute limit. |
| 409 | That call isn't waiting for a result. |

### `DELETE /api/me/conversation/runs/{runId}`

Stops the run. A call waiting for the device is released, and the assistant does nothing else. Returns 204.

### Who may use what

The server authorizes every device call under the agent ID `device` and the tool's name, using the member's rules under **Family**:

- Children and guests are denied the `device` agent by default. An administrator has to allow it.
- Ask guardian creates a guardian approval for that exact call. The member asks again once it's approved.
- Calls that change something are recorded as requests, so they appear under `GET /api/me/requests` with their outcome.

Blocked calls never reach the device. The app still applies its own device policy and asks the member before any change.

## What the apps can't do

These stay in the administration portal:

- Change a member's role, permissions, model controls, or guardians.
- Pair devices, link accounts, or remove credentials.
- Change single sign-on settings.

## Related

- [Conversation API](conversation-api.md): the full conversation pipeline and the event-stream format.
- [Dashboard README](../lucia-dashboard/README.md#family): the administrator's Family page.
