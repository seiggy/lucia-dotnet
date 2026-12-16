# Device extensions: MCP servers, Agent Skills, and WebMCP

Status: draft. A Windows slice is built in `prototypes/lucia-member-app`. It builds on [007 device tools](../007-device-tools/design.md): the same run, consent, policy, and audit path carries everything here.

## Goals

1. Lucia can use the MCP servers a member already runs for VS Code, Claude Desktop, or Copilot CLI, plus servers added for Lucia alone.
2. Lucia can use Agent Skills (folders with a `SKILL.md`), including their scripts.
3. Lucia can open a web page and use the tools the page registers through WebMCP.
4. None of this widens what Lucia can do without the member: changes ask first, and the device owner's policy and the server's family rules still apply.

## Shape

The server takes at most 32 device tools per request, and one MCP server can expose more than that. So the app offers a few gateway tools instead of one tool per MCP tool, and the model discovers the rest on demand:

| Tool | What it does | Asks first |
| --- | --- | --- |
| `ReadSkill` | Returns a skill's SKILL.md and its file list. Its description lists every installed skill's name and one-line description. | No |
| `ReadSkillFile` | Reads a text file inside a skill's folder. | No |
| `RunSkillScript` | Runs a script inside a skill's folder (`.py`, `.ps1`, `.sh`, `.js`, `.cmd`), two-minute limit. | Always |
| `RunShellCommand` | Runs a command in the shell chosen in Settings, two-minute limit, no input. Only for members allowed host code. | Always |
| `RunPython` | Runs Python in the Hyperlight sandbox chosen in Settings. | No |
| `SearchMcpTools` | Lists the turned-on servers' tools with descriptions and argument schemas, filtered by words. | No |
| `CallMcpTool` | Calls one tool on one server. | Unless the server marks the tool `readOnlyHint` |
| `OpenWebPage` | Opens an http(s) page in the app's browser panel and lists its WebMCP tools. | Always |
| `ListPageTools`, `ReadPage` | The open page's WebMCP tools, or its title and visible text. | No |
| `CallPageTool` | Calls one of the page's WebMCP tools. | Always |

Names follow the server's read-only convention (`Read…`, `Search…`, `List…`), so the server's role defaults allow reads and record the rest as requests. Tools are only offered when there's something behind them: no skills means no skill tools, and no turned-on server means no MCP tools.

Skills use progressive disclosure, as in the Agent Skills format: only names and descriptions travel with each request, and the model reads a skill's body when the request fits it.

## MCP servers

- **Sources**, first name wins: Lucia's own `%APPDATA%\LuciaMemberApp\mcp.json`, VS Code's user `mcp.json`, Claude Desktop's `claude_desktop_config.json`, and Copilot CLI's `~/.copilot/mcp-config.json`. Both the `servers` and `mcpServers` layouts are read.
- **Transports**: stdio (Copilot CLI's `local` is the same thing), streamable HTTP, and SSE.
- **Variables**: `${env:NAME}` and `${NAME}` come from the environment. A server that needs `${input:…}` or `${workspaceFolder}` is shown with the reason and can't be turned on. The member copies it into Lucia's own file with real values.
- **Off by default.** Turning a server on runs its command as the member, so the member decides, per server, on the Tools page. The choice is saved in `mcp-enabled.json`.
- **Lifetime.** A server connects the first time Lucia needs it, stays up until the app exits or the server is turned off, and gets 30 seconds to connect.
- **Trust.** `readOnlyHint` comes from a server the member chose to run, so the app believes it for consent. Tool results are untrusted data.

## Agent Skills

- **Folders**: `%USERPROFILE%\.lucia\skills` and `%USERPROFILE%\.claude\skills`. Each subfolder with a SKILL.md that has a `description` in its front matter is a skill. The first skill with a name wins. Up to 50 are listed.
- **Paths** are resolved inside the skill's folder; anything that leaves it is refused.
- **Scripts** run with the member's own access, in the skill's folder, with output capped at 16,000 characters. That's why every run asks. The consent card shows the script and its arguments.
- **Instructions.** A skill's own files are instructions the member installed. Script output is untrusted data.

## Shell

Settings lists the shells the app detects. On Windows that's PowerShell 7+ (each install), Windows PowerShell, Command Prompt, WSL, and Git Bash, with the newest PowerShell as the default. On macOS and Linux it's `/etc/shells`, with bash as the default. **No shell** removes `RunShellCommand`. The tool's description names the shell and its language, so the model writes commands for it. Skill scripts follow the choice when it can run them (`.ps1` in a PowerShell, `.sh` in bash, WSL, or Git Bash) and otherwise use the best detected shell. Under WSL, paths are passed as `/mnt/<drive>/…`.

## Code execution

Two ways to run code, with different trust:

| | Host code | Sandboxed code |
| --- | --- | --- |
| Tools | `RunShellCommand`, `RunSkillScript` | `RunPython` |
| Runs | On the device, as the member, in the chosen shell | In a Hyperlight micro-VM |
| Reaches | Everything the member can | No device files; only domains an administrator allowed |
| Asks first | Every call | No |
| Who | Administrators, and members an administrator allowed | Everyone the `device` (or server `sandbox`) agent rules allow |

**Admin control.** Each member has **Allow code on their devices** (`allowHostCodeExecution`, off by default) and **Sandbox web access** (`sandboxAllowedDomains`, up to 20 domains, empty means no network) under Family. Administrators always may run host code. The server enforces this twice: it drops `RunShellCommand` and `RunSkillScript` from a request's device tools, and `DeviceToolFunction` refuses them for anyone not allowed. The app reads `codeExecution` from `GET /api/me`, locks its Shell setting, and stops offering skill scripts.

**The device's shell.** The app sends `device.shell` (for example `PowerShell 7.6 (PowerShell)`), and the assistant's instructions say to write every command and script in that shell's language.

**Sandbox hosts.** The member picks one in Settings. With no choice saved, the first that works wins in this order:

| Option | Where | Needs | Python | Network |
| --- | --- | --- | --- | --- |
| A. Hyperlight in the app | Device, in process | Windows x64 with Windows Hypervisor Platform, Linux x64 with KVM, or an Apple silicon Mac | WASI, standard library, fresh each run | Allowed domains via `http_get` |
| B. mcp-server-hyperlight | Device, `uvx` plus `hluk` | uv and hluk; Windows, Linux, Apple silicon | CPython 3.12 with numpy and pandas, notebook-style state | None |
| C. Container | Device, Docker or Podman with `/dev/kvm` | Docker Desktop or Podman on Windows or Linux x64 | WASI, standard library, fresh each run | `--network none` unless domains are allowed, then the allow-list |
| D. Lucia server | Server, in process | An x64 server with KVM or Windows Hypervisor Platform | WASI, standard library, fresh each run | Allowed domains via `http_get` |

The server offers D's `RunPython` only when the device doesn't offer its own, which covers phones and voice. The Jetson is arm64, and Hyperlight ships no linux-arm64 build, so the Jetson reports D as unavailable. C's image is built from the app's `Sandbox` folder on first use (`lucia-hyperlight-sandbox:0.10.0`). Each run is a fresh container capped at 1 GB, one CPU, and 128 processes. The container runs as root, because `/dev/kvm` needs it and the code runs in the micro-VM anyway.

The device enforces the domain list for A to C. A member who changes the app could ignore it, which is acceptable for a prototype. D is enforced by the server.
## WebMCP

WebMCP (a W3C Community Group draft) has pages register tools with `document.modelContext.registerTool()`. There is no standard way for a host outside the page to list or call them, so the app bridges it:

- The browser panel is Avalonia's `NativeWebView` (WebView2 on Windows).
- On Windows the app reaches the WebView2 core and adds a bridge script that runs at document creation, before page scripts. Where the browser has no native `document.modelContext`, the bridge installs a small registry with `registerTool`, `getTools`, and `executeTool` (and the older `navigator.modelContext` and `provideContext`), so pages that register at load are caught.
- Calls run `getTools()` and `executeTool()` in the page and post the result back over the WebView message channel.
- Page-declared annotations aren't trusted: opening a page and every page tool call ask first. Only http and https pages can be opened.
- The panel uses the app's own browser profile, not the member's main browser.

## Not in the slice

- Declarative WebMCP (forms annotated with `toolname`), cross-origin frame tools, and MCP resources and prompts.
- macOS and Linux: MCP and skills would work, but browser bridging needs each platform's document-start script API.
- Skill install from a .zip, and per-skill or per-server rules in the device owner's policy file beyond the existing per-tool rules.
- Sandboxing skill scripts and stdio servers. They run as the member today; containers or AppContainer would be the next step.
