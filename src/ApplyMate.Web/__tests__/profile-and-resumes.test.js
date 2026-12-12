import { render, screen, waitFor, fireEvent } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import ProfileView from "../components/views/ProfileView";
import ResumesView from "../components/views/ResumesView";
import {
  SAMPLE_JOBS,
  SAMPLE_PROFILE,
  SAMPLE_RESUMES,
  SAMPLE_SUGGESTIONS,
  createBinaryResponse,
  createJsonResponse,
  setupDefaultFetchMock
} from "./testMocks";

describe("ProfileView editing, validation, and suggestion approval", () => {
  it("validates email and LinkedIn URL before saving profile", async () => {
    const fetchMock = setupDefaultFetchMock();
    const notify = vi.fn();

    render(
      <ProfileView
        profile={SAMPLE_PROFILE}
        loadingProfile={false}
        onProfileUpdated={vi.fn()}
        notify={notify}
      />
    );

    const emailInput = screen.getByTestId("profile-email-input");
    fireEvent.change(emailInput, { target: { value: "not-an-email" } });

    const linkedinInput = screen.getByTestId("profile-linkedin-input");
    fireEvent.change(linkedinInput, { target: { value: "ftp://bad-url" } });

    fireEvent.click(screen.getByTestId("save-profile-btn"));

    await waitFor(() => {
      expect(screen.getByText("Please enter a valid email address.")).toBeInTheDocument();
      expect(
        screen.getByText("LinkedIn URL must start with http:// or https://.")
      ).toBeInTheDocument();
    });

    expect(
      fetchMock.mock.calls.some(
        ([u, o]) => u.includes("/api/v1/candidate/profile") && o?.method === "PUT"
      )
    ).toBe(false);
  });

  it("edits structured skills, employment, generates AI summary, and approves suggestion", async () => {
    const suggestions = [...SAMPLE_SUGGESTIONS];
    const fetchMock = setupDefaultFetchMock((url, method) => {
      if (url === "/api/v1/candidate/suggestions" && method === "GET") {
        return createJsonResponse(suggestions);
      }
      if (url.includes("/review") && method === "POST") {
        suggestions[0] = { ...suggestions[0], status: "Approved" };
        return createJsonResponse(suggestions[0]);
      }
      return undefined;
    });

    const onProfileUpdated = vi.fn();
    const notify = vi.fn();

    render(
      <ProfileView
        profile={SAMPLE_PROFILE}
        loadingProfile={false}
        onProfileUpdated={onProfileUpdated}
        notify={notify}
      />
    );

    // Add a skill tag
    fireEvent.click(screen.getByTestId("profile-tab-skills"));
    fireEvent.change(screen.getByTestId("add-skill-input"), {
      target: { value: "Redis" }
    });
    fireEvent.click(screen.getByTestId("add-skill-btn"));
    expect(screen.getByTestId("skills-chip-list")).toHaveTextContent("Redis");

    // Add an employment entry visually (no raw JSON)
    fireEvent.click(screen.getByTestId("profile-tab-experience"));
    fireEvent.click(screen.getByTestId("add-employment-btn"));
    expect(screen.getByTestId("employment-card-1")).toBeInTheDocument();

    // Generate AI summary suggestion
    fireEvent.click(screen.getByTestId("profile-tab-preferences"));
    fireEvent.click(screen.getByTestId("generate-summary-btn"));
    await waitFor(() => {
      expect(screen.getByTestId("generated-summary-box")).toHaveTextContent(
        "Principal .NET & Cloud Platform Engineer"
      );
    });

    // Save verified profile
    fireEvent.click(screen.getByTestId("save-profile-btn"));
    await waitFor(() => {
      expect(onProfileUpdated).toHaveBeenCalled();
    });

    const putCall = fetchMock.mock.calls.find(
      ([u, o]) => u.includes("/api/v1/candidate/profile") && o?.method === "PUT"
    );
    expect(putCall).toBeTruthy();
    const putPayload = JSON.parse(putCall[1].body);
    expect(putPayload.skills).toContain("Redis");
    expect(JSON.parse(putPayload.employmentHistoryJson)).toHaveLength(2);

    // Approve pending suggestion
    fireEvent.click(screen.getByTestId("profile-tab-suggestions"));
    const approveBtn = await screen.findByTestId(
      `approve-suggestion-${SAMPLE_SUGGESTIONS[0].id}`
    );
    fireEvent.click(approveBtn);

    await waitFor(() => {
      expect(notify).toHaveBeenCalledWith(
        "success",
        expect.stringContaining("Approved suggestion")
      );
    });
  });
});

describe("ResumesView upload, delete confirmation, and Tailored Resume Studio", () => {
  it("uploads a resume, opens delete confirmation modal, and builds/exports a tailored resume", async () => {
    let tailored = [];
    let currentResumes = [...SAMPLE_RESUMES];

    const fetchMock = setupDefaultFetchMock((url, method, options) => {
      if (url.startsWith("/api/v1/resumes?") || (url === "/api/v1/resumes" && method === "POST")) {
        return createJsonResponse({
          resumeId: "99999999-9999-9999-9999-999999999999",
          fileName: "new-cv.pdf",
          parseStatus: "Completed",
          parseSource: "Fallback",
          extractedCharacters: 950,
          suggestionsCreated: 2,
          profile: SAMPLE_PROFILE
        });
      }
      if (url === `/api/v1/resumes/${SAMPLE_RESUMES[0].id}` && method === "DELETE") {
        currentResumes = [];
        return createJsonResponse(null, 204);
      }
      if (url === "/api/v1/resumes/tailored" && method === "GET") {
        return createJsonResponse(tailored);
      }
      if (url === "/api/v1/resumes/tailored" && method === "POST") {
        const created = {
          id: "77777777-7777-7777-7777-777777777777",
          jobPostingId: SAMPLE_JOBS[0].id,
          title: "Senior .NET Platform Engineer - CloudScale Inc",
          company: "CloudScale Inc",
          targetRole: "Senior .NET Platform Engineer",
          vacancyAnalysisJson: JSON.stringify({
            roleSummary: "Platform engineering role",
            seniorityLevel: "Senior",
            requiredSkills: ["C#", "Kafka"]
          }),
          improvementSuggestionsJson: JSON.stringify([
            "Emphasize verified distributed systems ownership."
          ]),
          contentJson: JSON.stringify({
            missingRequirementsWarnings: ["Missing required skill: Kafka"]
          }),
          renderedMarkdown: "# Ada Lovelace\nSenior .NET Engineer",
          updatedAtUtc: "2026-12-12T10:00:00Z"
        };
        tailored = [created];
        return createJsonResponse(created, 201);
      }
      if (url.startsWith("/api/v1/resumes/tailored/") && url.includes("/export")) {
        const isDocx = url.includes("format=docx");
        return createBinaryResponse(
          isDocx ? "tailored.docx" : "tailored.pdf",
          isDocx
            ? "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
            : "application/pdf"
        );
      }
      if (url.startsWith("/api/v1/resumes/tailored/") && method === "PUT") {
        const body = JSON.parse(options.body || "{}");
        tailored = [{ ...tailored[0], ...body }];
        return createJsonResponse(tailored[0]);
      }
      return undefined;
    });

    const onResumesChanged = vi.fn();
    const notify = vi.fn();

    render(
      <ResumesView
        resumes={currentResumes}
        jobs={SAMPLE_JOBS}
        loading={false}
        error=""
        onRetry={vi.fn()}
        onResumesChanged={onResumesChanged}
        onProfileChanged={vi.fn()}
        notify={notify}
      />
    );

    // Upload resume
    const file = new File(["pdf bytes"], "new-cv.pdf", { type: "application/pdf" });
    fireEvent.change(screen.getByTestId("resume-file-input"), {
      target: { files: [file] }
    });
    fireEvent.change(screen.getByTestId("resume-version-label-input"), {
      target: { value: "Cloud v2" }
    });
    fireEvent.click(screen.getByTestId("upload-resume-btn"));

    await waitFor(() => {
      expect(onResumesChanged).toHaveBeenCalled();
      expect(notify).toHaveBeenCalledWith(
        "success",
        expect.stringContaining("new-cv.pdf")
      );
    });

    // Delete resume opens confirmation modal
    fireEvent.click(screen.getByTestId(`delete-resume-${SAMPLE_RESUMES[0].id}`));
    expect(screen.getByTestId("confirm-modal")).toBeInTheDocument();
    fireEvent.click(screen.getByTestId("modal-confirm-btn"));

    await waitFor(() => {
      expect(
        fetchMock.mock.calls.some(
          ([u, o]) =>
            u.includes(`/api/v1/resumes/${SAMPLE_RESUMES[0].id}`) &&
            o?.method === "DELETE"
        )
      ).toBe(true);
    });

    // Tailored Resume Studio: generate, view warnings, edit markdown, export DOCX & PDF
    fireEvent.click(screen.getByTestId("generate-tailored-btn"));
    await waitFor(() => {
      expect(screen.getByTestId("tailored-editor-pane")).toBeInTheDocument();
      expect(screen.getByTestId("tailored-warnings-box")).toHaveTextContent(
        "Missing required skill: Kafka"
      );
    });

    fireEvent.change(screen.getByTestId("tailored-markdown-input"), {
      target: { value: "# Ada Lovelace\nUpdated Tailored Resume" }
    });
    fireEvent.click(screen.getByTestId("save-tailored-btn"));

    await waitFor(() => {
      expect(
        fetchMock.mock.calls.some(
          ([u, o]) =>
            u.includes("/api/v1/resumes/tailored/") && o?.method === "PUT"
        )
      ).toBe(true);
    });

    fireEvent.click(screen.getByTestId("export-tailored-docx-btn"));
    fireEvent.click(screen.getByTestId("export-tailored-pdf-btn"));

    await waitFor(() => {
      expect(
        fetchMock.mock.calls.some(([u]) => u.includes("format=docx"))
      ).toBe(true);
      expect(
        fetchMock.mock.calls.some(([u]) => u.includes("format=pdf"))
      ).toBe(true);
    });
  });

  it("shows empty state when no resumes exist", async () => {
    setupDefaultFetchMock();
    render(
      <ResumesView
        resumes={[]}
        jobs={[]}
        loading={false}
        error=""
        onRetry={vi.fn()}
        onResumesChanged={vi.fn()}
        onProfileChanged={vi.fn()}
        notify={vi.fn()}
      />
    );

    expect(screen.getByText("No resumes uploaded yet")).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.getByText("No tailored resumes generated yet")).toBeInTheDocument();
    });
  });
});
