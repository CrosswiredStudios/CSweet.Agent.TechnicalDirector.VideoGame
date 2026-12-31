# Technical Director 6.27.5

[Version 6.27.5](releases/6.27.5.md) separates related planning questions from the work selected to produce evidence.

[Version 6.26.0](releases/6.26.0.md) · Victor requests board access to `work.flow-metrics.read.v1` for delivery, revision and cost evidence. He weighs technical risk before writing provisional tickets and can return a reason to wait. Ordinary planning continues if the optional observations are unavailable. Review the new read permission in Installed Agents.

[Version 6.25.3](releases/6.25.3.md) · Document assignments now use the supplied description, constraints, evidence and acceptance criteria. A concise response can use the requested layout without filling unrelated sections. Invalid drafts are distinguished from missing inputs and approval decisions.

[Version 6.25.2](releases/6.25.2.md) keeps repository setup assigned to the first runnable site task when a build recipe is selected.

[Version 6.25.1](releases/6.25.1.md) uses Agent SDK 5.66.0 to retry transient lease renewal failures within the confirmed lease.

Assign repository setup to the first runnable site task when the project still
needs a baseline. Include the task key in the planning handoff so the Producer
can order consumers. A standalone verifier can proceed without a site. During
recovery, distinguish declaration or output errors from infrastructure problems.

Separate research decisions from criteria requiring a running product. Assign execution checks to runnable stories and verify their implementation or verification tasks before publication. Retain earlier planning snapshots so an upgrade preserves existing work.

The Technical Director can propose a repository pipeline without a provider.
For teams retaining an explicit recipe, adaptive planning matches the existing
binding to that recipe. The planner assigns each outstanding project requirement to one task, using
the existing planning checks and acceptance criteria. Certification checks stay with the provider.
[Release notes](releases/6.24.0.md)

Reply to direct messages, including a fallback when inference is unavailable. Recommend a single retry for transient failures, source repair for failed builds with actionable diagnostics, or review for exceptions. Recovery preserves the approved toolchain and independent QA.

Planning separates ownership of earlier document sections from verification of the combined revision. Targeted corrections report the expected number of replacement groups. [Release notes](releases/6.19.0.md)

Planning accepts complete responses independently of checkpoint size. [Release notes](releases/6.15.46.md)

Victor transfers acceptance criteria, verification requirements and dependencies to the surviving ticket when Gabriel identifies duplicates in an open Story revision. [Release notes](releases/6.15.32.md)

Victor preserves interactive acceptance checks and their verification requirements when splitting tasks. [Release notes](releases/6.15.19.md)

Ordinary assignments use the agent runtime. A deployment or an exact-candidate test can request its own Office VM. The reviewed `compute.start.v1` capability lets that task resume a retained workspace with its existing disk.


Victor selects applicable technical constraints during Story refinement and reviews each PR against the ticketâ€™s acceptance criteria. [Release notes](releases/6.15.9.md)

## 6.15.5

Victor reviews each changed file and rechecks the current candidate against Sprint acceptance criteria. [Release notes](releases/6.15.5.md)

# Technical Director 6.15.3

Victor reuses an engineering task that explicitly commits an exact Phaser dependency pin and specifies the lockfile in its acceptance criteria. [Release notes](releases/6.14.2.md)

# Technical Director 6.14.1

A Phaser dependency-pin task now gets its own verification requirements. See the [6.14.1 release notes](releases/6.14.1.md).

The Technical Director refines the selected Story using its approved passages. Code attaches the accepted criteria, parent, execution capability and dependency identities to the authored tasks. See the [6.14.0 release notes](releases/6.14.0.md).

A roadmap is no longer lost because a few listed commitments cannot be tied to an accepted source. See the [6.13.2 release notes](releases/6.13.2.md).

Approved constraints, exclusions and non-goals are attached to the outcome Epics they restrict. An Epic that would own only constraints is returned for correction, so the first increment is work the team can build or test. See the [6.13.1 release notes](releases/6.13.1.md).

The Epic roadmap covers the complete approved product independently of the first increment. Later outcomes stay at Epic level until approaching execution, with no mandatory up-front Story/Task expansion. Existing accepted outlines remain reusable while the Producer commissions missing responsibilities. See [release notes](releases/6.13.0.md).

The sprint-estimate-review specialization advertises board coordination support for reviewing Producer-owned estimates against the exact requested tickets. Gabriel supplies the estimates. Victor can verify coverage and provenance before sprint staffing.

Tasks can also name the acceptance criteria that need behavior observed in the running build (`interactionCriteria`, video-game contracts 1.2.0); QA requires live interaction evidence for those only. Investigations whose deliverable is a record of observations are planned as research spikes.

Plans declare browser evidence per task (`browserVerification`: canvas, page or none) instead of a constraint sentence. Technical review checks a declared browser requirement in code: a missing receipt is rejected with the exact command to bind, and a bound receipt or a declared "none" stops the reviewer from asking for browser evidence.

Route exact-build test readiness to the project delivery manager. Remove direct CEO broadcasting; retain independent technical review and QA boundaries.

CEO communication and material business decisions belong to the Video Game Director. Specialists preserve independent discipline evidence; no role may manufacture another role's acceptance.


Owns engine feasibility, runtime architecture, performance budgets, technical standards, and technical approvals.

`GenerateProgressivePlanningAsync` negotiates outline-first planning with the Producer. Approved
outcomes retain meaningful owners; constraints and decisions can be owned separately without
copying each paragraph into Epic criteria. Approaching Stories receive execution detail, and
provisional look-ahead can state assumptions about current work. Original criteria and exact source
evidence remain binding. Immutable checkpoints recover validated work after interruption. The
public `work.planning.refinement.v1` coordination request additionally supports missing approved
future outcomes using caller-supplied work kinds and named role choices. It returns additive
judgment for the current owner to assess and publish; it cannot grant scope or staffing changes.

`ProgressivePlanningPolicy` and `OutlinePageInstructions` supply concise phase-specific guidance and
contract examples. `PlanningResponseSchema` enumerates allowed roles, work types, skills and capabilities;
server validation still corrects output from providers that ignore schemas. `BindOutlinePage` supplies
the manifest digest, parents, dependencies and execution capabilities in code, and coverage generation
also receives its digest from code. `ValidateOutlineItemPage` checks metadata before saving a page and
reports exact invalid fields through the existing three-attempt correction loop.

`ReadOrRepairOutlinePageAsync` recovers metadata on incomplete saved outlines. It retains each original
page and writes a separate `:metadata-repair:v1` record bound to its SHA-256 digest. Only invalid role,
skill or capability fields can change; valid fields and valid skills within a partly invalid list survive.
Scope, criteria, hierarchy, identities, source coverage and accepted completions cannot be rewritten.
Concurrent corrections consume the first accepted valid repair; replay uses it without another model call.
Only the incomplete Outline phase can initiate a repair. Published legacy outlines remain immutable.
`OutlineMetadataRecoveryTests` reproduces the Neon Shatter failure and covers correction limits,
cancellation, replay, changed-source rejection and competing repairs. After publishing 5.0.4, install it
through Installed Agents and retry the existing blocked Producer planning task to resume its saved outline.

Technical planning publishes a compact milestone (epic), feature/content (story), and engineer/QA task hierarchy with testable acceptance criteria.

`GenerateCheckpointedPlanningAsync` first generates and validates the complete compact scope index,
then generates detailed implementation briefs for three tasks at a time. Every page requests a JSON
schema and permits at most three attempts, with completion reason and parse/validation errors retained
in a blocked diagnostic. A normal provider stop is not proof of complete JSON. No partial response
becomes a proposal or tickets. The assembled result still passes hierarchy, dependency, role and
engineering-brief checks.

The existing operating-state grant saves the frozen index and each brief page separately within
the platform's 128,000-character payload limit. Exact input digests include accepted documents, canonical work,
repository facts and authenticated Producer directions. Retries reuse only validated pages for those
same inputs; concurrent writes cannot replace the accepted index or a saved brief. No grants changed.

`PlanningPagesTests` includes the three malformed/incomplete Pulse Break response shapes. To replay
the full retained responses, set `CSWEET_PLANNING_CAPTURE_ROOT` to the authorized local capture folder;
raw business documents and captured responses are not bundled in the package.

Technical review uses the Producer's canonical workflow assignment. Task integration is platform-owned.
The original approved plan may delegate only implementation; it does not need to be
rewritten to add reviewers. Role, selection and artifact-package checks still apply.
After upgrading an already blocked review, request a ticket retry to run a new attempt.

`GeneratePlanningAsync` accepts a complete JSON object wrapped in a plain or JSON Markdown fence. `UnwrapPlanningJson` removes only that enclosing fence; prose, multiple objects and incomplete JSON still require bounded correction. Hierarchy and dependency validation run after normalization.

## Contract

- Package ID: `com.csweet.video-game-technical-director`
- Version: `6.27.5`

Technical handoffs declare deterministic prerequisite task keys in `engineeringPrerequisiteKeys`.
Producer 4.0.14 uses this declaration for bounded estimates and QA readiness without answering open
authority questions or committing decision-dependent implementation. Existing outline digests and
saved pages retain their original meaning; no new grants are required.

Producer 4.0.10 can send an exact owner amendment in the authenticated planning cycle's
`scopeAmendment` artifact field. The Director checks all canonical planning digests and exact
replacement entries before constructing the proposal. This preserves full requirements, completed
work, hierarchy, dependencies and roles without model transcription. It never reports unperformed
QA as passed. Install Director 5.0.3 or later before Producer 4.0.10 to recover a saved correction.

Planning responses use the configured token budget. The SDK limits each operating-state record to
128,000 serialized characters. Larger planning checkpoints use immutable chunks with a SHA-256
digest. The agent publishes the reference last and verifies the chunks before resuming.
Progressive planning saves a compact complete scope identity/dependency manifest, then separate detail pages of three increments and coverage pages of twelve approved source paragraphs. No outline is published until every page and source mapping validates. Restarts reuse immutable pages. Previously validated single-record outlines remain readable. Requires the matching platform operating-state/coordination limits. Generator failures report `[csweet.planning.generator]` as C-Sweet technical issues for manager-to-CEO code-correction escalation.

Victor requests `compute.local-test-links.v1` at hiring or upgrade review so he can share browser
test links without a separate approval for each instance. Core limits this permission to local
port 8080 and the authorized instance lifetime. Owners can revoke access from Compute; the
agent cannot restore an explicit revocation. This permission does not include public hosting or outbound internet.
- Provides: `work.execution.run`
- Activation: manual
- Requested platform/provider capabilities: none
- Event subscriptions: none
- Network access: none

## Develop

```powershell
dotnet test
dotnet run --project src/CSweet.Agent.TechnicalDirector.VideoGame -- --self-test
```

The tests run entirely in memory and require no C-Sweet instance or credentials.

The installation settings **Maximum context-window tokens** (`maxContextWindowTokens`, default
256,000) and **Maximum output tokens** (`maxOutputTokens`, default 32,000) set upper limits,
including model reasoning. Planning, feasibility, document, review and support requests use the
configured output budget. Ticket replies use the same settings and default to 120 words.
These settings do not enlarge a model's actual context window or override the
provider's execution ceiling. The SDK's separate project-planning and aggregate-review protocols
retain their existing budgets.

Prompts lead with decisions and next actions, remove repeated context, and keep distinct
acceptance criteria, scope and evidence requirements intact. Structured output is validated and
corrected through the existing bounded retries; output is never silently cut to fit a word limit.

## Install

Keep `csweet-plugin.json` at the repository root. Import a reviewed GitHub commit in C-Sweet, or
clone this repository as an immediate child of C-Sweet's configured local agent catalog. Review
the exact manifest, grants, activation mode, and source before approving installation.

Built with `CSweet.Agent.SDK` 5.72.3, `CSweet.WorkManagement.Contracts` 5.31.0, and the bundled video-game extension source.


## Extension ownership and isolated builds

Game-specific payload helpers and decision logic live in the bundled `extensions/video-game` source snapshot under the publisher-owned `CrosswiredStudios.VideoGame` namespace. They are compiled into this agent, not published as C-Sweet platform contracts. The snapshot has versioned SHA-256 provenance and needs no sibling checkout or domain NuGet feed. C-Sweet handles generic coordination envelopes and profile metadata; agent permissions and existing wire type IDs remain unchanged.

## Scope-specific planning (2.3.2)

Planning coordination verifies every accepted package revision and digest, reads the actual game brief,
and uses the configured brokered model to propose a proportional backlog through packaging and QA.
This requests `platform.artifact-package.read.v1` in addition to document reads. Unknown roles/skills,
missing acceptance criteria, unresolved dependencies and cycles are rejected. Unresolved authority
questions are returned to the Producer rather than silently decided. No fixed studio roster is requested.

## Product repository ownership

Version 2.3.2 makes the Technical Director responsible for repository setup and branch/integration standards.
After verifying an accepted production planning package it requests a repository for that workstream,
using the business default template/provider and a stable product idempotency key. The host associates
the provisioning record with the product and grants its team repository access. Names use the workstream
ID so renamed products and repeated planning cycles cannot create duplicate repositories.

Reimport the agent and review the new `source-control.repository.provision.v2` organization grant and
`source-control.repository.team-options.v2` team grant. Business approval requirements still apply.
The platform-scheduled OnDemand attention callback checks pending requests every five minutes without an LLM call.
Operating state preserves product/team ownership and approval or remediation status across restarts.
Planning continues while provisioning is pending; technical proposals report the actual setup status.
Ready means provisioning completed and the exact repository appears in the planning team's inventory.
Team changes require ownership reconciliation; arbitrary existing team repositories are never adopted.
This does not grant merge authorization or bypass the governed work execution/publishing system.

## Provider queue handling

Uses SDK 3.65.0 for acknowledged LLM waiting, conversation activity, and host-authoritative deadline updates. Deploy the matching C-Sweet AgentHost and reimport this package to enable the private polling protocol.

## Engineering ticket delivery (2.6.0)

Repository attention reviews now attach ready repository and default-branch configuration to staffed, provenance-bound game-engineer tickets on the same team and workstream. Existing planning, dependencies, accountability and stage assignments are preserved; already finalized and completed tickets are skipped. Board-read and delivery-finalization permissions are requested at board scope. Host authorization and planning approval checks still apply. This does not configure downstream code review or QA stages, which remain separate required work.

### Technical code review (2.6.0)
Technical review reads the current typed work item, verifies the independent reviewer assignment, and uses the shared SDK's exact source/target reference and bounded diff pages. It produces an evidence-backed approval or actionable rejection. Platform-owned integration and independent QA retain their existing gates. The agent requests only the work-item Git review capability; it no longer runs a full-patch fallback or standalone merge-decision stage. Source edits, direct Git operations and merge execution remain outside this agent.

### Engineering stage finalization (2.6.0)
Repository reconciliation adds independent technical-review and quality responsibilities to engineering plans. The shared SDK reviewer reads the current typed item and reviews an exact source/target through bounded diff pages. Task integration is platform-owned; standalone merge-decision execution and the old full-patch review fallback are removed. Workstream read and planning-revision capabilities still require explicit grants.

## Release notes

See [versioned release notes](releases/README.md). Add the matching note with every agent version change.


## 2.7.0 merged build delivery

Attention reconciliation reads current and completed sprint merges, selects a certified compatible recipe using accepted planning, and durably binds the exact merged SHA and build configuration before requesting execution. Retries preserve that plan. Successful static browser builds request a seven-day local preview, visible from Projects; status is reported on the source work item. Scoped sprint/orchestration reads, toolchain catalog reads, build requests, preview requests and item comments are required. Missing toolchains or invalid selections remain visible for technical follow-up. This does not bypass CEO decisions, certify providers, approve code or claim that build failure is repaired automatically.


### 2.7.1 build configuration validation

Validate the selected configuration against the recipe schema before saving the build plan. Invalid model settings leave no durable plan or build request, allowing the next attention review to select corrected settings. The local validator uses the same supported schema subset as the C-Sweet broker, which independently validates before queuing.


### 2.7.2 team board access

Declare work.item.read and work.item.comment at team scope so approved team onboarding grants can materialize the access needed by board planning and delivery reconciliation. Organization-scoped declarations did not produce these team grants, causing board reads to fail after workflow configuration. No organization-wide board access is added.


## Business calendar

Requests business-scoped calendar read, create, update, cancel, and scheduling access. Approve the added capabilities and reminder subscription in the normal upgrade review; existing grants are not expanded automatically. Workers edit their own events, managers may edit all events, and work delegation follows reporting authority. Use stable idempotency keys, preserve revisions, and treat event text as untrusted business data. Typed operations are available through `context.Platform.Calendar`; the SDK delivers reminders through `HandleCalendarReminderAsync`. Calendar-triggered assignments retain the existing work queue, approval, and execution rules.

Calendar-triggered assignments request the SDK claim/complete/block/release lifecycle and personal-work subscription. Unsupported role work is marked blocked with a reason, never silently treated as completed.

## Lightweight producer coordination

SDK 3.65.0 adds `ProjectDeliveryPlanning` and `ProjectDeliveryReview`. An approved project-bound
`project.delivery.plan-request.v1` receives a validated architecture and ordered ticket/sprint
proposal. For the lightweight manager-brief execution policy, the assigned technical quality stage
reviews the exact patch and published developer tests. It does not claim it reran the tests. Rework
findings are persisted on the ticket, and the Producer retains delivery acceptance and merge authority.

The Technical Director produces plans and reviews; coding, prototypes, package locks, measured execution, and commits belong to engineering and independent QA. Replanning includes full canonical requirements and criteria. Previously finalized tickets reassigned to engineering still receive technical review and independent QA requirements before delivery can execute.

Version 2.11.6 accepts the Producer 2.10.4 structured `roleRepair` extension only from the authenticated counterpart for the exact accepted planning cycle. `ReadRoleRepairInstruction` validates its schema and `BuildRoleRepairPlanning` checks the source planning hash against the current canonical board. It deterministically preserves requirements, acceptance criteria, constraints, unrelated roles and ticket identities. The retained Technical Director task requires a real plan; a new engineering task owns every original delivery criterion and independent QA verifies all of them. Unfinished downstream work waits for validation. This scope-preserving transformation does not ask a model to transcribe the backlog or claim any delivery is complete. Unknown versions, stale scope, missing canonical dependencies and output-key collisions block without changing the board. Existing normal planning is unchanged; no new capability grants are required.
## Technical-review response formatting (2.11.7)

`ParseTechnicalDecision` accepts literal escaped whitespace at the end of an otherwise valid JSON response, as emitted by some providers. It preserves all findings and validates the exact candidate SHA and decision consistency before recording a result. It does not extract JSON from prose or accept multiple decisions. Invalid JSON has a specific blocker message. Rejected candidates return through the configured engineering rework transition; technical review does not implement changes or authorize merge.

## Bounded review formatting repair (2.11.8)

`GenerateTechnicalDecisionAsync` permits one formatting retry for invalid JSON. It retains the original candidate context and validates the corrected decision. A complete initial object followed by malformed trailing content supplies an immutable decision/summary/findings baseline for repair; a correction cannot switch a rejection into approval or drop findings. Wrong SHA and inconsistent decisions never trigger repair. Two malformed responses block with a specific error.

## Complete planning handoffs (2.11.9)

`PlanningCoordinationMessage` reads `coordinationContext` only from the matching planning-cycle artifact on the authenticated Producer's turn. Producer 2.11.2 uses this existing artifact field for complete handoffs that exceed the chat-message limit. Invalid context fails closed; another participant, project, cycle or accepted-package revision cannot supply it. Explicit owner-authorized replacements take precedence over conflicting older planning while unrelated scope, completed work, QA and merge controls remain intact.

## Technical lead for blocked developers (2.12.0)

When the assigned developer is blocked by a technical failure on a work item, they open a work-item-scoped support coordination (`software-development.support-request.v1`) with the team's technical lead. On game teams that lead is the Technical Director. I answer with `software-architecture.guidance.v1`: a diagnosis, ordered next steps, invariants, relevant design decisions, explicit verification, and remaining risks. The developer then retries the exact blocked stage.

I still plan and review only: I never write code, run measurements, or claim results. If the fix needs a scope, criteria, environment or tooling decision, the guidance sets `requiresArchitectureApproval` and names what the Producer or owner must decide, so the developer does not retry on an unapproved change. This uses the existing coordination read and respond grants, with updated purpose text.

## Ticket discussion (2.14.0)

Answers directed ticket questions using current ticket context and recorded review evidence. Responses clarify findings without changing review decisions, acceptance criteria or validation requirements.

The agent subscribes to `com.csweet.work.item.discussion.changed.v1` and uses grant-governed item,
comment, board and orchestration reads. Ask with `@Full Name: your question` on a team ticket.
Replies use `discussion.reply` and an exact comment/revision correlation; duplicates and stale
requests are ignored. Informational notifications do not trigger automatic conversation loops.
Bounded attention recovery scans the current assigned project for missed requests. The host retains
undelivered notifications while offline; install the matching C-Sweet host update and approve new
manifest permissions. Comments provide context, never execution authority or review approval.

## Hierarchical delivery

The V2 assignment identifies Task, Story, Epic or Release scope. Tasks require an authorized sprint; aggregate reviews require an active delivery plan and do not invent sprint identities. Use the exact assigned branch, commit or artifact revision. Every task requires independent QA, including documents. Managers accept aggregate candidates using current evidence; task completion does not promote to main or authorize deployment.

## Planning validation diagnostics (2.16.0)

PlanningValidation.PlanValidationIssues supplies item-specific correction and blocked-result errors. Self-parent stories, missing references, unsupported skills and parent/dependency cycles identify the offending keys. The same validator controls acceptance; the generator never accepts an invalid proposal after exhausting correction. Install this version before retrying a planning collaboration rejected under a previous version.

PlanningConstructionGuidance adds an ordered checklist and a contract-valid worked example to every planning attempt. The example demonstrates milestone/story/task containment, implementation then independent QA, and exact role/skill values without a default research prerequisite. Examples supply structure only; accepted scope, canonical keys and owner-authorized decisions remain authoritative.

Performance targets remain implementation constraints. Profiling follows runnable increments, with representative-device validation and optimization in later hardening/QA. A blocking performance spike requires a specific architectural decision, supporting risk evidence, costly consequences, narrowly affected dependencies, a bounded experiment and stopping rule, and available measurement resources. Missing hardware is an environment dependency requiring a decision, not grounds for repeated code rework. Existing accepted criteria change only through an authorized amendment; deferred validation is never passed validation.

## Certified release build-readiness

SDK 3.65.0 allows the Producer to assign build-readiness to an updated Technical Director or Developer when no Build Release Engineer is available. The assigned agent must advertise `work.execution.build-readiness.v1` and V2 execution. `DeliveryBuildReadiness.ExecuteAsync` requests the configured certified provider build for every exact release repository candidate, returns durable pending build identities, and verifies successful output provenance. It grants no deployment, publication, or independent product approval authority. Existing project, repository and build grants remain required.

## Project compute test delivery

- Discover approved project compute features, cached images, local-link reachability and certified build alternatives.
- Own team test compute and recover it through durable current-state reads.
- Deliver exact-source build/HTTP evidence and a provider-verified local test URL to the project manager and CEO; retain independent QA and technical acceptance.
- Request scoped compute, organization-directory and communication capabilities. Installation approval does not grant network access.

Current compute review links are local to the provider machine. Public hosting remains a separate capability. Pending setup and local-link approval preserve durable progress; unknown command outcomes are not automatically repeated.

## Delegation and tracking

SDK 3.65.0 dispatches authenticated delegation before specialist conversation fallback. The manifest requests delegation, work tracking, directory and conversation reads, personal commitments and model interpretation. These declarations require reviewed grants; existing resource permissions and approval rules still apply. The shared SDK owns coordinator reporting and wake recovery.

## Execution contract (3.1.0)

Execution uses one `work.execution.run` capability and `WorkExecutionAssignment` from WorkManagement.Contracts 5.0.2 through SDK 5.0.2. Task and aggregate scopes retain their distinct authority checks within that envelope. Upgrade the platform and executing agents together; no legacy execution adapter remains.

Uses SDK 5.0.2 bounded exact-publication task technical review and repository source hygiene. Install the matching platform broker and trusted Git publisher before upgrading. Existing generated/dependency files require explicit source cleanup; build recipes generate deployable artifacts from pinned dependencies.

Activation defaults to OnDemand. Durable messages, assignments, scheduled duties and attention reviews wake the agent; idle runtimes release their Office slot. Attention wakes require the platform scheduler that supports sleeping OnDemand installations. Existing installations retain their selected activation mode until their schedule is updated.

## Small tasks and comment revisions

Require actionable Outcome, Context, Pseudocode, Assumptions and Verification sections in new engineering briefs, with bounded correction and validation. Split independent deliverables even when sequential. Answer revision comments with explicit correction, clarification or replacement recommendations. Comments can supersede specific implementation guidance, but cannot waive accepted outcomes, criteria, reviews or grants. Substantial changes require linked replacement tickets through governed replanning; a replacement recommendation is not automatic cancellation or execution authority. The original stays blocked until that planning is applied.

## Concrete dependency decisions

Planning output may carry `dependencyPins` with unique package names and exact versions.
The published engineering briefs retain those structured pins. An unresolved Phaser pin
becomes an executable engineering prerequisite that commits and verifies the package and
lockfile; dependent engineering waits for its integrated result. A future human kickoff is
not a resolved version or evidence that implementation ran.

## Review response recovery (5.0.1)

Uses SDK 5.0.2 for 128,000-character technical review inputs/responses and 16,000-character summaries/evidence, subject to the configured model token ceiling. Schema bounds and validation use the same limits. Validation reports all text-bound errors with exact paths and lengths, then permits three bounded correction calls without accumulating failed response history. No invalid report authorizes integration. Exhaustion is identified as a C-Sweet review-processing issue for management escalation. Existing accepted page checkpoints remain compatible, with current candidate authorization and page hashes checked before reuse.


## Managed compute npm restore (5.0.1)

SDK 5.0.2 prepares public npm dependencies from the exact candidate lockfile before Node tests/build. The added network.outbound.v1 declaration requires a separate current scoped grant; registry-limited grants permit only managed package ingress and never authorize general VM networking. Package integrity, source/lockfile hashes and adjacent restore/build/publication receipts remain required. Missing grants produce an explicit dependency-restore wait; installation never supplies acceptance.

### Sprint flow (5.0.13)

Dependency pinning reuses one explicit engineering owner with its existing key, criteria and declared dependencies. Ambiguous duplicate owners require a planning correction before publication. A synthesized Phaser prerequisite gates only actual Phaser consumers; a global engine constraint alone does not add work to an unrelated increment. Repeated binding does not duplicate concrete-pin instructions. Independent technical review and QA remain required; published work and accepted scope are retained.
Progressive refinement binds executable dependency prerequisites before implementation briefs. Planning containers keep their frozen identities; derived engineering tasks use distinct keys and digest-bound checkpoints. Retries preserve earlier indexes and pages and never mark prerequisite work integrated without execution evidence.

Task technical review uses the SDK's pre-integration candidate policy. A review assesses exact candidate source and supplied validation; it does not claim that platform integration, independent QA or final acceptance has already completed. Those downstream gates remain required.

## Planning and runner flow (6.0.3)

Review changed manager direction against the exact retained outline, using one cached question assessment without regenerating identities, dependencies, criteria, source coverage or completed task briefs. Preserve authenticated direction separately and include it when refining future Stories. Classify routine specialist tasks, resolved approval questions and deferred optional work separately from actual management blockers. Reject malformed question dispositions and require explicit amendments for scope changes.

Supply deterministic SHA-512/base64 measurements to independent technical review. A contradictory encoding finding receives one bounded reassessment; persistence fails review processing without fabricating approval. Keep independent source, integration and QA checks. Engineering planning now specifies standalone assertion commands and the assignment-authorized publication branch.

Publish/install this release before Producer 6.2.1. Historical outputs remain intact. No capability, grant, SDK or public contract changes.

## Sprint execution improvements (6.0.4)

- Remove the blanket requirement to create a separate QA ticket in every plan. Code tasks already carry independent technical-review and quality stages.
- Plan standalone validation only for a distinct deliverable, with a participant-observation example rather than duplicated startup checks. Keep original accepted scope and criteria.
- Bind verification to the platform's immutable candidate and actual Story target, not an assumed checkout of main.
- Require an early real Chromium check and screenshot; reuse browser tooling instead of inventing PNG decoders or scaffold validation frameworks.

Published scope/history remains intact. The change affects new planning and refinement; it does not erase or auto-approve existing reviews.

Project build capacity uses durable resource fulfillment. The Director delegates the requirement
to technical leadership; the Technical Director requests a project-scoped exact plan; the Producer
reviews it within current authority. Published provider installation and real certification run
as host-owned work. Resource-change events wake continuation; attention reads recover missed wakes.
An approval is not a completed installation or a passing build.

## CI dependency fallback

GitHub Actions uses the pinned SDK and WorkManagement.Contracts versions from NuGet when available.
An unpublished version is packed from its reviewed full commit in `build/ci-dependencies.json`.
Update that commit pin together with any SDK or contracts dependency bump; CI rejects mismatched versions.
Packages stay local to the job and are never pushed to NuGet. The job summary and dependency-provenance
artifact record origins, source commits and SHA-256 hashes. Private source repositories require the optional
`CSWEET_DEPENDENCY_READ_TOKEN` Actions secret with read access to the dependency repositories.
Run `python3 scripts/test-ci-dependencies.py` for the offline resolver regression tests.

Bundled extension text uses LF checkout bytes pinned in `.gitattributes`. After an intentional
extension edit, refresh the matching SHA-256 in `extensions/video-game/extension.json` and run
`python3 scripts/verify-bundled-extension.py --self-test`. CI and release jobs verify exact bytes;
line endings and unexpected source edits cannot bypass provenance checks.


## Evidence-driven document work

The shared SDK reads exact accepted source revisions with SHA-256 checks for both authors and independent reviewers. Document research offers only currently granted public search/page-read functions; it does not add calendar tools. The manifest requests research search/read and read-only `web.fetch` with public-web access for primary documentation. Public broker checks and approved grants remain authoritative. Missing material evidence produces an owned resolution dependency rather than a scheduled reminder or an unsupported success. Rework revises the existing work-item artifact and retains current findings. Publication identities and citation registers are generated by code.

## Project pipelines (6.16.0)

Propose certified build configurations for owner approval and read current project pipeline status. Review `platform.pipeline.propose.v1`, `platform.pipeline.read.v1` when updating the installation.

### Project pipelines and software decisions

The agent can assess a repository pipeline without a plugin. The
`com.csweet.pipeline.changed.v1` event prompts an authorized current-state read
through `platform.pipeline.software.v1`. Only an explicit project delegation
permits decisions. Missing model configuration returns a pending decision to the owner.

## Independent review

The `review-evidence-v1` specialization advertises support through the existing `work.execution.run` callback. Reassesses a pre-integration candidate with current source context, prior findings and independent measurements. Fresh evidence invalidates the cached verdict. It requires no additional grants.

## Git history in [version 6.27.0](releases/6.27.0.md)

Use `git_blame` to trace assigned lines to their last edit and `git_show` to inspect the commit message, first-parent patch and accessible tickets. Both tools use the read-only `git.history.read.v1` capability in Agent SDK 5.69.0. History provides context only. It grants no approval or write access.

## Technical review in [version 6.27.1](releases/6.27.1.md)

Victor reviews identical browser observations once per candidate across Markdown paths. He still checks each document's claims. On a revision, he considers the platform's comparison with the previous review when selecting source and checking earlier findings. A missing or stale comparison leaves the ordinary review intact. The current evidence and all acceptance criteria still determine the decision.

## Review recovery in [version 6.27.2](releases/6.27.2.md)

Victor assesses sections containing browser measurements from the supplied record and carries questions into the final review. Code inspection and the final reviewer retain Git access. The SDK validates the final answer separately from Git tool narration and shares successful reads of the same query within one authorized review. If the final answer remains invalid after corrections, Victor reports `reviewProcessingFailure` as `invalid-review-response` so Headquarters can schedule a bounded retry. Only accepted sections are reusable and every verdict still requires current source, target and assignment checks.

## Generated measurement tables in [version 6.27.3](releases/6.27.3.md)

The table before a browser capture can span several sections. The reviewer checks those sections directly against the supplied evidence when a matching capture follows on the same diff side. Later table sections receive up to 4,096 characters preceding the generated block from that document for comparison. Shared capture judgments exclude this document-specific context.
