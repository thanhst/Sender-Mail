# TEST_PLAN.md — Email Automation Studio

## Safety Policy
- **Zero real emails** are ever sent during automated tests.
- All sending tests use `MockEmailProvider` (or optional local Mailpit SMTP server).

## Test Matrix

| ID | Scenario | Verification Method | Expected Outcome |
|---|---|---|---|
| T-01 | Headerless Excel (`.xlsx` & `.xls`) auto-detection | `RecipientImporterTests` | Detects emails across arbitrary columns/rows; saves worksheet, row, column |
| T-02 | Multi-email in single cell | `RecipientImporterTests` | Extracts multiple valid addresses into separate recipient entries |
| T-03 | Duplicate & invalid email handling | `RecipientImporterTests` | Deduplicates case-insensitively; flags invalid formats in preview |
| T-04 | Template personalisation & fallback defaults | `TemplateRendererTests` | Substitutes `{{CustomerName}}`, `{{CompanyName}}`, custom fields, and fallback `"Customer"` |
| T-05 | Per-recipient Subject/Body override | `TemplateRendererTests` | Override takes precedence over campaign template |
| T-06 | Global & per-recipient attachments + size warning | `AttachmentValidatorTests` | Validates file existence, totals size, flags provider limit exceedance |
| T-07 | Pause, Resume & safe Stop | `SendingEngineTests` | Pause halts next send, Resume continues remaining `Pending`, Stop finishes active send & marks unstarted `Cancelled` |
| T-08 | SMTP pre-DATA vs post-DATA disconnection | `SendingEngineTests` | Pre-DATA retries boundedly; post-DATA disconnect marks `Unknown` without auto-retry |
| T-09 | Authentication failure (`535`) | `SendingEngineTests` | Trips Circuit Breaker immediately and halts campaign |
| T-10 | Daily sending limit exceeded (`550 5.4.5`) | `SendingEngineTests` | Trips Circuit Breaker immediately and halts campaign; no account rotation |
| T-11 | Application crash & recovery | `CrashRecoveryTests` | Orphaned `Sending` becomes `Unknown`; `Accepted` never re-sent; `Pending` resumes cleanly |
| T-12 | Duplicate prevention | `CrashRecoveryTests` | Unique `(CampaignId, RecipientId)` and status guard block double-send |
| T-13 | DPAPI secret protection & log redaction | `SecurityTests` | Encrypted blob != plaintext/Base64; logs redact passwords and tokens |
| T-14 | Scale benchmarks (700 & 10,000 recipients) | `ScaleBenchmarkTests` | Import, SQLite persistence, and async mock dispatch complete quickly without blocking UI dispatcher |
| T-15 | Responsive UI / ViewModel async dispatch | `UiResponsivenessTests` | Importing and sending execute off UI thread and report progress cleanly |
