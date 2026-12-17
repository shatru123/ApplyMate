# ApplyMate AI

A candidate job-search and assisted-application workspace built with ASP.NET Core 10, PostgreSQL 17, Next.js 16, Google Gemini Interactions API, and a Chrome Manifest V3 autofill helper. It preserves a local-first compatibility mode and supports isolated candidate workspaces when authentication is enabled.

Human review and explicit approval are mandatory across every workflow: ApplyMate AI never fabricates candidate facts, never marks an application submitted automatically, and never submits forms or bypasses login/CAPTCHA protections.

---

## Key Capabilities

- **Candidate Accounts & Isolated Workspaces**: Email/password registration with mandatory email verification, HTTP-only session cookies, CSRF-protected writes, per-workspace EF Core query filters, isolated candidate data, one-time generated extension keys stored as hashes, secure password change/recovery, and session/key revocation.
- **Candidate Profile & Verification Queue**: Structured editing for contact links, summary, experience, skills, employment history, education, projects, achievements, certifications, work authorization, preferences, and voluntary compensation — with completeness scoring and a pending AI suggestions approval queue.
- **Resume Version Management & Tailored Exports**: PDF and DOCX upload (magic-byte verified, path-safe local storage outside web roots), layout-aware text extraction, Gemini or deterministic parsing, version tracking, vacancy-grounded tailored resume generation, markdown editing, and ATS-friendly **PDF** and **DOCX** export.
- **Google Gemini Interactions API Integration**: Server-side HTTP client targeting `/v1/interactions` (`gemini-4-hydrogen` default, configurable via `GEMINI_MODEL`), JSON-schema structured outputs, controlled retries, categorized error diagnostics, and PII-free token usage telemetry.
- **India-Focused Multi-Source Job Discovery**: Adapters for **Greenhouse**, **Lever**, **Ashby**, **SmartRecruiters**, **Remotive**, **Adzuna India**, and **Jooble India**, candidate-profile-derived search terms, deduplication, stale-job detection, and configurable recurring sync for each candidate workspace.
- **Transparent Multi-Factor Job Matching**: Configurable weighted scoring across required skills, preferred skills, experience/seniority, job title relevance, location, work mode (Remote/Hybrid/Onsite), employment type, notice period, and compensation notes — with clear explanations (never presented as hiring probabilities) plus Save/Dismiss/Restore workflows.
- **Application Pipeline & AI Assistant**: 12-stage configurable workflow (`Discovered` → `Withdrawn`), activity timeline events, follow-up task checklists, editable cover letters, screening question drafting with gap disclosures, recruiter outreach/follow-up/referral email drafts, and CSV/JSON exports.
- **Interview Preparation & Analytics**: Job- and resume-grounded Technical, Behavioral, System Design, Coding, Resume Deep-Dive, and Vacancy-Specific questions with STAR outlines, practice answer storage, AI answer evaluation, conversion analytics, and due reminders.
- **Account MFA**: Optional authenticator-app TOTP with encrypted secrets, replay-resistant codes, single-use recovery codes, and account-level lockout after repeated invalid codes.
- **Data Portability & Security**: Workspace-scoped browser-extension keys, exact extension-origin allowlisting, rate limiting, security headers, portable JSON backup export/import with verified resume attachments, retention cleanup, and phrase-confirmed workspace reset.
- **Chrome MV3 Extension**: Safe localhost-only profile/cover-letter loading, preview-before-fill, empty-field-only default, pre-filled & file-input protection, CAPTCHA/login blocker detection, and zero auto-submit behavior.

---

## Architecture & Tech Stack

See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for component boundaries and data flows.

- **Backend**: .NET 10 (`net10.0`), ASP.NET Core Minimal APIs, EF Core 10, Npgsql 10, `UglyToad.PdfPig` (PDF parsing & export), `DocumentFormat.OpenXml` (DOCX parsing & export).
- **Database**: PostgreSQL 17 (`postgres:17-alpine`) with EF Core migrations (`src/ApplyMate.Api/Persistence/Migrations/`).
- **Frontend**: Next.js 16 (App Router, standalone build), React 19, custom accessible CSS, Vitest + React Testing Library.
- **Extension**: Chrome Manifest V3 (`extension/`) + Node built-in test runner (`tests/extension/autofill.test.mjs`).
- **E2E Testing**: Playwright (`tests/e2e/`).

---

## Repository Structure

```text
ApplyMate/
├── .github/workflows/ci.yml        # GitHub Actions CI (API, Web, Extension, Compose)
├── docker-compose.yml              # Local Postgres 17 + API + Web stack (127.0.0.1)
├── .env.example                    # Environment variable template
├── docs/ARCHITECTURE.md            # System architecture and data-flow overview
├── extension/                      # Chrome Manifest V3 autofill extension + guide
├── src/
│   ├── ApplyMate.Api/              # ASP.NET Core 10 API, EF Core migrations, services
│   └── ApplyMate.Web/              # Next.js 16 11-module dashboard + Vitest tests
└── tests/
    ├── ApplyMate.Api.Tests/        # xUnit unit & integration tests
    ├── extension/                  # Extension DOM & safety tests
    └── e2e/                        # Playwright full-journey E2E suite
```

---

## Prerequisites

- **Docker Desktop / Docker Engine** with Docker Compose (for full containerized stack)
- **.NET 10 SDK** (`10.0.100+`, see `global.json`) for local API builds/tests
- **Node.js 22+** and npm for frontend development, extension tests, and Playwright E2E

---

## Quick Start with Docker Compose

1. Copy `.env.example` to `.env`:
   ```bash
   cp .env.example .env
   ```
2. Edit `.env` and optionally set `GEMINI_API_KEY` (obtain from [Google AI Studio](https://aistudio.google.com/app/apikey)). All core deterministic, storage, discovery, matching, application tracking, and export workflows still run without a Gemini key.
3. Build and start the stack:
   ```bash
   docker compose up -d --build
   ```
4. Verify services:
   - Dashboard: http://localhost:3000
   - API Health: http://localhost:5080/health (and `/health/live`, `/health/ready`)
   - OpenAPI Spec: http://localhost:5080/openapi/v1.json
5. Shut down cleanly (preserving database and resume volumes):
   ```bash
   docker compose down
   ```

---

## Environment Variables

| Variable | Default | Description |
| --- | --- | --- |
| `POSTGRES_PASSWORD` | `local-dev-password` | PostgreSQL password used by `postgres` and `api` containers |
| `GEMINI_API_KEY` | _(empty)_ | Server-side Gemini Developer API key (never exposed to browser/client code) |
| `GEMINI_MODEL` | `gemini-4-hydrogen` | Configured Gemini model identifier (must support Interactions API) |
| `GEMINI_BASE_URL` | `https://generativelanguage.googleapis.com/v1` | Gemini API base URL (`POST {BaseUrl}/interactions`) |
| `ADZUNA_APP_ID` / `ADZUNA_APP_KEY` | _(empty)_ | Optional server-side credentials for Adzuna India job search |
| `JOOBLE_API_KEY` | _(empty)_ | Optional India-specific Jooble REST API key |
| `APPLYMATE_REQUIRE_AUTHENTICATION` | `false` in Compose | Enable account authentication and workspace isolation. **Set `true` for all internet-facing deployments.** |
| `APPLYMATE_MFA_ENCRYPTION_KEY` | _(empty)_ | Optional Base64-encoded 32-byte AES key for TOTP secret encryption. Generate with `openssl rand -base64 32`; keep it stable across restarts and API replicas. |
| `JOB_DISCOVERY_ENABLED` | `true` | Enable periodic discovery for every configured candidate workspace |
| `JOB_DISCOVERY_INTERVAL_MINUTES` | `360` | Scheduled sync interval; accepted range is 15 minutes to 24 hours |
| `APPLYMATE_API_KEY` | _(empty)_ | Legacy local extension key. Authenticated multi-candidate workspaces should generate their own key from **Settings → Workspace Security**. |
| `APPLYMATE_EXTENSION_ID` | _(empty)_ | Exact 32-character Chrome extension ID allowed by API CORS |
| `APPLYMATE_WEB_ORIGIN` | _(empty)_ | Optional exact web origin for a non-default local dashboard port |
| `APPLYMATE_POSTGRES_PORT` / `APPLYMATE_API_PORT` / `APPLYMATE_WEB_PORT` | `5433` / `5080` / `3000` | Host ports; use `5434` / `5081` / `3001` for the disposable E2E stack |
| `APPLYMATE_PUBLIC_API_URL` | `http://localhost:5080` | API URL embedded in the dashboard; use `http://127.0.0.1:5081` for isolated E2E |

---


## Authenticator-App MFA

- Candidates can optionally enable time-based one-time passwords (TOTP) from **Settings → Workspace Security** using any compatible authenticator app. Enrollment requires the current password and confirmation of a valid authenticator code.
- Set `APPLYMATE_MFA_ENCRYPTION_KEY` to a Base64-encoded 32-byte key before enabling MFA. Generate it with `openssl rand -base64 32`. The API uses AES-256-GCM to encrypt TOTP secrets; only encrypted values are stored in PostgreSQL.
- Keep the same encryption key across all API replicas and restarts. Losing the key makes existing authenticator secrets unreadable; rotating it requires a planned secret re-encryption migration.
- Ten one-time recovery codes are displayed after enrollment or rotation. Store them securely; each code can be used once. Five consecutive invalid second-factor attempts lock MFA login for ten minutes.
- Login requires the password plus a current authenticator code or an unused recovery code. TOTP time steps cannot be replayed after successful use. Enabling or disabling MFA increments a persistent session version and invalidates older browser sessions; the current browser receives a refreshed session.

## Account Email Verification & Password Recovery

- Candidate registration creates an inactive account and sends an email-verification link. Candidate workspace endpoints and sign-in remain unavailable until that link is verified.
- Verification links are single-use, stored only as SHA-256 hashes, and expire after 24 hours. **Settings are not needed to resend:** the sign-in screen has a Resend verification action.
- Verification and password-reset emails have a persistent two-minute per-account cooldown in addition to IP-based API throttling. Repeated or concurrent requests do not rotate active links or send duplicate messages during the cooldown.
- Password-reset requests return the same public response for known, unknown, and cooldown-limited addresses. Reset links are single-use, stored as hashes, and expire after one hour.
- A successful password reset changes the password hash, revokes the workspace Chrome extension key, and invalidates previously issued browser sessions.
- Configure `RESEND_API_KEY`, `EMAIL_FROM_ADDRESS` (a sender/domain verified in Resend), and `EMAIL_PUBLIC_BASE_URL` in the API environment. The API sends transactional mail through Resend; the key stays server-side. Use the public dashboard URL without a path, for example `https://applymate.example`.
- For local development, point `EMAIL_PUBLIC_BASE_URL` to `http://localhost:3000`. An email provider and verified sender are still required to receive the actual link; registration is deliberately not auto-verified when mail delivery is unavailable.

## Database Setup & EF Core Migrations

Schema evolution is managed via EF Core migrations under `src/ApplyMate.Api/Persistence/Migrations/`:
- `20261212150803_InitialMvpSchema`
- `20261212150954_FullPlatformSchema`
- `20261216145000_EmailVerificationAndPasswordRecovery`
- `20261216162000_AccountEmailCooldowns`
- `20261216170000_AccountAuthenticatorMfa`

On startup, `DatabaseStartupService` retries PostgreSQL connectivity with backoff, automatically baselines legacy MVP databases without discarding existing rows, applies EF migrations, provisions workspace ownership columns and account tables, and seeds a compatibility local workspace. Existing single-user rows are assigned to that local workspace.

To add or apply migrations locally against the Compose PostgreSQL container (`localhost:5433`):
```bash
dotnet ef database update --project src/ApplyMate.Api/ApplyMate.Api.csproj
```

---

## Local Development (Without Containers for API/Web)

1. Start PostgreSQL:
   ```bash
   docker compose up -d postgres
   ```
2. Run the API (port `5080`):
   ```bash
   ConnectionStrings__ApplyMate="Host=localhost;Port=5433;Database=applymate;Username=applymate;Password=local-dev-password" \
   ASPNETCORE_URLS="http://127.0.0.1:5080" \
   dotnet run --project src/ApplyMate.Api/ApplyMate.Api.csproj
   ```
3. Run the Next.js Web App (port `3000`):
   ```bash
   cd src/ApplyMate.Web
   npm install
   NEXT_PUBLIC_API_URL=http://localhost:5080 npm run dev
   ```

---

## Job Source Configuration

Navigate to **Discover Jobs** in the dashboard (or `POST /api/v1/jobs/sources`) to configure public boards and India-wide aggregator feeds:
- **Greenhouse**: `boards.greenhouse.io/<slug>` -> provider `greenhouse`, slug `<slug>`
- **Lever**: `jobs.lever.co/<slug>` -> provider `lever`, slug `<slug>`
- **Ashby**: `jobs.ashbyhq.com/<slug>` -> provider `ashby`, slug `<slug>`
- **SmartRecruiters**: `jobs.smartrecruiters.com/<slug>` -> provider `smartrecruiters`, slug `<slug>`
- **Remotive**: Global remote tech feed -> provider `remotive`, optional keyword filter
- **Adzuna India**: Broad India job-ad index -> provider `adzuna`; configure `ADZUNA_APP_ID` and `ADZUNA_APP_KEY` on the API service (register at [Adzuna Developer](https://developer.adzuna.com/)).
- **Jooble India**: India job-search index -> provider `jooble`; configure `JOOBLE_API_KEY` on the API service (request an India key at [Jooble India API](https://in.jooble.org/api/about)).

ApplyMate uses provider APIs/feeds and does not scrape login-gated portals such as LinkedIn, Naukri, or Indeed. Job cards expose a source-verification state: an ATS-provider-domain match confirms the destination host belongs to the configured ATS, not the employer's legal identity. Aggregator listings are explicitly marked as requiring independent employer review. Candidates should open the original employer career page and verify the vacancy before sharing personal information or applying. Coverage depends on provider availability, API credentials, provider terms, and the sources each provider indexes; it is not exhaustive coverage of every Indian vacancy.

---

## Chrome Autofill Extension

See [extension/README.md](extension/README.md) for detailed instructions.

1. Open `chrome://extensions` and enable **Developer mode**.
2. Click **Load unpacked** and select the `extension/` folder.
3. For an authenticated multi-candidate deployment, sign in to ApplyMate, open **Settings → Workspace Security**, generate a workspace-scoped extension key, and enter it in the extension settings. The key grants access only to that candidate workspace.
4. Open a job application page, open the ApplyMate AI extension popup, click **Preview Fields**, review matched/manual items, and click **Fill Empty Fields**.
5. Manually upload your resume file, review all values, and submit the application yourself.

---

## Running Automated Tests

- **Backend Unit & Integration Tests (xUnit)**:
  ```bash
  dotnet test tests/ApplyMate.Api.Tests/ApplyMate.Api.Tests.csproj --configuration Release
  ```
- **Frontend Unit & Component Tests (Vitest + RTL)**:
  ```bash
  cd src/ApplyMate.Web && npm test
  ```
- **Chrome Extension Unit & DOM Safety Tests**:
  ```bash
  node --test tests/extension/autofill.test.mjs
  ```
- **End-to-End Playwright Suite (destructive; use a separate disposable Compose project)**:
  ```bash
  APPLYMATE_API_KEY="" APPLYMATE_EXTENSION_ID="" \
  APPLYMATE_POSTGRES_PORT=5434 APPLYMATE_API_PORT=5081 APPLYMATE_WEB_PORT=3001 \
  APPLYMATE_PUBLIC_API_URL=http://127.0.0.1:5081 \
  APPLYMATE_WEB_ORIGIN=http://127.0.0.1:3001 \
  docker compose -p applymate-e2e down -v --remove-orphans
  APPLYMATE_API_KEY="" APPLYMATE_EXTENSION_ID="" \
  APPLYMATE_POSTGRES_PORT=5434 APPLYMATE_API_PORT=5081 APPLYMATE_WEB_PORT=3001 \
  APPLYMATE_PUBLIC_API_URL=http://127.0.0.1:5081 \
  APPLYMATE_WEB_ORIGIN=http://127.0.0.1:3001 \
  docker compose -p applymate-e2e up -d --build
  cd tests/e2e
  npm ci
  npx playwright install chromium
  APPLYMATE_API_URL=http://127.0.0.1:5081 \
  APPLYMATE_WEB_URL=http://127.0.0.1:3001 \
  APPLYMATE_E2E_ISOLATED=true \
  APPLYMATE_ALLOW_DESTRUCTIVE_E2E=true \
  npm run test:e2e
  cd ../..
  docker compose -p applymate-e2e down -v --remove-orphans
  ```
  The E2E suite resets its workspace before running. It refuses the normal API/web ports and requires explicit opt-in flags. Never target your personal workspace.

---

## Data Backup & Restore

- **Workspace JSON Export/Import**: Use **Settings → Data Management** (`GET /api/v1/data/export` and `POST /api/v1/data/import`). Schema 1.1 embeds each original PDF/DOCX attachment as base64 and verifies its size and SHA-256 on restore. Portable resume attachments are limited to 60 MB per workspace export. Legacy 1.0 imports remain supported but cannot recreate original file bytes that were not included.
- **PostgreSQL Volume Backup**:
  ```bash
  docker compose exec -T postgres pg_dump -U applymate -d applymate > applymate-backup.sql
  ```
- **PostgreSQL Restore**:
  ```bash
  cat applymate-backup.sql | docker compose exec -T postgres psql -U applymate -d applymate
  ```

---

## Troubleshooting

- **API reports `Unavailable` on startup**: Check `docker compose logs api` and verify `postgres` is healthy (`docker compose ps`). `DatabaseStartupService` retries automatically and `/health/ready` returns `503` with diagnostics until migrations finish.
- **Gemini errors**: Check **AI Assistant** or `/api/v1/ai/status` for configuration and error categories (`GEMINI_NOT_CONFIGURED`, `GEMINI_AUTH_FAILED`, `GEMINI_MODEL_UNAVAILABLE`, `GEMINI_RATE_LIMITED`). Verify `GEMINI_API_KEY` and `GEMINI_MODEL` in `.env` and restart `api` (`docker compose up -d api`).
- **Extension cannot connect**: Ensure `APPLYMATE_EXTENSION_ID` matches the extension ID shown in `chrome://extensions`, `APPLYMATE_API_KEY` is set on the API, and the same key is entered in the extension's Settings drawer. Restart the API after changing `.env`.

---

## Known Limitations & Security Considerations

- **Scanned/Image-Only PDFs**: OCR is not enabled; upload text-based PDFs or DOCX files.
- **Public ATS Coverage**: Job discovery relies on boards publishing public JSON endpoints and explicit company slugs. Use `GET /api/v1/jobs/providers` (or the Discover Jobs badges) to inspect live provider readiness.
- **Account Lifecycle & Deletion**: Authenticated candidates can update passwords (`POST /api/v1/auth/password`) or permanently delete their account and workspace (`POST /api/v1/auth/delete` with current password and `DELETE MY ACCOUNT`).
- **Authentication Deployment Mode**: Compose defaults to the legacy local workspace for backward compatibility. Set `APPLYMATE_REQUIRE_AUTHENTICATION=true` and configure `APPLYMATE_WEB_ORIGIN` for shared or internet-facing deployments. Put the API and dashboard behind HTTPS, use strong database credentials, and restrict CORS to the exact dashboard and extension origins. In non-development deployments, ApplyMate always marks session cookies `Secure`, including when TLS terminates at a reverse proxy. Keep the public dashboard and email action URLs on HTTPS.
- **Account Verification Scope**: Candidate email ownership is verified before workspace access, one-time password recovery is supported, and optional authenticator-app MFA is available when the server encryption key is configured. Employer KYC is not included. Do not position this as a regulated identity-verification product.
- **Scheduled Discovery**: Periodic discovery runs inside the API process. PostgreSQL session-level advisory-lock leader election coordinates multiple API replicas: one replica owns the scheduler lease, heartbeats it during long cycles, and followers retry election when the leader disconnects. Non-PostgreSQL providers use a local-only fallback without cross-replica coordination.
- **Human Verification Required**: AI outputs (parsed fields, suggestions, cover letters, screening drafts, interview feedback) may contain gaps or uncertainties and must be reviewed before use.
