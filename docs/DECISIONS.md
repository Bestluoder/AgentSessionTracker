# Decisions

- Target .NET Framework 4.8, WPF, Debug/Any CPU, and Visual Studio 2019.
- Keep the core domain independent of WPF and reference it from both UI and tests.
- Prefer framework libraries and local files; do not add networking, accounts, databases, or paid services.
- Store projects, tasks, and sessions as ID-linked top-level collections in one JSON document.
- Use `DataContractJsonSerializer` from the framework and translate malformed tracker JSON into `AgentSessionDataException`; loading never rewrites the source file.
- Save to a same-directory temporary file and atomically replace the destination only after serialization and disk flush succeed.
- Depend on `IAgentSessionRepository` from the ViewModel so UI behavior can be tested without user files.
- Build mutation candidates and persist them before updating observable UI state, keeping the current model unchanged when saving fails.
- Keep application composition in `App`; window code-behind contains no business rules.
- Disable all mutations after a load failure so an empty fallback view cannot overwrite unreadable persisted data.
- Read local Git repositories only through direct `git.exe` argument lists with shell execution disabled, a finite timeout, optional locks suppressed, and lazy fetching disabled.
- Treat a Git import as a pending candidate: validate and preview first, then save and apply only after confirmation; disable competing mutations while the preview is pending.
- Store optional repository identity and Git author metadata in backward-compatible JSON fields; deduplicate imported commits by repository identity plus full commit hash.
