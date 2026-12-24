# Video Game Technical Director repository instructions

This repository contains one standalone C-Sweet protocol-v2 agent. Its purpose is:

> Owns engine feasibility, runtime architecture, performance budgets, technical standards, and technical approvals.

## Invariants

- Apply SOLID to agent behavior and the work it plans and reviews. Check SDK capabilities first.
  Separate project behavior, evidence generation and validation through small public contracts.
  Assign each generated block one writer. Keep site and fixture targets distinct, validate
  retained evidence read-only and preserve independent QA.

- Keep `com.csweet.video-game-technical-director` and version `6.28.1` synchronized between agent code,
  `csweet-plugin.json`, tests, and releases.
- The root manifest is the reviewed authority request. Keep `provides`, `requires`, events,
  configuration, credentials, web access, and UI contributions synchronized with implementation
  and tests.
- Request the minimum authority needed. Manifest declarations never grant access.
- Use typed callbacks and `AgentRuntimeContext.Platform`. Do not implement MCP/JSON-RPC, access
  runtime/workload/lease tokens, connect directly to databases or Docker, or handle provider
  credentials.
- Agent work is delivered at least once. Honor cancellation and use stable domain idempotency keys
  for external mutations.
- Unknown capabilities and events must fail or be ignored safely without leaking sensitive data.

## Verification

Every agent-flow fix must ship with a deterministic `AgentTestHost` regression. Drive the affected callback with the incident inputs, pass its actual result to the next participant for handoff bugs, and assert the durable outcome. Cover replay after restart when delivery is involved. Report the scenario name and executed results.

Run from the repository root:

```powershell
dotnet test
dotnet run --project src/CSweet.Agent.TechnicalDirector.VideoGame -- --self-test
```

Any new capability, grant, event, configuration field, credential, or network rule requires a
manifest update, a README explanation, and tests.

## Release-note ordering

- Bump the agent version FIRST, synchronizing the root `csweet-plugin.json`, implementation identity, project/package version, and version assertions as required by this repository.
- Only AFTER the version bump, read the final `version` back from `csweet-plugin.json` and write `releases/<version>.md` for that exact version (no `v` prefix). Never write the new release's notes under the previous version.
- If the version changes again during the task, retarget the unpublished notes to the final version. Preserve already published historical notes.
- Before handoff or publishing, verify that the manifest, implementation/package version, release-note filename, and release-note heading all match. A version bump is incomplete without its matching release notes.
