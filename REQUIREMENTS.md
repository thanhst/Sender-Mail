# REQUIREMENTS.md — Email Automation Studio

## 1. Functional Requirements

### FR-01: Core Sending Model
- **FR-01.1**: Send one independent MIME email per eligible recipient. **Never** use BCC for bulk sending.
- **FR-01.2**: Zero AI API usage during runtime or background processing.
- **FR-01.3**: Fully local desktop execution with SQLite storage and no external backend dependency.

### FR-02: Recipient Management & Import
- **FR-02.1**: Import from `.xlsx`, `.xls`, `.csv`, and `.txt`.
- **FR-02.2**: Support selecting a specific worksheet or scanning all worksheets in a workbook.
- **FR-02.3**: Auto-detect email addresses anywhere in cells (no fixed header/column structure required).
- **FR-02.4**: Split and extract multiple email addresses from a single cell.
- **FR-02.5**: Deduplicate emails (case-insensitive) and validate format; preview valid, duplicate, invalid, and suppressed records before confirming import.
- **FR-02.6**: Interactive column mapping to standard fields (`EmailAddress` required, `CustomerName`, `CompanyName`, `Department`, `Position`, `PhoneNumber`, `Country`, `GroupName`, `Notes`, `AttachmentPath`) plus arbitrary `CustomFields`.
- **FR-02.7**: Persist `SourceWorksheet`, `SourceRow`, and `SourceColumn` for every imported recipient.
- **FR-02.8**: Full DataGrid management: add, inline edit, multi-select delete, undo delete (before sending starts), search, sort, multi-criteria filtering (domain, company, country, group, status), export to `.xlsx` or `.csv`, and suppression/opt-out list management.

### FR-03: Email Composer & Personalisation
- **FR-03.1**: Fields: `SenderName`, `SenderEmail`, `ReplyTo`, `Subject`, `Body` (Plain Text & HTML), `Signature`, and reusable `EmailTemplate` library.
- **FR-03.2**: Rich Text Editor with formatting toolbar and raw HTML toggle.
- **FR-03.3**: Variable substitution in Subject and Body: `{{CustomerName}}`, `{{CompanyName}}`, `{{Department}}`, `{{Position}}`, `{{Email}}`, `{{SenderName}}`, `{{Date}}`, and Excel `CustomFields`.
- **FR-03.4**: Configurable default fallback values for missing fields (e.g., `CustomerName` -> `"Customer"`).
- **FR-03.5**: Live per-recipient preview and per-recipient Subject/Body overrides.

### FR-04: Attachment Management
- **FR-04.1**: Add, remove, inspect metadata, and Drag & Drop attachments.
- **FR-04.2**: Support Global Attachments (all recipients) and Per-Recipient Attachments (manual or mapped from Excel).
- **FR-04.3**: Compute total email size (message + attachments), validate file existence before sending, and warn when exceeding provider size limits (e.g., 25 MB).

### FR-05: Email Provider Configuration
- **FR-05.1**: Provider abstraction supporting `SmtpEmailProvider`, `GmailApiEmailProvider`, `MockEmailProvider`, and future `AmazonSesEmailProvider` / `MicrosoftGraphEmailProvider`.
- **FR-05.2**: Multiple SMTP profiles with `ProfileName`, `EmailAddress`, `DisplayName`, `Host`, `Port`, `Username`, DPAPI-encrypted `Password`, `AuthenticationType`, `SecurityMode` (`SslTls`, `StartTls`, `None`), `TimeoutSeconds`, plus Gmail/Outlook/Custom presets.
- **FR-05.3**: Non-sending `TestConnectionAsync` reporting 4 stages independently: DNS resolution, TCP connection, TLS handshake, Authentication.
- **FR-05.4**: Gmail API Desktop OAuth 2.0 browser sign-in with minimal `gmail.send` scope, secure token storage, sign-out/revoke, in-app Google Cloud setup guide, and explicit quota limitation notices.

### FR-06: Email Sending Engine & Circuit Breaker
- **FR-06.1**: Async sequential sending by default with Start, Pause, Resume, Stop, Dry Run, Send Test Email, Send Selected, Send All Eligible.
- **FR-06.2**: Configurable interval delay, session/daily sending limits, connection reuse, and timeout.
- **FR-06.3**: Safe Stop completes the active in-flight transaction and saves actual status without `Thread.Abort`.
- **FR-06.4**: Circuit Breaker stops campaign immediately on quota exhaustion (e.g., `550 5.4.5 Daily user sending limit exceeded`) or critical auth failures (`535`, `534`, `invalid_grant`).
- **FR-06.5**: Respect `Retry-After` headers and transient network backoff (bounded retries); never auto-switch accounts; never auto-retry `Unknown` post-DATA disconnects.

### FR-07: Persistent Queue, Recovery & UI
- **FR-07.1**: SQLite persistence for Campaigns, Recipients, Templates, Profiles, SuppressionList, CampaignItems (`Pending`, `Sending`, `Accepted`, `Failed`, `Skipped`, `Cancelled`, `Unknown`), and Logs.
- **FR-07.2**: Distinguish `Accepted` vs `Delivered`. Prevent duplicates via `(CampaignId, RecipientId)` uniqueness and state checks.
- **FR-07.3**: Crash recovery marks interrupted `Sending` rows as `Unknown` and requires manual confirmation before re-sending `Unknown` rows.
- **FR-07.4**: Modern WPF UI with Dashboard, Recipients, Compose, Connections, Sending Monitor, History & Logs, Light/Dark themes, First-run Setup Wizard, and responsive behavior up to 10,000+ recipients.

## 2. Non-Functional Requirements
- **Security**: DPAPI encryption (`CurrentUser`), strict TLS validation, log redaction, zero hardcoded credentials.
- **Performance**: Import and render 10,000 recipients without freezing the UI thread.
- **Portability**: Windows 10/11 x64 self-contained / portable ready (Release build gated on user approval).
