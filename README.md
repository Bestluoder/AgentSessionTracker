# Agent Session Tracker

A local WPF application for recording AI-agent development work across projects, tasks, branches, and commits.

It can restore or export a complete JSON Backup, preview and import Git History from another read-only local repository, and Merge/Upsert Agent Trace JSONL v1 events after explicit confirmation. Agent Trace maps a project identity to a Project, a task identity to a Task, and each main-Agent or Subagent run to a separate Session linked by `ParentRunId` and `ConversationId`.

Agent Trace import reads only the JSONL file selected by the user. The repository-local Codex hook can emit compatible events outside the working tree, but the application still imports only after the user selects a file and confirms its preview. It never reads Codex internal databases. See `AGENT_TRACE_SCHEMA.md` for the public interchange contract and mapping.

## Requirements

- Windows
- Visual Studio 2019 with .NET Framework 4.8 developer tools

## Verify

Run `verify.cmd` from a Developer Command Prompt or ordinary Command Prompt.

## Opt-in Codex hook

The repository configuration `.codex/hooks.json` registers `UserPromptSubmit`, `Stop`, `Interrupt`, `SubagentStart`, and `SubagentStop`. Codex requires review and trust before non-managed repository hooks run. On first use, open `/hooks`, review the exact definition, and trust it; any later hook change has a new hash and requires review again. The current official behavior is documented in [Codex Hooks](https://learn.chatgpt.com/docs/hooks).

Start Codex from this repository root (`D:\Code\AgentSessionTracker`). The Windows hooks invoke `.codex\hooks\Write-AgentTrace.ps1` directly with PowerShell `-File`, so their repository-local relative path requires that working directory.

Start a development request with `Task: <safe, concise title>` as its first non-blank line. Only that one-line title is retained. Trace JSONL defaults to:

```text
%LOCALAPPDATA%\OpenAI\AgentSessionTracker\traces\agent-trace-<repository-hash>.jsonl
```

The hash-only filename keeps repositories separate without including prompt text. The hook also omits full prompts, transcripts, tool inputs, reasoning and token/usage information. It performs only small local file operations and read-only Git metadata commands.

The emitter keeps a hash-named state directory beside the JSONL for constant-time retry receipts and Main-run titles. Keep that state directory while the emitter is enabled. A pending receipt left by an interrupted append is recovered safely on the next retry; routine events do not rescan the growing trace.

To disable this repository emitter, disable its five entries through `/hooks` or remove/disable `.codex/hooks.json` in this repository. Do not delete the traces directory: disabling the hook does not require or imply deleting existing trace data. No user-level Codex configuration is needed.

If no trace appears, check `/hooks` for a pending trust review or disabled entry, verify that Windows PowerShell can run the script, and confirm that the local application-data directory is writable. A hook problem is fail-open: Codex continues and may show a `systemMessage` warning. The emitter does not run builds, tests, network requests, or transcript parsing while handling an event.

For a first smoke test, start a new Codex task rooted at this repository after trusting the hook, use `Task: Hook smoke test` as the first line, and let one turn complete. Then select the repository-specific JSONL under the directory above in AgentSessionTracker's Agent Trace import, review the Started/Completed preview, and confirm it. Starting a Subagent adds a child run; interrupting an active main turn produces a Failed main event whose error says only that the user interrupted it.
