"use client";

import { useCallback, useEffect, useState } from "react";
import {
  createApplication,
  dismissJob,
  formatDateTime,
  getJobs,
  restoreJob,
  unsaveJob
} from "../../lib/api";
import { EmptyState, ErrorBanner, LoadingState } from "../ToastAndModal";

export default function SavedJobsView({
  resumes = [],
  refreshRevision = 0,
  onJobsChanged,
  onApplicationsChanged,
  onNavigate,
  notify
}) {
  const [tab, setTab] = useState("saved");
  const [savedJobs, setSavedJobs] = useState([]);
  const [dismissedJobs, setDismissedJobs] = useState([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");

  const loadLists = useCallback(async () => {
    setLoading(true);
    setError("");
    try {
      const [savedRes, allWithDismissed] = await Promise.all([
        getJobs({ saved: true, pageSize: 100 }),
        getJobs({ includeDismissed: true, includeStale: true, pageSize: 100 })
      ]);
      setSavedJobs(savedRes.items || []);
      setDismissedJobs((allWithDismissed.items || []).filter((j) => j.isDismissed));
    } catch (err) {
      setError(err.message);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void refreshRevision;
    loadLists();
  }, [loadLists, refreshRevision]);

  const handleUnsave = async (job) => {
    try {
      await unsaveJob(job.id);
      await loadLists();
      if (onJobsChanged) await onJobsChanged();
      notify("info", `Removed "${job.title}" from Saved Jobs.`);
    } catch (err) {
      notify("error", err.message);
    }
  };

  const handleDismiss = async (job) => {
    try {
      await dismissJob(job.id, "Dismissed from Saved Jobs");
      await loadLists();
      if (onJobsChanged) await onJobsChanged();
      notify("info", `Moved "${job.title}" to Dismissed.`);
    } catch (err) {
      notify("error", err.message);
    }
  };

  const handleRestore = async (job) => {
    try {
      await restoreJob(job.id);
      await loadLists();
      if (onJobsChanged) await onJobsChanged();
      notify("success", `Restored "${job.title}".`);
    } catch (err) {
      notify("error", err.message);
    }
  };

  const handlePrepareApplication = async (job) => {
    try {
      const primaryResume = resumes.find((r) => r.isPrimary) || resumes[0];
      await createApplication({
        jobPostingId: job.id,
        resumeDocumentId: primaryResume?.id || null,
        notes: "Prepared from Saved Jobs.",
        coverLetter: ""
      });
      if (onApplicationsChanged) await onApplicationsChanged();
      notify("success", `Prepared application for "${job.title}".`);
      if (onNavigate) onNavigate("applications");
    } catch (err) {
      if (err.status === 409) {
        notify("warning", "An application already exists for this role.");
        if (onNavigate) onNavigate("applications");
      } else {
        notify("error", err.message);
      }
    }
  };

  return (
    <div className="view-stack" data-testid="view-saved">
      <section className="panel">
        <div className="panel-header-row">
          <div>
            <h2>Saved & Dismissed Jobs</h2>
            <p className="hint">
              Shortlisted roles ready for tailoring, plus dismissed roles you can restore anytime.
            </p>
          </div>
          <button
            type="button"
            className="btn secondary"
            onClick={loadLists}
            disabled={loading}
          >
            Refresh
          </button>
        </div>

        <div className="subtab-bar" role="tablist" aria-label="Saved jobs tabs">
          <button
            type="button"
            role="tab"
            aria-selected={tab === "saved"}
            className={`subtab ${tab === "saved" ? "active" : ""}`}
            onClick={() => setTab("saved")}
            data-testid="tab-saved-jobs"
          >
            Saved Jobs ({savedJobs.length})
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={tab === "dismissed"}
            className={`subtab ${tab === "dismissed" ? "active" : ""}`}
            onClick={() => setTab("dismissed")}
            data-testid="tab-dismissed-jobs"
          >
            Dismissed Jobs ({dismissedJobs.length})
          </button>
        </div>

        <ErrorBanner message={error} onRetry={loadLists} />

        {loading && savedJobs.length === 0 && dismissedJobs.length === 0 ? (
          <LoadingState message="Loading saved & dismissed jobs…" />
        ) : tab === "saved" ? (
          savedJobs.length === 0 ? (
            <EmptyState
              title="No saved jobs yet"
              description="Bookmark promising opportunities from Discover Jobs or Recommended Jobs."
              action={
                onNavigate ? (
                  <button
                    type="button"
                    className="btn"
                    onClick={() => onNavigate("recommended")}
                  >
                    Browse Recommended
                  </button>
                ) : null
              }
            />
          ) : (
            <div className="entry-list">
              {savedJobs.map((job) => (
                <article
                  key={job.id}
                  className="job-card"
                  data-testid={`saved-job-${job.id}`}
                >
                  <div className="job-main">
                    <div className="item-title-row">
                      <h3>{job.title}</h3>
                      <span className="badge badge-brand">{job.source}</span>
                      <span className="badge badge-muted">{job.sourceType || "Unclassified source"}</span>
                      <span className={`badge ${job.sourceVerificationStatus === "ATS_PROVIDER_DOMAIN_MATCH" ? "badge-success" : "badge-warning"}`}>
                        {job.sourceVerificationStatus || "UNCLASSIFIED_SOURCE"}
                      </span>
                      {job.workMode && (
                        <span className="badge badge-muted">{job.workMode}</span>
                      )}
                    </div>
                    <p className="subtle small-text">
                      {job.company} · {job.location || "Location unlisted"}
                      {job.savedAtUtc ? ` · Saved ${formatDateTime(job.savedAtUtc)}` : ""}
                    </p>
                    {job.sourceTrustNote && <p className="subtle small-text">{job.sourceTrustNote}</p>}
                    {job.url && (
                      <a
                        href={job.url}
                        target="_blank"
                        rel="noreferrer"
                        className="link-inline"
                      >
                        Open Vacancy ↗
                      </a>
                    )}
                  </div>
                  <div className="job-actions">
                    <button
                      type="button"
                      className="btn secondary small"
                      onClick={() => handleUnsave(job)}
                      data-testid={`unsave-job-${job.id}`}
                    >
                      Unsave
                    </button>
                    <button
                      type="button"
                      className="btn ghost small"
                      onClick={() => handleDismiss(job)}
                    >
                      Dismiss
                    </button>
                    <button
                      type="button"
                      className="btn small"
                      onClick={() => handlePrepareApplication(job)}
                      data-testid={`saved-prepare-app-${job.id}`}
                    >
                      Prepare Application
                    </button>
                  </div>
                </article>
              ))}
            </div>
          )
        ) : dismissedJobs.length === 0 ? (
          <EmptyState
            title="No dismissed jobs"
            description="Jobs you dismiss from Discover or Recommended appear here so you can restore them later."
          />
        ) : (
          <div className="entry-list">
            {dismissedJobs.map((job) => (
              <article
                key={job.id}
                className="job-card"
                data-testid={`dismissed-job-${job.id}`}
              >
                <div className="job-main">
                  <div className="item-title-row">
                    <h3>{job.title}</h3>
                    <span className="badge badge-muted">{job.source}</span>
                  </div>
                  <p className="subtle small-text">
                    {job.company} · {job.location || "Location unlisted"}
                    {job.dismissedAtUtc
                      ? ` · Dismissed ${formatDateTime(job.dismissedAtUtc)}`
                      : ""}
                  </p>
                  {job.dismissReason && (
                    <p className="small-text">
                      <strong>Reason:</strong> {job.dismissReason}
                    </p>
                  )}
                </div>
                <div className="job-actions">
                  <button
                    type="button"
                    className="btn secondary small"
                    onClick={() => handleRestore(job)}
                    data-testid={`restore-job-${job.id}`}
                  >
                    Restore
                  </button>
                </div>
              </article>
            ))}
          </div>
        )}
      </section>
    </div>
  );
}
