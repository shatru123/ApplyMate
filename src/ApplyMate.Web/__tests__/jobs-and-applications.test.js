import { render, screen, waitFor, fireEvent } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import DiscoverView from "../components/views/DiscoverView";
import RecommendedView from "../components/views/RecommendedView";
import SavedJobsView from "../components/views/SavedJobsView";
import ApplicationsView from "../components/views/ApplicationsView";
import {
  SAMPLE_APPLICATIONS,
  SAMPLE_JOBS,
  SAMPLE_MATCHES,
  SAMPLE_RESUMES,
  SAMPLE_SETTINGS,
  createJsonResponse,
  setupDefaultFetchMock
} from "./testMocks";

describe("DiscoverView, RecommendedView & SavedJobsView", () => {
  it("creates a job source, syncs jobs, and filters stored jobs", async () => {
    const sources = [];
    const fetchMock = setupDefaultFetchMock((url, method, options) => {
      if (url === "/api/v1/jobs/sources" && method === "GET") {
        return createJsonResponse(sources);
      }
      if (url === "/api/v1/jobs/sources" && method === "POST") {
        const body = JSON.parse(options.body || "{}");
        const created = {
          id: "src-1",
          provider: body.provider,
          boardSlug: body.boardSlug,
          displayName: body.displayName || "Stripe",
          enabled: true,
          lastSyncStatus: "Never",
          lastJobCount: 0
        };
        sources.push(created);
        return createJsonResponse(created, 201);
      }
      if (url === "/api/v1/jobs/discover" && method === "POST") {
        return createJsonResponse({
          status: "Completed",
          received: 12,
          added: 4,
          updated: 8,
          duplicatesSkipped: 0,
          totalStored: 14,
          reports: [
            {
              provider: "greenhouse",
              boardSlug: "stripe",
              succeeded: true,
              fetchedCount: 12,
              errorMessage: null
            }
          ]
        });
      }
      return undefined;
    });

    const notify = vi.fn();
    render(
      <DiscoverView
        resumes={SAMPLE_RESUMES}
        onJobsChanged={vi.fn()}
        onApplicationsChanged={vi.fn()}
        onNavigate={vi.fn()}
        notify={notify}
      />
    );

    fireEvent.change(screen.getByTestId("source-slug-input"), {
      target: { value: "stripe" }
    });
    fireEvent.change(screen.getByTestId("source-name-input"), {
      target: { value: "Stripe" }
    });
    fireEvent.click(screen.getByTestId("add-source-btn"));

    await waitFor(() => {
      expect(screen.getByTestId("source-card-src-1")).toBeInTheDocument();
    });

    fireEvent.click(screen.getByTestId("sync-now-btn"));

    await waitFor(() => {
      expect(screen.getByTestId("sync-summary-box")).toHaveTextContent(
        "Added: 4"
      );
    });

    fireEvent.change(screen.getByTestId("discover-search-input"), {
      target: { value: "CloudScale" }
    });

    await waitFor(() => {
      expect(
        fetchMock.mock.calls.some(([u]) => u.includes("query=CloudScale"))
      ).toBe(true);
    });
  });

  it("renders recommended score breakdown, AI match analysis, save & dismiss actions", async () => {
    const fetchMock = setupDefaultFetchMock((url, method) => {
      if (url.endsWith("/analyze-match") && method === "POST") {
        return createJsonResponse({
          jobPostingId: SAMPLE_JOBS[0].id,
          candidateMatch: {
            alignmentSummary: "Strong C# and Kubernetes evidence alignment.",
            recommendedNextStep: "Highlight Kafka familiarity gaps honestly."
          },
          disclaimer: "Not a hiring probability."
        });
      }
      if (url.endsWith("/save") && method === "POST") {
        return createJsonResponse({ ...SAMPLE_JOBS[0], isSaved: true });
      }
      if (url.endsWith("/dismiss") && method === "POST") {
        return createJsonResponse({ ...SAMPLE_JOBS[0], isDismissed: true });
      }
      return undefined;
    });

    const notify = vi.fn();
    render(
      <RecommendedView
        resumes={SAMPLE_RESUMES}
        settings={SAMPLE_SETTINGS}
        onJobsChanged={vi.fn()}
        onApplicationsChanged={vi.fn()}
        onNavigate={vi.fn()}
        notify={notify}
      />
    );

    await waitFor(() => {
      expect(screen.getByTestId(`match-card-${SAMPLE_JOBS[0].id}`)).toBeInTheDocument();
      expect(screen.getByTestId(`match-score-${SAMPLE_JOBS[0].id}`)).toHaveTextContent("86%");
      expect(
        screen.getByText(/Transparent Criteria Alignment — Not a Hiring Probability/i)
      ).toBeInTheDocument();
    });

    // Trigger AI deep match analysis
    fireEvent.click(screen.getByTestId(`analyze-match-btn-${SAMPLE_JOBS[0].id}`));
    await waitFor(() => {
      expect(screen.getByTestId(`ai-insight-${SAMPLE_JOBS[0].id}`)).toHaveTextContent(
        "Strong C# and Kubernetes evidence alignment."
      );
    });

    // Save & Dismiss actions
    fireEvent.click(screen.getByTestId(`recommended-save-btn-${SAMPLE_JOBS[0].id}`));
    await waitFor(() => {
      expect(
        fetchMock.mock.calls.some(
          ([u, o]) => u.endsWith("/save") && o?.method === "POST"
        )
      ).toBe(true);
    });

    fireEvent.click(screen.getByTestId(`recommended-dismiss-btn-${SAMPLE_JOBS[0].id}`));
    expect(screen.getByTestId("confirm-modal")).toBeInTheDocument();
    fireEvent.change(screen.getByTestId("dismiss-reason-input"), {
      target: { value: "Too senior" }
    });
    fireEvent.click(screen.getByTestId("modal-confirm-btn"));

    await waitFor(() => {
      expect(
        fetchMock.mock.calls.some(
          ([u, o]) => u.endsWith("/dismiss") && o?.method === "POST"
        )
      ).toBe(true);
    });
  });

  it("displays Saved and Dismissed tabs and restores dismissed jobs", async () => {
    const fetchMock = setupDefaultFetchMock((url, method) => {
      if (url.includes("includeDismissed=true")) {
        return createJsonResponse([
          {
            ...SAMPLE_JOBS[1],
            isDismissed: true,
            dismissReason: "Location mismatch"
          }
        ]);
      }
      if (url.endsWith("/restore") && method === "POST") {
        return createJsonResponse({ ...SAMPLE_JOBS[1], isDismissed: false });
      }
      return undefined;
    });

    render(
      <SavedJobsView
        resumes={SAMPLE_RESUMES}
        onJobsChanged={vi.fn()}
        onApplicationsChanged={vi.fn()}
        onNavigate={vi.fn()}
        notify={vi.fn()}
      />
    );

    fireEvent.click(screen.getByTestId("tab-dismissed-jobs"));

    await waitFor(() => {
      expect(screen.getByTestId(`dismissed-job-${SAMPLE_JOBS[1].id}`)).toHaveTextContent(
        "Location mismatch"
      );
    });

    fireEvent.click(screen.getByTestId(`restore-job-${SAMPLE_JOBS[1].id}`));
    await waitFor(() => {
      expect(
        fetchMock.mock.calls.some(
          ([u, o]) => u.endsWith("/restore") && o?.method === "POST"
        )
      ).toBe(true);
    });
  });
});

describe("ApplicationsView stage transitions, cover letter, and delete confirmation", () => {
  it("requires explicit confirmation modal before moving stage to Applied, drafts/edits cover letter, and confirms delete", async () => {
    let appState = { ...SAMPLE_APPLICATIONS[0] };

    const fetchMock = setupDefaultFetchMock((url, method, options) => {
      if (url === `/api/v1/applications/${appState.id}` && method === "GET") {
        return createJsonResponse({
          application: appState,
          events: [
            {
              id: "ev-1",
              eventType: "Created",
              summary: "Application created.",
              createdAtUtc: "2026-12-11T10:00:00Z"
            }
          ],
          tasks: [],
          interviewPrepItems: [],
          allowedNextStages: ["Saved", "ReadyForReview", "Applied", "Rejected", "Withdrawn"]
        });
      }
      if (url === `/api/v1/applications/${appState.id}` && method === "PUT") {
        const body = JSON.parse(options.body || "{}");
        appState = { ...appState, ...body };
        return createJsonResponse(appState);
      }
      if (url === `/api/v1/applications/${appState.id}/draft-cover-letter` && method === "POST") {
        appState = { ...appState, coverLetter: "Drafted grounded cover letter." };
        return createJsonResponse({ coverLetter: appState.coverLetter });
      }
      if (url === `/api/v1/applications/${appState.id}` && method === "DELETE") {
        return createJsonResponse(null, 204);
      }
      if (url === `/api/v1/applications/${appState.id}/tasks` && method === "POST") {
        const body = JSON.parse(options.body || "{}");
        return createJsonResponse(
          {
            id: "task-1",
            jobApplicationId: appState.id,
            title: body.title,
            dueAtUtc: body.dueAtUtc,
            isCompleted: false
          },
          201
        );
      }
      return undefined;
    });

    const onApplicationsChanged = vi.fn();
    const notify = vi.fn();

    render(
      <ApplicationsView
        applications={[appState]}
        resumes={SAMPLE_RESUMES}
        jobs={SAMPLE_JOBS}
        selectedApplicationId={appState.id}
        onSelectApplicationId={vi.fn()}
        onApplicationsChanged={onApplicationsChanged}
        onNavigate={vi.fn()}
        notify={notify}
      />
    );

    await waitFor(() => {
      expect(screen.getByTestId("application-detail-pane")).toBeInTheDocument();
      expect(screen.getByTestId("stage-pill-Applied")).toBeInTheDocument();
      expect(screen.getByTestId("stage-pill-RecruiterScreening")).toBeInTheDocument();
    });

    // Draft & edit cover letter
    fireEvent.click(screen.getByTestId("draft-cover-letter-btn"));
    await waitFor(() => {
      expect(screen.getByTestId("app-cover-letter-input")).toHaveValue(
        "Drafted grounded cover letter."
      );
    });

    fireEvent.change(screen.getByTestId("app-cover-letter-input"), {
      target: { value: "Human-edited cover letter ready for review." }
    });

    // Moving to Applied opens explicit confirmation modal first
    fireEvent.change(screen.getByTestId("app-stage-select"), {
      target: { value: "Applied" }
    });
    expect(screen.getByTestId("confirm-modal")).toHaveTextContent(
      "Confirm Manual Application Submission"
    );

    fireEvent.click(screen.getByTestId("modal-confirm-btn"));

    await waitFor(() => {
      const putCall = fetchMock.mock.calls.find(
        ([u, o]) =>
          u.includes(`/api/v1/applications/${appState.id}`) && o?.method === "PUT"
      );
      expect(putCall).toBeTruthy();
      expect(JSON.parse(putCall[1].body).status).toBe("Applied");
    });

    // Add follow-up task
    fireEvent.change(screen.getByTestId("new-task-title-input"), {
      target: { value: "Follow up with Samira" }
    });
    fireEvent.click(screen.getByTestId("add-task-btn"));
    await waitFor(() => {
      expect(
        fetchMock.mock.calls.some(
          ([u, o]) =>
            u.endsWith(`/api/v1/applications/${appState.id}/tasks`) &&
            o?.method === "POST"
        )
      ).toBe(true);
    });

    // Delete requires confirmation modal
    fireEvent.click(screen.getByTestId("delete-application-btn"));
    expect(screen.getByTestId("confirm-modal")).toHaveTextContent(
      "Delete Application Record?"
    );
    fireEvent.click(screen.getByTestId("modal-confirm-btn"));

    await waitFor(() => {
      expect(
        fetchMock.mock.calls.some(
          ([u, o]) =>
            u.includes(`/api/v1/applications/${appState.id}`) &&
            o?.method === "DELETE"
        )
      ).toBe(true);
    });
  });
});
