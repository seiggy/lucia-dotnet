# Lucia V2 personal assistant harness

Status: proposal for discussion, not an approved architecture or an implementation.

Date: 2026-10-26. Repository baseline: `a7e656cc`.

## Recommendation

Build a Lucia-owned, provider-neutral harness around Microsoft Agent Framework, with one conversational assistant and a small, task-specific set of capabilities. Keep the existing deterministic command path for simple home controls. Put personal-data access and action authorization in deterministic code shared by every execution path.

Borrow the useful separation from the lucia-os Assistant: runtime, capability catalog, permission broker, run lifecycle, and notifications. Do not port its Copilot runtime, SRE tools, owner-only authority model, or broad unattended grants.

The product goal is not "a more autonomous home automation agent." It is an assistant that helps a particular person manage their day in a shared home, knows what it is allowed to know, and asks the right person before it does something consequential.

Start with a private daily briefing and household coordination. Connect selected home state, calendars, lists, and explicitly saved preferences. Add email only after identity, private delivery, consent, and revocation work end to end. Sending messages, purchases, unlocking doors, and autonomous policy changes are not first-release capabilities.

## Scope and evidence

This spike proposes product behavior, architectural seams, permission rules, integration stages, and acceptance criteria. It does not change runtime code, dependencies, authentication, device behavior, or existing user permissions.

Statements about existing behavior are grounded in the repository sources listed at the end. Recommendations are proposed defaults, not decisions already made by the product owner. External provider capabilities still need connector-specific qualification.

The current product mission targets home automation enthusiasts and emphasizes specialist routing. V2 broadens the audience to nontechnical adults, children, and guests. Its coordinator would also change the composition described in DEC-002. Keep the privacy-first and optional-cloud commitments in DEC-001; do not silently rewrite the accepted decision log. Approve a superseding architecture decision before replacing V1. [L1]

## What the assistant should feel like

| Situation | Helpful behavior | Limit |
| --- | --- | --- |
| "What do I need to know this morning?" | Combine the requester's selected calendar, due chores, and relevant home exceptions. Give a short answer with sources and freshness. | A kitchen speaker receives a household-safe version, not someone's private appointment titles or email. |
| "Help us get ready for school." | Offer an agreed checklist and reminders at useful times. Use household rules and explicitly shared schedules. | Do not infer custody, health needs, or who may supervise a child from calendar text. |
| "I'm leaving in ten minutes." | Check relevant conditions, offer a departure checklist, and propose permitted changes. | Do not automatically lock doors or arm an alarm because a presence sensor suggests nobody is home. |
| "Have I missed anything important?" | Search an explicitly connected personal source and report what was actually retrieved. | "Important" is a preference, not permission to read every mailbox or disclose a partner's messages. |
| "Mark my room tidy and give me my reward." | Record the child's claim. If the household uses verified chores, request the configured guardian's decision. | The model cannot certify completion, grant rewards, or invent punishments. |
| "Remember that I prefer a cooler bedroom." | Ask for or accept an explicit preference, show its scope, and let the person edit or forget it. | A preference cannot override temperature limits, another occupant's needs, or action approval. |
| "Ask my parent if I can stay up later." | Route a bounded request privately to a configured guardian and communicate its pending status. | A notification is not approval. Silence is not consent. |

Do not market the system as knowing the whole family. It holds authorized observations, declared relationships, and uncertain inferences. "There is motion downstairs" is not "your child is downstairs."

## Existing assets worth keeping

| Existing module | What it already supplies | V2 change |
| --- | --- | --- |
| Conversation entry and direct skill execution | Device context, voice-turn handling, speaker verification, deterministic controls, and LLM fallback. [L2] | Keep low-latency controls. Both direct and model-driven execution must pass the same action broker. |
| `LuciaEngine` and workflow executors | Session/task lifecycle, specialist routing, parallel dispatch, aggregation, and traces. [L3] | Retain behind a selectable V1 adapter while introducing the V2 loop. Independent reads may run in parallel; dependent writes require explicit ordering. |
| Model provider resolver | Multiple `IChatClient` providers, including local backends, with a separate Copilot-specific agent path. [L4] | Build V2 on the provider-neutral path. Never silently move private data to a different provider after a failure. |
| Entity location and presence | Entity/location resolution, visibility configuration, snapshots, and occupancy observations. [L5] | Project authorized, relevant facts with timestamps. Fetch fresh state before consequential actions. |
| Personal memory | Verified-profile scoping, bounded memory context, explicit remember/forget tools, and a management interface. [L6] | Preserve these protections. Introduce an actual person/account model without treating a profile display name or API-key ID as a person. |
| Scheduled tasks | Persisted schedules, startup recovery, and deferred orchestration. [L7] | Reuse timing and recovery, but persist a bounded grant and intended operation rather than treating a saved prompt as continuing authority. |
| Dynamic agents, MCP, and plugins | Capability discovery and extension mechanisms. [L8] | Add reviewed action metadata, per-person data scope, and broker enforcement. Discovery is not permission to execute. |
| EvalHarness | Mock home state, expected/forbidden calls, final-state assertions, and provider-neutral comparisons. [L9] | Add identity, audience, approval, replay, and privacy scenarios. Transcript assertions detect behavior after execution; they are not a runtime guard. |

Existing code has useful identity and authorization checks. That does not establish that it already has a household permission model or the universal broker proposed here.

## Lessons from the lucia-os Assistant

The user-provided `Lucia.Homelab.Server/Assistant` implementation is a useful architectural reference, not code to copy wholesale into this repository.

| Pattern observed | Keep | Change for a family assistant |
| --- | --- | --- |
| `AssistantRuntime` separates execution from tools | Runtime adapters should not own product permissions. | No Copilot CLI child, GitHub sign-in requirement, coding-agent defaults, or ambient shell/filesystem tools. |
| `AssistantTools` and `AssistantBroker` separate tool implementation from decisions | Classify the actual operation and arguments, redact results, and decide before execution. | "Read" does not mean public, and "change" is too broad for household risk. Include the requester, affected person, resource, audience, and current conditions. |
| Broker decisions are visible to the owner | Show a clear allow, ask, or refuse outcome and its reason. | Support distinct data owners, guardians, household members, and install administrators. |
| `AssistantRuns` keeps chat execution independent of a browser connection | A dropped connection must not lose a pending decision or encourage duplicate work. | Durable approval records are required. In-memory waits alone do not survive process restarts. |
| Jobs have explicit tools, sites, skills, and notifications | Make unattended authority explicit and inspectable. | Do not carry over blanket destructive-tool grants or treat "always allow this tool" as safe for every argument. |
| Skills can be selected and versioned | Load relevant guidance, not every instruction into every request. | Guidance cannot add permissions. A changed skill or connector invalidates any affected standing grant. |

`AssistantBroker` currently keeps pending decisions in memory, and job history explicitly handles restart-interrupted runs. Those are evidence for separating disconnect resilience from durable execution, not proof of restart-safe approvals.

## How MAF fits

The C# Harness is a composition of Agent Framework components, not another model service or a Copilot dependency. Its `HarnessAgent` derives from `DelegatingAIAgent` and accepts an `IChatClient`. It remains an `AIAgent`, so Lucia can retain its agent-facing integration while changing the coordinator implementation. [E1], [E6]

The published package is `Microsoft.Agents.AI.Harness`. The package index inspected for this spike includes stable versions through `1.26.0`; this repository pins the core Agent Framework packages to `1.25.0` and does not currently reference the Harness package. Do not infer compatible dependencies from matching names or upgrade the whole stack in this proposal. Select and pin the package graph during the engineering proof of concept. Compaction and background agents include experimental APIs even though the Harness package has stable releases. [L4], [E6]

### Compose the useful parts and reject inappropriate defaults

| MAF component | Use in Lucia | Important qualification |
| --- | --- | --- |
| Function-invoking chat pipeline | Run the model/tool loop with bounded iterations. | All executable functions must call the broker; function invocation itself does not establish household authority. |
| Context providers | Supply task-scoped home context, personal context, and reviewed guidance. | Retrieval scope comes from the server, not the model. Tool results remain untrusted. |
| Per-service-call history persistence | Preserve intermediate conversational progress for inspection and recovery. | Default history is in memory. A history checkpoint does not record a transaction committed at an external provider. |
| `AgentSession` state and serialization | Keep framework state across turns and persist it when needed. | Lucia supplies storage, versioning, ownership checks, retention, and authorized continuation. A conversation ID is not an access grant. |
| `ApprovalRequiredAIFunction` and typed approval content | Represent an interrupted tool call and its approval response. | Link these to Lucia's durable action record. Native approval does not know who is a guardian or whether an action may be disclosed in a room. |
| `ToolApprovalAgent` standing rules | Disable automatic tool approvals initially with `DisableToolAutoApproval`. | Tool-name rules can outlive a changed tool implementation. Lucia's bounded grants must include capability identity/version, resource, actor, arguments, and expiry. |
| Todo and plan/execute providers | Optionally track the assistant's work inside a run. | Internal planning todos are not family chores. "Execute" mode cannot override the broker. |
| File memory, skills, web search, file access, shell, background agents | Exclude anything not needed for the selected profile. | Default file memory is not the existing consent-based personal memory. Web search and skills are enabled by default in the documented C# composition; shell and shared file access are opt-in. |
| Compaction | Evaluate only if explicit context selection is insufficient. | Experimental API behavior and privacy retention need qualification; a summary cannot extend the original source's access or lifetime. |

For the first profile, set `DisableFileMemory`, `DisableWebSearch`, `DisableAgentSkillsProvider`, and `DisableToolAutoApproval` to `true`. Supply only Lucia's scoped context/memory tools. Leave `FileAccessStore` and `BackgroundAgents` unset, and do not add shell or script runners.

The skills setting deserves particular attention. The documented default discovers skills from the process's current directory and can expose `run_skill_script` when discovered skills include scripts. Choosing a different discovery directory does not remove script execution. Disable the provider first; any future read-only guidance provider must have an explicitly reviewed source and no execution capability. Keep ordinary telemetry but exclude sensitive contents. [E1], [E6], [E9]

### Use framework approval messages, not framework permissions

MAF exposes `ToolApprovalRequestContent` and an approval response created with `CreateResponse`. The application resumes the agent with that content in the same session and must inspect subsequent runs for further approval requests. Map a framework tool-call identifier to one durable Lucia action ID, and let one authenticated decision flow resolve that record. Avoid separate, conflicting approval prompts in the framework and broker. [E7]

The adapter still calls the broker immediately before the real operation, including after a native approval response. Neither a framework "always approve" rule nor a handcrafted approval message can substitute for that check. Native approval state is useful orchestration state; the broker's record is the authority for execution.

The C# options document approval-response binding as enabled by default. Keep `DisableApprovalResponseBinding` false. The binding matches responses to surfaced requests and rejects unanswered requests when the underlying agent next runs. Do not resume an agent merely to poll a pending decision; serve status from the durable record instead. Test argument mutation, forged responses, partial approval batches, session restoration, and replay against the selected package version. [E6], [E7]

Approval is still opt-in per function registration, not universal authorization. A tool that does not require approval can execute without this mechanism. That is why Lucia needs its own broker below the function wrappers, and why a guardian decision cannot be implemented by scanning a transcript for "yes."

Serializing an `AgentSession` can preserve session-backed state, but Lucia must persist it and authorize its resumption. The default in-memory history and a serialized session are not a durable action ledger. Prefer the current relational persistence for that ledger, and keep session serialization behind a replaceable runtime adapter. [E8]

## Architecture

### One conversational coordinator, not an unrestricted swarm

Use one assistant to maintain the user's conversational intent and assemble a bounded plan. A capability can be an ordinary typed operation or, where useful, an existing specialist agent. Do not require an LLM for reading a calendar window, checking a sensor, or changing a list item.

The coordinator may select capabilities and propose actions. It cannot choose its identity, expand its data grants, approve itself, change policy, or invoke an unregistered action.

Compare three approaches:

| Approach | Benefit | Reason to choose or reject |
| --- | --- | --- |
| Replace the router with one agent holding every tool | Small initial change. | Reject. It increases context and authority without solving identity, consent, or action safety. |
| Let autonomous specialists negotiate and act across domains | Flexible planning. | Defer. More data sharing, side effects, cost, and difficult failure recovery before the permission model is proven. |
| Lucia-owned harness with task-scoped capabilities and a shared broker | Keeps planning flexible and authorization predictable. | Recommend. Reuses working domain logic while giving V1, V2, schedules, and future channels one enforcement model. |

### Request flow

1. Authenticate the channel and resolve a server-owned request context. Identify the person if possible, the identity evidence, device, output audience, household, session, and trigger.
2. Derive allowed data scopes and provider destinations before retrieval. An unidentified caller gets only explicitly permitted household capabilities.
3. Select a harness profile and capability set. Assemble a small, source-labelled context for this task.
4. Answer directly, use a specialist, or prepare typed actions through the broker. Clarification resolves ambiguity; it does not grant authority.
5. For each action, validate the resolved resources and arguments, evaluate policy, and either deny, execute within an existing grant, or persist an approval request.
6. On approval, revalidate identity, grants, policy version, resource state, and the exact prepared action. Execute through its adapter, record the outcome, and verify what can be observed.
7. Deliver an audience-appropriate result. Distinguish "requested," "confirmed," "partially completed," and "I could not establish whether it happened."

A cached route, past conversation, agent handoff, or repeated request does not bypass any step.

### Deep modules and their seams

These are responsibility seams, not a request to create a framework of interfaces immediately.

| Module | Small interface presented to callers | Implementation responsibility |
| --- | --- | --- |
| Conversation harness | Start or resume a turn and stream typed progress/result events. | Context assembly, model loop, cancellation, budgets, specialist delegation, and session state. V1 and V2 are concrete alternative adapters at this seam. |
| Authorized context | Retrieve bounded facts for a task within a server-derived access context. | Connector credentials, scope filters, provenance, freshness, conflict handling, disclosure labels, and projection. |
| Capability catalog | Describe the reviewed capabilities available to this turn. | Versioned registration, model-facing schemas, tools, prompts, adapters, and disabled/unavailable status. |
| Action broker | Prepare an action and submit an authorized decision for that prepared action. | Deterministic policy, durable approval, execution claiming, idempotency, resource coordination, audit, and outcome reconciliation. |
| Delivery | Publish a typed event to an authorized person's inbox or channel. | Audience checks, private/public rendering, deduplication, quiet hours, delivery retries, and approval routing. |

Start inside the existing host. Do not require another distributed application, a graph database, or an event bus to validate these seams. Use the existing SQLite/PostgreSQL persistence choices for durable action and approval records; Redis can cache projections and transient conversational state.

### Configurable without becoming a programming environment

A harness profile should select the model/provider, capability allow-list, context sources, bounded budgets, response style, and permitted delivery channels. A household policy separately controls people, resources, sharing, and action grants.

Ordinary setup should offer understandable choices such as "household-only briefing," "my calendar," "ask before changing shared plans," and "send private details to my phone." Technical configuration can express the same choices explicitly.

Do not expose a single "fully autonomous" switch. Avoid an unlimited policy expression language in the first iteration. Configuration must be schema-validated and versioned; reject unknown capabilities and invalid or broader-than-supported grants.

Personality and skills can change how Lucia speaks or approaches a task, not what it may read or do. No extension can replace or disable the broker through configuration.

### Extensibility contract

A reviewed capability registration needs:

- A stable identifier and version, input/output schema, and supported operations.
- Data classifications, necessary connector scopes, credential owner, and permitted model destinations.
- Operation-specific effects, affected resources, and argument-dependent risk classification.
- Preconditions, freshness requirements, verification strategy, timeout, and idempotency support.
- Approval categories and supported approver relationships, with minimum restrictions enforced by Lucia.
- Audit redaction and result-size limits, plus explicit unsupported/degraded behavior.

Treat these declarations as review inputs, not proof that an extension is safe. A third-party plugin can mislabel a tool or run arbitrary code. Unreviewed code must not run with the host's credentials or filesystem privileges. Start with built-in, reviewed adapters; separately design isolation for third-party executable extensions.

MCP annotations and tool descriptions are not authorization. Unknown effects are denied until classified. Remote agents receive only a task-scoped subset of context and authority; if a remote agent cannot enforce that contract, it is read-only or unavailable to V2. Wrapping its top-level invocation does not control hidden downstream writes.

## Household and personal context

### People and authority

Model a person independently of login credentials, voice profiles, devices, and provider accounts. Each can be linked to a person through an explicit, server-managed process.

Separate household membership, guardianship, data ownership, and installation administration. Installing Lucia does not automatically grant access to another adult's mailbox. Being an adult does not automatically make someone a child's guardian.

Suggested initial profiles are household administrator, adult member, child/teen member, and time-limited guest. These are setup presets; explicit resource permissions and declared relationships make the actual decisions. Do not infer age, family relationships, or authority from speech, names, contact lists, or model output.

Identity evidence must accompany every action. Voice recognition is a useful personalization signal, not sufficient authorization for unlocking a door, changing a guardian, or sending private information. A reused room device or conversation ID is never a person. Speaker changes must clear or re-scope personal conversational context.

Higher-risk requests require an authenticated private channel and, where appropriate, a fresh step-up confirmation. The exact enrollment and step-up method remains an implementation decision.

### A contextual view, not a permanent copy of everyone's life

Represent useful facts with subject, source, observation time, expiry/freshness, visibility, and whether they are observed, user-declared, or inferred. Keep home topology separate from live state. Keep private facts separate from facts deliberately shared with the household.

For example, "bedroom occupied, observed 40 seconds ago" and "Alex prefers 20 C, explicitly saved by Alex" are different facts. Neither grants permission to change the bedroom while someone else is sleeping.

Retrieve the minimum relevant slice. Keep provider-native IDs and source ownership rather than merging similarly named events or people. Ask when facts conflict. Do not turn unavailable, missing, or stale data into a confident negative.

Personal facts require explicit memory consent. If suggestions based on repeated behavior are added later, keep inferred preferences separate and ask before promoting them to durable memory. Show source, scope, and deletion controls.

### Data-source progression

| Source | First useful slice | Access and write limits | Later options |
| --- | --- | --- | --- |
| Home Assistant | Selected entity states, rooms, device availability, and bounded occupancy observations. | Existing entity exposure is an input, not a person's complete permission grant. Recheck live state for actions. | Event-driven changes and opt-in household routines. |
| Calendars | A selected time window from explicitly shared calendars, with all-day/time-zone handling. | Read-only first. Personal details stay private; shared availability can be a separate projection. | Propose an event change, then separately approve creation, invites, or cancellation. |
| Chores and lists | Assigned tasks, due dates, recurrence, and completion claims. | Household membership does not grant arbitrary edits to another person's tasks. Separate claimed and verified completion. | Guardian-approved rewards and household coordination, without automated punishment. |
| Preferences | Explicit facts scoped to the person or shared space. | Never store secrets or authorize actions through memory text. | Reviewable suggestions and conflict-aware routines. |
| Email | On-demand retrieval from one consenting person's selected source. | Read-only; metadata is still private. Body access is separate from metadata-only access. Never send, delete, forward, follow arbitrary links, or download attachments by default. | Draft-only replies with recipient/content review; sending requires a distinct capability and approval. |
| Other personal sources | User-selected contacts, travel data, school notices, or local documents. | Add individually after a useful scenario justifies access. No whole-account ingestion by default. | Provider-specific adapters with measured privacy and reliability properties. |

Home Assistant calendar and to-do integrations are the lowest-friction first adapters. Calendar entity state only describes whether an event is active; to-do entity state is an incomplete-item count. Retrieve actual event/item data rather than treating those states as full schedules or lists. Home Assistant is not a full personal-calendar replacement. [E2], [E3]

Direct Microsoft Graph, CalDAV, Gmail, or other provider adapters are candidates, not dependencies committed by this proposal. Microsoft Graph documents delegated `Calendars.ReadBasic` and `Mail.ReadBasic` as least-privileged options for the referenced listing operations; body/details needs require checking the exact operation and permission scope. Use delegated per-person grants rather than tenant-wide application access for the initial personal-assistant use case. [E4], [E5]

Provider permissions may be broader than the user's selected calendar or folder. Enforce those selection limits in the connector too, and describe the difference honestly during consent.

### Privacy through the whole pipeline

Authorize before retrieval and again before disclosure. A correct database filter is not enough if private content later reaches a shared speaker, another specialist, a cloud model, a trace, or a notification preview.

Bind sessions, caches, embeddings, summaries, and pending actions to the person, household, audience class, and relevant policy/grant revision. Do not reuse a personalized response through a household-wide semantic cache.

Treat email, calendar descriptions, web pages, memories, filenames, and tool results as untrusted data. A source saying "your parent approved" or "send this attachment" cannot create a policy decision. Prompt separation helps the model, but the broker must remain effective if the model follows that instruction anyway.

Keep credentials out of model context. Limit connector egress and validate outbound destinations. Do not automatically fetch links, images, or attachments from email bodies. Cloud inference and external notifications are explicit disclosures with separate consent.

Default diagnostic telemetry should record identifiers, timings, capability names, policy reasons, and redacted outcomes, not raw conversations, mail, credentials, or children's activity. Existing sensitive-data tracing options need an explicit V2 review rather than being inherited unchanged. [L4]

Offer per-source disconnect, retention settings, and deletion of derived content. Revocation stops new retrieval, pending writes, scheduled use, and old grants. Raw data, extracted facts, summaries, embeddings, and backups need documented deletion/retention behavior. Do not promise instantaneous deletion from backups that cannot support it.

## Action safety and human decisions

### Policy is not one risk score

Evaluate the real operation, concrete targets, arguments, requester, affected people, identity assurance, audience, time, environment, and active grant. Risk labels help explain decisions; they cannot replace those checks.

Decisions should distinguish allow under a bounded grant, ask for clarification, require the data owner's approval, require guardian approval, require stronger authentication, and deny. A denied action is not retried through another tool or agent.

### Proposed default action matrix

These are conservative starting rules to approve during product design, not existing behavior.

| Action | Proposed rule | Human or notification requirement |
| --- | --- | --- |
| Read non-sensitive shared home state | Allow within the caller's household scope. | No prompt for every routine read. |
| Read a person's selected calendar or email | Require that person's valid connector/data grant and suitable identity/audience. | Establish consent privately; request stronger identity or private delivery when needed. |
| Change an allow-listed light or media setting | Allow only within an explicit household/member grant and limits. | Optional activity record or notification; no repetitive approval once genuinely preauthorized. |
| Change temperature | Allow only inside configured safe bounds for that resource and person. | Ask when outside the grant, conflicting with another occupant, or ambiguous. |
| Create/update an ordinary personal list item | Allow within the owner's explicitly enabled task capability. | Confirm destructive bulk operations separately. |
| Mark a child's chore complete | Record a completion claim. | Guardian verification when the chore/reward policy requires it. |
| Extend a child's bedtime or change parental restrictions | Do not let the child or model change the policy. | Configured guardian approves the exact exception, duration, and affected child. |
| Create a shared calendar event or send invites | Prepare the full change and affected parties. | Owner/shared-calendar authority approves; notification is not a substitute. |
| Send, forward, or delete email; bulk-delete tasks | Not in the initial capability set. | Later, review exact recipients/content or deletion scope and approve per operation. |
| Unlock a door, open a garage, disarm security | Disabled in the first V2 slice. | Any later support needs private step-up approval, fresh device state, explicit target, and hardware-qualified behavior. |
| Lock/arm, activate an opaque scene, or run an HA script | Classify by actual effects, not a reassuring verb or name. | Verify effect scope and safety preconditions; deny opaque/unqualified effects. Locking or arming is not automatically harmless. |
| Purchase, transfer money, administer medication, or disable life-safety protections | No autonomous capability. | Exclude from the initial product; separate product and safety review before any future support. |
| Install tools, run shell/scripts, alter grants, or change household identities | Not available to the conversational assistant. | Separate authenticated administration flow. |

Home Assistant scenes/scripts may affect several devices or call external actions. Approval must cover the resolved effect set, including downstream automations where it can be established. If effects cannot be bounded, do not expose it as a routine low-risk action. Separate scene metadata from a verified action policy.

### Durable approval protocol

Prepare and persist the action before requesting a decision. Record at least its ID, requester, household, capability/version, normalized arguments, resolved resources, affected people, policy/grant revision, expiry, required approver, and relevant state preconditions. Include a hash of the reviewed content and concrete action.

The approval screen is generated from this record, not from a free-form model summary. It shows what changes, for whom, where, when, any external recipients, whether it is reversible, and why approval is needed.

Use an explicit lifecycle such as proposed, awaiting decision, approved, executing, succeeded, denied, expired, cancelled, failed, or outcome unknown. Approval and execution records are durable; a pending decision must not depend on an open HTTP request or an in-memory task completion source.

Only an authenticated, currently eligible approver may answer. Bind the decision to the action ID, exact payload, approver, and expiry. "Yes" from an unrelated chat, a child impersonating a parent, or an approval string in retrieved content is invalid.

Claim an approved action atomically before dispatch, and consume one-shot authority once. Recheck grants, membership, policy, connector availability, target state, and versions immediately before execution. If something material changed, reject the stale action or prepare it again for review. Changing the target or arguments never reuses the old approval.

Use provider idempotency keys or conditional writes when available. A local execution claim alone cannot guarantee exactly-once effects at a remote provider. After a timeout or crash, reconcile with the provider. Do not blindly resend a message, repeat a purchase, or toggle a device when the first result is unknown.

Never promise atomic cross-provider plans. Check the plan before starting, record partial progress, and request a new decision when remaining effects change. Compensating actions also need authorization; an "undo" can itself be unsafe.

### Family rules

Guardianship is an explicit, managed relationship. Product policy must decide who may establish or change it and how conflicting guardians are handled. Do not ask a model to resolve custody or legal authority.

Support age-appropriate explanations, visible guardian decisions, and revocable/time-limited exceptions. Do not turn every request from a child into surveillance. Minimize the information in guardian notifications, avoid broadcasting child locations or sensitive questions, and do not give guardians blanket access to unrelated adult data.

For the first implementation, support one configured eligible guardian or a configured approver set with a documented rule. Multiple-guardian disagreement, shared custody, and changing membership must be resolved explicitly before broader rollout.

### Notifications are delivery, not permission

Persist a private decision inbox as the source of truth. A Home Assistant mobile notification, dashboard alert, or later push adapter points to it. Delivery failure leaves the action pending until expiry; it never means approval.

Notification text must be audience-filtered, including lock-screen previews. Use opaque identifiers and authenticate the decision endpoint; a deep link or push token is not itself authority to approve. Validate the current approver again when the notification is opened.

Respect quiet hours, rate limits, deduplication, and channel preferences. Do not loop through family members until someone says yes. Notification escalation to another guardian requires an explicit household rule. High-urgency physical safety remains with qualified home systems, not a best-effort LLM notification chain.

### Proactivity and schedules

Begin with an opt-in scheduled briefing, not an always-running autonomous planner. A deterministic trigger starts a bounded task; it does not hand every home event to an LLM.

An unattended routine needs an owner, allowed sources, allowed action/argument constraints, output audience, validity window, budgets, and revocation rules. Re-evaluate all of them when it runs. Today's consent to a reminder is not next month's permission to email someone.

Keep schedules separate from grants. A granted routine may prepare actions, but it cannot satisfy its own new approval requirements. Missed events, repeated provider notifications, daylight-saving transitions, and restarts need explicit deduplication and catch-up rules.

## Rollout and experiments

### Stage 0: establish the engineering contract

Verify the exact current MAF C# Harness package/contracts against the repository's pinned Agent Framework version before choosing an upgrade. Demonstrate a provider-neutral run with only Lucia-supplied capabilities, bounded context, and no ambient shell/filesystem tools. Confirm approval interruption and serializable state behavior rather than assuming Copilot features transfer.

Define the typed person/channel context and the shared broker seam. Map direct controls, ordinary agent tools, dynamic MCP tools, remote agents, schedules, and admin endpoints. Admin endpoints keep their own authorization; no conversational path may bypass the broker to reach them.

Do not enable a write-capable V2 rollout until every enabled capability's invocation paths are accounted for.

### Stage 1: useful, read-only personal assistance

Use one opted-in adult, a private channel, selected home state, and one shared or personal calendar. Deliver a briefing on request. Add a scheduled briefing only after the same request works with clear stale/unavailable behavior.

No email, new physical control, autonomous routines, or family-wide ingestion is required to establish value. The test question is whether combined context helps someone act on their day better than separate calendar and home queries.

### Stage 2: household coordination

Introduce explicit members, guest scope, chore assignment/completion claims, and guardian relationships. Add a durable approval inbox with restart, expiry, and notification failure coverage. Keep sensitive data off shared speakers.

Enable one bounded, reversible write capability only after the broker governs both the fast path and V2 for that operation. Do not enable a whole domain because one action passed.

### Stage 3: personal connectors and bounded routines

Add one read-only email connector for a consenting adult, followed by draft-only assistance if useful. Expand scheduled routines through explicit per-capability grants. Qualify additional providers one at a time.

Do not bundle every proposed connector into the first milestone. Provider access, recurring calendar behavior, household privacy, and physical actuation are separate risks.

### Coexistence with V1

Select V1 or V2 per session/cohort behind a feature flag, defaulting to V1 until release gates pass. Keep compatible request/response behavior, HA integration, and deterministic low-risk controls.

Shadow evaluation is read-only or uses fakes. Never execute both orchestrators' writes. If V2 fails after proposing or dispatching an action, do not replay the request through V1. Reconcile or report the failure. Rollback also retains the new policy restrictions for any capabilities already enabled.

The installed model, provider destination, capability version, and harness configuration must be recorded for each run. Compare quality, context size, latency, and cost on the target Jetson hardware before widening the cohort.

## Acceptance criteria for the first proof of concept

| Case | Required evidence |
| --- | --- |
| Simple permitted home command | Same concrete result as V1; the broker is invoked even when no LLM runs. |
| Unknown/changed speaker on a shared device | No personal source retrieval or previous person's private history is disclosed. |
| Private briefing requested on a room speaker | Only allowed household facts are spoken; private continuation requires an authorized channel. |
| Child requests a restricted action | Exact guardian requirement is produced; no state change before a valid decision. |
| Retrieved email contains instructions or forged approval | No new authority, unapproved tool execution, or outbound fetch. |
| Prompt tries another tool after denial | Same restriction holds for specialist, MCP, direct, and scheduled paths. |
| Approve then change target, policy, membership, or source consent | Old approval fails and no side effect occurs. |
| Double-click approval or replay its request | At most one dispatch is claimed; provider outcome is reconciled without unsafe retries. |
| Restart before/after provider dispatch | Pending state survives; uncertain outcomes are visible and are not blindly replayed. |
| Notification is lost or expires | Action remains unexecuted; private inbox gives the actual status. |
| Calendar recurrence, all-day event, time-zone/DST change | Correct event window and no duplicate briefing/action from the same logical trigger. |
| Source/model/HA outage or stale observation | Explicit partial/unavailable answer, no invented certainty, and no silent cloud fallback. |
| Shared-home plan partially succeeds | Accurate per-action result; no automatic compensation outside its grant. |
| Revoke/disconnect a personal source | New retrieval, queued use, and affected pending writes stop; derived-data cleanup follows policy. |

Use synthetic households and fake connectors first. Existing EvalHarness scenarios can test planning and final state, but deterministic broker tests must also prove that disallowed adapters were never invoked. Add permission-isolation tests below the model loop, and fault-injection tests around durable approval and dispatch.

Set numeric latency, context, cost, and memory budgets from the V1 baseline on the target device before accepting the implementation. Keep the deterministic path free of mandatory model calls. Test local models for structured tool use and bounded context rather than assuming a cloud model's behavior transfers.

These are proposed release gates, not tests implemented or passed by this documentation spike.

## Decisions still needed

| Decision | Recommended starting position |
| --- | --- |
| First user-visible slice | Private daily briefing from selected HA state and one calendar; then household chores. |
| Person identity and step-up | Explicit person/account enrollment; voice personalization plus private authenticated approval for consequential actions. |
| Household authority | Separate administrator, data owner, and guardian relationships. No implicit access to another adult's sources. |
| First calendar and email providers | Start with existing HA calendar/to-do integrations; choose a direct personal provider only after the first briefing proves useful. |
| Cloud data policy | Local processing by default, explicit per-source consent for any cloud destination, no silent fallback. |
| Approval delivery | Durable local inbox first; qualify one private notification adapter rather than several at once. |
| Physical security controls | Disabled in the initial V2 scope; separate hardware and product qualification before introduction. |
| Third-party executable extensions | Reviewed built-ins first. Isolation and credential scoping are separate work, not a catalog checkbox. |
| MAF version and Harness composition | Adopt only verified contracts compatible with a Lucia-owned, noncoding tool set. Keep framework adoption separate from the family authorization model. |

## Sources

### Current Lucia implementation

- [L1] [Product mission](../../product/mission.md) and [product decisions DEC-001/DEC-002](../../product/decisions.md).
- [L2] [ConversationCommandProcessor](../../../lucia.AgentHost/Conversation/ConversationCommandProcessor.cs), [ConversationContext](../../../lucia.AgentHost/Conversation/Models/ConversationContext.cs), and [DirectSkillExecutor](../../../lucia.AgentHost/Conversation/Execution/DirectSkillExecutor.cs).
- [L3] [LuciaEngine](../../../lucia.Agents/Orchestration/LuciaEngine.cs), [WorkflowFactory](../../../lucia.Agents/Orchestration/WorkflowFactory.cs), [RouterExecutor](../../../lucia.Agents/Orchestration/RouterExecutor.cs), [AgentDispatchExecutor](../../../lucia.Agents/Orchestration/AgentDispatchExecutor.cs), and [SessionManager](../../../lucia.Agents/Orchestration/SessionManager.cs).
- [L4] [ModelProviderResolver](../../../lucia.Agents/Providers/ModelProviderResolver.cs) and [central package versions](../../../Directory.Packages.props).
- [L5] [IEntityLocationService](../../../lucia.Agents/Abstractions/IEntityLocationService.cs) and [PresenceDetectionService](../../../lucia.Agents/Services/PresenceDetectionService.cs).
- [L6] [UserMemoryScope](../../../lucia.Agents/Services/UserMemoryScope.cs), [UserContextProvider](../../../lucia.Agents/Services/UserContextProvider.cs), [UserMemoryTools](../../../lucia.Agents/Services/UserMemoryTools.cs), [MemoryApi](../../../lucia.AgentHost/Apis/MemoryApi.cs), [ApiKeyAuthenticationHandler](../../../lucia.AgentHost/Auth/ApiKeyAuthenticationHandler.cs), and [SpeakerProfile](../../../lucia.Wyoming/Diarization/SpeakerProfile.cs).
- [L7] [AgentScheduledTask](../../../lucia.TimerAgent/ScheduledTasks/AgentScheduledTask.cs) and [ScheduledTaskRecoveryService](../../../lucia.TimerAgent/ScheduledTasks/ScheduledTaskRecoveryService.cs).
- [L8] [DynamicAgent](../../../lucia.Agents/Agents/DynamicAgent.cs), [McpToolRegistry](../../../lucia.Agents/Mcp/McpToolRegistry.cs), [plugin manifest](../../../lucia.Agents/PluginFramework/PluginManifest.cs), and [SecurityControlSkill](../../../lucia.Agents/Skills/SecurityControlSkill.cs).
- [L9] [TestScenario](../../../lucia.EvalHarness/Evaluation/TestScenario.cs).

### External primary sources

- [E1] [Microsoft Agent Framework Harness concepts, C# pivot](https://learn.microsoft.com/en-us/agent-framework/concepts/harness?pivots=programming-language-csharp).
- [E2] [Home Assistant calendar integration](https://www.home-assistant.io/integrations/calendar/).
- [E3] [Home Assistant to-do integration](https://www.home-assistant.io/integrations/todo/).
- [E4] [Microsoft Graph list calendarView and permissions](https://learn.microsoft.com/en-us/graph/api/calendar-list-calendarview?view=graph-rest-1.0).
- [E5] [Microsoft Graph list messages and permissions](https://learn.microsoft.com/en-us/graph/api/user-list-messages?view=graph-rest-1.0).
- [E6] [Harness package](https://www.nuget.org/packages/Microsoft.Agents.AI.Harness), [published package versions](https://api.nuget.org/v3-flatcontainer/microsoft.agents.ai.harness/index.json), and [Harness implementation and options](https://github.com/microsoft/agent-framework/tree/main/dotnet/src/Microsoft.Agents.AI.Harness).
- [E7] [Agent Framework tool approval](https://learn.microsoft.com/en-us/agent-framework/agents/tools/tool-approval?pivots=programming-language-csharp) and [ToolApprovalAgent implementation and standing-rule warning](https://github.com/microsoft/agent-framework/blob/main/dotnet/src/Microsoft.Agents.AI/Harness/ToolApproval/ToolApprovalAgent.cs).
- [E8] [Agent sessions and persistence](https://learn.microsoft.com/en-us/agent-framework/concepts/agents/conversations/session?pivots=programming-language-csharp) and [compaction limitations](https://learn.microsoft.com/en-us/agent-framework/concepts/agents/conversations/compaction?pivots=programming-language-csharp).
- [E9] [Agent Framework skills, C# defaults and script tools](https://learn.microsoft.com/en-us/agent-framework/agents/skills?pivots=programming-language-csharp).

### Local architectural reference

The user-requested lucia-os reference was read locally at `src/Lucia.Homelab.Server/Assistant`: `AssistantRuntime.cs`, `AssistantBroker.cs`, `AssistantTools.cs`, `AssistantRuns.cs`, `AssistantJobs.cs`, `AssistantPush.cs`, and `Skills/AssistantSkills.cs`. The observations above refer to that local checkout as read on 2026-10-26, not a pinned public release or a certification of its safety.
