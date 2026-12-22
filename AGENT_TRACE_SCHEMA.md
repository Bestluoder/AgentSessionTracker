# Agent Trace JSONL v1

Agent Trace JSONL is a public, file-based interchange contract for importing one main Agent run and any Subagent runs into Agent Session Tracker. The tracker reads only the JSONL file explicitly selected by the user; it does not read Codex desktop databases or internal files.

Each physical line is one complete UTF-8 JSON object. Blank lines and partially valid batches are rejected. Version 1 requires every field below to be present, including fields whose value may be `null` or an empty string.

## Fields

| Field | JSON type | Rules |
| --- | --- | --- |
| `SchemaVersion` | integer | Required; must be `1`. |
| `EventId` | string | Required, non-blank, case-sensitive event identity. |
| `EventType` | string | Required; `Started`, `Completed`, or `Failed`. |
| `TimestampUtc` | string | Required ISO 8601 timestamp with an explicit UTC offset (`Z` or `00:00`). |
| `ProjectIdentity` | string | Required, non-blank stable repository/project identity. Matching is case-insensitive. |
| `ProjectName` | string | Required, non-blank display name. |
| `TaskId` | string | Required, non-blank, case-sensitive task identity within the project. |
| `TaskTitle` | string | Required, non-blank display title. |
| `RunId` | string | Required, non-blank, case-sensitive Session/Run identity within the project. |
| `ParentRunId` | string or null | Required field; `null` for a main run, otherwise a non-blank RunId in the same project. The parent may appear later in the same file. |
| `ConversationId` | string or null | Required field; optional external conversation identity shared by related runs. |
| `AgentName` | string | Required, non-blank display name. |
| `AgentRole` | string | Required; `Main`, `Explorer`, `TestPlanner`, `Reviewer`, or `Other`. |
| `Model` | string or null | Required field; value may be empty or `null`. |
| `Branch` | string or null | Required field; value may be empty or `null`. |
| `CommitHash` | string or null | Required field; normally populated by `Completed`. |
| `Summary` | string or null | Required field; completion/failure summary, preserving Unicode and escaped whitespace. |
| `Error` | string or null | Required field; normally populated by `Failed`. |

## Identity and lifecycle

- Project upsert key: `ProjectIdentity`.
- Task upsert key: `ProjectIdentity + TaskId`.
- Session upsert key: `ProjectIdentity + RunId`.
- Event receipt key: `EventId`. A normalized SHA-256 fingerprint distinguishes an identical retry from conflicting content.
- `Started` creates or refreshes an `InProgress` Session.
- `Completed` changes an existing `InProgress` Session to `Succeeded` and records its end, commit and summary.
- `Failed` changes an existing `InProgress` Session to `Failed` and records its end, error and summary.
- Terminal events require an earlier `Started` event, either in the same batch or a prior import. Terminal-to-terminal and terminal-to-start transitions are invalid.
- A Main run must use `ParentRunId: null`. Every non-Main run must identify a Main run in the same Project and Task; missing, self-referencing, cross-project and cyclic relationships reject the whole batch.

## Import transaction

The UI follows one fixed transaction: select JSONL → read → parse → validate the complete candidate → preview → confirm → save → apply. Import is Merge/Upsert, never Backup-style replacement. Cancellation, read/validation failure, preview cancellation or save failure leaves persisted data, in-memory data, selection, filters and statistics unchanged.

## Minimal example

The following two JSONL lines describe one main Agent run from start to completion:

```jsonl
{"SchemaVersion":1,"EventId":"evt-001","EventType":"Started","TimestampUtc":"2026-09-14T01:00:00Z","ProjectIdentity":"D:/Code/AgentSessionTracker","ProjectName":"AgentSessionTracker","TaskId":"agent-trace-v1","TaskTitle":"Import Agent Trace JSONL","RunId":"run-main-001","ParentRunId":null,"ConversationId":"conversation-001","AgentName":"Codex","AgentRole":"Main","Model":"gpt-5","Branch":"codex/agent-trace-v1","CommitHash":null,"Summary":null,"Error":null}
{"SchemaVersion":1,"EventId":"evt-002","EventType":"Completed","TimestampUtc":"2026-09-14T01:25:00Z","ProjectIdentity":"D:/Code/AgentSessionTracker","ProjectName":"AgentSessionTracker","TaskId":"agent-trace-v1","TaskTitle":"Import Agent Trace JSONL","RunId":"run-main-001","ParentRunId":null,"ConversationId":"conversation-001","AgentName":"Codex","AgentRole":"Main","Model":"gpt-5","Branch":"codex/agent-trace-v1","CommitHash":"0123456789abcdef","Summary":"Agent Trace import completed.","Error":null}
```

For a Subagent, use a distinct `RunId`, keep the same `ProjectIdentity`, `TaskId`, and usually `ConversationId`, set the appropriate `AgentRole`, and set `ParentRunId` to the main run's `RunId`.

## Codex Hooks mapping

AgentSessionTracker includes an opt-in repository hook emitter at `.codex/hooks/Write-AgentTrace.ps1`. It consumes the current public Codex hook JSON from standard input and maps only these supported lifecycle events:

| Codex hook | Agent Trace event | Run |
| --- | --- | --- |
| `UserPromptSubmit` | `Started` | Main |
| `Stop` | `Completed` | Main |
| `Interrupt` | `Failed` | Main; `Error` is exactly `Interrupted by user.` |
| `SubagentStart` | `Started` | Subagent |
| `SubagentStop` | `Completed` | Subagent |

The mapping uses the following identities:

- `ConversationId` and `TaskId`: hook `session_id`.
- Main `RunId`: `<session_id>/<UserPromptSubmit turn_id>/main`; Stop and Interrupt reuse this identity even if their hooks have a different `turn_id`.
- Subagent `RunId`: `<session_id>/<SubagentStart turn_id>/<agent_id>`; SubagentStop reuses this identity even if its hook has a different `turn_id`.
- Subagent `ParentRunId`: the recorded Main `RunId` for the session when the Subagent started. SubagentStop reuses the same parent.
- Main `AgentName` / `AgentRole`: `main` / `Main`.
- Subagent `AgentName`: hook `agent_type`. Roles map `project_explorer` to `Explorer`, `test_planner` to `TestPlanner`, `reviewer` to `Reviewer`, and every other type to `Other`.
- `Model`: hook `model`.
- `ProjectIdentity`: the normalized absolute result of read-only `git rev-parse --show-toplevel`, matching Git History import. If Git is unavailable, the repository path derived from the emitter location is used, while `Branch` and `CommitHash` remain empty.
- `EventId`: a SHA-256 identity derived from schema version, hook event name, `session_id`, `turn_id`, and main/Subagent identity. A named cross-process lock protects the receipt check and append, so a retried hook does not add a second physical event with a different timestamp. Bounded per-event receipts, per-main-run title state, and recorded Main/Subagent run identities live beside the JSONL; only recovery from an interrupted pending append scans the trace. A Subagent hook without a recorded Main or Subagent Started identity does not append an event.
- `TimestampUtc`: UTC time immediately before the new line is appended.

For `UserPromptSubmit`, only a `Task: <title>` first non-blank line is retained, trimmed to 160 Unicode text elements. Otherwise the title is `Codex conversation <session-id-short>`. Later lifecycle events reuse the Main Started title. `Stop` and `SubagentStop` may retain a single-line `last_assistant_message`, trimmed to 500 Unicode text elements, as `Summary`; absent or unreliable summaries stay empty.

The emitter never reads `transcript_path` or `agent_transcript_path` and never writes the complete prompt, tool input, transcript, reasoning, or token/usage data.
