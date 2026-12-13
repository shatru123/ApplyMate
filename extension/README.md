# ApplyMate AI Chrome Extension (Manifest V3)

Local-first, human-reviewed autofill assistant for ApplyMate AI. Inspects visible job application fields on the active tab, previews safe matches against your local candidate profile and tracked applications, and fills approved fields without ever submitting forms.

## Installation

1. Start the local ApplyMate AI backend (`http://localhost:5080`) using Docker Compose or `dotnet run`.
2. Open Google Chrome (or another Chromium-based browser) and navigate to `chrome://extensions`.
3. Enable **Developer mode** (toggle in the top-right corner).
4. Click **Load unpacked** and select this repository's `extension/` directory.
5. Copy the extension ID shown on the extension card. Set it as `APPLYMATE_EXTENSION_ID` in the API's `.env` file, set a strong `APPLYMATE_API_KEY`, then restart the API.
6. Pin **ApplyMate AI Autofill** to your toolbar for quick access on job application tabs.

## Configuration

Click **Settings** inside the extension popup to configure:

- **Local ApplyMate API URL** (default: `http://localhost:5080`):
  - Restricted strictly to `http://localhost` or `http://127.0.0.1` so candidate data never leaves your local machine.
  - Note: Manifest host permissions are scoped to `http://localhost:5080/*` and `http://127.0.0.1:5080/*`.
- **Workspace API Key** (required for extension access):
  - Paste the same `APPLYMATE_API_KEY` configured on your ApplyMate API.
  - Stored locally in `chrome.storage.local` and sent only in the `X-ApplyMate-Key` request header to your local API.
- **Auto-preview on popup open** (default: enabled):
  - Safely previews matched fields, skipped fields, and manual gaps without modifying page inputs until you click **Fill empty fields**.

## Updating the Extension

After pulling new changes to `extension/`:

1. Open `chrome://extensions`.
2. Locate **ApplyMate AI Autofill** and click the **Reload** icon.
3. Re-open any active job application tab if needed, then open the extension popup.

## Supported ATS Patterns & Fields

ApplyMate uses ATS-agnostic label and attribute matching (`label[for]`, wrapping `<label>`, `aria-label`, `aria-labelledby`, `placeholder`, `autocomplete`, `name`, `id`, and ATS data attributes) with tailored support for:

- **Greenhouse** (`boards.greenhouse.io`, `job_application[...]` fields)
- **Lever** (`jobs.lever.co`, `urls[LinkedIn]`, `urls[GitHub]`, `urls[Portfolio]`)
- **Ashby** (`jobs.ashbyhq.com`, `_systemfield_*` attributes)
- **Workday** (`*.myworkdayjobs.com`, `data-automation-id` fields)
- **SmartRecruiters** and **Generic** HTML application forms

### Supported Profile & Application Fields

- `fullName`, `firstName`, `lastName`
- `email`, `phone`
- `headline` / current job title
- `location` / city / country (including safe `<select>` matching)
- `yearsExperience` (including unambiguous range dropdowns)
- `linkedInUrl`, `gitHubUrl`, `portfolioUrl`
- `workAuthorization` (conservative `<select>` matching; flags ambiguous options as **Needs manual selection**)
- `noticePeriod` / availability
- `expectedSalary`
- `summary` and prepared `coverLetter` from `GET /api/v1/applications` (filled **only** when explicitly selected and confirmed in the popup)

## Safety Guarantees

- **Minimum permissions only**: uses `activeTab`, `scripting`, and `storage`. No `<all_urls>`, no background web tracking, and no cookie access.
- **Local-only API communication**: API URL validation rejects remote hosts, credentials in URLs, and non-HTTP schemes.
- **Origin + key protection**: the API grants CORS only to the exact extension ID configured in `APPLYMATE_EXTENSION_ID`; extension-origin API requests fail closed unless `APPLYMATE_API_KEY` is configured and the same key is supplied.
- **Empty fields only by default**: existing user-entered values and user-selected dropdowns are preserved unless you explicitly opt into **Allow overwriting fields that already contain values** (unchecked by default and accompanied by a warning).
- **Never clicks Submit, Next, or Apply**: ApplyMate only updates form field values and dispatches standard `input`/`change`/`blur` events. You always review and submit manually.
- **Never auto-uploads files**: `<input type="file">` fields are skipped and reported under manual actions (`Resume file upload requires manual selection for security`).
- **Never bypasses CAPTCHAs or login gates**: detects reCAPTCHA / hCaptcha / Cloudflare Turnstile and password/sign-in gates, refuses to touch security fields, and prompts you to complete them manually.
- **Transparent reporting**: clearly lists filled/ready fields, protected skipped fields, missing profile fields, `<select>` options needing manual selection, and unidentified custom questions.

## Automated Tests

Run the extension's zero-dependency automated unit and DOM tests (Node.js 22+):

```bash
node --test tests/extension/autofill.test.mjs
```
