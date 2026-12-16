# Technical Stack

> Last Updated: 2026-10-26
> Version: 1.3.0

## Core Technologies

### Application Framework
- **Framework:** ASP.NET Core Web API
- **Version:** .NET 10.0.14, built with SDK 10.0.403 or a later stable .NET 10 feature band
- **Language:** C# 14 with nullable reference types

### AI/ML Framework
- **Primary:** [Microsoft Agent Framework](https://learn.microsoft.com/agent-framework/)
- **Version:** 1.25.0 (A2A, hosting, and hosting adapters on the matching 1.25.0 preview/alpha builds; A2A SDK 1.0.0-preview3)
- **Orchestration:** Sequential & Fan-out/Fan-in custom orchestration workflow

### Database
- **Primary:** Redis + PostgreSQL (runtime)
- **Lightweight Option:** SQLite (default store) via `Microsoft.Data.Sqlite`; PostgreSQL via `Npgsql`
- **Runtime Usage:** Redis for session/task persistence; PostgreSQL or SQLite for traces, config overrides, and task records
- **Storage:** databases `luciatraces`, `luciaconfig`, `luciatasks` (separate PostgreSQL databases or SQLite files)
- **Optional long-term memory:** Neo4j 5.x through AgentMemory 1.9.0 (`AgentMemory.AgentFramework`, `AgentMemory.Neo4j`, `AgentMemory.Extraction.Llm`, which bring in `Neo4j.Driver` 6.3.0). Off unless `AgentMemory:Enabled` is true. It adds graph recall and LLM fact extraction as a Microsoft Agent Framework `AIContextProvider`, so Lucia does not maintain its own graph memory code.

## Agent Stack

### LLM Providers
- **Online:** Azure OpenAI, OpenAI, Google Gemini, Anthropic Claude
- **GitHub Copilot:** GitHub.Copilot.SDK 1.0.14 for GitHub authentication, model discovery, context tiers, and reasoning effort. The evaluation harness can use Copilot as its judge while keeping models under test on local backends.
- **Copilot Agent Framework adapter:** Microsoft.Agents.AI.GitHub.Copilot 1.25.0 preserves the existing `AIAgent` integration, on the same release line as the core and workflow packages.
- **V2 assistant harness:** Microsoft.Agents.AI.Harness 1.25.0, on the same release line, provides the `HarnessAgent` coordinator. It is off unless the `AssistantHarness` feature flag is on and a family member opts in. File memory, web search, skills, todo, agent mode, compaction, and automatic tool approval are disabled; its only tools are Lucia's local and dynamic agents, and the action broker governs every call.
- **Evaluation:** AgentEval 0.43.0-beta on Microsoft.Extensions.AI.Evaluation 10.11.0. `lucia.Agents` also uses its runtime guardrail gates (`KeywordOracleGate`, `TokenInjectionGate`, `RegexPiiGate`) for family members' blocked topics, prompt-injection checks, and personal-data redaction.
- **Evaluation judge:** Azure OpenAI v1 Responses API through the existing OpenAI and Microsoft.Extensions.AI packages, with an explicit legacy Chat Completions opt-out.
- **Offline:** OLLaMa and llama.CPP
- **Embeddings:** Support for Azure OpenAI, OpenAI, and local deployed Embeddings

### Agent Runtime
- **Core:** Microsoft Agent Framework Agents
- **Communication:** A2A (Agent-to-Agent) Protocol
- **Registry:** Custom agent registry with HTTP API

### Web Search (Plugins)
- **Integration:** Web Search for the General Agent is configured through the plugin library using either the SearXNG or Brave Plugins

### MCP Tool Servers
- **Protocol:** [Model Context Protocol (MCP)](https://modelcontextprotocol.io/) over HTTP/SSE
- **Client:** ModelContextProtocol C# SDK (v1.4.1)
- **Transports:** stdio (local processes), HTTP/SSE (remote, e.g. MetaMCP)
- **Dynamic Agents:** MCP tools are assigned to agent definitions and resolved at runtime via `IMcpToolRegistry`
- **Python stdio tools:** AgentHost container variants include uv/uvx 0.12.16 from the digest-pinned multi-architecture Astral image. Cache, tools, and managed Python use writable `/tmp/uv-*` directories created by the runtime user. No installer script runs during image builds.

### Code Sandbox
- **Runtime:** Hyperlight micro-VMs through `Hyperlight.HyperlightSandbox.Api`, `.PInvoke`, and `.Guest.Python` 0.10.0 (preview). Python runs as a WASI guest with no host files and network limited to each member's admin-set domain list.
- **Hosts:** native builds exist for linux-x64 (KVM or MSHV), win-x64 (Windows Hypervisor Platform), and osx-arm64. There's no linux-arm64 build, so the Jetson appliance reports the server sandbox as unavailable; x64 servers offer it as the `RunPython` tool.

### Chat Attachments
- **Documents:** `PdfPig` 0.1.16 reads PDF text and `DocumentFormat.OpenXml` 3.5.1 reads Word, Excel, and PowerPoint text for files members attach in the member app. Both are pure managed code, so they run on the Jetson without native dependencies.
- **Rationale:** the default code-execution path for members an administrator hasn't allowed to run code directly on their devices. See `specs/009-device-extensions/design.md`.

## Frontend Stack

### Home Assistant Plugin
- **Language:** Python 3.12+
- **Framework:** Home Assistant Custom Component
- **API Client:** aiohttp for async HTTP

### Management UI
- **Framework:** React
- **Version:** Latest stable
- **Build Tool:** Vite
- **QR codes:** `qrcode` 1.5 renders device pairing codes in the browser, so the one-time pairing secret is never sent to an external service.

## Infrastructure

### Container Platform
- **Runtime:** Docker with Linux containers
- **Orchestration:** Kubernetes

### Jetson Appliance
- **Base:** Jetson Linux 36.5.2 on Jetson Orin Nano Super P3767-0005
- **Runtime:** Native self-contained .NET 10 AgentHost
- **Persistence:** Redis 8.2.9 with AOF for active work; SQLite for configuration, traces, schedules, and archives
- **Redis toolchain:** GCC 11 on Debian Bullseye, pinned by image digest, with an execution check against the Jetson rootfs before packaging
- **Runtime helpers:** Pinned Ubuntu 22.04 ARM64 curl and libcurl packages for manager health checks and updates
- **Installer:** Client-isolated microSD captive setup with explicit NVMe erase authorization
- **Updates:** Separate attested Lucia and Jetson OS assets published through GitHub Releases

### Cloud-Native Framework
- **Platform:** .NET Aspire
- **Version:** The AppHost uses `Microsoft.NET.Sdk` with Aspire hosting packages 17.0.0. Aspire.Hosting.Testing uses 13.6.5, the Azure OpenAI client integration uses 13.6.5-preview.1.26559.7, and Azure AI Foundry hosting uses 13.1.3-preview.1.26166.8.
- **Features:** Service discovery, resilience, observability

### Observability
- **Tracing:** OpenTelemetry
- **Metrics:** OpenTelemetry Metrics
- **Logging:** Microsoft.Extensions.Logging
- **Remote ingestion:** OpenTelemetry Collector Contrib 0.139.0 behind Caddy 2.10.2
- **Remote backends:** Grafana 12.2.0, Tempo 2.8.2, Prometheus 3.7.1, and Loki 3.6.2
- **Jetson infrastructure metrics:** OpenTelemetry hostmetrics plus PostgreSQL exporter 0.20.1 and Redis exporter 1.89.0, scraped by a local Collector and exported through authenticated OTLP/gRPC
- **Deployment rationale:** The remote stack keeps telemetry storage and analysis off the Jetson while bounded Collector queues absorb short backend outages. Exporters and the Jetson Collector stay on the private Compose network with no host ports.

## Home Assistant Integration

### API Integration
- **REST API:** Hand-written strongly-typed `HomeAssistantClient`
- **WebSocket:** Real-time event streaming (planned)
- **LLM API:** Home Assistant LLM integration endpoint
- **Conversation API:** Natural language processing
- **Music Assistant:** Direct authenticated HTTP API for library search, audiobooks, and playback, with the Home Assistant Music Assistant services retained as the appliance fallback

### Authentication
- **Method:** Long-lived access tokens
- **Storage:** Secure configuration management

### Lucia API authentication
- **Portal and integrations:** Hashed `lk_` API keys (`X-API-Key`) and HMAC-signed session cookies. Portal sign-in accepts only full-access (`*`) keys, or an OpenID Connect account linked to an active Administrator family member. Portal single sign-on uses the authorization code flow with PKCE via Microsoft.AspNetCore.Authentication.OpenIdConnect 10.0.15; it was added because the standard handler covers state, nonce, PKCE, and ID token validation, which a hand-written flow would have to repeat.
- **Family members:** Member-only (`member` scope) device keys issued through one-time QR pairing codes, plus optional OIDC bearer tokens via Microsoft.AspNetCore.Authentication.JwtBearer 10.0.15. Both resolve to a `FamilyMember` through an administrator-managed identity link, and reach only endpoints that use the `Member` policy.

## Development Tools

### Home Assistant Client Implementation
- **Approach:** Hand-written typed client in `lucia.HomeAssistant/Services`
- **Contract:** `IHomeAssistantClient` abstraction for integration usage

### Testing
- **Framework:** xUnit
- **Mocking:** FakeItEasy
- **Integration:** Aspire.Hosting.Testing; Microsoft.AspNetCore.TestHost for in-process HTTP tests of authentication and family endpoints; Testcontainers 4.11 (PostgreSQL and Redis), with SSH.NET pinned to 2026.0
- **Browser testing:** Playwright 1.65 for the `lucia-playwright` appliance and end-to-end tests, including Ubuntu 26.04 CI runners.
- **Evaluation backends:** Ollama, local/remote OpenAI-compatible servers, Foundry Responses deployments, and OpenRouter. Per-test token usage and estimated USD costs are reported separately from quality; lower known cost breaks quality ties. OpenRouter rates come from its catalog, while Foundry rates are configured per deployment.

### CI/CD Pipeline
- **Platform:** GitHub Actions
- **Trigger:** Push to main/develop branches
- **Tests:** Unit and integration tests

## Deployment

### Environments
- **Production:** Kubernetes cluster (home lab)
- **Staging:** Docker Compose
- **Development:** .NET Aspire AppHost

### Service Discovery
- **Method:** .NET Aspire service discovery

### Configuration
- **Management:** ASP.NET Core Configuration
- **Secrets:** User Secrets (dev) / Kubernetes Secrets (prod)

## Code Repository
- **URL:** https://github.com/seiggy/lucia-dotnet
- **Structure:** Monorepo with multiple projects
- **Version Control:** Git with conventional commits