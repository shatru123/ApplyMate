import { render, screen, waitFor, fireEvent } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import AssistantView from "../components/views/AssistantView";
import InterviewPrepView from "../components/views/InterviewPrepView";
import AnalyticsView from "../components/views/AnalyticsView";
import SettingsView from "../components/views/SettingsView";
import {
  SAMPLE_APPLICATIONS,
  SAMPLE_JOBS,
  SAMPLE_RESUMES,
  createJsonResponse,
  setupDefaultFetchMock
} from "./testMocks";

describe("AssistantView screening questions & AI status", () => {
  it("displays AI status/tokens, drafts a screening answer, and approves & saves to application", async () => {
    const fetchMock = setupDefaultFetchMock((url, method) => {
      if (url === "/api/v1/ai/screening-question" && method === "POST") {
        return createJsonResponse({
          question: "Describe your PostgreSQL tuning experience.",
          jobApplicationId: SAMPLE_APPLICATIONS[0].id,
          requiresUserConfirmation: true,
          draft: {
            questionIntent: "Assess database performance experience.",
            verifiedFactsUsed: ["Cut p99 latency by 40% using PostgreSQL."],
            draftAnswer: "I optimized PostgreSQL queries at Analytical Engine Co.",
            assumptionsOrMissingInfo: ["Specify exact dataset size."],
            requiresManualInput: true
          }
        });
      }
      if (url.endsWith("/answers") && method === "POST") {
        return createJsonResponse({
          applicationId: SAMPLE_APPLICATIONS[0].id,
          savedAnswer: { question: "Describe your PostgreSQL tuning experience." }
        });
      }
      return undefined;
    });

    const onApplicationsChanged = vi.fn();
    render(
      <AssistantView
        applications={SAMPLE_APPLICATIONS}
        jobs={SAMPLE_JOBS}
        resumes={SAMPLE_RESUMES}
        onApplicationsChanged={onApplicationsChanged}
        onProfileChanged={vi.fn()}
        onNavigate={vi.fn()}
        notify={vi.fn()}
      />
    );

    await waitFor(() => {
      expect(screen.getByTestId("ai-total-calls")).toHaveTextContent("4");
      expect(screen.getByTestId("ai-total-tokens")).toHaveTextContent("1850");
    });

    fireEvent.click(screen.getByTestId("assistant-tab-screening"));
    fireEvent.change(screen.getByTestId("screening-question-input"), {
      target: { value: "Describe your PostgreSQL tuning experience." }
    });
    fireEvent.click(screen.getByTestId("draft-screening-btn"));

    await waitFor(() => {
      expect(screen.getByTestId("screening-result-box")).toBeInTheDocument();
      expect(screen.getByTestId("screening-approved-input")).toHaveValue(
        "I optimized PostgreSQL queries at Analytical Engine Co."
      );
    });

    fireEvent.change(screen.getByTestId("screening-approved-input"), {
      target: {
        value:
          "I optimized PostgreSQL indexes at Analytical Engine Co, cutting p99 latency by 40%."
      }
    });
    fireEvent.click(screen.getByTestId("save-screening-answer-btn"));

    await waitFor(() => {
      expect(onApplicationsChanged).toHaveBeenCalled();
      expect(
        fetchMock.mock.calls.some(
          ([u, o]) => u.endsWith("/answers") && o?.method === "POST"
        )
      ).toBe(true);
    });
  });
});

describe("InterviewPrepView generation, answer saving & evaluation", () => {
  it("generates interview questions, edits & saves practice answer, and evaluates with AI", async () => {
    let prepItems = [];
    const prepId = "88888888-8888-8888-8888-888888888888";

    const fetchMock = setupDefaultFetchMock((url, method, options) => {
      if (url.startsWith("/api/v1/interview-prep?") || (url === "/api/v1/interview-prep" && method === "GET")) {
        return createJsonResponse(prepItems);
      }
      if (url === "/api/v1/interview-prep/generate" && method === "POST") {
        prepItems = [
          {
            id: prepId,
            category: "SystemDesign",
            question: "How would you design a resilient job discovery scheduler?",
            starOutlineJson: JSON.stringify({
              rationale: "Evaluates distributed orchestration skills.",
              starSituationHint: "High-volume feed polling",
              starTaskHint: "Ensure idempotent ingestion",
              starActionHint: "Used canonical keys and backoff",
              starResultHint: "Zero duplicate postings",
              groundedCandidateFacts: ["Designed distributed job scheduler"]
            }),
            candidateDraftAnswer: "",
            notes: "",
            isSaved: true
          }
        ];
        return createJsonResponse({
          items: prepItems,
          source: "GroundedFallback",
          count: 1
        });
      }
      if (url === `/api/v1/interview-prep/${prepId}` && method === "PUT") {
        const body = JSON.parse(options.body || "{}");
        prepItems = [{ ...prepItems[0], ...body }];
        return createJsonResponse(prepItems[0]);
      }
      if (url === `/api/v1/interview-prep/${prepId}/evaluate` && method === "POST") {
        return createJsonResponse({
          item: { ...prepItems[0], evaluationScore: 9 },
          scoreOutOfTen: 9,
          strengths: ["Clear idempotency strategy"],
          gapsOrRisks: ["Mention dead-letter queue alerting"],
          improvedStarOutline: "Start with throughput SLAs.",
          likelyFollowUpQuestion: "How do you handle provider rate limits?"
        });
      }
      return undefined;
    });

    render(
      <InterviewPrepView
        applications={SAMPLE_APPLICATIONS}
        jobs={SAMPLE_JOBS}
        notify={vi.fn()}
      />
    );

    fireEvent.click(screen.getByTestId("generate-interview-btn"));

    await waitFor(() => {
      expect(screen.getByTestId(`interview-item-${prepId}`)).toBeInTheDocument();
    });

    fireEvent.change(screen.getByTestId(`interview-answer-input-${prepId}`), {
      target: { value: "I used canonical deduplication keys and exponential backoff." }
    });
    fireEvent.click(screen.getByTestId(`save-interview-answer-${prepId}`));

    await waitFor(() => {
      expect(
        fetchMock.mock.calls.some(
          ([u, o]) =>
            u.includes(`/api/v1/interview-prep/${prepId}`) && o?.method === "PUT"
        )
      ).toBe(true);
    });

    fireEvent.click(screen.getByTestId(`evaluate-interview-${prepId}`));
    await waitFor(() => {
      expect(screen.getByTestId(`interview-eval-${prepId}`)).toHaveTextContent(
        "AI Evaluation (9/10)"
      );
    });
  });
});

describe("AnalyticsView & SettingsView", () => {
  it("renders analytics metrics, metric definitions, and exports CSV/JSON", async () => {
    const fetchMock = setupDefaultFetchMock();

    render(<AnalyticsView onOpenApplication={vi.fn()} notify={vi.fn()} />);

    await waitFor(() => {
      expect(screen.getByTestId("metric-jobs-discovered")).toHaveTextContent("2");
      expect(screen.getByTestId("metric-apps-prepared")).toHaveTextContent("1");
      expect(
        screen.getByText(/Pre-submission pipeline records in Discovered/i)
      ).toBeInTheDocument();
    });

    fireEvent.click(screen.getByTestId("analytics-export-csv-btn"));
    await waitFor(() => {
      expect(
        fetchMock.mock.calls.some(([u]) =>
          u.includes("/api/v1/analytics/export?format=csv")
        )
      ).toBe(true);
    });
  });

  it("saves matching weights, backup/restore, and requires exact phrase for reset confirmation", async () => {
    const fetchMock = setupDefaultFetchMock((url, method, options) => {
      if (url === "/api/v1/settings" && method === "PUT") {
        return createJsonResponse(JSON.parse(options.body || "{}"));
      }
      if (url === "/api/v1/data/import" && method === "POST") {
        return createJsonResponse({
          imported: true,
          jobSourcesUpserted: 2,
          resumesUpserted: 1,
          jobPostingsUpserted: 5,
          applicationsUpserted: 1,
          interviewPrepItemsUpserted: 3
        });
      }
      if (url === "/api/v1/data/retention-cleanup" && method === "POST") {
        return createJsonResponse({
          jobsMarkedStale: 2,
          jobPostingsDeleted: 1,
          aiUsageLogsDeleted: 3,
          retentionCutoffUtc: "2026-06-01T00:00:00Z"
        });
      }
      if (url === "/api/v1/data/reset" && method === "POST") {
        return createJsonResponse({
          resetCompleted: true,
          deletedFilesCount: 1,
          resetAtUtc: "2026-12-12T12:00:00Z"
        });
      }
      return undefined;
    });

    const onWorkspaceReset = vi.fn();
    render(
      <SettingsView
        onSettingsUpdated={vi.fn()}
        onWorkspaceReset={onWorkspaceReset}
        onAuthKeyChanged={vi.fn()}
        notify={vi.fn()}
      />
    );

    await waitFor(() => {
      expect(screen.getByTestId("weight-required-input")).toHaveValue(45);
    });

    fireEvent.change(screen.getByTestId("weight-required-input"), {
      target: { value: "50" }
    });
    fireEvent.click(screen.getByTestId("save-settings-btn"));

    await waitFor(() => {
      expect(
        fetchMock.mock.calls.some(
          ([u, o]) => u.endsWith("/api/v1/settings") && o?.method === "PUT"
        )
      ).toBe(true);
    });

    // Restore backup JSON
    fireEvent.change(screen.getByTestId("restore-json-input"), {
      target: { value: '{"schemaVersion":"1.0","jobSources":[]}' }
    });
    fireEvent.click(screen.getByTestId("restore-backup-btn"));

    await waitFor(() => {
      expect(screen.getByText(/Backup Restored:/i)).toBeInTheDocument();
    });

    // Reset modal requires DELETE ALL LOCAL DATA phrase
    fireEvent.click(screen.getByTestId("open-reset-modal-btn"));
    const confirmResetBtn = screen.getByTestId("modal-confirm-btn");
    expect(confirmResetBtn).toBeDisabled();

    fireEvent.change(screen.getByTestId("confirm-phrase-input"), {
      target: { value: "DELETE ALL LOCAL DATA" }
    });
    expect(confirmResetBtn).toBeEnabled();

    fireEvent.click(confirmResetBtn);
    await waitFor(() => {
      expect(onWorkspaceReset).toHaveBeenCalled();
      expect(
        fetchMock.mock.calls.some(
          ([u, o]) => u.endsWith("/api/v1/data/reset") && o?.method === "POST"
        )
      ).toBe(true);
    });

    // Save API Key to localStorage & trigger retention cleanup + backup download
    fireEvent.change(screen.getByTestId("workspace-api-key-input"), {
      target: { value: "secret-local-key" }
    });
    fireEvent.click(screen.getByTestId("save-api-key-btn"));
    await waitFor(() => {
      expect(window.localStorage.getItem("applymate_api_key")).toBe("secret-local-key");
    });

    fireEvent.click(screen.getByTestId("download-backup-btn"));
    fireEvent.click(screen.getByTestId("run-cleanup-btn"));
    await waitFor(() => {
      expect(
        fetchMock.mock.calls.some(([u]) => u.endsWith("/api/v1/data/export"))
      ).toBe(true);
      expect(
        fetchMock.mock.calls.some(
          ([u, o]) =>
            u.endsWith("/api/v1/data/retention-cleanup") &&
            o?.method === "POST" &&
            o?.headers?.["X-ApplyMate-Key"] === "secret-local-key"
        )
      ).toBe(true);
    });
    window.localStorage.removeItem("applymate_api_key");
  });

  it("changes the account password from Workspace Security and clears the form", async () => {
    const fetchMock = setupDefaultFetchMock((url, method, options) => {
      if (url === "/api/v1/auth/password/change" && method === "POST") {
        return new Response(null, { status: 204 });
      }
      return undefined;
    });
    const notify = vi.fn();
    render(
      <SettingsView
        onSettingsUpdated={vi.fn()}
        onWorkspaceReset={vi.fn()}
        onAuthKeyChanged={vi.fn()}
        notify={notify}
      />
    );

    await waitFor(() => {
      expect(screen.getByTestId("change-password-current")).toBeInTheDocument();
    });

    fireEvent.change(screen.getByTestId("change-password-current"), {
      target: { value: "Current-password-2026" }
    });
    fireEvent.change(screen.getByTestId("change-password-new"), {
      target: { value: "New-candidate-password-2027" }
    });
    fireEvent.change(screen.getByTestId("change-password-confirm"), {
      target: { value: "New-candidate-password-2027" }
    });
    fireEvent.click(screen.getByTestId("change-password-btn"));

    await waitFor(() => {
      const request = fetchMock.mock.calls.find(([url, options]) =>
        String(url).endsWith("/api/v1/auth/password/change") && options?.method === "POST"
      );
      expect(request).toBeDefined();
      expect(JSON.parse(request[1].body)).toEqual({
        currentPassword: "Current-password-2026",
        newPassword: "New-candidate-password-2027"
      });
    });

    expect(notify).toHaveBeenCalledWith(
      "success",
      expect.stringContaining("Other browser sessions")
    );
    expect(screen.getByTestId("change-password-current")).toHaveValue("");
    expect(screen.getByTestId("change-password-new")).toHaveValue("");
    expect(screen.getByTestId("change-password-confirm")).toHaveValue("");
  });

});
