# ApplyMate AI

A local-first, single-user AI job-search and assisted-application workspace.

## MVP features
- PDF and DOCX resume upload, text extraction and editable profile parsing
- Optional Gemini-powered structured resume extraction and tailored cover-letter drafting
- PostgreSQL persistence using EF Core
- Public Greenhouse and Lever job-board discovery (configure company board slugs)
- Skill-based match scoring with an explanation and detected skill gaps
- Saved jobs and application pipeline
- Local Chrome extension to fill common form fields from the candidate profile
- Human approval is mandatory: the extension fills fields only; it never submits forms

## Build requirements
- .NET 10 SDK; the API uses EF Core 10 and Npgsql 10.
- PDF extraction uses the `PdfPig` package (0.1.16).
- Node.js 22+ for the Next.js 16 frontend.

## Run with Docker
1. Install Docker Desktop / Docker Engine with Compose and .NET 10 SDK for local builds.
2. Copy `.env.example` to `.env`.
3. Set `GEMINI_API_KEY` in `.env` (get a key from [Google AI Studio](https://aistudio.google.com/app/apikey)). Basic parsing still works without it.
4. Run `docker compose up --build`.
5. Open http://localhost:3000. API health: http://localhost:5080/health. OpenAPI: http://localhost:5080/openapi/v1.json.

Data persists in Docker volumes. Services bind to localhost only. This is a personal local MVP, not hardened for public hosting or multiple users.

## Configure job sources
In the dashboard, add the public Greenhouse or Lever board slug used by a company's career page. For example, if a board URL is `boards.greenhouse.io/acme`, its slug is `acme`. Search is limited to the boards you configure; it does not crawl LinkedIn, Naukri or Indeed.

## Chrome autofill extension
1. Open `chrome://extensions` and enable Developer mode.
2. Choose **Load unpacked** and select the `extension` folder.
3. Open a supported application form, choose the ApplyMate extension and select **Fill empty fields**.
4. Review every field and submit the application yourself.

The extension uses the local API at `http://localhost:5080`. It will not overwrite existing values or click Submit.

## Important limitations
- Scanned/image-only PDFs are not OCR-processed.
- Job coverage depends on the ATS boards that you configure and the public endpoints available for those boards.
- AI output must be checked for accuracy. The Gemini key is used only by the API container; never commit it or expose it in frontend code. Avoid sending sensitive identifiers to the AI provider.
- Authentication, a migration-managed production schema, and broad ATS-specific field adapters are required before any cloud/public deployment.
