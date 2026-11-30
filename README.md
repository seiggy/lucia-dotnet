<p align="center">
  <img src="./lucia.png" width="250">
</p>

# Lucia — Autonomous Home Assistant AI

[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&labelColor=2C003E&color=5656FF)](https://dotnet.microsoft.com/)
[![Agent Framework](https://img.shields.io/badge/Agent%20Framework-1.0.0-blue)](https://learn.microsoft.com/agent-framework/)
[![License](https://img.shields.io/github/license/seiggy/lucia-dotnet)](LICENSE)
[![Home Assistant](https://img.shields.io/badge/Home%20Assistant-Compatible-41BDF5)](https://www.home-assistant.io/)
![Latest Version](https://img.shields.io/badge/v1.2.0-cornflowerblue?logo=homeassistantcommunitystore&label=Release)

Lucia *(pronounced LOO-sha)* is an open-source, privacy-focused AI assistant that serves as a complete replacement for Amazon Alexa and Google Home. Built on the [Microsoft Agent Framework](https://learn.microsoft.com/agent-framework/) with a multi-agent architecture, Lucia provides autonomous whole-home automation management through deep integration with Home Assistant. A full-featured React dashboard lets you manage agents, inspect traces, tune configuration, and export training data—all from a single UI.

## ☀️ About the Name

Lucia is named after **Lucia**, the ancient Nordic sun goddess associated with light, wisdom, and bringing illumination during the darkest time of year. In Norse mythology, Lucia represents the return of light and the power to guide through darkness—a fitting name for an AI assistant that brings intelligent automation and insight to your home.

The name is pronounced **LOO-sha** (or **LOO-thee-ah** in traditional Nordic pronunciation), with the emphasis on the first syllable.

## 🎯 Key Features

- **🤖 Multi-Agent Orchestration** — Router, dispatcher, and result aggregator executors coordinate specialized agents end-to-end using the A2A (Agent-to-Agent) protocol
- **🧠 Semantic Understanding** — Natural language processing using embeddings and semantic search—no rigid command structures required
- **🔍 HybridEntityMatcher** — Multi-weighted entity search combining Levenshtein distance, Jaro-Winkler similarity, phonetic matching (Soundex/Metaphone), alias resolution, and embedding similarity—all tunable per-search
- **🔒 Privacy First** — Fully local operation with optional cloud LLM support; your data stays yours
- **🏠 Deep Home Assistant Integration** — Native integration via custom component with agent selection, conversation API, JSON-RPC communication, and WebSocket entity registry access
- **👁️ Entity Visibility Filtering** — Control which Home Assistant entities Lucia can see via dashboard UI or by pulling the HA exposed-entity list over WebSocket
- **📊 Live Activity Dashboard** — Real-time agent mesh visualization with SSE-powered event streaming, summary metrics, and activity timeline
- **📋 Management Dashboard** — React dashboard with System, Light, and Dark themes across 20+ pages for agent management, trace inspection, configuration, entity management, and dataset exports
- **🧙 Guided Setup Wizard** — Multi-step onboarding with AI provider configuration, live connectivity tests, agent health gate, and Home Assistant plugin connection
- **📦 Kubernetes Ready** — Cloud-native deployment with .NET Aspire, Helm charts, and K8s manifests
- **⏰ Alarm Clock System** — CRON-scheduled alarms with volume ramping, voice dismissal/snooze, presence-based speaker routing, and sound library with file upload
- **📡 Presence Detection** — Auto-discovered motion/occupancy/mmWave sensors with room-level confidence scoring for context-aware automations
- **📅 Scheduled Task System** — Extensible CRON-based scheduler with database persistence supporting alarms, timers, and deferred agent actions
- **🔌 Extensible** — Script-based plugin system for adding capabilities without recompiling. Plugin repository for discovery and one-click install.
- **🛠️ Runtime Agent Builder** — Create custom agents via the dashboard with plugin and MCP tools, no code required
- **🔌 Model Provider System** — Configure OpenAI, llama.cpp, OpenRouter, Azure OpenAI, Azure AI Inference, Ollama, Anthropic, and Google Gemini from the dashboard with per-agent model assignment
- **🧭 General Knowledge Fallback** — Built-in `general-assistant` handles open-ended requests when no specialist is a clean match
- **🎭 Dynamic Agent Selection** — Switch between specialized agents (light control, climate, scenes, music, timers, lists, etc.) without reconfiguring
- **💬 Conversation Threading** — Context-aware conversations with proper message threading support
- **⚡ Two-Tier Prompt Caching** — Independent routing and chat caches with semantic similarity matching, hot-reloadable thresholds, and infinite retention

### Voice onboarding and personal memory

On a Satellite1 using Lucia's Wyoming speech-to-text and the Lucia Home Assistant
conversation agent, say **"Learn my voice"** or **"Enroll my voice."**
**"I want to enroll my voice"** and **"Onboard me"** also work. Lucia asks permission to save a voice
profile, your preferred name, and an optional birthday including the year. Say
**"skip this question"** if you do not want to share your birthday. After
you confirm the answers, repeat the prompted phrases. These are enrollment samples,
not commands that control your home.

Say **"repeat"** to hear a prompt again or **"cancel"** to stop. An unfinished
conversation expires after ten minutes of inactivity. A speaker recognition model
must be active, and both speech-to-text and the conversation API must use the same
Lucia server instance.
Lucia keeps an active enrollment bound to its satellite even if the caller changes
the conversation ID between turns. Cmd Traces shows these turns as voice
onboarding, with stage and continuation metadata rather than an LLM invocation.
With **Enrolled voices only** enabled, Lucia rejects ordinary voice requests
before command routing or agent invocation unless the captured voice matches an
authorized enrolled profile. Unknown voices can still enter the explicit
enrollment flow. Typed dashboard conversations are unaffected.

New installations use NVIDIA's English TitaNet Small speaker model
(`nemo_en_titanet_small`) with a 0.35 match threshold. The threshold accepts
values from 0.10 to 0.95. Neither default has been calibrated against recordings
from real homes yet. Installations that have already activated a speaker model
keep it. Voice profiles store embeddings only for the model that created them,
so re-enroll each voice after switching the speaker model.

Other facts and preferences can come up during normal conversations instead of
an onboarding questionnaire. Once enrolled, ask Lucia to remember, recall, or
forget a personal detail. Memories use
the existing configured database and the voice profile's stable ID, not a display
name or the satellite's Home Assistant account. Unknown voices receive no personal
memory context. See the [conversation API guide](docs/conversation-api.md#voice-onboarding)
for the turn sequence and deployment requirements.

The dashboard's **User memories** page shows the personal facts stored for each
enrolled voice profile. Administrators can search, edit values, and delete
individual memories without deleting the voice profile or its recordings.

The dashboard's **Family** page (experimental) manages the people who use the
Lucia apps: roles, guardians, per-agent and per-tool permissions, model and
spending controls, and QR device pairing. App developers should read the
[family member app API](docs/member-app-api.md).

Optionally, set `AgentMemory:Enabled` and a Neo4j connection to replace the
built-in memory provider with a Neo4j knowledge graph that extracts facts and
preferences automatically. See
[Neo4j Agent Memory](docs/conversation-api.md#neo4j-agent-memory-optional).

Status questions, negations and conditional requests, such as "Are the office
lights on?", "Don't turn on the porch light" or "Turn on the lights if nobody is
home", go to the agent instead of a fast-path template. Explicit commands such
as "office lights on" keep the fast path.

### Supported Inference Platforms

| Platform | Status |
|----------|--------|
| Azure OpenAI / AI Foundry | ✅ Supported |
| OpenAI | ✅ Supported |
| llama.cpp | ✅ Supported |
| Ollama | ✅ Supported |
| Anthropic (Claude) | ✅ Supported |
| Google Gemini | ✅ Supported |
| Azure AI Inference | ✅ Supported |
| OpenAI-compatible (Open Router, etc.) | ✅ Supported |
| GitHub Copilot SDK | 🧪 Experimental |
| ONNX | ❌ No function calling support |

## 🚀 Quick Start

### Prerequisites

- [Docker](https://www.docker.com/) and Docker Compose
- Home Assistant instance (2024.12 or later)
- An LLM provider API key (Azure AI Foundry, OpenAI, Ollama, etc.)

### Installation

1. **Create a `docker-compose.yml`** anywhere on your machine:

   ```yaml
   services:
     lucia-redis:
       image: redis:8.2-alpine
       container_name: lucia-redis
       networks: [lucia-network]
       ports: ["127.0.0.1:6379:6379"]
       command: >
         redis-server --appendonly yes
         --maxmemory 256mb --maxmemory-policy allkeys-lru
       volumes: [lucia-redis-data:/data]
       healthcheck:
         test: ["CMD", "redis-cli", "PING"]
         interval: 30s
         timeout: 10s
         retries: 3
       restart: unless-stopped

     lucia-postgres:
       image: postgres:17-alpine
       container_name: lucia-postgres
       networks: [lucia-network]
       environment:
         # Pick a password without ';' (it is also used in the connection strings below)
         - POSTGRES_PASSWORD=${POSTGRES_PASSWORD:?set POSTGRES_PASSWORD}
       volumes: [lucia-postgres-data:/var/lib/postgresql/data]
       configs:
         - source: lucia-postgres-init
           target: /docker-entrypoint-initdb.d/01-create-databases.sql
       healthcheck:
         test: ["CMD", "pg_isready", "-U", "postgres"]
         interval: 10s
         timeout: 5s
         retries: 5
       restart: unless-stopped

     lucia:
       image: seiggy/lucia-agenthost:latest
       container_name: lucia
       depends_on:
         lucia-redis: { condition: service_healthy }
         lucia-postgres: { condition: service_healthy }
       networks: [lucia-network]
       ports: ["7233:8080"]
       environment:
         - ASPNETCORE_ENVIRONMENT=Production
         - ASPNETCORE_URLS=http://+:8080
         - DataProvider__Store=PostgreSQL
         - DataProvider__Cache=Redis
         - ConnectionStrings__luciaconfig=Host=lucia-postgres;Database=luciaconfig;Username=postgres;Password=${POSTGRES_PASSWORD}
         - ConnectionStrings__luciatraces=Host=lucia-postgres;Database=luciatraces;Username=postgres;Password=${POSTGRES_PASSWORD}
         - ConnectionStrings__luciatasks=Host=lucia-postgres;Database=luciatasks;Username=postgres;Password=${POSTGRES_PASSWORD}
         - ConnectionStrings__redis=lucia-redis:6379
         - DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
         - DOTNET_RUNNING_IN_CONTAINER=true
       healthcheck:
         test: ["CMD-SHELL", "wget -qO- http://localhost:8080/health || exit 1"]
         interval: 30s
         timeout: 10s
         retries: 3
       restart: unless-stopped

   networks:
     lucia-network:
       driver: bridge

   configs:
     lucia-postgres-init:
       content: |
         CREATE DATABASE luciaconfig;
         CREATE DATABASE luciatraces;
         CREATE DATABASE luciatasks;

   volumes:
     lucia-redis-data:
     lucia-postgres-data:
   ```

   Set `POSTGRES_PASSWORD` in your shell or a `.env` file next to the compose file. The inline `configs` block needs Docker Compose 2.23.1 or newer.

2. **Start the stack**

   ```bash
   docker compose up -d
   ```

### Docker Image Variants

| Image Tag | GPU | Size | Use Case |
|-----------|-----|------|----------|
| `seiggy/lucia-agenthost:latest` | None | ~250MB | Base orchestration (no voice) |
| `seiggy/lucia-agenthost:voice` | NVIDIA CUDA 12.8 | ~3GB | Voice + NVIDIA GPU acceleration |
| `seiggy/lucia-agenthost:voice-cpu` | None | ~3GB | Voice with CPU-only inference |
| `seiggy/lucia-agenthost:ha-mono` | None | ~350MB | Home Assistant add-on (mono-container, no Redis/PostgreSQL) |
| *Self-build only* | AMD ROCm 6.4 | ~25GB | Voice + AMD GPU acceleration |

The application images include `uv` and `uvx` for local Python MCP servers.
Their cache and tool directories are writable by the runtime user. See the
[Docker deployment guide](infra/docker/DEPLOYMENT.md) for configuration.

> **Note:** The ROCm image is not published to Docker Hub due to its ~25GB size exceeding CI storage limits. AMD GPU users can build it locally:
> ```bash
> docker build -t lucia:voice-rocm -f infra/docker/Dockerfile.voice-rocm .
> ```
> The image is large because AMD's ROCm runtime (~20GB) is much less modular than NVIDIA's CUDA runtime (~1.5GB). This is an upstream constraint. If disk space is a concern, the `voice-cpu` image provides CPU-only inference that is still fast enough for real-time voice processing on modern hardware.

To use the voice variants, change the image in your `docker-compose.yml`:
```yaml
# NVIDIA GPU (requires nvidia-container-toolkit)
image: seiggy/lucia-agenthost:voice

# AMD GPU (requires ROCm kernel driver + --device /dev/kfd --device /dev/dri)
image: seiggy/lucia-agenthost:voice-rocm

# CPU only (no GPU requirements)
image: seiggy/lucia-agenthost:voice-cpu
```

### Home Assistant Add-on (Mono-Container)

The `ha` image variant runs Lucia as a single container with **no external dependencies** — no Redis, no PostgreSQL. It uses in-memory caching and SQLite for persistence, making it ideal for Home Assistant add-on deployments or resource-constrained devices.

#### Quick Start

```bash
docker build -f infra/docker/Dockerfile.ha -t lucia:ha .

docker run -d \
  --name lucia \
  --network host \
  -v lucia-data:/data \
  -v lucia-models:/app/models \
  -v lucia-plugins:/app/plugins \
  lucia:ha
```

#### Volumes

| Mount Point | Purpose | Required |
|-------------|---------|----------|
| `/data` | SQLite database (`lucia.db`) — all configuration, traces, tasks, and user data | **Yes** — data persists across restarts |
| `/app/models` | Wyoming voice models (STT, VAD, wake word, speaker embedding) | Recommended — avoids re-downloading models |
| `/app/plugins` | Lua/script plugins | Optional |

#### Ports

| Port | Protocol | Purpose |
|------|----------|---------|
| 8099 | HTTP | Web dashboard and REST API |
| 10400 | TCP | Wyoming voice protocol |

#### Environment Variables

| Variable | Default | Description |
|----------|---------|-------------|
| `DataProvider__Cache` | `InMemory` | Cache backend (`InMemory` or `Redis`) |
| `DataProvider__Store` | `SQLite` | Persistence backend (`SQLite` or `PostgreSQL`) |
| `DataProvider__SqlitePath` | `/data/lucia.db` | SQLite database file path |
| `HomeAssistant__BaseUrl` | — | Home Assistant URL (e.g. `http://homeassistant.local:8123`) |
| `HomeAssistant__AccessToken` | — | Home Assistant long-lived access token |

#### Data Provider Configuration

Lucia supports pluggable data providers, letting you choose between full-scale (Redis + PostgreSQL) and lightweight (InMemory + SQLite) backends:

| Configuration | Cache | Store | Use Case |
|--------------|-------|-------|----------|
| **Full** | Redis | PostgreSQL | Full deployment with dedicated infrastructure |
| **Lightweight** (default store) | InMemory | SQLite | Home Assistant add-on, single-container, resource-constrained |
| **Hybrid** | InMemory | PostgreSQL | Reduce infrastructure while keeping a shared relational store |
| **Hybrid** | Redis | SQLite | Shared cache with embedded persistence |

To switch providers on any deployment, set the environment variables:
```bash
# Lightweight mode (no external dependencies)
-e DataProvider__Cache=InMemory
-e DataProvider__Store=SQLite

# Full mode (requires Redis + PostgreSQL)
-e DataProvider__Cache=Redis
-e DataProvider__Store=PostgreSQL
```

> **Note:** The HA image (`Dockerfile.ha`) defaults to InMemory + SQLite. The standard compose files (`infra/docker/docker-compose*.yml`) run Redis + PostgreSQL. MongoDB is no longer supported; set up fresh on PostgreSQL or SQLite.

3. **Open the Lucia Dashboard**

   Navigate to `http://localhost:7233`. On first launch, the setup wizard guides you through configuration:

   ![Setup Wizard — Welcome](docs/images/setup-welcome.png)

   **Step 1 — Welcome:** Overview of what the wizard will configure.

   ![Setup Wizard — Configure](docs/images/setup-configure.png)

   **Step 2 — Configure:** Generate a Dashboard API key and connect to your Home Assistant instance by entering its URL and a long-lived access token.

   ![Setup Wizard — Connect](docs/images/setup-connect.png)

   **Step 3 — Connect HA Plugin:** Generate an API key for the Home Assistant custom component, configure it in HA, and wait for the plugin to connect back to Lucia.

   ![Setup Wizard — Done](docs/images/setup-done.png)

   **Step 4 — Done:** Setup is complete. You'll use the generated API key to sign in.

4. **Sign in to the Dashboard**

   ![Login](docs/images/login.png)

   Enter the API key generated during setup to access the full dashboard.

5. **Install the Home Assistant Integration**

   **Option A: HACS (Recommended)**

   1. Go to HACS → Integrations → three-dot menu → Custom repositories
   2. Add repository URL: `https://github.com/seiggy/lucia-dotnet`
   3. Select category: Integration → Click "Add"
   4. Find "Lucia" in HACS and click "Download"
   5. Restart Home Assistant
   6. Add integration: Settings → Devices & Services → Add Integration → Lucia

   **Option B: Manual Installation**

   ```bash
   cp -r custom_components/lucia /path/to/homeassistant/custom_components/
   # Restart Home Assistant, then add the integration via UI
   ```

## 📊 Dashboard

Lucia includes a full-featured React dashboard for managing your agent platform. Built with React 19, Vite 7, TanStack Query, and Tailwind CSS, it runs as part of the Aspire-orchestrated development stack.

### Activity

![Activity Dashboard](docs/images/activity.png)

The default landing page shows real-time platform metrics and a live agent mesh visualization. Summary cards display total requests, error rate, cache hit rate, and task completion. The interactive mesh graph (powered by React Flow) shows the orchestrator, agents, and tools with animated connections during active requests. A live activity feed streams SSE events as they happen—routing decisions, tool calls, agent completions, and errors—all in real time.

### Traces

![Traces](docs/images/traces.png)

Monitor every conversation passing through the orchestrator. Filter by label, agent, and date range. View stats at a glance with color-coded counters for positive, negative, unlabeled, and errored traces. Click any trace to see the full routing decision, agent execution details, and tool calls.

### Agents

![Agent Registry](docs/images/agents.png)

View all registered agents with their capabilities, skills, and connection status. Register new A2A agents, refresh agent metadata, and send test messages directly from the dashboard. Each agent card shows its version, endpoint URL, supported capabilities (Push, Streaming, History), and associated skills.

### Agent Definitions

![Agent Definitions](docs/images/agent-definitions.png)

Create and manage custom agents at runtime. Each agent definition includes a name, system prompt, optional model connection override, and a picker for individual plugin and MCP tools. Tags indicate system vs. user-defined agents. Use **Reload Agents** after saving to rebuild custom agents from their stored definitions.

### Model Providers

![Model Providers](docs/images/model-providers.png)

Manage LLM provider connections across the platform. Configure Azure AI Foundry, OpenAI, Ollama, and other OpenAI-compatible endpoints. Each provider card shows the model name, endpoint URL, and deployment type. Copilot-connected models display a badge.

### MCP Servers

![MCP Servers](docs/images/mcp-servers.png)

Register and manage MCP (Model Context Protocol) tool servers. Add stdio-based local tools (e.g., `dnx` .NET tools) or remote HTTP/SSE servers. Connect servers to discover available tools, view connection status, and manage environment variables and authentication headers.

### Configuration

![Configuration](docs/images/configuration.png)

Schema-driven configuration editor with categorized settings. Manage Home Assistant connection details, orchestration parameters (RouterExecutor, AgentInvoker, ResultAggregator), Redis/PostgreSQL connection strings, Music Assistant integration, trace capture settings, and agent definitions—all from one page. Sensitive values are masked with a "Show secrets" toggle. Mobile-friendly with a dropdown category selector on small screens.

### Dataset Exports

![Exports](docs/images/exports.png)

Export labeled conversation traces as training datasets. Filter by label, date range, and agent. Optionally include human corrections for RLHF-style fine-tuning. View export history and re-download previous exports.

### Prompt Cache

![Prompt Cache](docs/images/prompt-cache.png)

Monitor the routing prompt cache that accelerates repeated queries. View cache statistics (total entries, hit rate, hits vs misses), browse cached entries with their routed agents and confidence scores, and clear the cache when needed. Tabbed view separates Router and Agent cache namespaces with independent stats.

### Tasks

![Tasks](docs/images/tasks.png)

Track active and archived tasks with status counters (Active, Completed, Failed, Cancelled). Switch between Active Tasks and Task History views to monitor ongoing work and review completed operations.

### Entity Location

Manage the Home Assistant entity hierarchy — floors, areas, and entities — with visibility controls. Toggle entity visibility to control which devices Lucia agents can see. Pull the HA exposed-entity list over WebSocket for pre-filtered entity management. Search and filter entities by area, domain, or name.

Visibility applies to the timer agent too. Timers and alarms resolve a location
through the agent-scoped hierarchy search as `timer-agent`, including the
presence lookup when an alarm fires. The dashboard's own entity search stays
unfiltered. Visibility controls discovery, not Home Assistant authorization, so
a full entity ID still passes through. See [agent-scoped entity discovery](docs/AGENT_ENTITY_VISIBILITY.md).

### Matcher Debug

Interactive testing page for the HybridEntityMatcher. Enter a search query and see scored results with per-signal breakdowns (Levenshtein, Jaro-Winkler, phonetic, embedding similarity, alias match). Useful for tuning match weights and diagnosing entity resolution issues.

## 🏗️ Architecture

Lucia uses the **A2A (Agent-to-Agent) Protocol** with **JSON-RPC 2.0** for agent communication. The orchestrator routes incoming requests to the best-fit specialized agent, with results aggregated and returned to Home Assistant.

```mermaid
graph TB
    HA[Home Assistant] <-->|Conversation API| HP[Lucia Custom Component]
    HP <-->|JSON-RPC| AH[AgentHost]

    AH <--> O[Orchestrator]
    O <--> Router[RouterExecutor]
    O <--> Dispatch[AgentDispatchExecutor]
    O <--> Agg[ResultAggregatorExecutor]

    Dispatch <--> LA[LightAgent]
    Dispatch <--> CA[ClimateAgent]
    Dispatch <--> SA[SceneAgent]
    Dispatch <--> LiA[ListsAgent]
    Dispatch <--> GA[GeneralAgent]
    Dispatch <--> MA[MusicAgent]
    Dispatch <--> TA[TimerAgent]

    AH <--> DB[(PostgreSQL / SQLite)]
    AH <--> Cache[(Redis)]
    AH <--> Dashboard[React Dashboard]

    subgraph "LLM Providers"
        Azure[Azure AI Foundry]
        OAI[OpenAI]
        Ollama[Ollama]
        Anthropic[Anthropic]
        Gemini[Google Gemini]
    end

    Router -.-> Azure
    LA -.-> Azure
    GA -.-> OAI
    MA -.-> Azure
```

### Communication Flow

1. **User Input** → Home Assistant receives a voice or text command
2. **Conversation API** → Lucia custom component sends the message via JSON-RPC
3. **Orchestrator** → RouterExecutor selects the best agent using semantic matching and prompt caching
4. **Agent Dispatch** → AgentDispatchExecutor forwards the request (in-process or via A2A)
5. **LLM Processing** → The selected agent calls its LLM with domain-specific tools
6. **Result Aggregation** → ResultAggregatorExecutor formats the final response
7. **Response** → JSON-RPC response returned to Home Assistant for speech output

### Key Components

| Component | Description |
|-----------|-------------|
| **AgentHost** (`lucia.AgentHost`) | Main API server hosting the orchestrator, agents, auth, configuration, and dashboard proxy |
+

| **Orchestrator** (`lucia.Agents/Orchestration`) | Router → Dispatch → Aggregator pipeline for multi-agent coordination |
| **Dashboard** (`lucia-dashboard`) | React 19 SPA with 20+ pages for management, traces, entity control, exports, and configuration |
| **Home Assistant Integration** (`custom_components/lucia`) | Python custom component with conversation platform |
| **HomeAssistant Client** (`lucia.HomeAssistant`) | Strongly-typed .NET client for the HA REST and WebSocket APIs |
| **Entity Location Service** (`lucia.Agents/Services`) | Centralized entity resolution with hierarchical floor/area/entity search and Redis caching |
| **HybridEntityMatcher** (`lucia.Agents/Models`) | Multi-weighted entity matching engine (Levenshtein, Jaro-Winkler, phonetic, embeddings, aliases) |
| **Model Provider System** (`lucia.Agents/Services`) | Configurable LLM backend management with per-agent model assignment and connection testing |
| **Plugin System** (`lucia.Agents/Extensions`) | Roslyn script plugin engine with four-hook lifecycle, repository management, and dashboard UI |
| **Alarm Clock System** (`lucia.Agents/Alarms`) | CRON-scheduled alarms with volume ramping, sound library, and voice dismissal |
| **Presence Detection** (`lucia.Agents/Services`) | Auto-discovered room-level presence with confidence-weighted sensor fusion |

## 📁 Project Structure

```
lucia-dotnet/
├── lucia.AppHost/                # .NET Aspire orchestrator (recommended dev entrypoint)
├── lucia.AgentHost/              # ASP.NET Core API host
│   ├── Auth/                     # API key authentication and session management
│   ├── Extensions/               # Setup, Configuration, A2A, Plugin, and Auth API endpoints
│   └── plugins/                  # Agent Framework plugins

├── lucia.Agents/                 # Shared agent implementations and orchestration
│   ├── Abstractions/             # ILuciaPlugin, IWebSearchSkill, IAgentToolProvider, IEntityLocationService, IHybridEntityMatcher
│   ├── Agents/                   # GeneralAgent, LightAgent, ClimateAgent, SceneAgent, ListsAgent, OrchestratorAgent
│   ├── Configuration/            # Plugin, repository, and manifest models
│   ├── Extensions/               # PluginLoader, PluginScriptHost, service registrations
│   ├── Integration/              # SearchTermCache, SearchTermNormalizer
│   ├── Models/                   # HybridEntityMatcher, HomeAssistantEntity, HybridMatchOptions
│   ├── Orchestration/            # RouterExecutor, AgentDispatchExecutor, etc.
│   ├── Registry/                 # Agent discovery and registration
│   ├── Services/                 # EntityLocationService, PresenceDetection, PluginManagement, ModelProviders
│   ├── Skills/                   # LightControlSkill, ClimateControlSkill, FanControlSkill, SceneControlSkill, ListSkill
│   └── Training/                 # Trace capture and export
├── lucia.MusicAgent/             # Music Assistant playback agent
├── lucia.TimerAgent/             # Timer and reminder agent
├── lucia.Data/                  # Data providers (InMemory cache, SQLite and PostgreSQL repositories)
├── lucia.HomeAssistant/          # Strongly-typed HA REST API client
│   ├── Models/                   # Entity, state, and service models
│   ├── Services/                 # IHomeAssistantClient implementation
│   └── Configuration/            # Client settings
├── lucia-dashboard/              # React 19 + Vite 7 management dashboard
│   └── src/
│       ├── pages/                # Activity, Traces, Agents, AgentDefs, ModelProviders, McpServers, Config, Exports, Cache, Tasks, Alarms, Presence, Plugins, EntityLocation, MatcherDebug, SkillOptimizer, Lists
│       ├── components/           # MeshGraph, PluginRepoDialog, RestartBanner, shared UI
│       ├── hooks/                # useActivityStream and custom React hooks
│       ├── context/              # Auth context and providers
│       └── api.ts                # API client functions
├── plugins/                      # Plugin scripts (each subfolder = one plugin)
│   ├── metamcp/plugin.cs         # MetaMCP tool aggregation bridge
│   └── searxng/plugin.cs         # SearXNG web search skill
├── lucia-plugins.json            # Official plugin repository manifest
├── lucia.ServiceDefaults/        # OpenTelemetry, health checks, resilience
├── lucia.Tests/                  # xUnit tests (unit, integration, eval, plugin system)
├── custom_components/lucia/      # Home Assistant Python custom component
│   ├── conversation.py           # JSON-RPC conversation platform
│   ├── config_flow.py            # HA configuration UI with agent selection
│   └── translations/             # Multi-language UI strings
└── infra/                        # Deployment infrastructure
    ├── docker/                   # Dockerfiles and docker-compose.yml
    ├── kubernetes/
    │   ├── manifests/            # K8s YAML manifests
    │   └── helm/                 # Helm chart
    └── systemd/                  # systemd service units
```

## 🔧 Configuration

Lucia uses a schema-driven configuration system stored in the database. On first run, the setup wizard guides you through the essential settings. After setup, all configuration can be managed through the dashboard's Configuration page.

### Headless setup (Docker / env)

When deploying with Docker or automation, you can skip the setup wizard by providing all required values via environment variables. If **both** a dashboard API key and a Home Assistant connection are present (in the config store or seeded from env), Lucia marks setup complete and the wizard is not shown.

| Variable | Purpose |
|----------|---------|
| `DASHBOARD_API_KEY` | Dashboard login key (e.g. `lk_...`). Used to seed the Dashboard API key. |
| `HOMEASSISTANT__BASEURL` | Home Assistant instance URL (e.g. `http://homeassistant.local:8123`). |
| `HOMEASSISTANT__ACCESSTOKEN` | Long-lived access token from HA (Profile → Long-Lived Access Tokens). |
| `LUCIA_HA_API_KEY` | Optional: API key for the Home Assistant integration (same as shown in the wizard). |
| `MUSICASSISTANT_URL` | Optional: direct Music Assistant server URL. Preferred when URL and token are both set. |
| `MUSICASSISTANT_TOKEN` | Optional: Music Assistant long-lived access token. |
| `MUSICASSISTANT__INTEGRATIONID` | Optional: HA Music Assistant config entry ID used when direct access is not configured. |

The Docker image includes the official plugins (MetaMCP, SearXNG) under `/app/plugins`. To register **tools** from env without using the dashboard:

| Variable | Purpose |
|----------|---------|
| `SEARXNG_URL` | When set, the General Agent gets a `web_search` tool (SearXNG instance URL). |
| `METAMCP_URL` | When set, MetaMCP is seeded as an MCP tool server (full URL to SSE or MCP endpoint). |
| `METAMCP_API_KEY` | Optional: Bearer token for MetaMCP (e.g. from Open Web UI Dashboard → Keys). |

See `infra/docker/.env.lucia.example` for a full template. ComfyUI, Whisper, Piper, and Wyoming env vars are **not** used by Lucia (they may be used by other stacks such as Open Web UI).

### Key Configuration Sections

| Section | Description |
|---------|-------------|
| **HomeAssistant** | Base URL, access token, API timeout, SSL validation |
| **RouterExecutor** | Agent routing model, semantic similarity threshold |
| **AgentInvoker** | Agent execution timeout settings |
| **ResultAggregator** | Response aggregation settings |
| **Redis** | Connection string and task persistence TTL |
| **MusicAssistant** | Direct Music Assistant URL/token and Home Assistant fallback settings |
| **TraceCapture** | Conversation trace storage settings |
| **ConnectionStrings** | AI Foundry, PostgreSQL, and Redis connection details |
| **Agents** | Agent definitions and registration |
| **ModelProviders** | LLM backend configurations (per-agent model assignment) |
| **PromptCache** | Routing and chat cache thresholds (hot-reloadable) |

Tool-result previews are off by default. Set `TraceCapture:CaptureToolResults` to
`true` to store sanitized, bounded previews. `TraceCapture:MaxToolResultBytes`
defaults to 4096 UTF-8 bytes per result. Newly generated training exports exclude
results unless `TraceCapture:IncludeToolResultsInTrainingExport` is also enabled.
`TraceCapture:Enabled=false` disables both orchestrator and per-agent trace
persistence. See [safe tool-result capture](docs/TOOL_RESULT_CAPTURE.md) for scope,
limits and migration notes.

### Home Assistant Integration Setup

After installing the custom component:

1. Go to Settings → Devices & Services → Add Integration → Lucia
2. Enter your Agent Repository URL (e.g., `https://localhost:7235`)
3. Add the API Key generated during dashboard setup
4. Configure agent selection — choose from discovered agents in the dropdown
5. Set as your conversation agent under Settings → Voice Assistants → Assist

## 🤝 Agent System

### A2A Protocol (Agent-to-Agent)

Agents communicate via the A2A Protocol with JSON-RPC 2.0. The AgentHost runs in-process agents (LightAgent, ClimateAgent, SceneAgent, ListsAgent, GeneralAgent, Orchestrator) including MusicAgent and TimerAgent in the default standalone mode.

#### Agent Discovery

```bash
# List all registered agents
curl http://localhost:5151/agents
```

#### Sending Messages

```bash
curl -X POST http://localhost:5151/a2a/light-agent \
  -H "Content-Type: application/json" \
  -d '{
    "jsonrpc": "2.0",
    "method": "message/send",
    "params": {
      "message": {
        "kind": "message",
        "role": "user",
        "parts": [{"kind": "text", "text": "Turn on the living room lights"}],
        "messageId": "550e8400-e29b-41d4-a716-446655440000",
        "contextId": "550e8400-e29b-41d4-a716-446655440001"
      }
    },
    "id": 1
  }'
```

### Creating Custom Agents (Runtime)

Lucia supports creating agents at runtime through the dashboard UI. Custom agents are stored in the database and loaded dynamically—no code changes or restarts required.

**1. Register MCP Tool Servers**

Navigate to **MCP Servers** in the dashboard and add your tool servers:

- **stdio transports** — local processes (e.g., `dnx my-tool`, `npx @scope/tool`). The container ships with the .NET SDK, so `dnx` tools work out of the box. For `npx`, `python`, or other runtimes, extend the container image.
- **HTTP/SSE transports** — remote MCP servers accessible via URL.

After adding a server, click **Connect** then **Discover Tools** to see available tools.

**2. Define an Agent**

Navigate to **Agent Definitions** and click **New Agent**:

| Field | Description |
|-------|-------------|
| **Name** | Unique agent identifier (e.g., `research-agent`) |
| **Display Name** | Human-readable name for the dashboard |
| **Instructions** | System prompt that defines the agent's behavior |
| **Model Connection** | Optional override (blank = default model) |
| **Agent Tools** | Select individual tools from registered plugin providers and MCP servers |

**3. Use the Agent**

Once saved, the agent is immediately available to the orchestrator's router. The router considers the agent's description and tool capabilities when making routing decisions. No reload required—agents are loaded from the database on each invocation.

**Extending the container for non-.NET runtimes:**

```dockerfile
# Example: Add Node.js for npx-based MCP tools
FROM ghcr.io/seiggy/lucia-dotnet:latest
RUN apt-get update && apt-get install -y nodejs npm
```

## 🔌 Plugin System

Lucia features a script-based plugin system powered by [Roslyn CSharpScript](https://learn.microsoft.com/en-us/dotnet/csharp/roslyn-sdk/). Plugins are plain C# files — no project files, no separate DLLs, no compilation step. Drop a folder with a `plugin.cs` into the `plugins/` directory and Lucia loads it at startup.

### Plugin Lifecycle

Plugins implement the `ILuciaPlugin` interface and participate in four lifecycle hooks, called in order:

| Hook | When | Use Case |
|------|------|----------|
| `ConfigureServices(IHostApplicationBuilder)` | Before app is built | Register DI services (e.g., `IWebSearchSkill`, `IAgentToolProvider`) |
| `ExecuteAsync(IServiceProvider, CancellationToken)` | After app is built, before HTTP starts | Run initialization, seed data |
| `MapEndpoints(WebApplication)` | During endpoint registration | Add custom HTTP endpoints |
| `OnSystemReadyAsync(IServiceProvider, CancellationToken)` | After all agents are online | Logic that depends on agents or Home Assistant |

All hooks have default no-op implementations — only override what you need.

### Creating a Plugin

**1. Create a folder** under `plugins/` with your plugin's ID:

```
plugins/
└── my-plugin/
    └── plugin.cs
```

**2. Write your `plugin.cs`** — the script must define a class implementing `ILuciaPlugin` and end with an expression that returns an instance of it:

```csharp
// plugins/my-plugin/plugin.cs
using lucia.Agents.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

public class MyPlugin : ILuciaPlugin
{
    public string PluginId => "my-plugin";

    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        // Register services into the DI container before the app is built
        builder.Services.AddSingleton<IMyService, MyServiceImpl>();
    }

    public async Task ExecuteAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("MyPlugin");
        logger.LogInformation("My plugin initialized.");
    }

    public async Task OnSystemReadyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        // Agents and Home Assistant are fully available here
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("MyPlugin");
        logger.LogInformation("System ready — all agents online.");
    }
}

// The last expression MUST return an ILuciaPlugin instance
new MyPlugin()
```

**3. That's it.** Restart Lucia and your plugin will be discovered and loaded automatically.

### Available Namespaces and Assemblies

Plugin scripts run in a sandboxed Roslyn environment with a curated set of assemblies and auto-imported namespaces. You do **not** need `using` directives for these — they are pre-imported:

**Auto-imported namespaces:**

| Namespace | Description |
|-----------|-------------|
| `System` | Core .NET types |
| `System.Collections.Generic` | Lists, dictionaries, etc. |
| `System.Linq` | LINQ query operators |
| `System.Threading` | `CancellationToken`, synchronization |
| `System.Threading.Tasks` | `Task`, `ValueTask`, async patterns |
| `System.Net.Http` | `HttpClient`, `IHttpClientFactory` |
| `lucia.Agents.Abstractions` | `ILuciaPlugin`, `IWebSearchSkill`, etc. |
| `Microsoft.Extensions.DependencyInjection` | `IServiceCollection`, `AddSingleton`, etc. |
| `Microsoft.Extensions.Hosting` | `IHostApplicationBuilder`, `BackgroundService` |
| `Microsoft.Extensions.Logging` | `ILogger`, `ILoggerFactory` |
| `Microsoft.Extensions.Configuration` | `IConfiguration` |
| `Microsoft.Extensions.AI` | `AITool`, `AIFunctionFactory` |

**Additional assemblies available** (require explicit `using` in your script):

| Assembly | Key Types |
|----------|-----------|
| `System.Text.Json` | `JsonSerializer`, `JsonSerializerOptions` |
| `System.ComponentModel.Primitives` | `DescriptionAttribute` |
| `System.Diagnostics.DiagnosticSource` | `ActivitySource`, `Meter`, `Counter<T>`, `Histogram<T>` |
| `Microsoft.AspNetCore` | `WebApplication`, `IEndpointRouteBuilder` |

> **Note:** If you need an assembly that isn't listed above, the plugin won't compile. File an issue or PR to add it to the host's reference set in `PluginScriptHost.cs`.

### Plugin Examples

**MetaMCP Bridge** (`plugins/metamcp/`) — Seeds a MetaMCP tool server into the agent registry when `METAMCP_URL` (and optionally `METAMCP_API_KEY`) are set. The plugin runs in `OnSystemReadyAsync` so the host invokes it after agents and HA are ready.

**SearXNG Web Search** (`plugins/searxng/`) — Registers `IWebSearchSkill` so the GeneralAgent gains web search:

```csharp
public sealed class SearXngPlugin : ILuciaPlugin
{
    public string PluginId => "searxng";

    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        var url = builder.Configuration["SearXng:BaseUrl"];
        if (!string.IsNullOrWhiteSpace(url))
        {
            builder.Services.AddSingleton<IWebSearchSkill>(sp =>
                new SearXngWebSearchSkill(
                    sp.GetRequiredService<IHttpClientFactory>(),
                    url,
                    sp.GetRequiredService<ILoggerFactory>().CreateLogger<SearXngWebSearchSkill>()));
        }
    }
}
// ... skill class, then:
new SearXngPlugin()
```

### Contributing tools to agents

Register one or more `IAgentToolProvider` implementations in `ConfigureServices`. The general agent automatically includes their tools and lists each provider as a skill on its agent card. Custom agents can select individual plugin tools alongside MCP tools in **Definitions > New Agent > Agent Tools**. Each agent receives instruction hints only for providers whose tools it uses, appended after its system instructions.

The authenticated `GET /api/agent-definitions/tools/plugins` endpoint lists provider names, descriptions, tools, and initialization errors. Saved plugin references use `source: "plugin"`, `serverId: "plugin:{provider.Name}"`, and the tool's name. Keep provider names unique and stable across plugin updates. Existing MCP references remain valid, including server IDs beginning with `plugin:`.

Providers initialize once per host, shared by discovery, the general agent, and custom agents. A failed provider has no callable tools and its error appears in the picker. Fix its configuration and restart Lucia to retry. Missing tools remain visible in saved definitions and are skipped with a warning at runtime. Remove unavailable selections explicitly, or restore the plugin and restart Lucia. After saving a custom agent, use **Reload Agents** to apply its tool selection. Select only one tool with any given name.

```csharp
public sealed class FlightWeatherTools : IAgentToolProvider
{
    public string Name => "Flight weather";
    public string Description => "Checks whether conditions are flyable for paramotors and ultralights.";
    public string? InstructionHint => "For flying questions, call check_flight_conditions before answering.";

    public IList<AITool> GetTools() =>
        [AIFunctionFactory.Create((string location) => $"Calm at {location}", "check_flight_conditions")];
}

// In your plugin:
public void ConfigureServices(IHostApplicationBuilder builder) =>
    builder.Services.AddSingleton<IAgentToolProvider, FlightWeatherTools>();
```

If two providers expose a tool with the same name, the first one wins and the agent logs a warning. A provider whose `InitializeAsync` throws is logged and skipped during initialization; it does not stop the agent. Custom definition instructions set in the dashboard replace the default instructions, so instruction hints apply only to the defaults.

### Plugin configuration and uninstall

A plugin that sets `ConfigSection` and `ConfigProperties` gets a config form on the **Plugins** page. Values live in the config store under `{ConfigSection}:*`. Uninstalling the plugin deletes those entries, including API keys. Lucia keeps the section only when another loaded plugin declares the same `ConfigSection`.

### Plugin Repository System

Plugins can be discovered, installed, and managed through the dashboard's **Plugins** page. Repositories are remote or local sources that provide a manifest of available plugins.

#### Repository Manifest (`lucia-plugins.json`)

Every repository is defined by a `lucia-plugins.json` manifest file:

```json
{
  "id": "lucia-official",
  "name": "Lucia Official Plugins",
  "plugins": [
    {
      "id": "metamcp",
      "name": "MetaMCP Bridge",
      "description": "Bridges MetaMCP tool aggregation into Lucia agents.",
      "version": "1.0.0",
      "path": "plugins/metamcp"
    },
    {
      "id": "searxng",
      "name": "SearXNG Web Search",
      "description": "Privacy-respecting web search via SearXNG.",
      "version": "1.0.0",
      "path": "plugins/searxng"
    }
  ]
}
```

| Field | Required | Description |
|-------|----------|-------------|
| `id` | ✅ | Unique repository identifier |
| `name` | ✅ | Human-readable repository name |
| `plugins` | ✅ | Array of plugin entries |
| `plugins[].id` | ✅ | Unique plugin identifier |
| `plugins[].name` | ✅ | Display name |
| `plugins[].description` | ✅ | Short description |
| `plugins[].version` | ✅ | SemVer version string |
| `plugins[].path` | ✅ | Path to the plugin folder, relative to the repo root |
| `plugins[].author` | ❌ | Author name |
| `plugins[].tags` | ❌ | Array of tags for categorization |

#### Creating Your Own Plugin Repository

To publish your own plugins as a repository:

1. **Create a GitHub repository** with your plugins under a `plugins/` directory
2. **Add a `lucia-plugins.json`** at the repo root with your manifest
3. **Each plugin** must have a `plugin.cs` entry point in its folder
4. **Add the repo in Lucia** — go to Plugins → Repositories → Add Repository, enter your GitHub URL and branch

#### Git Blob Source Strategies

When adding a Git-based repository, the `blobSource` field controls how plugin archives are downloaded:

| Strategy | Behavior |
|----------|----------|
| `release` (default) | Fetches the latest GitHub Release. Looks for a `{pluginId}.zip` asset first, falls back to the release zipball, then to a branch archive. Best for production repositories. |
| `tag` | Downloads the archive at a specific tag (`Branch` field = tag name). Useful for pinning to a known version. |
| `branch` | Downloads the archive at branch HEAD. Best for development or bleeding-edge tracking. |

The release strategy is recommended for production use — publish per-plugin zip files as GitHub Release assets for the fastest, most targeted downloads.

#### Managing Plugins via the Dashboard

The **Plugins** page has three tabs:

- **Installed** — View, enable/disable, and uninstall plugins. Changes require an app restart (a banner will prompt you). Plugins that implement `IPluginStatusProvider` show a live status line under their row (e.g. the resolved home location for a weather plugin); the line hides itself when there is nothing to report.
- **Store** — Browse available plugins from all configured repositories. One-click install.
- **Repositories** — Add, remove, and sync plugin repositories. Supports both local (development) and Git (production) sources.

## 🧪 Development

### Prerequisites

- [.NET 10 SDK 10.0.403](https://dotnet.microsoft.com/download/dotnet/10.0) or a later stable .NET 10 SDK, with runtime 10.0.14 or later
- [Node.js 22+](https://nodejs.org/) (for the dashboard)
- [Docker](https://www.docker.com/) (required for Redis and PostgreSQL via Aspire)

### Building from Source

```bash
# Build the entire solution
dotnet build lucia-dotnet.slnx

# Run via Aspire (recommended — starts all services in mesh mode)
dotnet run --project lucia.AppHost

# Run tests (excludes slow eval tests)
dotnet test --filter 'Category!=Eval'

# Run all tests including LLM-based evals
dotnet test

# Run AgentHost directly (without Aspire)
dotnet run --project lucia.AgentHost

# Dashboard dev server (standalone)
cd lucia-dashboard && npm install && npm run dev
```

### Service Endpoints

When running via Aspire AppHost:

| Service | HTTP | HTTPS |
|---------|------|-------|
| AgentHost API | `http://localhost:5151` | `https://localhost:7235` |
| Dashboard | Assigned by Aspire | — |
| Aspire Dashboard | — | `https://localhost:17274` |
| API Documentation (Scalar) | — | `https://localhost:7235/scalar` |
| Health Check | `http://localhost:5151/health` | — |

### Building the Docker Image Locally

To build from source instead of using the pre-built image:

```bash
git clone https://github.com/seiggy/lucia-dotnet.git
cd lucia-dotnet/infra/docker
docker compose up -d
```

The [`docker-compose.yml`](infra/docker/docker-compose.yml) in the repo builds the image from the local Dockerfile. See [`infra/docker/DEPLOYMENT.md`](infra/docker/DEPLOYMENT.md) for the full deployment guide.

## 🐳 Deployment

### Jetson appliance image

Lucia can run natively on a Jetson Orin Nano Super without Docker. The
experimental microSD installer provisions A/B Jetson Linux 36.5.2 slots, a
versioned Lucia partition, persistent Redis and SQLite data, captive setup, and
appliance management.
The installer writes both OS partitions. OS updates write the inactive partition
and Lucia boots it once through GRUB, which NVIDIA's UEFI launcher supports on
stock firmware; the new OS is committed only after it passes health checks, and
any failed boot returns to the previous OS. No firmware flash is needed.

The recovery password chosen during setup signs in as `lucia-recovery` over
SSH or at the local console and authorizes sudo. Direct root SSH login is
disabled. The installer enables recovery access before writing the NVMe so a
failed installation can be diagnosed from the SD card.

See [the appliance release guide](infra/appliance/release/README.md) and
[implementation status](specs/006-jetson-appliance-image/tasks.md). Stable
releases publish Lucia application updates. OS and installer images are published
when their build inputs change or a maintainer forces a full build. Application
updates do not change the installed OS version or replace `lucia.env`.
For a fresh installation, use the newest supported installer in the
[release history](https://github.com/seiggy/lucia-dotnet/releases), which may be
older than the latest application release.

The update page reports progress for the current phase, not an estimated overall
percentage. Downloads and OS writes show measured bytes; phases without a known
total remain indeterminate. Reconnecting restores the operation's progress.
Reaching 100% of a download or write does not mean the update passed validation.
Older OS images need the matching native helpers before they can report OS-write
progress.

### Deployment Modes

Lucia supports two deployment topologies controlled by the `Deployment__Mode` environment variable:

| Mode | Value | Description |
|------|-------|-------------|
| **Standalone** (default) | `standalone` | All agents (Music, Timer, etc.) run embedded in the main AgentHost process. Simplest setup — single container plus Redis and PostgreSQL, or zero-dependency with the HA image (InMemory + SQLite). Recommended for most users. |
| **Mesh** | `mesh` | Agents run as separate A2A containers that register with the AgentHost over the network. The Timer Agent is only available in standalone mode. |

> **⚠️ Single-Instance Constraint:** The AgentHost must run as a **single instance** (no horizontal scaling via replicas). The in-memory `ScheduledTaskStore` and `ActiveTimerStore` hold active alarms and timers — running multiple replicas would split scheduled task state across instances. For high availability, use a single replica with fast restart policies rather than multiple replicas behind a load balancer. This constraint applies to both standalone and mesh modes (the AgentHost itself must be single-instance; mesh agents can scale independently).

**When to use each mode:**

- **Standalone** — Home lab, single-server, Docker Compose, or any deployment where simplicity matters. External A2A agents can still connect to a standalone AgentHost.
- **Mesh** — Multi-node setups that run your own A2A agents. The Helm chart and K8s manifests default to standalone mode.

To switch modes, add the environment variable to your `docker-compose.yml`:
```yaml
environment:
  - Deployment__Mode=mesh
```

### Kubernetes

```bash
# Using manifests
kubectl apply -f infra/kubernetes/manifests/

# Using Helm
helm install lucia infra/kubernetes/helm/lucia-helm \
  --namespace lucia --create-namespace
```

The Kubernetes deployment runs in **standalone mode** by default, with every agent embedded in the AgentHost pod. See [`infra/kubernetes/`](infra/kubernetes/) for manifests and Helm chart documentation.
The chart bundles a single-node PostgreSQL StatefulSet by default. It also supports an
external PostgreSQL database with credentials supplied through Kubernetes Secrets.

### systemd

For bare-metal or VM deployments, systemd service units are provided in [`infra/systemd/`](infra/systemd/).

### Home Assistant Add-on

Lucia can run as a Home Assistant add-on using the mono-container image:

1. Build: `docker build -f infra/docker/Dockerfile.ha -t lucia:ha .`
2. The add-on configuration is in [`ha-addon/`](ha-addon/) with `config.yaml` for the HA Supervisor
3. All data persists in `/data/lucia.db` (SQLite) — back up this single file to preserve your configuration, traces, and scheduled tasks

See [Home Assistant Add-on (Mono-Container)](#home-assistant-add-on-mono-container) for full setup details.

## 📊 Monitoring and Observability

Lucia includes OpenTelemetry instrumentation out of the box via the `lucia.ServiceDefaults` project:

- **Traces** — Distributed tracing across orchestrator, agents, and Home Assistant API calls
- **Metrics** — Request rates, agent execution duration, LLM token usage
- **Logs** — Structured logging with correlation IDs and agent-specific filtering

The Aspire Dashboard provides built-in log aggregation, trace visualization, and metrics during development. Lucia's own Activity Dashboard shows a live agent mesh graph and real-time event stream. For production, export to Prometheus, Grafana, Jaeger, or any OTLP-compatible backend.

Model-provider telemetry records prompts and responses by default, as earlier
releases did, which helps with troubleshooting and collecting training data. The
setup wizard explains this and lets you turn it off. Upgraded installs keep it on.
To change it later, set `ModelTelemetry:IncludeModelContent` on the Configuration
page and restart Lucia. With it off, traces keep model metadata, timing, token
usage and errors without message content.

Personality rewrites share a configurable `PersonalityPrompt:MaxOutputTokens`
output ceiling. Missing or blank values fall back to 4096 tokens. A rewrite that
reaches its output limit returns the original response instead of partial text.
See [model telemetry privacy and personality limits](docs/MODEL_PRIVACY_AND_PERSONALITY.md)
for configuration, scope and tests.

## 🗺️ Roadmap

### ✅ Completed

- Multi-agent orchestration with Router → Dispatch → Aggregator pipeline
- LightAgent with semantic entity search
- ClimateAgent with HVAC and fan control
- SceneAgent for scene activation and management
- ListsAgent for todo and reminder list management
- MusicAgent for Music Assistant playback
- TimerAgent with background timer lifecycle and satellite announce
- Entity Location Service with floor/area/alias/feature resolution
- HybridEntityMatcher with multi-weighted search (Levenshtein, Jaro-Winkler, phonetic, embeddings, aliases)
- Unified entity architecture with `HomeAssistantEntity` base class and domain subtypes
- Entity visibility filtering with dashboard controls and HA exposed-entity WebSocket support
- Model Provider system with 6+ LLM backends configurable from the dashboard
- Runtime MCP tool server registration and dynamic agent definitions with hot-reload
- A2A Protocol (JSON-RPC 2.0) implementation
- Home Assistant custom component with agent selection
- Guided setup wizard with AI provider configuration, agent health gate, and resume flow
- React management dashboard (20+ pages) with traces, entity management, exports, configuration
- Live Activity Dashboard with real-time agent mesh visualization
- Full OpenTelemetry coverage for LLM calls (gen_ai.* spans)
- Per-agent error rate metrics and observability
- Two-tier prompt caching (routing + chat) with semantic similarity and hot-reloadable thresholds
- Helm charts and Kubernetes manifests
- Multi-LLM support (Azure AI Foundry, OpenAI, llama.cpp, OpenRouter, Ollama, Anthropic, Google Gemini, Azure AI Inference)
- Dataset export for fine-tuning workflows
- Schema-driven configuration system
- Playwright E2E tests for all agent routing modes
- Scheduled Task System with CRON scheduling and database persistence
- Alarm Clock System with volume ramping and voice dismissal
- Presence Detection Service with auto-discovered sensors and confidence levels
- Alarm Clocks dashboard page with CRON builder and sound management
- Presence Detection dashboard page with sensor management
- Alarm sound file upload with HA media library integration
- Mesh mode deployment hardening (conditional service registration, URL resolution, endpoint deduplication)
- Script-based plugin system with Roslyn CSharpScript, four-hook lifecycle, and plugin repository management
- Plugin dashboard with store, install/uninstall, enable/disable, and repository management
- Internal token authentication for service-to-service A2A communication
- SemVer versioning with preview release support in CI/CD
- Matcher debug API and dashboard page for testing entity search queries
- Pluggable data providers (InMemory + SQLite) for mono-container deployment
- Home Assistant add-on Dockerfile with CPU-only ONNX

### 🔄 In Progress

- Unified entity search pipeline (replacing per-skill entity lookups with HybridEntityMatcher)
- WebSocket real-time event streaming from Home Assistant (persistent connection)
- HACS store listing for one-click installation

### ⏳ Planned

- CalendarAgent (calendar management and scheduling)
- SecurityAgent (security monitoring and alerts)
- Pattern recognition and automation suggestions
- Local LLM optimization (Ollama performance tuning, edge deployment)
- Voice integration (local STT/TTS)
- GitHub Copilot SDK as a first-class LLM provider
- Mobile companion app

See [.docs/product/roadmap.md](.docs/product/roadmap.md) for the detailed roadmap.

## 🤝 Contributing

We welcome contributions! Whether you're fixing bugs, adding agents, or improving documentation.

1. Fork the repository
2. Create a feature branch: `git checkout -b feature/amazing-feature`
3. Make your changes following existing code style and conventions
4. Add tests for new functionality
5. Commit using [conventional commits](https://www.conventionalcommits.org/): `git commit -m 'feat: add amazing feature'`
6. Push and open a Pull Request

### Areas for Contribution

- 🤖 New specialized agents (security, calendar, media, etc.)
- 🔌 Community plugins (search providers, notification services, calendar integrations)
- 🧠 Additional LLM provider integrations
- 🏠 Enhanced Home Assistant integrations
- 📊 Dashboard features and improvements
- 📚 Documentation
- 🧪 Test coverage
- 🌍 Translations for the Home Assistant custom component

## 📄 License

This project is licensed under the MIT License — see the [LICENSE](LICENSE) file for details.

## 🙏 Acknowledgments

- **[Microsoft Agent Framework](https://github.com/microsoft/agent-framework)** — AI orchestration framework powering our agents
- **[Home Assistant](https://www.home-assistant.io/)** — Open-source home automation platform
- **[.NET Aspire](https://learn.microsoft.com/en-us/dotnet/aspire/)** — Cloud-native app development stack
- **[A2A Protocol](https://github.com/a2aproject/A2A)** — Standardized agent communication protocol
- **[Music Assistant](https://music-assistant.io/)** — Universal music library and playback system

## 📞 Support

- **🐛 Bug Reports**: [GitHub Issues](https://github.com/seiggy/lucia-dotnet/issues)
- **💬 Discussions**: [GitHub Discussions](https://github.com/seiggy/lucia-dotnet/discussions)
- **🏠 Home Assistant**: [Community Forum](https://community.home-assistant.io/)

---

**Built with ❤️ for the Home Assistant community**
