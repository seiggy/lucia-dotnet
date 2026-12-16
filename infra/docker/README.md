# Docker Deployment for Lucia Agent Host

> Last Updated: 2026-02-25  
> Status: Production Ready  
> Version: 2.0.0

## Overview

This directory contains Docker configurations for deploying Lucia Agent Host in containerized environments. The default configuration runs in **standalone mode** — all agents (Music, Timer, Orchestrator) embedded in a single process with Redis and PostgreSQL. Set `POSTGRES_PASSWORD` (environment or `.env`); a built-in setup wizard handles all other configuration on first launch.

## Directory Structure

```
infra/docker/
├── Dockerfile                     # Multi-stage Dockerfile for Lucia application
├── docker-compose.yml             # Docker Compose configuration
├── docker-compose.lucia-sidecar.yml # Override for Open Web UI alongside deployment
├── .env.lucia.example             # Env template for sidecar (HA, Ollama, capability URLs)
├── deploy-lucia.sh                # One-command deploy for sidecar mode
├── DEPLOYMENT.md                  # Complete deployment guide
├── DEPLOYMENT-OPENWEBUI.md        # Lucia alongside Open Web UI + remote HA
├── TESTING.md                     # Testing guide and procedures
├── TESTING-CHECKLIST.md           # Manual testing checklist
├── verify-mvp.sh                  # Automated verification script
└── README.md                      # This file
```

See also:

- `.env.example` — Environment variables reference (in project root). Only needed for Aspire dev or advanced overrides, not for Docker Compose.
- `redis:8.2-alpine` — Official Redis image used (no custom Dockerfile needed)
- `postgres:17-alpine` — Official PostgreSQL image for config, traces, and tasks storage

## Quick Start

The dashboard sidebar shows the version embedded in the running image. Published
release builds set `LUCIA_VERSION` from their build-time `VERSION` argument.
For a self-built image, pass `--build-arg VERSION=your-version`; the default is
`development`, not an assumed release number. Retagging an existing image does
not change its embedded version. Release CI rebuilds the metadata layer for a
versioned release rather than reusing a `master` image's version.

Build images use .NET SDK 10.0.405, and runtime images use .NET 10.0.16.
Microsoft base images are pinned by digest, including the ARM64 Jetson variants.
CUDA and ROCm variants install ASP.NET Core 10.0.16 explicitly. Rebuild and
redeploy existing images to apply the
[10.0.16 security update](https://github.com/dotnet/core/blob/main/release-notes/10.0/10.0.16/10.0.16.md)
(CVE-2026-128145, a JSON and CBOR denial of service);
pulling source changes does not patch an already-running container.

### 1. Start Services

```bash
# Clone repository
git clone https://github.com/seiggy/lucia-dotnet.git
cd lucia-dotnet/infra/docker

# Start all services
docker compose up -d

# View logs
docker compose logs -f lucia
```

### 2. Complete Setup

Open `http://localhost:7233` in your browser. The setup wizard guides you through connecting your LLM provider and Home Assistant instance. All configuration is persisted to PostgreSQL.

### 3. Verify

```bash
docker compose ps
curl http://localhost:7233/health
```

### Lucia alongside Open Web UI (remote Home Assistant)

If you already run Open Web UI (Ollama, SearXNG, ComfyUI, Whisper, Piper, MetaMCP) and Home Assistant on another host, use the sidecar compose and script so Lucia shares Ollama without touching the Open Web UI stack:

```bash
cp .env.lucia.example .env
# Edit .env: set HOMEASSISTANT__ACCESSTOKEN (and optionally HOMEASSISTANT__BASEURL)
./deploy-lucia.sh
```

See [DEPLOYMENT-OPENWEBUI.md](DEPLOYMENT-OPENWEBUI.md) for the shared capabilities table and full steps.

## Services

### lucia (Agent Host)

- Image: Built from `Dockerfile` (multi-stage, optimized)
- Port: `0.0.0.0:7233` → `8080` (HTTP API, LAN-accessible)
- Mode: Standalone (all agents in-process) by default
- Health: `/health` endpoint
- Restart: Unless stopped
- Resources: CPU ≤ 2, Memory ≤ 1GB

### redis

- Image: `redis:8.2-alpine`
- Port: `127.0.0.1:6379` (Redis protocol)
- Health: `redis-cli PING`
- Persistence: AOF enabled, 256MB max memory
- Resources: CPU ≤ 1, Memory ≤ 512MB

### postgres

- Image: `postgres:17-alpine`
- Port: not published (reachable as `lucia-postgres:5432` on `lucia-network`)
- Health: `pg_isready`
- Databases: `luciatraces`, `luciaconfig`, `luciatasks` (created by `postgres-init/01-create-databases.sql` on first start)
- Resources: CPU ≤ 1, Memory ≤ 512MB

### Networks

`lucia-network` — Bridge network for service-to-service communication

### Volumes

- `lucia-redis-data` — Persistent Redis data store
- `lucia-postgres-data` — Persistent PostgreSQL data store
- `lucia-models` — Writable storage for STT/VAD/wake-word/speech-enhancement/speaker-embedding ONNX models — populated at runtime via HuggingFace CLI
- `lucia-voice-data` — Voice recordings under `/app/data/voice-clips`; speaker embeddings remain in the persistent configuration database

## Deployment Modes

|           Mode           |     Value    |                                     Description                                          |
| ------------------------ | ------------ | ---------------------------------------------------------------------------------------- |
| **Standalone** (default) | `standalone` | All agents embedded in AgentHost. Single container + Redis + PostgreSQL.                 |
| **Mesh**                 | `mesh`       | Agents run as separate A2A containers. Set `Deployment__Mode=mesh` on the lucia service. |

Standalone mode is the default. External A2A agents can still connect to a standalone AgentHost. See [DEPLOYMENT.md](DEPLOYMENT.md) for details.

## Configuration

### Setup Wizard (Default)

All user-facing configuration is handled by the setup wizard on first launch at `http://localhost:7233`. Settings are stored in PostgreSQL and persist across restarts. No `.env` file needed.

### Environment Variable Overrides

For headless or automated deployments, add config directly to the `lucia` service in `docker-compose.yml`:

```yaml
environment:
  - ConnectionStrings__chat-model=Endpoint=https://api.openai.com/v1;AccessKey=sk-proj-YOUR_KEY;Model=gpt-4o;Provider=openai
  - HOMEASSISTANT__BASEURL=http://192.168.1.100:8123
  - HOMEASSISTANT__ACCESSTOKEN=eyJ...
```

Environment variables override values saved in the dashboard. Remove a variable before changing that setting in the UI.

### LLM Providers

#### OpenAI (Recommended)

```
ConnectionStrings__chat-model=Endpoint=https://api.openai.com/v1;AccessKey=sk-proj-YOUR_KEY;Model=gpt-4o;Provider=openai
```

#### Ollama (Local LLM)

```
ConnectionStrings__chat-model=Endpoint=http://host.docker.internal:11434;AccessKey=ollama;Model=llama3.2;Provider=ollama
```

#### Azure OpenAI (Enterprise)

```
ConnectionStrings__chat-model=Endpoint=https://YOUR_RESOURCE.openai.azure.com/;AccessKey=YOUR_KEY;Model=gpt-4-deployment;Provider=azureopenai
```

## Common Operations

### Startup

```bash
docker compose up -d          # Start all in background
docker compose up             # Start and show logs
docker compose up -d lucia    # Start specific service
```

### View Logs

```bash
docker compose logs           # All services
docker compose logs lucia     # Lucia only
docker compose logs -f lucia  # Follow real-time
docker compose logs --tail=100 lucia
```

### Health Checks

```bash
docker compose ps
curl http://localhost:7233/health
docker compose exec lucia-redis redis-cli PING
docker compose exec lucia-postgres pg_isready -U postgres
```

### Restart Services

```bash
docker compose restart lucia  # Lucia only
docker compose restart        # All
docker compose down && docker compose up -d  # Full cycle
```

### Shutdown

```bash
docker compose stop           # Stop (keep volumes)
docker compose down           # Stop and remove containers
docker compose down -v        # Stop and remove volumes (destructive!)
```

### Backup/Restore

```bash
# Backup PostgreSQL
docker compose exec lucia-postgres sh -c 'for db in luciaconfig luciatraces luciatasks; do pg_dump -U postgres -Fc $db > /tmp/$db.dump; done'
mkdir -p ./backup/postgres-$(date +%Y%m%d)
docker cp lucia-postgres:/tmp/. ./backup/postgres-$(date +%Y%m%d)/

# Backup Redis
docker run --rm -v lucia-redis-data:/data -v ./backup:/backup \
  redis:8.2-alpine tar czf /backup/redis-$(date +%Y%m%d).tar.gz -C / data

# Copy voice recordings for local benchmarks
docker compose -f docker-compose.voice.yml cp lucia:/app/data/voice-clips ../../benchmarks/voice/live-clips
```

## Troubleshooting

### Services won't start

```bash
docker compose logs lucia
# Common: port 7233 in use, Docker not running, insufficient memory
```

### Setup wizard not appearing

```bash
docker compose ps               # Container running?
curl -v http://localhost:7233    # Port reachable?
docker compose exec lucia-postgres pg_isready -U postgres  # PostgreSQL healthy?
```

### Home Assistant connection fails

```bash
curl http://192.168.1.100:8123
curl -H "Authorization: Bearer YOUR_TOKEN" http://192.168.1.100:8123/api/
# Re-run setup wizard to update credentials
```

### LLM API errors

```bash
# OpenAI
curl -H "Authorization: Bearer sk-proj-YOUR_KEY" https://api.openai.com/v1/models

# Ollama
curl http://localhost:11434/api/tags
```

See [DEPLOYMENT.md](DEPLOYMENT.md) for comprehensive troubleshooting.

## Security

The `docker-compose.yml` includes security hardening by default:

- ✅ LAN-accessible AgentHost port (`0.0.0.0:7233`), localhost-only backing services
- ✅ Read-only filesystem with tmpfs mounts
- ✅ `no-new-privileges` security option
- ✅ Dropped capabilities (`NET_RAW`, `SYS_PTRACE`, `SYS_ADMIN`)
- ✅ No secrets in environment (setup wizard stores to PostgreSQL)

**For remote access**, use a reverse proxy (nginx, Caddy) with authentication, a VPN, or Cloudflare Tunnel. Do not bind to `0.0.0.0` without authentication.

## Jetson Nano ARM64 Deployment

For deployment on NVIDIA Jetson Nano (ARM64/aarch64) or other ARM64 boards **without speech pipeline**:

### Build for Jetson

```bash
# Build ARM64 image without speech pipeline
docker build -f infra/docker/Dockerfile.agenthost-jetson -t lucia:jetson .

# Or cross-compile from non-ARM host
docker buildx build -f infra/docker/Dockerfile.agenthost-jetson --platform linux/arm64 -t lucia:jetson .
```

### Deploy with Jetson Compose

```bash
# Start all services with resource limits optimized for 4GB RAM
docker compose -f docker-compose.jetson.yml up -d

# View logs
docker compose -f docker-compose.jetson.yml logs -f lucia

# Stop
docker compose -f docker-compose.jetson.yml down
```

### Key Differences

The `Dockerfile.agenthost-jetson` and `docker-compose.jetson.yml` are optimized for resource-constrained Jetson Nano:

| Feature | Standard | Jetson |
| --- | --- | --- |
| **Base Image** | `mcr.microsoft.com/dotnet/aspnet:10.0.16` | `mcr.microsoft.com/dotnet/aspnet:10.0.16-noble-arm64v8` |
| **Architecture** | x64 | ARM64 (aarch64) |
| **Speech Pipeline** | ✅ Enabled (Wyoming + ONNX) | ❌ Disabled (ExcludeSpeech=true) |
| **Model Storage** | ~585MB voice models | None |
| **Redis Max Memory** | 256MB | 128MB |
| **PostgreSQL Max Memory** | 512MB | 256MB |
| **AgentHost CPU/Memory** | 2 CPU / 1GB | 1.5 CPU / 512MB |
| **Total RAM Needed** | ~2.5GB | ~1.5GB |

### Prerequisites

- NVIDIA Jetson Nano or similar ARM64 board
- Docker & Docker Compose installed
- At least 2GB free disk space for images and volumes
- Network access to LLM provider (OpenAI, Ollama, etc.)
- Home Assistant instance (remote or local)

### Post-Start Configuration

After starting services, open `http://localhost:7233` and complete the setup wizard to:

1. Connect your LLM provider (OpenAI, Ollama, etc.)
2. Connect your Home Assistant instance
3. Configure home automation preferences

All settings persist to PostgreSQL across restarts.

## Next Steps

1. **Deploy** — Follow [DEPLOYMENT.md](DEPLOYMENT.md) for the full walkthrough
2. **Test** — Use [TESTING.md](TESTING.md) or [TESTING-CHECKLIST.md](TESTING-CHECKLIST.md)
3. **Verify** — Run `./verify-mvp.sh`
4. **Monitor** — Setup OpenTelemetry integration
5. **Scale** — Consider [Kubernetes](../kubernetes/README.md) for mesh mode (note: AgentHost must run as a single instance due to in-memory scheduled task state)
