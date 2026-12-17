# ApplyMate AI — Architecture & Data Flow

## System overview

ApplyMate AI is a multi-candidate job-search and assisted-application platform. It supports authenticated, workspace-isolated accounts for shared deployments and a local compatibility mode for trusted single-user development. Candidate review and explicit approval remain required: the product does not fabricate candidate facts, submit application forms, bypass login/CAPTCHA controls, or mark an application submitted without the candidate's confirmation.

| Layer | Responsibility |
| --- | --- |
| Web dashboard (src/ApplyMate.Web) | Next.js 16, React 19 and accessible workspace UI. The 11 views cover Dashboard, Profile, Resumes, Discover Jobs, Recommended Jobs, Saved Jobs, Applications, AI Assistant, Interview Prep, Analytics and Settings. |
| API (src/ApplyMate.Api) | ASP.NET Core 10 Minimal APIs for account security, tenant/workspace resolution, resume processing, discovery, matching, applications, AI workflows, analytics and data management. |
| Persistence and files | PostgreSQL 17 through EF Core migrations; resume and generated document files are stored under Storage:ResumePath, outside public web roots. Docker Compose mounts persistent volumes. |
| Browser extension (extension/) | Chrome Manifest V3 helper that previews field mappings and fills eligible empty form fields from a candidate workspace. It never submits forms or uploads files automatically. |

The local Compose defaults bind the dashboard, API and PostgreSQL ports to loopback. Those defaults are for local development, not a public deployment configuration.

## Backend modules

- **Domain and contracts:** Domain/Entities.cs, Domain/WorkspaceEntities.cs and Domain/Contracts.cs define candidate/workspace/account records, resumes, suggestions, job sources and postings, applications, timeline events, follow-up tasks, interview preparation, workspace settings and API DTOs.
- **Persistence:** AppDbContext.cs configures EF Core mappings, workspace-aware query filters and ownership checks. Persistence/DatabaseInitializer.cs applies migrations with PostgreSQL connectivity retry/readiness handling and maintains the legacy local-workspace compatibility path. Versioned migrations live in Persistence/Migrations/.
- **Infrastructure:** middleware and helpers provide correlation IDs, security headers, exception translation, authentication/workspace resolution, CSRF-header enforcement, URL and request validation, and safe storage-path handling.
- **Accounts and security:** AccountService owns registration, email verification, authentication, password recovery/change, account deletion, extension-key lifecycle and MFA state. MfaSecurity.cs contains TOTP and authenticated encryption primitives.
- **Profiles and resumes:** profile completeness and a candidate-approved suggestion queue; PDF/DOCX extraction; resume versioning; vacancy-grounded tailoring; ATS-friendly PDF and DOCX export.
- **Job discovery and matching:** provider adapters, query construction, normalization, deduplication, source diagnostics and stale-job handling; deterministic profile-to-vacancy scoring with an explanation and configurable weights.
- **Applications and career workflows:** the configurable 12-stage application state machine, explicit submission confirmation, activity timeline, follow-up tasks, interview preparation and conversion analytics.
- **AI:** server-side Gemini Interactions API client, schema-constrained prompts, candidate-grounded drafting and token/latency telemetry. AI suggestions remain reviewable and must be confirmed by the candidate.

## Workspace isolation and authentication

### Workspace resolution

An account owns a workspace. Workspace-owned records are queried in the context of the active workspace, and EF Core query filters and save-time ownership checks help prevent cross-workspace reads or modifications.

For authenticated requests, WorkspaceResolutionMiddleware validates the account ID, workspace claim and current authentication version against the account record before activating the workspace context. If the account has been deleted, the workspace claim no longer matches, or the authentication version has changed, the stale cookie is rejected.

The local compatibility mode is intended for a trusted local machine. Set APPLYMATE_REQUIRE_AUTHENTICATION=true for shared or internet-facing deployments. Do not expose the Compose default authentication setting as a public service.

### Cookie, request and extension protections

- The candidate session uses an HttpOnly cookie with SameSite=Lax and a 14-day expiry. Production/non-development deployments mark the cookie Secure, including when TLS terminates at a reverse proxy.
- Cookie-authenticated writes require the non-simple X-ApplyMate-Request: 1 header, in addition to same-site cookies and the configured exact-origin CORS policy.
- The Chrome extension uses a workspace-scoped API key. The raw key is shown once; the API stores only its hash. Generating a replacement revokes the previous key.
- Password changes, password resets, account deletion and MFA state transitions invalidate prior authentication state as appropriate.
- Authentication and sensitive account endpoints are rate-limited. Security events and errors should be investigated using correlation IDs without logging passwords, raw extension keys, TOTP secrets, recovery codes, resume text or other candidate PII.

### Email verification and password recovery

New candidate accounts must verify their email address before workspace access. Verification and password-reset tokens are random, single-use, stored as hashes and time-limited. Repeated verification and reset email requests have persistent per-account cooldowns; reset responses do not reveal whether an address is registered. Transactional email is sent through the configured Resend integration. Email API keys and sender configuration remain server-side.

### Authenticator-app MFA

MFA is optional and available only when the API is configured with APPLYMATE_MFA_ENCRYPTION_KEY, a Base64-encoded 32-byte key.

- Authenticator secrets are encrypted with AES-256-GCM and bound to the owning account through associated data.
- TOTP uses six-digit, 30-second codes with a bounded clock-drift window. A previously accepted time step cannot be reused.
- Ten recovery codes are generated at enrollment or rotation. Only hashes are persisted; each code is single-use and displayed once.
- Five consecutive invalid second-factor attempts lock MFA login for ten minutes.
- Enabling or disabling MFA increments a persistent session version so older browser sessions are rejected. The current browser is re-issued a session after the transition.
- Keep the encryption key stable across API replicas and restarts. Losing it makes existing authenticator secrets unreadable. Key rotation requires a planned re-encryption operation; simply replacing the environment variable is not a rotation procedure.

## Job discovery and matching

### Supported sources

The API supports public job feeds from:

- Greenhouse, Lever, Ashby and SmartRecruiters company boards. These require the company's public board slug.
- Remotive for global remote roles.
- Adzuna India and Jooble India aggregators when their server-side API credentials are configured.

Candidate skills, target job titles and headline can supply default search terms. Location and remote/work-mode preferences contribute to discovery and matching. Saved boards can be enabled, disabled, updated or removed from the Discover Jobs view. Provider readiness is exposed so candidates can distinguish a configured aggregator from one that still needs credentials.

ApplyMate uses public feeds/APIs and does not scrape login-gated portals such as LinkedIn, Naukri or Indeed. A matching ATS host verifies that the destination is on that provider's domain; it does not prove the employer's legal identity or guarantee that a vacancy is genuine. Aggregator listings require independent employer and vacancy review. Coverage depends on provider availability, credentials, terms and indexed sources; it is not an exhaustive index of every Indian vacancy.

### Discovery flow

1. A manual discovery request or scheduled workspace run builds queries from candidate-entered terms and enabled sources.
2. Provider adapters fetch and normalize public postings. Requests are throttled and transient failures are reported per provider.
3. Canonical URLs, canonical keys and provider external IDs are used to deduplicate results.
4. Successful source syncs update last-seen timestamps and stale state. Failed sources are reported rather than treated as proof that their jobs have closed.
5. Candidate matching scores required/preferred skills, experience/seniority, job-title relevance, location, work mode and employment type using workspace-configured weights. Scores describe alignment with the vacancy criteria, not hiring probability.

### Scheduler deployment constraint

Automatic discovery runs inside the API process, with a configurable interval from 15 minutes to 24 hours (default: 360 minutes). The service waits for database readiness before running. On PostgreSQL, replicas elect one scheduler leader through a session-level advisory lock. The leader holds that lock for its lifetime, checks the lease connection every 30 seconds (including during long workspace cycles), and followers retry election every 15 seconds. If the leader shuts down or loses its database session, PostgreSQL releases the lock so another replica can take over. Non-PostgreSQL providers use a local fallback and do not provide cross-replica coordination. Configure JOB_DISCOVERY_ENABLED and JOB_DISCOVERY_INTERVAL_MINUTES deliberately for the deployment.

## Resume, AI and application data flows

### Resume parsing and fact verification

1. A candidate uploads a PDF or DOCX file. The API checks the file type/signature, size, filename and storage boundary.
2. Text is extracted using layout-aware PDF/DOCX libraries. Image-only/scanned PDFs are not OCR-processed and return a clear diagnostic.
3. When Gemini is configured, structured extraction uses the server-side Interactions API; otherwise deterministic parsing can provide a fallback.
4. Extracted changes are presented as candidate profile suggestions. The candidate reviews and approves them before verified profile facts are changed.

### AI-assisted preparation

Prompts are grounded in the candidate's verified profile, resume and selected vacancy. Missing or uncertain facts are disclosed rather than invented. Cover letters, screening drafts, recruiter messages, tailored resume content and interview practice responses remain editable drafts until the candidate approves them.

### Application and extension flow

1. A candidate saves a job or prepares an application in a pre-submission stage.
2. The API validates stage changes against the workspace's configured transition rules and records activity events and follow-up tasks.
3. The candidate reviews tailored resume/cover-letter content, completes employer questions and uploads files manually.
4. The browser extension previews field mappings and, by default, fills only empty supported fields. It skips protected/pre-filled fields and file inputs, and stops at login/CAPTCHA barriers.
5. Only the candidate submits the employer's form and explicitly records the submitted stage in ApplyMate.

## Operational endpoints and configuration

- Liveness/readiness: /health/live and /health/ready. Readiness remains unavailable until database initialization/migrations complete.
- OpenAPI: /openapi/v1.json.
- Auth status: GET /api/v1/auth/status reports whether authentication is required, email delivery is available and MFA is configured.
- Job provider readiness: GET /api/v1/jobs/providers.
- Key server configuration includes PostgreSQL connection settings, APPLYMATE_REQUIRE_AUTHENTICATION, email sender/public URL configuration, APPLYMATE_MFA_ENCRYPTION_KEY, optional Gemini/Adzuna/Jooble credentials, exact web/extension origins, and scheduled discovery settings.

Never commit production secrets or populate client-side variables with server API keys. Use HTTPS, strong PostgreSQL credentials, exact CORS origins and durable database/file volumes for a shared deployment.

## Validation

GitHub Actions validates four jobs on pull requests to main:

1. **API:** .NET restore, build and xUnit integration/unit tests.
2. **Web:** Next.js/Vitest tests and production build.
3. **Extension:** JavaScript syntax and extension DOM/safety tests.
4. **Compose/E2E:** disposable PostgreSQL/API/Web stack, EF migrations/readiness, profile persistence across API restart, Playwright user journeys and test-volume cleanup.

Run destructive Playwright scenarios only against the isolated E2E Compose project. Do not point that suite at a candidate's local or production workspace.
