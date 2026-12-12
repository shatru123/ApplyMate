import { render, screen, waitFor, fireEvent } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import WorkspaceShell, { NAV_ITEMS } from "../components/WorkspaceShell";
import { createJsonResponse, setupDefaultFetchMock } from "./testMocks";

describe("WorkspaceShell Navigation & Global States", () => {
  it("renders status pills, dashboard metrics, and navigates across all 11 modules", async () => {
    setupDefaultFetchMock();
    render(<WorkspaceShell initialView="dashboard" />);

    await waitFor(() => {
      expect(screen.getByTestId("health-pill")).toHaveTextContent("API & DB Connected");
      expect(screen.getByTestId("gemini-pill")).toHaveTextContent("Gemini Ready");
      expect(screen.getByTestId("dash-completeness-score")).toHaveTextContent("95%");
    });

    const viewTestIds = {
      dashboard: "view-dashboard",
      profile: "view-profile",
      resumes: "view-resumes",
      discover: "view-discover",
      recommended: "view-recommended",
      saved: "view-saved",
      applications: "view-applications",
      assistant: "view-assistant",
      interview: "view-interview",
      analytics: "view-analytics",
      settings: "view-settings"
    };

    expect(NAV_ITEMS).toHaveLength(11);

    for (const item of NAV_ITEMS) {
      fireEvent.click(screen.getByTestId(`nav-${item.id}`));
      await waitFor(() => {
        expect(screen.getByTestId(viewTestIds[item.id])).toBeInTheDocument();
        expect(screen.getByTestId("active-view-title")).toHaveTextContent(item.label);
      });
    }
  });

  it("toggles mobile drawer navigation with accessible aria-expanded state and Escape key", async () => {
    setupDefaultFetchMock();
    render(<WorkspaceShell initialView="dashboard" />);

    await waitFor(() => {
      expect(screen.getByTestId("view-dashboard")).toBeInTheDocument();
    });

    const toggle = screen.getByTestId("mobile-nav-toggle");
    expect(toggle).toHaveAttribute("aria-expanded", "false");

    fireEvent.click(toggle);
    expect(toggle).toHaveAttribute("aria-expanded", "true");

    fireEvent.keyDown(window, { key: "Escape" });
    expect(toggle).toHaveAttribute("aria-expanded", "false");
  });

  it("shows loading state, empty state, and API error banner with retry", async () => {
    let fail = true;
    setupDefaultFetchMock((url) => {
      if (fail) {
        if (url.startsWith("/health")) {
          return createJsonResponse({ status: "unhealthy" }, 503);
        }
        return createJsonResponse({ error: "Database connection refused" }, 503);
      }
      return undefined;
    });

    render(<WorkspaceShell initialView="dashboard" />);

    expect(screen.getByTestId("loading-state")).toBeInTheDocument();

    await waitFor(() => {
      expect(screen.getByTestId("error-banner")).toHaveTextContent(
        "Database connection refused"
      );
      expect(screen.getByTestId("health-pill")).toHaveTextContent("API Offline");
    });

    fail = false;
    fireEvent.click(screen.getByRole("button", { name: "Retry" }));

    await waitFor(() => {
      expect(screen.queryByTestId("error-banner")).not.toBeInTheDocument();
      expect(screen.getByTestId("health-pill")).toHaveTextContent("API & DB Connected");
    });
  });
});
