# ARCHITECTURE.md — Email Automation Studio

## 1. Technology Stack Comparison & Selection

| Criterion | WPF (.NET 8 LTS) — **Selected** | WinUI 3 (.NET 8 LTS) |
|---|---|---|
| Windows 10/11 Deployment | Built into `Microsoft.WindowsDesktop.App`; trivial self-contained xcopy portable `.exe` or Setup.exe; zero Windows App SDK installer | Requires Windows App SDK runtime / MSIX or bootstrapper; higher packaging friction on clean Windows 10 machines |
| UI Performance & DataGrid | Mature virtualized `DataGrid` handles 10,000+ rows smoothly; native Drag & Drop, `RichTextBox` + `WebBrowser` preview | CommunityToolkit DataGrid is lighter but less feature-complete for inline editing & multi-column virtualization |
| Ecosystem & Offline Build | Fully supported in `.NET 8.0.103` SDK and cached NuGet packages | Needs extra WindowsAppSDK NuGet/MSIX build tooling |
| Maintainability | Clean MVVM with `CommunityToolkit.Mvvm` 8.0.0, XAML ResourceDictionaries for Light/Dark themes | Also MVVM, but tighter coupling to WinAppSDK versions |

### Core Libraries Selected
- **Runtime**: `.NET 8.0 LTS` (`net8.0` for Core/Infrastructure/Tests, `net8.0-windows` for WPF UI)
- **Email & MIME**: `MailKit 4.10.0` + `MimeKit 4.10.0` (async SMTP, exact `SmtpCommandException` status codes & enhanced codes, connection reuse, STARTTLS/SSL/TLS)
- **Gmail API**: `Google.Apis.Auth 1.63.0` (OAuth 2.0 loopback browser flow, `UserCredential`, token refresh) + Gmail REST v1 `users/me/messages/send` over `HttpClient` using `MimeMessage` base64url encoding
- **Spreadsheets & Delimited Files**: Pure .NET OpenXML (`.xlsx` read/write via `ZipArchive` + `System.Xml.Linq`), pure .NET BIFF8 OLE2 (`.xls` reader), and RFC-4180 `.csv`/`.txt` parser/writer (zero external NuGet bloat, streaming-friendly)
- **Persistence**: `Microsoft.Data.Sqlite 8.0.34` + `Dapper 2.1.35` (WAL mode, parameterized SQL, zero external DB server)
- **Security**: `System.Security.Cryptography.ProtectedData 9.0.1` (Windows DPAPI `DataProtectionScope.CurrentUser`)
- **Diagnostics & DNS**: `DnsClient 1.6.1`, `Microsoft.Extensions.Logging 8.0.2` + custom thread-safe rolling file logger with secret redaction
- **Testing**: `xUnit 2.4.1`, `Microsoft.NET.Test.Sdk 17.2.0`

## 2. Layered Solution Architecture

```text
EmailAutomationStudio.sln
├── src/
│   ├── EmailAutomationStudio.Core/            # Domain entities, enums, interfaces, pure services
│   │   ├── Models/                            # Recipient, Campaign, CampaignItem, EmailTemplate, ProviderProfile, SendResult
│   │   ├── Abstractions/                      # IEmailProvider, ICampaignStore, ISecretStore, IRecipientImporter, etc.
│   │   └── Services/                          # TemplateRenderer, EmailValidator, ErrorClassifier, SendingEngine, CircuitBreaker
│   ├── EmailAutomationStudio.Infrastructure/  # Concrete implementations (no UI dependency)
│   │   ├── Persistence/                       # SqliteConnectionFactory, SqliteSchemaInitializer, SqliteCampaignStore, SqliteRecipientRepository
│   │   ├── Security/                          # DpapiSecretStore, SecretRedactor
│   │   ├── ImportExport/                      # XlsxWorksheetReader, XlsBiff8Reader, CsvTxtReader, RecipientImporter, RecipientExporter
│   │   ├── Providers/                         # SmtpEmailProvider (MailKit), GmailApiEmailProvider, MockEmailProvider
│   │   └── Logging/                           # RollingFileLoggerProvider
│   └── EmailAutomationStudio.Desktop/         # WPF MVVM Application
│       ├── Themes/                            # LightTheme.xaml, DarkTheme.xaml, Controls.xaml
│       ├── ViewModels/                        # MainViewModel, DashboardViewModel, RecipientsViewModel, ComposeViewModel, ConnectionsViewModel, MonitorViewModel, HistoryViewModel, SetupWizardViewModel
│       ├── Views/                             # UserControls & Dialogs (ImportPreviewDialog, SetupWizardWindow, etc.)
│       └── Services/                          # ThemeService, DialogService, AppDataPaths
└── tests/
    └── EmailAutomationStudio.Tests/           # xUnit automated tests (unit, integration, 700 & 10,000 benchmarks)
```

## 3. SQLite Database Schema

All tables live in `%LocalAppData%\EmailAutomationStudio\studio.db` (configurable for tests/portable mode) with `PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;`.

- **`Recipients`**: `Id` (TEXT PK), `EmailAddress` (TEXT NOT NULL), `NormalizedEmail` (TEXT NOT NULL UNIQUE), `CustomerName`, `CompanyName`, `Department`, `Position`, `PhoneNumber`, `Country`, `GroupName`, `Notes`, `CustomFieldsJson`, `OverrideSubject`, `OverrideBody`, `AttachmentPathsJson`, `SourceWorksheet`, `SourceRow` (INTEGER), `SourceColumn`, `CreatedAt`, `UpdatedAt`.
- **`SuppressionList`**: `Id` (TEXT PK), `NormalizedEmail` (TEXT NOT NULL UNIQUE), `Reason`, `Source`, `CreatedAt`.
- **`EmailTemplates`**: `Id` (TEXT PK), `Name`, `Subject`, `BodyHtml`, `BodyText`, `IsHtml` (INTEGER), `Signature`, `FallbackValuesJson`, `UpdatedAt`.
- **`ProviderProfiles`**: `Id` (TEXT PK), `ProfileName`, `ProviderType` (`Smtp` | `GmailApi` | `Mock`), `EmailAddress`, `DisplayName`, `ReplyTo`, `Host`, `Port`, `Username`, `EncryptedSecret` (TEXT — DPAPI protected, never plain/Base64), `AuthType`, `SecurityMode`, `TimeoutSeconds`, `DailyLimit`, `SendIntervalMs`, `IsDefault`, `UpdatedAt`.
- **`Campaigns`**: `Id` (TEXT PK), `Name`, `TemplateId`, `ProfileId`, `SubjectSnapshot`, `BodyHtmlSnapshot`, `BodyTextSnapshot`, `IsHtml`, `SignatureSnapshot`, `GlobalAttachmentsJson`, `FallbackValuesJson`, `Status` (`Draft` | `Running` | `Paused` | `Stopped` | `Completed` | `HaltedByCircuitBreaker`), `StopReason`, `IsDryRun` (INTEGER), `SendIntervalMs`, `MaxBatchLimit`, `CreatedAt`, `StartedAt`, `CompletedAt`.
- **`CampaignItems`**: `Id` (TEXT PK), `CampaignId` (TEXT FK), `RecipientId` (TEXT FK), `RecipientEmail`, `Status` (`Pending` | `Sending` | `Accepted` | `Failed` | `Skipped` | `Cancelled` | `Unknown`), `AttemptCount`, `LastSmtpCode`, `LastErrorCategory`, `LastErrorMessage`, `ProviderMessageId`, `IsUnknownConfirmedForRetry` (INTEGER), `SentAt`, `UpdatedAt`, `UNIQUE(CampaignId, RecipientId)`.
- **`CampaignLogs`**: `Id` (INTEGER PK AUTOINCREMENT), `CampaignId`, `RecipientId`, `RecipientEmail`, `Level`, `EventType`, `Status`, `SmtpCode`, `Message`, `CreatedAt`.

## 4. Sending Engine State Machine & Circuit Breaker

```text
[Pending] --(claim & persist)--> [Sending]
   │                                │
   │                    ┌───────────┼───────────────────┐
   │                    ▼           ▼                   ▼
   │               [Accepted]  [Failed]            [Unknown]
   │              (250 / 200)  (5xx / bad addr)   (drop after DATA or crash)
   │
   ├──(Suppressed / Invalid / Missing File)──> [Skipped]
   └──(User Stop before claim)───────────────> [Cancelled]
```

### Error Classification Policy
1. **QuotaExceeded** (`550 5.4.5`, `550 5.7.1` daily limit, `452`/`552` quota phrases, Gmail `dailyLimitExceeded` / `userRateLimitExceeded` / `429`): **Trip Circuit Breaker -> Halt Campaign immediately**, persist `HaltedByCircuitBreaker`, never rotate accounts.
2. **AuthenticationFailure** (`535`, `534`, `530`, OAuth `invalid_grant` / `401`): **Trip Circuit Breaker -> Halt Campaign immediately**.
3. **Throttling / RateLimit** (`421`, `450`, `451`, HTTP `429` with `Retry-After`): Wait `Retry-After` (bounded) or backoff; trip circuit breaker after consecutive throttle failures.
4. **TransientNetworkBeforeData**: Bounded retry (configurable, default 2 attempts) with exponential backoff.
5. **AmbiguousDisconnectAfterData** / **Crash while `Sending`**: Mark item `Unknown`. Excluded from automatic retry; requires explicit operator confirmation before re-sending.
6. **PermanentRecipientError** (`550 5.1.1` User Unknown, `553` Mailbox syntax): Mark recipient `Failed`, record SMTP code & message, proceed to next recipient.
