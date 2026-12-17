# AGENTS.md — Email Automation Studio

## Purpose
Operational instructions and engineering guardrails for AI agents working in `EmailAutomationStudio`.

## Reference Skills & Principles
> Note: The external repository `https://github.com/thanhst/SkillRepo` was unreachable from the offline build sandbox. The implementation strictly follows the requested engineering disciplines:
- **architecture-patterns**: Clean / Layered Architecture (`Domain` -> `Application` -> `Infrastructure` -> `Desktop.WPF`), Dependency Inversion, Repository & Provider Strategy patterns, State Machine + Circuit Breaker for email dispatch.
- **api-and-interface-design**: Explicit async contracts (`IEmailProvider`, `IRecipientImporter`, `ICampaignQueueStore`, `ISecretStore`) with `CancellationToken`, structured result objects instead of ambiguous nulls or control-flow exceptions.
- **security-and-hardening**: Windows DPAPI (`ProtectedData`, `CurrentUser`) for secrets/tokens; zero plaintext or Base64 credential storage; strict TLS certificate validation; log redaction; parameterized SQLite queries; zero AI API telemetry/calls; suppression list enforcement.
- **debugging-and-error-recovery**: Per-transaction SQLite WAL persistence, `Unknown` status for ambiguous post-DATA disconnects, immediate Circuit Breaker trip on `550 5.4.5` / quota / auth errors, safe `Stop` without `Thread.Abort`.
- **code-review-and-quality**: Small single-purpose classes, uniform error classification tables, no duplicated logic, xUnit coverage for core workflows and failure modes.
- **windows-app-distribution**: `.NET 8 LTS` `win-x64` self-contained/portable publish profile (`Scripts/publish-win-x64.ps1`) + Inno Setup script (`Installer/EmailAutomationStudio.iss`) + First-run Setup Wizard.

## Workspace Rules
1. **Only run Debug builds and automated tests** (`dotnet build -c Debug`, `dotnet test -c Debug`) unless the user explicitly authorizes a Release build or software distribution.
2. **Never send real emails in automated tests.** Always use `MockEmailProvider` or a local test sink such as Mailpit.
3. **Maintain `PROGRESS.md`** after every milestone so subsequent sessions can resume immediately without re-analyzing the codebase.
4. **Offline NuGet awareness**: A workspace `nuget.config` configures package resolution cleanly (including local NuGet cache when offline). Do not modify user-global `%APPDATA%\NuGet\NuGet.Config`.
5. **Preserve comments & existing docstrings** when editing files.
