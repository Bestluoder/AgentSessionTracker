# Opt-in Codex Hook Guide

This repository includes an optional, fail-open Codex hook configuration in [`.codex/hooks.json`](../.codex/hooks.json) and [`.codex/hooks/Write-AgentTrace.ps1`](../.codex/hooks/Write-AgentTrace.ps1) that emits [Agent Trace JSONL v1](../AGENT_TRACE_SCHEMA.md) events outside the working tree.

## 1. Registered Events & Trust Model

`.codex/hooks.json` registers five lifecycle events:

- `UserPromptSubmit`
- `Stop`
- `Interrupt`
- `SubagentStart`
- `SubagentStop`

Codex requires explicit review and trust before running non-managed repository hooks. On first use, open `/hooks`, review the exact definition, and trust it (any subsequent change updates the hash and requires re-approval). See the official [Codex Hooks documentation](https://learn.chatgpt.com/docs/hooks).

## 2. Running & Trace Output Location

Start Codex from your clone root (`<repo-root>`). Because the Windows hooks invoke `.codex\hooks\Write-AgentTrace.ps1` via a repository-relative path with PowerShell `-File`, the working directory must be `<repo-root>`.

Begin a development request with `Task: <safe, concise title>` as its first non-blank line. Only that single-line title is retained. Trace files default to:

```text
%LOCALAPPDATA%\OpenAI\AgentSessionTracker\traces\agent-trace-<repository-hash>.jsonl
```

## 3. Privacy, Crash Safety & Performance Guarantees

- **Strict privacy boundary**: The hash-only filename isolates repositories without exposing prompt text. The hook omits full prompts, transcripts, tool inputs, reasoning, and token/usage metrics, and never reads Codex internal databases.
- **O(1) retry receipts**: A hash-named state directory beside the JSONL maintains constant-time retry receipts and Main-run titles so routine events never rescan the growing trace file. Any pending receipt left by an interrupted append is recovered safely on the next retry.
- **Fail-open isolation**: The emitter only performs small local file writes and read-only Git metadata reads (never builds, tests, or network calls). Any emitter error is fail-open and will not block Codex.

## 4. Smoke Test & Disabling

1. After trusting the hook in `/hooks`, start a Codex task from `<repo-root>` with `Task: Hook smoke test` on the first line and let one turn complete.
2. Open **Agent Session Tracker**, select the generated JSONL file under `%LOCALAPPDATA%\OpenAI\AgentSessionTracker\traces\`, inspect the Started/Completed preview (including any nested Subagent child runs), and click **Confirm import**.
3. To disable emission at any time, disable the five entries in `/hooks` or remove `.codex/hooks.json`. Disabling the hook never deletes existing trace files.
