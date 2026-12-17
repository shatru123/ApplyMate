import { render, screen, waitFor, fireEvent } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import AuthGate from "../components/AuthGate";
import SettingsView from "../components/views/SettingsView";
import DiscoverView from "../components/views/DiscoverView";
import { SAMPLE_RESUMES, createJsonResponse, setupDefaultFetchMock } from "./testMocks";

describe("AuthGate, Account Management & Discovery Provider Status", () => {
  it("validates confirm password on registration and opens authenticated workspace", async () => {
    const fetchMock = setupDefaultFetchMock((url, method, options) => {
      if (url === "/api/v1/auth/status" && method === "GET") {
        return createJsonResponse({ authenticationRequired: true, registrationEnabled: true });
      }
      if (url === "/api/v1/auth/me" && method === "GET") {
        return createJsonResponse({ authenticated: false });
      }
      if (url === "/api/v1/auth/register" && method === "POST") {
        const body = JSON.parse(options.body || "{}");
        return createJsonResponse(
          {
            email: body.email,
            verificationRequired: true,
            message: "Check your inbox to verify your email address."
          },
          201
        );
      }
      return undefined;
    });

    render(<AuthGate />);

    await waitFor(() => {
      expect(screen.getByTestId("auth-gate")).toBeInTheDocument();
    });

    fireEvent.change(screen.getByTestId("auth-fullname-input"), {
      target: { value: "Ada Lovelace" }
    });
    fireEvent.change(screen.getByTestId("auth-email-input"), {
      target: { value: "ada@example.com" }
    });
    fireEvent.change(screen.getByTestId("auth-password-input"), {
      target: { value: "Strong-Password-2026!" }
    });
    fireEvent.change(screen.getByTestId("auth-confirm-password-input"), {
      target: { value: "Different-Password-2026!" }
    });
    fireEvent.click(screen.getByTestId("auth-submit-btn"));

    await waitFor(() => {
      expect(screen.getByTestId("auth-error")).toHaveTextContent(/do not match/i);
    });

    fireEvent.change(screen.getByTestId("auth-confirm-password-input"), {
      target: { value: "Strong-Password-2026!" }
    });
    fireEvent.click(screen.getByTestId("auth-submit-btn"));

    await waitFor(() => {
      expect(screen.getByRole("heading", { name: "Verify your email address" })).toBeInTheDocument();
      expect(screen.getByTestId("resend-verification-btn")).toBeInTheDocument();
      expect(screen.queryByTestId("sign-out-btn")).not.toBeInTheDocument();
      expect(
        fetchMock.mock.calls.some(
          ([u, o]) => String(u).endsWith("/api/v1/auth/register") && o?.method === "POST"
        )
      ).toBe(true);
    });
  });


  it("requests a password reset without exposing account existence", async () => {
    const fetchMock = setupDefaultFetchMock((url, method) => {
      if (url === "/api/v1/auth/status" && method === "GET") {
        return createJsonResponse({ authenticationRequired: true, registrationEnabled: true });
      }
      if (url === "/api/v1/auth/me" && method === "GET") {
        return createJsonResponse({ authenticated: false });
      }
      if (url === "/api/v1/auth/password/forgot" && method === "POST") {
        return createJsonResponse({
          message: "If a verified account exists for that address, password reset instructions will be sent."
        }, 202);
      }
      return undefined;
    });

    render(<AuthGate />);
    await waitFor(() => expect(screen.getByTestId("auth-gate")).toBeInTheDocument());
    fireEvent.click(screen.getByTestId("auth-mode-switch"));
    fireEvent.click(screen.getByTestId("forgot-password-link"));
    fireEvent.change(screen.getByTestId("auth-email-input"), {
      target: { value: "candidate@example.com" }
    });
    fireEvent.click(screen.getByTestId("auth-submit-btn"));

    await waitFor(() => {
      expect(screen.getByTestId("auth-notice")).toHaveTextContent(/if a verified account exists/i);
    });
    const call = fetchMock.mock.calls.find(([url, options]) =>
      String(url).endsWith("/api/v1/auth/password/forgot") && options?.method === "POST"
    );
    expect(call).toBeDefined();
    expect(JSON.parse(call[1].body)).toEqual({ email: "candidate@example.com" });
  });

  it("renders signed-in account info and permanently deletes account with confirmation", async () => {
    const fetchMock = setupDefaultFetchMock((url, method) => {
      if (url === "/api/v1/auth/delete" && method === "POST") {
        return createJsonResponse({}, 204);
      }
      return undefined;
    });
    const notify = vi.fn();

    render(
      <SettingsView
        account={{
          userId: "user-123",
          workspaceId: "ws-123",
          email: "ada@example.com",
          fullName: "Ada Lovelace"
        }}
        authenticationRequired={true}
        onSettingsUpdated={vi.fn()}
        onWorkspaceReset={vi.fn()}
        onAuthKeyChanged={vi.fn()}
        notify={notify}
      />
    );

    await waitFor(() => {
      expect(screen.getByTestId("signed-in-account-box")).toHaveTextContent("ada@example.com");
      expect(screen.getByTestId("delete-account-section")).toBeInTheDocument();
    });

    const deleteBtn = screen.getByTestId("delete-account-btn");
    expect(deleteBtn).toBeDisabled();

    fireEvent.change(screen.getByTestId("delete-account-password"), {
      target: { value: "Strong-Password-2026!" }
    });
    fireEvent.change(screen.getByTestId("delete-account-phrase"), {
      target: { value: "DELETE MY ACCOUNT" }
    });
    expect(deleteBtn).toBeEnabled();

    fireEvent.click(deleteBtn);

    await waitFor(() => {
      expect(
        fetchMock.mock.calls.some(
          ([u, o]) => String(u).endsWith("/api/v1/auth/delete") && o?.method === "POST"
        )
      ).toBe(true);
    });
  });

  it("displays India provider readiness badges and automatic discovery interval", async () => {
    setupDefaultFetchMock((url, method) => {
      if (url === "/api/v1/jobs/providers" && method === "GET") {
        return createJsonResponse({
          automaticDiscoveryEnabled: true,
          intervalMinutes: 180,
          providers: [
            { key: "adzuna", label: "Adzuna", configured: true },
            { key: "jooble", label: "Jooble", configured: false }
          ]
        });
      }
      return undefined;
    });

    render(
      <DiscoverView
        resumes={SAMPLE_RESUMES}
        onJobsChanged={vi.fn()}
        onApplicationsChanged={vi.fn()}
        onNavigate={vi.fn()}
        notify={vi.fn()}
      />
    );

    await waitFor(() => {
      expect(screen.getByTestId("provider-readiness-note")).toHaveTextContent(/every 180 min/i);
      expect(screen.getByText("Configured")).toBeInTheDocument();
      expect(screen.getByText("Needs API key")).toBeInTheDocument();
    });
  });

  it("includes cookie credentials on headered requests and file downloads", async () => {
    const fetchMock = setupDefaultFetchMock();
    const api = await import("../lib/api");

    await api.getJobs({ query: "backend" });
    await api.exportWorkspaceBackup();

    const jobsCall = fetchMock.mock.calls.find(([u]) => String(u).includes("/api/v1/jobs?"));
    const exportCall = fetchMock.mock.calls.find(([u]) => String(u).includes("/api/v1/data/export"));
    expect(jobsCall?.[1]?.credentials).toBe("include");
    expect(exportCall?.[1]?.credentials).toBe("include");
  });
  it("shows MFA input after the API requests a second factor", async () => {
    let attempts = 0;
    setupDefaultFetchMock((url, method) => {
      if (url === "/api/v1/auth/status" && method === "GET")
        return createJsonResponse({ authenticationRequired: true, registrationEnabled: true });
      if (url === "/api/v1/auth/me" && method === "GET")
        return createJsonResponse({ authenticated: false });
      if (url === "/api/v1/auth/login" && method === "POST") {
        attempts += 1;
        return createJsonResponse(
          attempts === 1
            ? { error: "MFA required", code: "MFA_REQUIRED" }
            : { userId: "user-1", workspaceId: "workspace-1", email: "ada@example.com" },
          attempts === 1 ? 401 : 200
        );
      }
      return undefined;
    });

    render(<AuthGate />);
    await waitFor(() => expect(screen.getByTestId("auth-gate")).toBeInTheDocument());
    fireEvent.click(screen.getByTestId("auth-mode-switch"));
    fireEvent.change(screen.getByTestId("auth-email-input"), { target: { value: "ada@example.com" } });
    fireEvent.change(screen.getByTestId("auth-password-input"), { target: { value: "test-value" } });
    fireEvent.click(screen.getByTestId("auth-submit-btn"));
    await waitFor(() => expect(screen.getByTestId("auth-mfa-code-input")).toBeInTheDocument());
  });

  it("enrolls MFA and presents the one-time recovery codes", async () => {
    const recoveryCodes = ["CODE-ONE", "CODE-TWO"];
    const submitted = {};
    setupDefaultFetchMock((url, method, options) => {
      if (url === "/api/v1/auth/status" && method === "GET")
        return createJsonResponse({ authenticationRequired: true, registrationEnabled: true, mfaAvailable: true });
      if (url === "/api/v1/auth/me" && method === "GET")
        return createJsonResponse({
          userId: "user-1",
          workspaceId: "workspace-1",
          email: "ada@example.com",
          mfaEnabled: false,
          mfaRecoveryCodesRemaining: 0
        });
      if (url === "/api/v1/auth/mfa/enroll" && method === "POST") {
        submitted.enrollment = JSON.parse(options.body || "{}");
        return createJsonResponse({
          manualEntryKey: "JBSWY3DPEHPK3PXP",
          authenticatorUri: "otpauth://totp/ApplyMate?secret=JBSWY3DPEHPK3PXP",
          expiresAtUtc: "2026-12-17T08:00:00Z"
        });
      }
      if (url === "/api/v1/auth/mfa/enable" && method === "POST") {
        submitted.enable = JSON.parse(options.body || "{}");
        return createJsonResponse({ recoveryCodes });
      }
      return undefined;
    });

    render(
      <SettingsView
        account={{ userId: "user-1", workspaceId: "workspace-1", email: "ada@example.com" }}
        authenticationRequired={true}
        onSettingsUpdated={vi.fn()}
        onWorkspaceReset={vi.fn()}
        onAuthKeyChanged={vi.fn()}
        notify={vi.fn()}
      />
    );

    await waitFor(() => expect(screen.getByTestId("mfa-begin-btn")).toBeInTheDocument());
    const setupInput = screen.getByTestId("mfa-begin-btn").closest("form").querySelector("input");
    fireEvent.change(setupInput, { target: { value: "test-value" } });
    fireEvent.click(screen.getByTestId("mfa-begin-btn"));

    await waitFor(() => expect(screen.getByTestId("mfa-enrollment-panel")).toBeInTheDocument());
    expect(screen.getByTestId("mfa-manual-key")).toHaveValue("JBSWY3DPEHPK3PXP");

    fireEvent.change(screen.getByTestId("mfa-setup-code"), { target: { value: "123456" } });
    fireEvent.click(screen.getByTestId("mfa-enable-btn"));

    await waitFor(() => expect(screen.getByTestId("mfa-recovery-codes")).toBeInTheDocument());
    expect(submitted.enrollment).toEqual({ currentPassword: "test-value" });
    expect(submitted.enable).toEqual({ code: "123456" });
    const displayedCodes = screen.getByTestId("mfa-recovery-codes").querySelector("textarea").value;
    expect(displayedCodes).toContain("CODE-ONE");
    expect(displayedCodes).toContain("CODE-TWO");
  });

});