"use client";

import { useCallback, useEffect, useState } from "react";
import {
  getAnalyticsOverview,
  getApplications,
  getHealth,
  getJobMatches,
  getJobs,
  getProfile,
  getResumes,
  getSettings,
  logoutAccount
} from "../lib/api";
import { ToastContainer } from "./ToastAndModal";
import DashboardView from "./views/DashboardView";
import ProfileView from "./views/ProfileView";
import ResumesView from "./views/ResumesView";
import DiscoverView from "./views/DiscoverView";
import RecommendedView from "./views/RecommendedView";
import SavedJobsView from "./views/SavedJobsView";
import ApplicationsView from "./views/ApplicationsView";
import AssistantView from "./views/AssistantView";
import InterviewPrepView from "./views/InterviewPrepView";
import AnalyticsView from "./views/AnalyticsView";
import SettingsView from "./views/SettingsView";

export const NAV_ITEMS = [
  { id: "dashboard", label: "Dashboard", shortLabel: "Home" },
  { id: "profile", label: "My Profile", shortLabel: "Profile" },
  { id: "resumes", label: "Resumes & Tailoring", shortLabel: "Resumes" },
  { id: "discover", label: "Discover Jobs", shortLabel: "Discover" },
  { id: "recommended", label: "Recommended Jobs", shortLabel: "Matches" },
  { id: "saved", label: "Saved Jobs", shortLabel: "Saved" },
  { id: "applications", label: "Applications", shortLabel: "Pipeline" },
  { id: "assistant", label: "AI Assistant", shortLabel: "Copilot" },
  { id: "interview", label: "Interview Prep", shortLabel: "Interview" },
  { id: "analytics", label: "Analytics", shortLabel: "Analytics" },
  { id: "settings", label: "Settings", shortLabel: "Settings" }
];

function NavIcon({ id }) {
  const props = {
    width: 17,
    height: 17,
    viewBox: "0 0 24 24",
    fill: "none",
    stroke: "currentColor",
    strokeWidth: 2,
    strokeLinecap: "round",
    strokeLinejoin: "round",
    "aria-hidden": true
  };
  switch (id) {
    case "dashboard":
      return (
        <svg {...props}>
          <rect x="3" y="3" width="7" height="9" rx="1" />
          <rect x="14" y="3" width="7" height="5" rx="1" />
          <rect x="14" y="12" width="7" height="9" rx="1" />
          <rect x="3" y="16" width="7" height="5" rx="1" />
        </svg>
      );
    case "profile":
      return (
        <svg {...props}>
          <circle cx="12" cy="8" r="4" />
          <path d="M5 20a7 7 0 0 1 14 0" />
        </svg>
      );
    case "resumes":
      return (
        <svg {...props}>
          <path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z" />
          <polyline points="14 2 14 8 20 8" />
          <line x1="8" y1="13" x2="16" y2="13" />
          <line x1="8" y1="17" x2="13" y2="17" />
        </svg>
      );
    case "discover":
      return (
        <svg {...props}>
          <circle cx="11" cy="11" r="7" />
          <line x1="21" y1="21" x2="16.65" y2="16.65" />
        </svg>
      );
    case "recommended":
      return (
        <svg {...props}>
          <polygon points="12 2 15.09 8.26 22 9.27 17 14.14 18.18 21.02 12 17.77 5.82 21.02 7 14.14 2 9.27 8.91 8.26 12 2" />
        </svg>
      );
    case "saved":
      return (
        <svg {...props}>
          <path d="M19 21l-7-5-7 5V5a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2z" />
        </svg>
      );
    case "applications":
      return (
        <svg {...props}>
          <rect x="2" y="7" width="20" height="14" rx="2" />
          <path d="M16 7V5a2 2 0 0 0-2-2h-4a2 2 0 0 0-2 2v2" />
        </svg>
      );
    case "assistant":
      return (
        <svg {...props}>
          <path d="M12 3l1.9 5.8L20 10.7l-5.2 3.6 1.8 5.7L12 16.6 7.4 20l1.8-5.7L4 10.7l6.1-1.9z" />
        </svg>
      );
    case "interview":
      return (
        <svg {...props}>
          <path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z" />
        </svg>
      );
    case "analytics":
      return (
        <svg {...props}>
          <line x1="18" y1="20" x2="18" y2="10" />
          <line x1="12" y1="20" x2="12" y2="4" />
          <line x1="6" y1="20" x2="6" y2="14" />
        </svg>
      );
    default:
      return (
        <svg {...props}>
          <circle cx="12" cy="12" r="3" />
          <path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 0 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 0 1-4 0v-.09a1.65 1.65 0 0 0-1-1.51 1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 0 1-2.83-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 0 1 0-4h.09a1.65 1.65 0 0 0 1.51-1 1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 0 1 2.83-2.83l.06.06a1.65 1.65 0 0 0 1.82.33h.01a1.65 1.65 0 0 0 1-1.51V3a2 2 0 0 1 4 0v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 0 1 2.83 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82v.01a1.65 1.65 0 0 0 1.51 1H21a2 2 0 0 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1z" />
        </svg>
      );
  }
}

export default function WorkspaceShell({
  initialView = "dashboard",
  account = null,
  authenticationRequired = false
}) {
  const [activeView, setActiveView] = useState(initialView);
  const [mobileNavOpen, setMobileNavOpen] = useState(false);

  const [health, setHealth] = useState(null);
  const [profile, setProfile] = useState(null);
  const [resumes, setResumes] = useState([]);
  const [jobs, setJobs] = useState([]);
  const [matches, setMatches] = useState([]);
  const [applications, setApplications] = useState([]);
  const [analytics, setAnalytics] = useState(null);
  const [settings, setSettings] = useState(null);

  const [selectedApplicationId, setSelectedApplicationId] = useState(null);

  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [refreshRevision, setRefreshRevision] = useState(0);
  const [globalError, setGlobalError] = useState("");
  const [toasts, setToasts] = useState([]);

  const dismissToast = useCallback((id) => {
    setToasts((prev) => prev.filter((t) => t.id !== id));
  }, []);

  const notify = useCallback((tone, message, title = "") => {
    const id = `${Date.now()}-${Math.random().toString(36).slice(2, 7)}`;
    setToasts((prev) => [...prev.slice(-3), { id, tone, title, message }]);
    setTimeout(() => {
      setToasts((prev) => prev.filter((t) => t.id !== id));
    }, 6000);
  }, []);

  const refreshAll = useCallback(async (isInitial = false) => {
    if (isInitial) setLoading(true);
    else setRefreshing(true);
    setGlobalError("");

    try {
      const results = await Promise.allSettled([
        getHealth(),
        getProfile(),
        getResumes(),
        getJobMatches(),
        getJobs({ pageSize: 100 }),
        getApplications(),
        getAnalyticsOverview(),
        getSettings()
      ]);

      const [h, p, r, m, j, a, an, s] = results;

      if (h.status === "fulfilled") setHealth(h.value);
      else setHealth({ status: "unreachable", database: "unavailable", geminiConfigured: false });

      if (p.status === "fulfilled") setProfile(p.value);
      if (r.status === "fulfilled") setResumes(Array.isArray(r.value) ? r.value : []);
      if (m.status === "fulfilled") setMatches(Array.isArray(m.value) ? m.value : []);
      if (j.status === "fulfilled") setJobs(Array.isArray(j.value?.items) ? j.value.items : []);
      if (a.status === "fulfilled") setApplications(Array.isArray(a.value) ? a.value : []);
      if (an.status === "fulfilled") setAnalytics(an.value);
      if (s.status === "fulfilled") setSettings(s.value);

      const firstRejected = results.find((res) => res.status === "rejected");
      if (p.status === "rejected") {
        setGlobalError(
          p.reason?.message ||
            "Unable to connect to ApplyMate API. Verify backend is running on port 5080."
        );
      } else if (firstRejected) {
        setGlobalError(
          firstRejected.reason?.message ||
            "Some workspace data failed to load."
        );
      }
      if (!isInitial) {
        setRefreshRevision((rev) => rev + 1);
      }
    } catch (err) {
      setGlobalError(err.message || "Failed to load workspace.");
    } finally {
      setLoading(false);
      setRefreshing(false);
    }
  }, []);

  useEffect(() => {
    refreshAll(true);
  }, [refreshAll]);

  useEffect(() => {
    if (!mobileNavOpen) return;
    const handleKey = (e) => {
      if (e.key === "Escape") setMobileNavOpen(false);
    };
    window.addEventListener("keydown", handleKey);
    return () => window.removeEventListener("keydown", handleKey);
  }, [mobileNavOpen]);

  const refreshProfile = useCallback(async (updatedDirect = null) => {
    if (updatedDirect && updatedDirect.id) {
      setProfile(updatedDirect);
      return;
    }
    try {
      const p = await getProfile();
      setProfile(p);
    } catch {
      // Handled by caller
    }
  }, []);

  const refreshResumes = useCallback(async () => {
    try {
      const list = await getResumes();
      setResumes(Array.isArray(list) ? list : []);
    } catch {
      // Handled by caller
    }
  }, []);

  const refreshJobsAndMatches = useCallback(async () => {
    try {
      const [m, j, an] = await Promise.all([
        getJobMatches(),
        getJobs({ pageSize: 100 }),
        getAnalyticsOverview()
      ]);
      setMatches(Array.isArray(m) ? m : []);
      setJobs(Array.isArray(j?.items) ? j.items : []);
      setAnalytics(an);
    } catch {
      // Handled by caller
    }
  }, []);

  const refreshApplications = useCallback(async () => {
    try {
      const [a, an] = await Promise.all([
        getApplications(),
        getAnalyticsOverview()
      ]);
      setApplications(Array.isArray(a) ? a : []);
      setAnalytics(an);
    } catch {
      // Handled by caller
    }
  }, []);

  const handleNavigate = useCallback((viewId) => {
    setActiveView(viewId);
    setMobileNavOpen(false);
  }, []);

  const handleOpenApplication = useCallback((appId) => {
    setSelectedApplicationId(appId);
    setActiveView("applications");
    setMobileNavOpen(false);
  }, []);

  const navCounts = {
    profile: profile?.pendingSuggestionsCount || 0,
    resumes: resumes.length,
    recommended: matches.length,
    applications: applications.length
  };

  const activeNavMeta =
    NAV_ITEMS.find((n) => n.id === activeView) || NAV_ITEMS[0];

  const isHealthy = health?.status === "healthy";
  const isGeminiReady = Boolean(health?.geminiConfigured);

  return (
    <div className="workspace-root">
      <a href="#main-content" className="skip-link">
        Skip to main content
      </a>

      {mobileNavOpen && (
        <div
          className="drawer-backdrop"
          onClick={() => setMobileNavOpen(false)}
          aria-hidden="true"
        />
      )}

      <aside
        id="workspace-nav"
        className={`sidebar ${mobileNavOpen ? "open" : ""}`}
        aria-label="Primary Workspace Navigation"
      >
        <div className="sidebar-brand">
          <div>
            <span className="eyebrow">JOB SEARCH COPILOT</span>
            <h1 className="brand-title">
              ApplyMate <span className="brand-accent">AI</span>
            </h1>
          </div>
          <button
            type="button"
            className="btn-icon mobile-only"
            onClick={() => setMobileNavOpen(false)}
            aria-label="Close navigation menu"
          >
            ✕
          </button>
        </div>

        <nav className="nav-list">
          {NAV_ITEMS.map((item) => {
            const count = navCounts[item.id];
            const isActive = activeView === item.id;
            return (
              <button
                key={item.id}
                type="button"
                className={`nav-item ${isActive ? "active" : ""}`}
                aria-current={isActive ? "page" : undefined}
                onClick={() => handleNavigate(item.id)}
                data-testid={`nav-${item.id}`}
              >
                <span className="nav-item-inner">
                  <NavIcon id={item.id} />
                  <span>{item.label}</span>
                </span>
                {count > 0 && (
                  <span
                    className={`nav-badge ${
                      item.id === "profile" ? "warning" : ""
                    }`}
                  >
                    {count}
                  </span>
                )}
              </button>
            );
          })}
        </nav>

        <div className="sidebar-footer">
          <p>
            {account ? "Private candidate workspace. AI assists drafting; human review & manual submission required." : "Local-first workspace. AI assists drafting; human review & manual submission required."}
          </p>
        </div>
      </aside>

      <div className="workspace-main-col">
        <header className="topbar">
          <div className="topbar-left">
            <button
              type="button"
              className="btn secondary icon-toggle mobile-only"
              aria-expanded={mobileNavOpen}
              aria-controls="workspace-nav"
              aria-label="Toggle navigation menu"
              onClick={() => setMobileNavOpen((prev) => !prev)}
              data-testid="mobile-nav-toggle"
            >
              ☰ Menu
            </button>
            <div>
              <h2 className="topbar-title" data-testid="active-view-title">
                {activeNavMeta.label}
              </h2>
              <p className="subtle small-text">
                {profile?.fullName
                  ? `Workspace: ${profile.fullName}${account?.email ? ` (${account.email})` : ""}`
                  : account?.email
                    ? `Signed in: ${account.email}`
                    : "Local-first job search & assisted application workspace"}
              </p>
            </div>
          </div>

          <div className="topbar-right">
            <span
              className={`status-pill ${isHealthy ? "ok" : "bad"}`}
              data-testid="health-pill"
              title={`API: ${health?.status || "checking"} · DB: ${health?.database || "checking"}`}
            >
              ● {isHealthy ? "API & DB Connected" : "API Offline / Degraded"}
            </span>
            <span
              className={`status-pill ${isGeminiReady ? "ok" : "warn"}`}
              data-testid="gemini-pill"
            >
              ◆ {isGeminiReady ? "Gemini Ready" : "Gemini Fallback Mode"}
            </span>
            <button
              type="button"
              className="btn secondary small"
              onClick={() => refreshAll(false)}
              disabled={refreshing}
              data-testid="refresh-workspace-btn"
            >
              {refreshing ? "Refreshing…" : "Refresh"}
            </button>
            {account && (
              <button
                type="button"
                className="btn ghost small"
                onClick={async () => { await logoutAccount().catch(() => {}); window.location.assign("/"); }}
                title={account.email}
                data-testid="sign-out-btn"
              >
                Sign out
              </button>
            )}
          </div>
        </header>

        <main id="main-content" className="workspace-content" tabIndex={-1}>
          {activeView === "dashboard" && (
            <DashboardView
              loading={loading}
              error={globalError}
              onRetry={() => refreshAll(true)}
              profile={profile}
              matches={matches}
              applications={applications}
              resumes={resumes}
              analytics={analytics}
              onNavigate={handleNavigate}
              onOpenApplication={handleOpenApplication}
            />
          )}

          {activeView === "profile" && (
            <ProfileView
              profile={profile}
              loadingProfile={loading}
              onProfileUpdated={refreshProfile}
              notify={notify}
            />
          )}

          {activeView === "resumes" && (
            <ResumesView
              resumes={resumes}
              jobs={jobs}
              loading={loading}
              error={globalError}
              onRetry={() => refreshAll(true)}
              onResumesChanged={refreshResumes}
              onProfileChanged={refreshProfile}
              notify={notify}
            />
          )}

          {activeView === "discover" && (
            <DiscoverView
              resumes={resumes}
              refreshRevision={refreshRevision}
              onJobsChanged={refreshJobsAndMatches}
              onApplicationsChanged={refreshApplications}
              onNavigate={handleNavigate}
              notify={notify}
            />
          )}

          {activeView === "recommended" && (
            <RecommendedView
              resumes={resumes}
              settings={settings}
              refreshRevision={refreshRevision}
              onJobsChanged={refreshJobsAndMatches}
              onApplicationsChanged={refreshApplications}
              onNavigate={handleNavigate}
              notify={notify}
            />
          )}

          {activeView === "saved" && (
            <SavedJobsView
              resumes={resumes}
              refreshRevision={refreshRevision}
              onJobsChanged={refreshJobsAndMatches}
              onApplicationsChanged={refreshApplications}
              onNavigate={handleNavigate}
              notify={notify}
            />
          )}

          {activeView === "applications" && (
            <ApplicationsView
              applications={applications}
              resumes={resumes}
              jobs={jobs}
              selectedApplicationId={selectedApplicationId}
              onSelectApplicationId={setSelectedApplicationId}
              onApplicationsChanged={refreshApplications}
              onNavigate={handleNavigate}
              notify={notify}
            />
          )}

          {activeView === "assistant" && (
            <AssistantView
              applications={applications}
              jobs={jobs}
              resumes={resumes}
              onApplicationsChanged={refreshApplications}
              onProfileChanged={refreshProfile}
              onNavigate={handleNavigate}
              notify={notify}
            />
          )}

          {activeView === "interview" && (
            <InterviewPrepView
              applications={applications}
              jobs={jobs}
              notify={notify}
            />
          )}

          {activeView === "analytics" && (
            <AnalyticsView
              onOpenApplication={handleOpenApplication}
              notify={notify}
            />
          )}

          {activeView === "settings" && (
            <SettingsView
              account={account}
              authenticationRequired={authenticationRequired}
              onSettingsUpdated={(s) => setSettings(s)}
              onWorkspaceReset={() => refreshAll(false)}
              onAuthKeyChanged={() => refreshAll(false)}
              notify={notify}
            />
          )}

          <footer className="workspace-footer">
            ApplyMate AI stores resume files and application history locally. AI outputs require human verification and approval. The Chrome autofill extension fills empty fields only with your confirmation and never submits forms, bypasses login, or interacts with CAPTCHA.
          </footer>
        </main>
      </div>

      <ToastContainer toasts={toasts} onDismiss={dismissToast} />
    </div>
  );
}
