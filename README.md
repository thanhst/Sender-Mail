# Email Automation Studio

Windows Desktop Application (`.NET 8 LTS` + `WPF`) for reliable, personalized, sequential multi-recipient email campaigns with persistent SQLite queuing, DPAPI credential protection, and Circuit Breaker error control.

## Key Features
- **Independent Per-Recipient Delivery**: Every recipient receives an individual email (no BCC bulk sending, zero AI API calls).
- **Flexible Import & Data Management**: Headerless `.xlsx`, `.xls`, `.csv`, and `.txt` auto-detection, multi-email cell splitting, duplicate/format preview, column mapping, source traceability, inline DataGrid editing, undo delete, suppression/opt-out list, and `.xlsx`/`.csv` export.
- **Rich Personalisation & Attachments**: Plain Text & HTML rich editor, reusable templates, `{{Variable}}` substitution with fallback defaults, per-recipient overrides, global & per-recipient attachments with Drag & Drop and size limit checks.
- **Provider Abstraction**: SMTP (`MailKit` with 4-stage `TestConnectionAsync` & connection reuse), Gmail API (`OAuth 2.0` browser sign-in with minimal `gmail.send` scope & token revocation), and `MockEmailProvider` for safe testing.
- **Resilient Sending & Recovery**: Sequential async engine with `Start`/`Pause`/`Resume`/`Stop`/`Dry Run`, immediate Circuit Breaker stop on `550 5.4.5` quota or auth failures, `Unknown` status handling on post-DATA disconnects, and SQLite WAL crash recovery.

## Documentation
- [REQUIREMENTS.md](REQUIREMENTS.md)
- [ARCHITECTURE.md](ARCHITECTURE.md)
- [DEVELOPMENT_PLAN.md](DEVELOPMENT_PLAN.md)
- [TEST_PLAN.md](TEST_PLAN.md)
- [PROGRESS.md](PROGRESS.md)
- [AGENTS.md](AGENTS.md)

## Quick Build & Test (Debug)
```powershell
dotnet test -c Debug
dotnet build src/EmailAutomationStudio.Desktop/EmailAutomationStudio.Desktop.csproj -c Debug
```
