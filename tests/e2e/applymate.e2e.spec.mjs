import { test, expect } from "@playwright/test";
import http from "node:http";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { PDFDocument, StandardFonts } from "pdf-lib";
import { Document, Packer, Paragraph, TextRun } from "docx";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const REPO_ROOT = path.resolve(__dirname, "../..");
const API_URL = process.env.APPLYMATE_API_URL;
if (!API_URL) {
  throw new Error("APPLYMATE_API_URL must point to a disposable E2E API instance (never the normal workspace).");
}
const apiEndpoint = new URL(API_URL);
if (!["localhost", "127.0.0.1"].includes(apiEndpoint.hostname) || !apiEndpoint.port || apiEndpoint.port === "5080") {
  throw new Error("Destructive E2E tests only accept a local disposable API on an explicit non-default port (for example 5081).");
}
const SCREENSHOT_DIR =
  process.env.APPLYMATE_SCREENSHOT_DIR ||
  path.join(REPO_ROOT, "tests/e2e/screenshots");

fs.mkdirSync(SCREENSHOT_DIR, { recursive: true });

async function buildSamplePdfBuffer() {
  const pdfDoc = await PDFDocument.create();
  const page = pdfDoc.addPage([612, 792]);
  const font = await pdfDoc.embedFont(StandardFonts.Helvetica);
  const lines = [
    "Elena Vance",
    "elena.vance@example.com | +1 555-314-1592 | Austin, TX",
    "Senior .NET Distributed Systems Engineer",
    "EXPERIENCE",
    "CloudScale Systems - Senior Backend Engineer (2020 - Present)",
    "Built C#, ASP.NET Core, PostgreSQL, Docker, and Redis services.",
    "EDUCATION",
    "B.S. Computer Science, University of Texas (2018)"
  ];
  let y = 740;
  for (const line of lines) {
    page.drawText(line, { x: 48, y, size: 11, font });
    y -= 20;
  }
  return Buffer.from(await pdfDoc.save());
}

async function buildSampleDocxBuffer() {
  const doc = new Document({
    sections: [
      {
        children: [
          new Paragraph({ children: [new TextRun({ text: "Elena Vance", bold: true })] }),
          new Paragraph("Senior .NET & React Platform Engineer"),
          new Paragraph("Skills: C#, .NET, ASP.NET Core, PostgreSQL, TypeScript, React, Docker"),
          new Paragraph("Projects: ApplyMate AI local job search platform")
        ]
      }
    ]
  });
  return Packer.toBuffer(doc);
}

function startMockAtsFormServer() {
  let submitCount = 0;
  const server = http.createServer((req, res) => {
    if (req.url === "/submit" && req.method === "POST") {
      submitCount++;
      res.writeHead(200, { "Content-Type": "text/plain" });
      res.end("submitted");
      return;
    }

    res.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
    res.end(`<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <title>Senior .NET Backend Engineer - CloudScale Corp</title>
  <style>
    body { font-family: system-ui, sans-serif; max-width: 640px; margin: 32px auto; padding: 16px; background: #f8fafc; color: #0f172a; }
    label { display: block; margin: 12px 0; font-weight: 600; font-size: 14px; }
    input, textarea, select { display: block; width: 100%; padding: 8px 10px; margin-top: 4px; border: 1px solid #cbd5e1; border-radius: 6px; box-sizing: border-box; }
    button { margin-top: 16px; padding: 10px 18px; background: #2563eb; color: #fff; border: 0; border-radius: 6px; font-weight: 700; }
  </style>
</head>
<body>
  <h1>Senior .NET Backend Engineer</h1>
  <p>CloudScale Corp · Remote</p>
  <form id="ats-form" action="/submit" method="post">
    <label>Full Name <input id="full_name" name="fullName" type="text" /></label>
    <label>Email Address <input id="email" name="email" type="email" /></label>
    <label>Phone Number <input id="phone" name="phone" type="tel" /></label>
    <label>Current Title <input id="headline" name="headline" type="text" /></label>
    <label>LinkedIn URL <input id="linkedin" name="linkedin" type="url" /></label>
    <label>Location <input id="location" name="location" type="text" /></label>
    <label>Candidate Existing Note (Do Not Overwrite)
      <input id="existing_note" name="additional_notes" type="text" value="User typed custom note" />
    </label>
    <label>Resume PDF Upload <input id="resume_file" name="resume" type="file" /></label>
    <label>Cover Letter <textarea id="cover_letter" name="coverLetter"></textarea></label>
    <button id="submit_btn" type="submit">Submit Application</button>
  </form>
  <script>
    window.__submitAttempts = 0;
    document.getElementById("ats-form").addEventListener("submit", function (e) {
      e.preventDefault();
      window.__submitAttempts++;
    });
  </script>
</body>
</html>`);
  });

  return new Promise((resolve) => {
    server.listen(0, "127.0.0.1", () => {
      const addr = server.address();
      resolve({
        url: `http://127.0.0.1:${addr.port}/`,
        getSubmitCount: () => submitCount,
        close: () => new Promise((r) => server.close(r))
      });
    });
  });
}

test.describe("ApplyMate AI Complete End-to-End Journeys", () => {
  test("Journeys A through G + Extension Safety + Responsive Screens", async ({ page, request }) => {
    if (process.env.APPLYMATE_E2E_ISOLATED !== "true" ||
        process.env.APPLYMATE_ALLOW_DESTRUCTIVE_E2E !== "true") {
      throw new Error("This suite resets its workspace. Set APPLYMATE_E2E_ISOLATED=true and APPLYMATE_ALLOW_DESTRUCTIVE_E2E=true only for the disposable compose stack.");
    }

    const consoleErrors = [];
    const pageErrors = [];
    const server500s = [];

    page.on("console", (msg) => {
      if (msg.type() === "error") consoleErrors.push(msg.text());
    });
    page.on("pageerror", (err) => pageErrors.push(err.message));
    page.on("response", (res) => {
      if (res.status() >= 500) server500s.push(`${res.status()} ${res.url()}`);
    });

    // Clean workspace state before running E2E journeys
    const resetRes = await request.post(`${API_URL}/api/v1/data/reset`, {
      data: { confirm: true, confirmationPhrase: "DELETE ALL LOCAL DATA" }
    });
    expect(resetRes.ok()).toBeTruthy();

    await page.setViewportSize({ width: 1440, height: 900 });
    await page.goto("/");

    // Verify API & DB connected
    await expect(page.getByTestId("health-pill")).toContainText("API & DB Connected");
    await expect(page.getByTestId("view-dashboard")).toBeVisible();
    await page.screenshot({ path: path.join(SCREENSHOT_DIR, "01-dashboard.png"), fullPage: true });

    // =========================================================================
    // JOURNEY A: Onboarding — Profile setup, PDF & DOCX resume upload, suggestion approval
    // =========================================================================
    await page.getByTestId("nav-profile").click();
    await expect(page.getByTestId("view-profile")).toBeVisible();

    await page.getByTestId("profile-fullname-input").fill("Elena Vance");
    await page.getByTestId("profile-email-input").fill("elena.vance@example.com");
    await page.getByTestId("profile-linkedin-input").fill("https://linkedin.com/in/elenavance");

    await page.getByTestId("profile-tab-preferences").click();
    await page.getByTestId("profile-headline-input").fill("Senior .NET Backend Engineer");
    await page.getByTestId("profile-years-input").fill("7");
    await page.getByTestId("profile-summary-input").fill(
      "Distributed systems engineer with 7 years building C#, ASP.NET Core, and PostgreSQL backends."
    );

    await page.getByTestId("profile-tab-skills").click();
    for (const skill of ["C#", ".NET", "ASP.NET Core", "PostgreSQL", "Docker"]) {
      await page.getByTestId("add-skill-input").fill(skill);
      await page.getByTestId("add-skill-btn").click();
    }

    await page.getByTestId("profile-tab-experience").click();
    await page.getByTestId("add-employment-btn").click();
    await page.locator('[data-testid="employment-card-0"] input').first().fill("CloudScale Systems");

    await page.getByTestId("save-profile-btn").click();
    await expect(page.getByTestId("toast-success").first()).toBeVisible();
    await page.screenshot({ path: path.join(SCREENSHOT_DIR, "02-profile.png"), fullPage: true });

    // Upload PDF and DOCX resumes without silently overwriting verified profile
    await page.getByTestId("nav-resumes").click();
    await expect(page.getByTestId("view-resumes")).toBeVisible();

    const pdfBuf = await buildSamplePdfBuffer();
    await page.getByTestId("resume-version-label-input").fill("Backend Lead Resume (PDF)");
    await page.getByTestId("resume-target-role-input").fill("Senior .NET Engineer");
    await page.getByTestId("resume-make-primary-checkbox").check();
    await page.getByTestId("resume-file-input").setInputFiles({
      name: "elena-vance-resume.pdf",
      mimeType: "application/pdf",
      buffer: pdfBuf
    });
    await page.getByTestId("upload-resume-btn").click();
    await expect(page.getByText("elena-vance-resume.pdf").first()).toBeVisible();

    const docxBuf = await buildSampleDocxBuffer();
    await page.getByTestId("resume-version-label-input").fill("Fullstack Resume (DOCX)");
    await page.getByTestId("resume-file-input").setInputFiles({
      name: "elena-vance-resume.docx",
      mimeType: "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
      buffer: docxBuf
    });
    await page.getByTestId("upload-resume-btn").click();
    await expect(page.getByText("elena-vance-resume.docx").first()).toBeVisible();
    await page.screenshot({ path: path.join(SCREENSHOT_DIR, "03-resumes.png"), fullPage: true });

    // Review extracted suggestion if generated
    await page.getByTestId("nav-profile").click();
    await page.getByTestId("profile-tab-suggestions").click();
    const approveBtn = page.locator('[data-testid^="approve-suggestion-"]').first();
    if ((await approveBtn.count()) > 0) {
      await approveBtn.click();
      await expect(page.getByTestId("toast-success").first()).toBeVisible();
    }

    // =========================================================================
    // JOURNEY B: Job Discovery — Configure source boards, seed realistic jobs, search/filter, save
    // =========================================================================
    await page.getByTestId("nav-discover").click();
    await expect(page.getByTestId("view-discover")).toBeVisible();

    await page.getByTestId("source-provider-select").selectOption("greenhouse");
    await page.getByTestId("source-slug-input").fill("cloudscale");
    await page.getByTestId("source-name-input").fill("CloudScale Careers");
    await page.getByTestId("add-source-btn").click();
    await expect(page.getByText("CloudScale Careers").first()).toBeVisible();

    // Seed two realistic deterministic vacancies via workspace backup import so E2E is immune to external internet flakiness
    const strongJobId = "11111111-1111-4111-8111-111111111101";
    const weakJobId = "22222222-2222-4222-8222-222222222202";
    const importRes = await request.post(`${API_URL}/api/v1/data/import`, {
      data: {
        schemaVersion: "1.0",
        jobPostings: [
          {
            id: strongJobId,
            externalId: "greenhouse:cloudscale:101",
            source: "greenhouse",
            company: "CloudScale Corp",
            title: "Senior .NET Backend Engineer",
            location: "Remote - US",
            url: "https://boards.greenhouse.io/cloudscale/jobs/101",
            canonicalUrl: "https://boards.greenhouse.io/cloudscale/jobs/101",
            canonicalKey: "cloudscale corp|senior net backend engineer|https://boards.greenhouse.io/cloudscale/jobs/101",
            description: "Requirements: 5+ years with C#, .NET, ASP.NET Core, PostgreSQL, Docker. Nice to have: Kubernetes. Remote Full-time. $165,000 - $195,000.",
            isRemote: true,
            workMode: "Remote",
            employmentType: "Full-time",
            experienceLevel: "Senior",
            minYearsExperience: 5,
            compensationText: "$165,000 - $195,000",
            skills: ["C#", ".NET", "ASP.NET Core", "PostgreSQL", "Docker"],
            preferredSkills: ["Kubernetes"],
            linkStatus: "Valid"
          },
          {
            id: weakJobId,
            externalId: "lever:mobilelabs:202",
            source: "lever",
            company: "MobileLabs",
            title: "Principal iOS Designer",
            location: "Berlin, Germany",
            url: "https://jobs.lever.co/mobilelabs/202",
            canonicalUrl: "https://jobs.lever.co/mobilelabs/202",
            canonicalKey: "mobilelabs|principal ios designer|https://jobs.lever.co/mobilelabs/202",
            description: "Onsite Berlin contract role requiring Swift and Figma.",
            isRemote: false,
            workMode: "Onsite",
            employmentType: "Contract",
            experienceLevel: "Staff/Lead",
            minYearsExperience: 10,
            skills: ["Swift", "Figma"],
            preferredSkills: [],
            linkStatus: "Valid"
          }
        ]
      }
    });
    expect(importRes.ok()).toBeTruthy();

    await page.getByTestId("refresh-workspace-btn").click();
    await expect(page.getByTestId(`discover-job-${strongJobId}`)).toBeVisible();
    await page.getByTestId("discover-search-input").fill("Senior .NET");
    await expect(page.getByTestId(`discover-job-${strongJobId}`)).toBeVisible();
    await page.getByTestId(`save-job-btn-${strongJobId}`).click();
    await page.getByTestId("discover-search-input").fill("");
    await page.screenshot({ path: path.join(SCREENSHOT_DIR, "04-discover.png"), fullPage: true });

    // =========================================================================
    // JOURNEY C: Intelligent Matching — Verify score explanation, dismiss & restore
    // =========================================================================
    await page.getByTestId("nav-recommended").click();
    await expect(page.getByTestId("view-recommended")).toBeVisible();
    await expect(page.getByTestId(`match-card-${strongJobId}`)).toBeVisible();
    await expect(page.getByTestId(`match-score-${strongJobId}`)).toContainText("%");
    await expect(page.getByText(/not a hiring probability/i).first()).toBeVisible();
    await page.screenshot({ path: path.join(SCREENSHOT_DIR, "05-recommended.png"), fullPage: true });

    // Dismiss weak job -> disappears from recommendations -> restore from Saved Jobs > Dismissed
    await page.getByTestId(`recommended-dismiss-btn-${weakJobId}`).click();
    await page.getByTestId("dismiss-reason-input").fill("Different stack");
    await page.getByTestId("modal-confirm-btn").click();
    await expect(page.getByTestId(`match-card-${weakJobId}`)).toBeHidden();

    await page.getByTestId("nav-saved").click();
    await expect(page.getByTestId(`saved-job-${strongJobId}`)).toBeVisible();
    await page.getByTestId("tab-dismissed-jobs").click();
    await expect(page.getByTestId(`dismissed-job-${weakJobId}`)).toBeVisible();
    await page.getByTestId(`restore-job-${weakJobId}`).click();

    // =========================================================================
    // JOURNEY D: Application Preparation + Tailored Resume Export
    // =========================================================================
    await page.getByTestId("nav-resumes").click();
    await page.getByTestId("tailored-job-select").selectOption(strongJobId);
    await page.getByTestId("generate-tailored-btn").click();
    await expect(page.getByTestId("tailored-editor-pane")).toBeVisible();
    await expect(page.getByTestId("tailored-warnings-box")).toContainText("Kubernetes");

    await page.getByTestId("tailored-title-input").fill("Elena Vance - CloudScale .NET");
    await page.getByTestId("save-tailored-btn").click();

    // Verify DOCX & PDF download triggers return valid files
    const [pdfDownload] = await Promise.all([
      page.waitForEvent("download"),
      page.getByTestId("export-tailored-pdf-btn").click()
    ]);
    const pdfPath = await pdfDownload.path();
    expect(fs.readFileSync(pdfPath).subarray(0, 5).toString()).toBe("%PDF-");

    const [docxDownload] = await Promise.all([
      page.waitForEvent("download"),
      page.getByTestId("export-tailored-docx-btn").click()
    ]);
    const docxPath = await docxDownload.path();
    expect(fs.readFileSync(docxPath).subarray(0, 2).toString()).toBe("PK");
    await page.screenshot({ path: path.join(SCREENSHOT_DIR, "06-tailored-resume.png"), fullPage: true });

    // Prepare Application from Recommended Jobs
    await page.getByTestId("nav-recommended").click();
    await page.getByTestId(`recommended-prepare-btn-${strongJobId}`).click();
    await expect(page.getByTestId("view-applications")).toBeVisible();
    await expect(page.getByTestId("application-detail-pane")).toBeVisible();

    // Verify stage is Preparing, edit notes & cover letter, add follow-up task, move to Applied with explicit confirmation
    await expect(page.getByTestId("app-stage-select")).toHaveValue("Preparing");
    await page.getByTestId("app-notes-input").fill("Reviewed requirements; verified all skills except Kubernetes.");
    await page.getByTestId("app-cover-letter-input").fill(
      "Dear CloudScale Team,\n\nI bring 7 years of verified C#, ASP.NET Core, and PostgreSQL experience."
    );
    await page.getByTestId("save-application-btn").click();

    await page.getByTestId("new-task-title-input").fill("Follow up with CloudScale recruiter");
    await page.getByTestId("add-task-btn").click();
    await expect(page.getByText("Follow up with CloudScale recruiter").first()).toBeVisible();

    await page.getByTestId("app-stage-select").selectOption("Applied");
    await expect(page.getByTestId("confirm-modal")).toBeVisible();
    await page.getByTestId("modal-confirm-btn").click();
    await expect(page.getByTestId("app-stage-select")).toHaveValue("Applied");
    await page.screenshot({ path: path.join(SCREENSHOT_DIR, "07-applications.png"), fullPage: true });

    // =========================================================================
    // JOURNEY F: Interview Preparation
    // =========================================================================
    await page.getByTestId("nav-interview").click();
    await expect(page.getByTestId("view-interview")).toBeVisible();
    await page.getByTestId("generate-interview-btn").click();
    const firstAnswerInput = page.locator('[data-testid^="interview-answer-input-"]').first();
    await expect(firstAnswerInput).toBeVisible();
    await firstAnswerInput.fill("In my role at CloudScale Systems, I diagnosed slow PostgreSQL queries using EXPLAIN ANALYZE.");
    await page.locator('[data-testid^="save-interview-answer-"]').first().click();
    await page.screenshot({ path: path.join(SCREENSHOT_DIR, "08-interview-prep.png"), fullPage: true });

    // =========================================================================
    // JOURNEY G: Analytics, AI Assistant, Settings & Responsive Layouts
    // =========================================================================
    await page.getByTestId("nav-assistant").click();
    await expect(page.getByTestId("view-assistant")).toBeVisible();
    await page.screenshot({ path: path.join(SCREENSHOT_DIR, "09-ai-assistant.png"), fullPage: true });

    await page.getByTestId("nav-analytics").click();
    await expect(page.getByTestId("view-analytics")).toBeVisible();
    await expect(page.getByTestId("metric-jobs-discovered")).toContainText("2");
    await expect(page.getByTestId("metric-apps-submitted")).toContainText("1");
    await page.screenshot({ path: path.join(SCREENSHOT_DIR, "10-analytics.png"), fullPage: true });

    await page.getByTestId("nav-settings").click();
    await expect(page.getByTestId("view-settings")).toBeVisible();
    await page.getByTestId("weight-required-input").fill("50");
    await page.getByTestId("save-settings-btn").click();
    await page.screenshot({ path: path.join(SCREENSHOT_DIR, "11-settings.png"), fullPage: true });

    // Responsive Tablet & Mobile checks (zero horizontal overflow)
    await page.setViewportSize({ width: 820, height: 1080 });
    await page.getByTestId("mobile-nav-toggle").click();
    await page.getByTestId("nav-applications").click();
    await page.waitForTimeout(300);
    const tabletOverflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1);
    expect(tabletOverflow).toBeFalsy();
    await page.screenshot({ path: path.join(SCREENSHOT_DIR, "12-applications-tablet.png"), fullPage: true });

    await page.setViewportSize({ width: 390, height: 844 });
    await page.getByTestId("mobile-nav-toggle").click();
    await page.getByTestId("nav-dashboard").click();
    await page.waitForTimeout(300);
    const mobileOverflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1);
    expect(mobileOverflow).toBeFalsy();
    await page.screenshot({ path: path.join(SCREENSHOT_DIR, "13-dashboard-mobile.png"), fullPage: true });

    // =========================================================================
    // JOURNEY E: Chrome Extension Autofill Safety on Representative ATS Form
    // =========================================================================
    const atsServer = await startMockAtsFormServer();
    try {
      await page.setViewportSize({ width: 1024, height: 900 });
      await page.goto(atsServer.url);
      const profileResp = await request.get(`${API_URL}/api/v1/candidate/profile`);
      expect(profileResp.ok()).toBeTruthy();
      const liveProfile = await profileResp.json();

      const extensionCoreSource = fs.readFileSync(
        path.join(REPO_ROOT, "extension/autofill-core.js"),
        "utf8"
      );
      await page.addScriptTag({ content: extensionCoreSource });

      const extensionResult = await page.evaluate((profile) => {
        const api = globalThis.ApplyMateAutofill;
        const options = {
          allowOverwrite: false,
          coverLetterText: "Tailored cover letter",
          includeCoverLetter: true
        };
        const plan = api.buildAutofillPlan(document, profile, options);
        const applied = api.applyAutofillPlan(document, profile, options);
        return {
          plan,
          applied,
          fullName: document.getElementById("full_name").value,
          email: document.getElementById("email").value,
          headline: document.getElementById("headline").value,
          linkedin: document.getElementById("linkedin").value,
          existingNote: document.getElementById("existing_note").value,
          fileValue: document.getElementById("resume_file").value,
          coverLetter: document.getElementById("cover_letter").value,
          submitAttempts: window.__submitAttempts
        };
      }, liveProfile);

      expect(extensionResult.fullName).toBe("Elena Vance");
      expect(extensionResult.email).toBe("elena.vance@example.com");
      expect(extensionResult.headline).toBe("Senior .NET Backend Engineer");
      expect(extensionResult.linkedin).toBe("https://linkedin.com/in/elenavance");
      expect(extensionResult.existingNote).toBe("User typed custom note");
      expect(extensionResult.fileValue).toBe("");
      expect(extensionResult.coverLetter).toBe("Tailored cover letter");
      expect(extensionResult.submitAttempts).toBe(0);
      expect(atsServer.getSubmitCount()).toBe(0);
      expect(extensionResult.applied.manualActions.some((m) => /upload|file/i.test(m.reason || m.label))).toBeTruthy();

      await page.screenshot({ path: path.join(SCREENSHOT_DIR, "14-extension-ats-form.png"), fullPage: true });
    } finally {
      await atsServer.close();
    }

    expect(consoleErrors).toEqual([]);
    expect(pageErrors).toEqual([]);
    expect(server500s).toEqual([]);
  });
});
