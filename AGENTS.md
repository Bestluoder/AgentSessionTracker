# Agent Working Agreement

- Do not develop features directly on `main`. Each task uses one small branch and one focused commit.
- Type A behavior changes require genuine RED/GREEN TDD: observe a relevant failing test before implementation, then make it pass.
- After changes, run relevant tests, the complete `verify.cmd`, and `git diff --check`.
- Before completion, request a read-only Reviewer inspection of the complete task diff. Fix findings and repeat verification and review.
- Do not merge, push, change the target framework, platform, or packages without explicit approval.
- Keep status and completion reports concise; avoid line-by-line narration.
- Preserve unrelated user changes and never modify `D:\Code\TradingPractice`.
- Start development prompts with `Task: <safe, concise title>` as the first non-blank line so the repository Codex hook can record a useful title without retaining the full prompt.

## Subagent Coordination

- Use Subagents when work crosses two or more architecture layers or has two independently analyzable concerns.
- For complex features, run `project_explorer` and `test_planner` in parallel before implementation.
- Only the primary Agent may modify files; use `reviewer` after implementation.
- Simple, single-file, well-defined tasks do not require Subagents.
- Run at most two Subagents concurrently.
- Add a concise Subagent observation to the final report; do not expose full reasoning or verbose tool logs.
