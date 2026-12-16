# Lucia Dashboard

The Lucia Dashboard is a React management UI for the [Lucia](../README.md) home assistant AI platform. It provides real-time monitoring, agent configuration, trace inspection, and full system administration through a mobile-responsive interface with System, Light, and Dark themes.

## Tech Stack

- **React 19** with TypeScript 5.9
- **Vite 7** for development and bundling
- **Tailwind CSS 4** for styling
- **TanStack Query 5** for server-state management
- **React Router 7** for client-side routing
- **XYFlow (React Flow)** for agent mesh graph visualization
- **Lucide React** for icons
- **Playwright** for E2E testing

## Prerequisites

- **Node.js 22+**
- A running Lucia AgentHost backend (default: `http://localhost:5151`)

## Getting Started

```bash
# Install dependencies
npm install

# Start development server
npm run dev
```

The dev server starts at **http://localhost:7233** by default and proxies API requests to the AgentHost backend.

### Running via Aspire

When launched through the .NET Aspire AppHost (`dotnet run --project lucia.AppHost`), the dashboard starts automatically. Aspire injects the AgentHost URL via environment variables so no manual proxy configuration is needed.

## Available Scripts

| Script | Description |
|--------|-------------|
| `npm run dev` | Start Vite dev server with HMR |
| `npm run build` | Type-check with `tsc` then build for production |
| `npm run lint` | Run ESLint across the project |
| `npm run preview` | Preview the production build locally |

## Project Structure

```
src/
├── api.ts              # Typed API client (50+ functions)
├── types.ts            # Shared TypeScript interfaces
├── App.tsx             # Root component, routing, sidebar navigation
├── auth/
│   └── AuthContext.tsx  # Authentication provider and route guards
├── pages/              # 20 page components (one per route)
│   ├── ActivityPage.tsx          # Real-time agent mesh & event stream
│   ├── AgentDefinitionsPage.tsx  # Create/edit agent definitions
│   ├── AgentsPage.tsx            # Agent registry & test chat
│   ├── AlarmsPage.tsx            # Alarm clock management
│   ├── ConfigurationPage.tsx     # System configuration editor and single sign-on
│   ├── EntityLocationPage.tsx    # Entity-to-area mapping
│   ├── ExportPage.tsx            # JSONL dataset export for fine-tuning
│   ├── FamilyPage.tsx            # Family members, permissions, model controls, device pairing
│   ├── ListsPage.tsx             # List management
│   ├── LoginPage.tsx             # API key and single sign-on login
│   ├── MatcherDebugPage.tsx      # Entity matcher diagnostics
│   ├── McpServersPage.tsx        # MCP tool server management
│   ├── ModelProvidersPage.tsx    # LLM provider configuration
│   ├── PluginsPage.tsx           # Plugin installation & management
│   ├── PresencePage.tsx          # Presence sensor configuration
│   ├── PromptCachePage.tsx       # Routing/chat cache management
│   ├── SetupPage.tsx             # Guided onboarding wizard
│   ├── SkillOptimizerPage.tsx    # Skill threshold tuning
│   ├── TasksPage.tsx             # Active & archived task viewer
│   ├── TraceDetailPage.tsx       # Individual trace inspection
│   └── TraceListPage.tsx         # Trace browsing with filters
├── components/         # Shared reusable components
│   ├── CustomSelect.tsx          # Styled dropdown select
│   ├── EntityMultiSelect.tsx     # Multi-entity picker
│   ├── MeshGraph.tsx             # React Flow agent mesh visualization
│   ├── PluginConfigTab.tsx       # Plugin configuration panel
│   ├── PluginRepoDialog.tsx      # Plugin repository browser
│   ├── RestartBanner.tsx         # Service restart notification
│   ├── SkillConfigEditor.tsx     # Skill parameter editor
│   └── SpanTimeline.tsx          # Trace span timeline view
└── hooks/
    └── useActivityStream.ts      # SSE hook for live activity events
```

## API Proxy

The Vite dev server proxies API requests to the AgentHost backend. The proxy target is resolved in this order:

1. `services__lucia-agenthost__https__0` — set by Aspire
2. `services__lucia-agenthost__http__0` — set by Aspire
3. `http://localhost:5151` — default fallback

Proxied route prefixes: `/api`, `/agents`, `/a2a`, `/agent` (POST only).

## Authentication

The dashboard uses API key authentication with HMAC-signed sessions:

1. **First run** — The setup wizard at `/setup` generates a dashboard API key.
2. **Login** — Users authenticate at `/login` with their API key, or with single sign-on when it's turned on.
3. **Route guards** — `AuthContext` redirects unauthenticated users to login and users who haven't completed setup to the wizard.

### Single sign-on

**Configuration → Single sign-on** connects Lucia to an OpenID Connect provider
such as Microsoft Entra ID, Google, Authentik, or Keycloak. One provider serves
two separate switches.

- **Portal sign-in** adds a "Sign in with single sign-on" button to the login
  page. Register Lucia with the provider as a web application, add the redirect
  URI the page lists (`<your Lucia address>/api/auth/oidc/callback`), then enter
  the client ID and, if the provider requires one, the client secret. Lucia
  never sends the secret back to the browser.
- **App sign-in** lets family members sign in to the Lucia apps. Register one
  public client with no secret for every platform. The page lists the redirect
  URIs the apps are expected to use. They are marked as planned because the
  apps haven't shipped.

Only an account linked to an active Administrator family member can sign in to
the portal. Link it under **Family**, on the member's **Devices & sign-in** tab.
If someone signs in before their account is linked, the login page shows the
issuer and subject to link. Lucia rechecks the link on every request, so
unlinking, pausing, or demoting the member ends their portal session.

Lucia builds the sign-in handlers at startup, so saved changes take effect
after a restart.

## Custom agent tools

The **Agent Tools** picker in **Definitions > New Agent** lists registered plugin
providers and MCP servers. Select individual tools from either source. Plugin
descriptions and initialization errors appear with each provider; discovery
failures in one source do not hide tools from the other.

Saved selections use the existing server ID and tool name fields. Plugin IDs use
`plugin:{providerName}`. Unavailable plugin selections stay in the definition
until explicitly removed, even if discovery fails. Fix the plugin configuration
and restart Lucia to retry initialization. Use **Reload Agents** after saving
to apply the new selection.

Run the picker regression checks against a production build:

```powershell
npm run build
node --test tests\agent-plugin-tools.mjs
```

These checks use the installed Playwright Chromium browser and mocked API
responses, without modifying a running Lucia instance.

## Appliance OS update prerequisites

The Appliance page reports why an OS update is blocked, including unavailable
RootFS A/B checks or disabled redundancy. The manager rechecks prerequisites
when an operation is submitted. Missing readiness fields from an older manager
do not count as approval. Lucia-only updates and normal service controls remain
available. The installer also warns that writing an NVMe image does not enable
RootFS A/B in firmware; it does not remove the offline setup path.

The two update controls can target different release tags. App-only releases
do not hide an older compatible OS update or the latest supported installer.
The installer link opens the release that actually contains its image.

Progress shows the current phase, not a weighted estimate of the whole update.
Downloads aggregate all parts; OS writes use uncompressed partition sizes.
Unknown totals use an indeterminate progress bar. Validation and restart are
separate phases, and reaching 100% does not mark an update successful.
Reloading or reconnecting retrieves the same operation ID. Failures keep their
last phase and measured bytes. Older OS helpers report indeterminate apply
progress until updated through an approved OS or repair path.

## Running version

Non-appliance deployments display the running server's version below Sign Out
in the sidebar, including in the mobile drawer. Docker builds embed `VERSION`
as `LUCIA_VERSION`; the footer reads it through the authenticated
`GET /api/system/version` endpoint. Untagged local builds report `development`.
An unavailable endpoint shows `Version unavailable` without blocking navigation.

## Voice onboarding traces
Cmd Traces labels voice enrollment as **Voice onboarding**. Its detail view shows
the stage, whether another reply is needed, and the returned conversation ID
alongside the incoming request context. Personal answers are redacted, and no
command-match score or LLM invocation is shown for the local workflow.

## Family

Open **Family** in the sidebar to manage the people who use the Lucia apps. The
web dashboard stays an administration portal; family members use their own apps.

- **Members:** add administrators, adults, children, and time-limited guests.
  A child needs at least one active adult or administrator as a guardian, and a
  guardian cannot be removed while they are a child's only guardian.
- **Permissions:** each agent can follow the role default, or be set to Allow,
  Ask guardian, or Block for that member. Individual tools can be overridden by
  name; the stricter of the agent and tool rules applies.
- **Model & safety:** allowed and preferred model providers, daily and monthly
  spending limits, extra instructions, blocked topics, quiet hours, and the
  optional prompt-injection and personal-data guardrails. Spending is estimated
  from the input and output token prices on each provider (Providers page).
- **Devices & sign-in:** create a one-time QR pairing code for a member's phone
  or tablet, link an enrolled voice profile, link a single sign-on account, and
  remove any of them. Removing a device key stops that device immediately.
  When the server hosts a Windows app release, the **Pair a device** section
  also links its installer (see `docs/member-app-api.md`).
- **Usage:** today's and this month's estimated spending against the limits,
  with the latest model calls.

Single sign-on settings live under **Configuration → Single sign-on**.

Guardians approve requests from the apps, not from this portal. The API the
apps use is described in the [family member app API](../docs/member-app-api.md).

## User memories

Open **User memories** in the sidebar, or **View memories** on an enrolled voice
profile. The page uses the stable profile ID to list personal memories, including
preferred name, birthday, and preferences shared during conversations. Existing
room and preference entries remain available. It supports search, inline editing, and
confirmed deletion of individual entries. Edits retain the entry's expiration.

Internal chat-history entries are excluded. The store records a save time and
optional expiration, but does not record whether the author was onboarding or an
AI tool. Results are limited to 200 matches; use search to find older entries.
Administrator sessions can manage other profiles through the existing memory API.
With Neo4j Agent Memory enabled, this page still shows the built-in store only.
Onboarding answers and facts learned in conversation are in the Neo4j graph.

## Building for Production

```bash
npm run build
```

Output is written to `dist/`. The production build is a static SPA that expects the AgentHost API to be available at the same origin (or behind a reverse proxy).
