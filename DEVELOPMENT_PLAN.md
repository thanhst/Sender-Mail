# DEVELOPMENT_PLAN.md — Email Automation Studio

## Milestone Breakdown & Acceptance Criteria

### Milestone 1: Foundation, Documentation & Offline Build Verification
- **Deliverables**: Solution structure (`Core`, `Infrastructure`, `Desktop`, `Tests`), `nuget.config`, design documents, domain models & abstractions.
- **Acceptance Criteria**: `dotnet build -c Debug` succeeds cleanly with zero errors using local NuGet packages.

### Milestone 2: Persistence, Security & Recipient Management
- **Deliverables**: SQLite schema & WAL store, Windows DPAPI secret store & secret redactor, `.xlsx`/`.xls`/`.csv`/`.txt` headerless auto-detection importer, multi-email cell splitting, deduplication, preview model, column mapping, undo-delete stack, `.xlsx`/`.csv` exporter, suppression list.
- **Acceptance Criteria**: Unit & benchmark tests pass for headerless Excel, multi-email cells, deduplication, source traceability, suppression filtering, and 700 / 10,000 recipient datasets.

### Milestone 3: Email Composer, Attachments, Providers & Resilient Engine
- **Deliverables**: `TemplateRenderer` with `{{Variable}}` + fallback defaults + per-recipient override, Attachment validator & size calculator, `MockEmailProvider`, `SmtpEmailProvider` (MailKit with 4-stage `TestConnectionAsync` & connection reuse), `GmailApiEmailProvider` (OAuth 2.0 + token revocation), `ErrorClassifier`, `CircuitBreaker`, `SendingEngine` with `Pause`/`Resume`/`Stop`/`DryRun` & crash recovery.
- **Acceptance Criteria**: Automated tests pass for Pause/Resume/Stop, `550 5.4.5` quota halt, auth failure halt, post-DATA disconnect `Unknown` state, crash recovery, duplicate prevention, and 700 / 10,000 mock sending.

### Milestone 4: Modern WPF Desktop UI & Setup Wizard
- **Deliverables**: Fluent-inspired Light & Dark themes, Navigation Shell, Dashboard, Recipients DataGrid (inline edit, multi-delete, undo, filter/search, import wizard, export, suppression manager), Compose (Rich Text + HTML toggle + templates + live preview + attachments drag/drop), Connections (SMTP profiles + presets + 4-stage Test Connection + Gmail OAuth & guide), Sending Monitor (persistent Start/Pause/Resume/Stop controls), History & Logs (report export + `Unknown` reconciliation UI), First-run Setup Wizard.
- **Acceptance Criteria**: Full application builds in Debug, launches cleanly, UI stays responsive under 10,000-row import and sending operations.

### Milestone 5: Packaging Artifacts & Final Verification
- **Deliverables**: `Scripts/publish-win-x64.ps1`, `Installer/EmailAutomationStudio.iss`, complete `TEST_PLAN.md` execution report, updated `PROGRESS.md` & `README.md`.
- **Acceptance Criteria**: All automated tests pass in Debug after final edit; Release packaging scripts documented and ready pending user authorization.
