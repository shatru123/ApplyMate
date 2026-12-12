# ApplyMate AI — Architecture & Data Flow

## System Overview

ApplyMate AI is a local-first, single-user job-search and assisted-application platform composed of four layers:

1. **Web Dashboard (`src/ApplyMate.Web`)**: Next.js 16 + React 19 standalone app (`http://127.0.0.1:3000`) providing 11 workspace views (`Dashboard`, `My Profile`, `Resumes`, `Discover Jobs`, `Recommended Jobs`, `Saved Jobs`, `Applications`, `AI Assistant`, `Interview Prep`, `Analytics`, `Settings`).
2. **Backend API (`src/ApplyMate.Api`)**: ASP.NET Core 10 Minimal API (`http://127.0.0.1:5080`) handling persistence, resume extraction/export, job discovery/matching, application workflow enforcement, analytics, backup/restore, and server-side Gemini orchestration.
3. **Database & File Storage**: PostgreSQL 17 (`127.0.0.1:5433` in Compose) managed via EF Core migrations (`src/ApplyMate.Api/Persistence/Migrations/`) plus persistent local/volume storage (`Storage:ResumePath`, `/app/data/resumes` in Docker) outside any public web directory.
4. **Chrome MV3 Autofill Extension (`extension/`)**: Minimal-permission (`activeTab`, `scripting`, `storage`) extension scoped to `http://localhost:5080/*` and `http://127.0.0.1:5080/*` that reads the verified profile/applications and previews or fills empty fields only — never submitting forms, uploading files automatically, or bypassing login/CAPTCHA.

## Backend Modular Layout (`src/ApplyMate.Api`)

- `Domain/Entities.cs` & `Domain/Contracts.cs`: 13 domain entities (`CandidateProfile`, `CandidateSuggestion`, `ResumeDocument`, `TailoredResume`, `JobSource`, `DiscoveryRun`, `JobPosting`, `JobApplication`, `ApplicationEvent`, `FollowUpTask`, `InterviewPrepItem`, `WorkspaceSettings`, `AiUsageLog`) and request/response DTOs.
- `AppDbContext.cs` & `Persistence/DatabaseInitializer.cs`: EF Core DbContext and startup migration service (`DatabaseStartupService` + `DatabaseReadinessState`) with transient retry/backoff, clean-DB migrations, and legacy `EnsureCreated` baseline detection.
- `Infrastructure/`: `CorrelationIdMiddleware`, `SecurityHeadersMiddleware`, `WorkspaceAuthMiddleware` (constant-time `X-ApplyMate-Key` / `Bearer` check when `APPLYMATE_API_KEY` is configured), `ApiExceptionHandler`, and `ValidationHelpers` (email, safe `http`/`https` URLs, JSON validation, path-traversal boundary checks).
- `Services/Ai/`: `GeminiApiClient` (server-side HTTP client for Google Gemini Interactions API `POST /v1/interactions`), `AiPromptsAndSchemas` (9+ JSON-schema-enforced prompt templates with strict anti-fabrication rules), and `AiAssistantService` (safe usage/token telemetry without logging resume text or PII).
- `Services/Profile/` & `Services/Resumes/`: `ProfileService` (completeness scoring + suggestion approval queue), `ResumeTextExtractor` (magic-byte checks + layout-aware PdfPig PDF & OpenXML DOCX extraction), `ResumeProfileParser`, `ResumeService` (multi-version storage + grounded tailored resume generation), and `ResumeDocumentExporter` (ATS-friendly DOCX via `DocumentFormat.OpenXml` and pure-managed PDF via `PdfDocumentBuilder`).
- `Services/Jobs/`: `IJobSourceProvider` adapters (`GreenhouseJobProvider`, `LeverJobProvider`, `AshbyJobProvider`, `SmartRecruitersJobProvider`, `RemotiveJobProvider`), `SkillTaxonomy`, `JobDiscoveryService` (throttling, retries, `ExternalId`/`CanonicalKey`/`CanonicalUrl` deduplication, stale marking), and `JobMatchingService` (configurable multi-factor scoring + non-probability explanation).
- `Services/Applications/`: `ApplicationService` (12-stage configurable state machine, explicit human `Applied` confirmation, timeline `ApplicationEvent`s, follow-up tasks, CSV formula-safe export), `InterviewPrepService`, `AnalyticsService`, and `DataManagementService` (JSON backup export/import, retention cleanup, confirmation-gated reset).

## Key Data Flows

### 1. Resume Parsing & Fact Verification Boundary
1. User uploads `.pdf` or `.docx` -> API validates size (`<= 10 MB`), extension, magic bytes, and path safety inside `Storage:ResumePath`.
2. `ResumeTextExtractor` extracts text preserving line breaks and headings; image-only/scanned PDFs return a clear `400` diagnostic.
3. `ResumeProfileParser` uses Gemini Interactions API (when configured) or deterministic fallback to structure fields.
4. Extracted updates are queued as `Pending` `CandidateSuggestion` records rather than overwriting verified profile data silently (unless the caller explicitly requests direct apply).

### 2. Job Discovery & Matching
1. `JobDiscoveryService` polls enabled `JobSource` boards sequentially with polite throttling and transient retries.
2. Each posting is normalized (safe URL verification, `CanonicalUrl`, `CanonicalKey`, `SkillTaxonomy` extraction) and deduplicated.
3. `JobMatchingService` scores non-dismissed, non-stale postings across required skills, preferred skills, experience/seniority, title overlap, location, work mode, and employment type using `WorkspaceSettings.MatchingWeightsJson`.

### 3. Human-in-the-Loop Application & Extension Flow
1. Applications start in pre-submission stages (`Preparing`, `Saved`, `Interested`) and validate transitions via `AllowedStageTransitionsJson`.
2. Tailored resumes and cover letters use strictly verified facts and flag missing requirements in warnings; users edit and approve content before export or use.
3. In the browser, the Chrome extension previews field mappings, fills empty fields only, leaves file uploads and CAPTCHA/login gates to the candidate, and never clicks Submit.
