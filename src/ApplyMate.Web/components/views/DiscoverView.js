"use client";

import { useCallback, useEffect, useState } from "react";
import {
  JOB_PROVIDERS,
  createApplication,
  createJobSource,
  deleteJobSource,
  discoverJobs,
  dismissJob,
  formatDateTime,
  getDiscoveryRuns,
  getJobProviders,
  getJobSources,
  getJobs,
  saveJob,
  unsaveJob,
  updateJobSource
} from "../../lib/api";
import {
  ConfirmModal,
  EmptyState,
  ErrorBanner,
  LoadingState,
  TextPreviewModal
} from "../ToastAndModal";

export default function DiscoverView({
  resumes = [],
  refreshRevision = 0,
  onJobsChanged,
  onApplicationsChanged,
  onNavigate,
  notify
}) {
  // Sources state
  const [sources, setSources] = useState([]);
  const [loadingSources, setLoadingSources] = useState(false);
  const [sourceError, setSourceError] = useState("");
  const [provider, setProvider] = useState("greenhouse");
  const [boardSlug, setBoardSlug] = useState("");
  const [displayName, setDisplayName] = useState("");
  const [defaultKeywords, setDefaultKeywords] = useState("");
  const [creatingSource, setCreatingSource] = useState(false);
  const [deleteSourceTarget, setDeleteSourceTarget] = useState(null);
  const [deletingSource, setDeletingSource] = useState(false);

  // Sync & Discovery Run state
  const [syncKeywords, setSyncKeywords] = useState("");
  const [syncLocation, setSyncLocation] = useState("");
  const [syncRemoteOnly, setSyncRemoteOnly] = useState(false);
  const [includeRemotive, setIncludeRemotive] = useState(false);
  const [includeAdzuna, setIncludeAdzuna] = useState(false);
  const [includeJooble, setIncludeJooble] = useState(false);
  const [providerCatalog, setProviderCatalog] = useState(null);
  const [adHocGreenhouse, setAdHocGreenhouse] = useState("");
  const [adHocLever, setAdHocLever] = useState("");
  const [syncing, setSyncing] = useState(false);
  const [lastSyncSummary, setLastSyncSummary] = useState(null);
  const [runs, setRuns] = useState([]);

  // Stored Jobs Browser state
  const [jobs, setJobs] = useState([]);
  const [totalCount, setTotalCount] = useState(0);
  const [loadingJobs, setLoadingJobs] = useState(false);
  const [jobsError, setJobsError] = useState("");
  const [filters, setFilters] = useState({
    query: "",
    location: "",
    source: "",
    workMode: "",
    employmentType: "",
    experienceLevel: "",
    remote: "",
    includeDismissed: false,
    includeStale: false,
    page: 1,
    pageSize: 15
  });

  const [dismissTarget, setDismissTarget] = useState(null);
  const [dismissReason, setDismissReason] = useState("");
  const [inspectJob, setInspectJob] = useState(null);

  const loadSourcesAndRuns = useCallback(async () => {
    setLoadingSources(true);
    setSourceError("");
    try {
      const [srcData, runData, catalogData] = await Promise.all([
        getJobSources(),
        getDiscoveryRuns(10),
        getJobProviders().catch(() => null)
      ]);
      setSources(Array.isArray(srcData) ? srcData : []);
      setRuns(Array.isArray(runData) ? runData : []);
      if (catalogData && Array.isArray(catalogData.providers)) {
        setProviderCatalog(catalogData);
        const adz = catalogData.providers.find((p) => p.key === "adzuna");
        const joo = catalogData.providers.find((p) => p.key === "jooble");
        if (adz?.configured) setIncludeAdzuna(true);
        if (joo?.configured) setIncludeJooble(true);
      }
    } catch (err) {
      setSourceError(err.message);
    } finally {
      setLoadingSources(false);
    }
  }, []);

  const loadStoredJobs = useCallback(async (activeFilters) => {
    setLoadingJobs(true);
    setJobsError("");
    try {
      const params = {
        query: activeFilters.query || undefined,
        location: activeFilters.location || undefined,
        source: activeFilters.source || undefined,
        workMode: activeFilters.workMode || undefined,
        employmentType: activeFilters.employmentType || undefined,
        experienceLevel: activeFilters.experienceLevel || undefined,
        remote:
          activeFilters.remote === ""
            ? undefined
            : activeFilters.remote === "true",
        includeDismissed: activeFilters.includeDismissed,
        includeStale: activeFilters.includeStale,
        page: activeFilters.page,
        pageSize: activeFilters.pageSize
      };
      const result = await getJobs(params);
      setJobs(result.items || []);
      setTotalCount(result.totalCount || 0);
    } catch (err) {
      setJobsError(err.message);
    } finally {
      setLoadingJobs(false);
    }
  }, []);

  useEffect(() => {
    void refreshRevision;
    loadSourcesAndRuns();
  }, [loadSourcesAndRuns, refreshRevision]);

  useEffect(() => {
    void refreshRevision;
    loadStoredJobs(filters);
  }, [loadStoredJobs, filters, refreshRevision]);

  const currentProviderMeta =
    JOB_PROVIDERS.find((p) => p.value === provider) || JOB_PROVIDERS[0];

  const handleCreateSource = async (e) => {
    e.preventDefault();
    if (currentProviderMeta.requiresSlug && !boardSlug.trim()) {
      notify("error", `Enter a board slug for ${currentProviderMeta.label}.`);
      return;
    }
    setCreatingSource(true);
    try {
      await createJobSource({
        provider,
        boardSlug: boardSlug.trim() || (provider === "remotive" ? "global" : ""),
        displayName: displayName.trim() || null,
        enabled: true,
        defaultKeywords: defaultKeywords.trim() || null
      });
      setBoardSlug("");
      setDisplayName("");
      setDefaultKeywords("");
      await loadSourcesAndRuns();
      notify("success", "Job source added.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setCreatingSource(false);
    }
  };

  const handleToggleSource = async (src) => {
    try {
      await updateJobSource(src.id, { enabled: !src.enabled });
      await loadSourcesAndRuns();
      notify("info", `${src.displayName} ${src.enabled ? "disabled" : "enabled"}.`);
    } catch (err) {
      notify("error", err.message);
    }
  };

  const confirmDeleteSource = async () => {
    if (!deleteSourceTarget) return;
    setDeletingSource(true);
    try {
      await deleteJobSource(deleteSourceTarget.id);
      setDeleteSourceTarget(null);
      await loadSourcesAndRuns();
      notify("success", "Job source deleted.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setDeletingSource(false);
    }
  };

  const handleRunDiscovery = async () => {
    const gh = adHocGreenhouse
      .split(",")
      .map((s) => s.trim())
      .filter(Boolean);
    const lv = adHocLever
      .split(",")
      .map((s) => s.trim())
      .filter(Boolean);

    const hasEnabledSaved = sources.some((s) => s.enabled);
    if (!hasEnabledSaved && !gh.length && !lv.length && !includeRemotive && !includeAdzuna && !includeJooble) {
      notify(
        "error",
        "Add/enable at least one saved job source, enter a board slug, or check Remotive."
      );
      return;
    }

    setSyncing(true);
    try {
      const summary = await discoverJobs({
        greenhouseBoards: gh,
        leverBoards: lv,
        ashbyBoards: [],
        smartRecruitersBoards: [],
        includeRemotive,
        includeAdzuna,
        includeJooble,
        useSavedSources: true,
        keywords: syncKeywords.trim() || null,
        location: syncLocation.trim() || null,
        remoteOnly: syncRemoteOnly || null
      });
      setLastSyncSummary(summary);
      await Promise.all([loadSourcesAndRuns(), loadStoredJobs(filters)]);
      if (onJobsChanged) await onJobsChanged();
      notify(
        "success",
        `Sync complete: ${summary.received} fetched, ${summary.added} added, ${summary.updated} updated.`
      );
    } catch (err) {
      notify("error", err.message);
    } finally {
      setSyncing(false);
    }
  };

  const handleToggleSave = async (job) => {
    try {
      if (job.isSaved) {
        await unsaveJob(job.id);
        notify("info", `Removed "${job.title}" from Saved Jobs.`);
      } else {
        await saveJob(job.id);
        notify("success", `Saved "${job.title}".`);
      }
      await loadStoredJobs(filters);
      if (onJobsChanged) await onJobsChanged();
    } catch (err) {
      notify("error", err.message);
    }
  };

  const handleConfirmDismiss = async () => {
    if (!dismissTarget) return;
    try {
      await dismissJob(dismissTarget.id, dismissReason.trim());
      setDismissTarget(null);
      setDismissReason("");
      await loadStoredJobs(filters);
      if (onJobsChanged) await onJobsChanged();
      notify("info", "Job dismissed.");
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
        notes: "Review the original vacancy details and complete manually.",
        coverLetter: ""
      });
      if (onApplicationsChanged) await onApplicationsChanged();
      notify("success", `Application prepared for "${job.title}".`);
      if (onNavigate) onNavigate("applications");
    } catch (err) {
      if (err.status === 409) {
        notify("warning", "An application already exists for this role. Opening Applications…");
        if (onNavigate) onNavigate("applications");
      } else {
        notify("error", err.message);
      }
    }
  };

  const totalPages = Math.max(1, Math.ceil(totalCount / filters.pageSize));

  return (
    <div className="view-stack" data-testid="view-discover">
      <div className="two-col-grid">
        {/* Saved Job Sources */}
        <section className="panel" aria-labelledby="job-sources-heading">
          <h2 id="job-sources-heading">Saved Job Sources</h2>
          <p className="hint">
            Configure public ATS feeds (Greenhouse, Lever, Ashby, SmartRecruiters, Remotive). No scraping of login-only sites.
          </p>

          <form onSubmit={handleCreateSource} className="view-stack-sm" data-testid="create-source-form">
            <div className="form-grid">
              <label className="field">
                ATS Provider
                <select
                  className="control"
                  value={provider}
                  onChange={(e) => setProvider(e.target.value)}
                  data-testid="source-provider-select"
                >
                  {JOB_PROVIDERS.map((p) => (
                    <option key={p.value} value={p.value}>
                      {p.label}
                    </option>
                  ))}
                </select>
              </label>

              <label className="field">
                Board Slug
                <input
                  className="control"
                  value={boardSlug}
                  onChange={(e) => setBoardSlug(e.target.value)}
                  placeholder={currentProviderMeta.placeholder}
                  data-testid="source-slug-input"
                />
              </label>
            </div>

            <div className="form-grid">
              <label className="field">
                Display Name (optional)
                <input
                  className="control"
                  value={displayName}
                  onChange={(e) => setDisplayName(e.target.value)}
                  placeholder="e.g. Stripe Engineering"
                  data-testid="source-name-input"
                />
              </label>
              <label className="field">
                Default Keywords (optional)
                <input
                  className="control"
                  value={defaultKeywords}
                  onChange={(e) => setDefaultKeywords(e.target.value)}
                  placeholder="e.g. backend, distributed"
                />
              </label>
            </div>

            <button
              type="submit"
              className="btn secondary"
              disabled={creatingSource}
              data-testid="add-source-btn"
            >
              {creatingSource ? "Adding…" : "+ Add Job Source"}
            </button>
          </form>

          <div className="section-divider" />

          <ErrorBanner message={sourceError} onRetry={loadSourcesAndRuns} />

          {loadingSources && sources.length === 0 ? (
            <LoadingState message="Loading configured sources…" />
          ) : sources.length === 0 ? (
            <EmptyState
              title="No saved job sources yet"
              description="Add a Greenhouse, Lever, Ashby, SmartRecruiters, or Remotive source above."
            />
          ) : (
            <div className="entry-list">
              {sources.map((src) => (
                <div
                  key={src.id}
                  className="entry-card"
                  data-testid={`source-card-${src.id}`}
                >
                  <div className="panel-header-row">
                    <div>
                      <div className="item-title-row">
                        <strong>{src.displayName}</strong>
                        <span className="badge badge-brand">{src.provider}</span>
                        <span className="badge badge-muted">{src.boardSlug}</span>
                        <span
                          className={`badge ${
                            src.enabled ? "badge-success" : "badge-muted"
                          }`}
                        >
                          {src.enabled ? "Enabled" : "Paused"}
                        </span>
                      </div>
                      <div className="subtle small-text">
                        Last sync: {src.lastSyncStatus} · {src.lastJobCount} job(s)
                        {src.lastSyncedAtUtc
                          ? ` · ${formatDateTime(src.lastSyncedAtUtc)}`
                          : ""}
                      </div>
                      {src.lastError && (
                        <p className="small-text warning-text">{src.lastError}</p>
                      )}
                    </div>
                    <div className="actions">
                      <button
                        type="button"
                        className="btn ghost small"
                        onClick={() => handleToggleSource(src)}
                      >
                        {src.enabled ? "Pause" : "Enable"}
                      </button>
                      <button
                        type="button"
                        className="btn ghost danger-text small"
                        onClick={() => setDeleteSourceTarget(src)}
                      >
                        Delete
                      </button>
                    </div>
                  </div>
                </div>
              ))}
            </div>
          )}
        </section>

        {/* Sync Runner & History */}
        <section className="panel" aria-labelledby="sync-runner-heading">
          <h2 id="sync-runner-heading">Sync Open Vacancies</h2>
          <p className="hint">
            Fetch from enabled ATS boards and selected India-wide aggregators. Leave keywords blank to build a query from the candidate profile; aggregator feeds require API credentials configured on the server.
          </p>

          <div className="view-stack-sm">
            <div className="form-grid">
              <label className="field">
                Filter Keywords (optional)
                <input
                  className="control"
                  value={syncKeywords}
                  onChange={(e) => setSyncKeywords(e.target.value)}
                  placeholder="e.g. C#, .NET, React"
                  data-testid="sync-keywords-input"
                />
              </label>
              <label className="field">
                Filter Location (optional)
                <input
                  className="control"
                  value={syncLocation}
                  onChange={(e) => setSyncLocation(e.target.value)}
                  placeholder="e.g. New York, Europe"
                  data-testid="sync-location-input"
                />
              </label>
            </div>

            <div className="form-grid">
              <label className="field">
                Ad-hoc Greenhouse Slugs
                <input
                  className="control"
                  value={adHocGreenhouse}
                  onChange={(e) => setAdHocGreenhouse(e.target.value)}
                  placeholder="slug-one, slug-two"
                />
              </label>
              <label className="field">
                Ad-hoc Lever Slugs
                <input
                  className="control"
                  value={adHocLever}
                  onChange={(e) => setAdHocLever(e.target.value)}
                  placeholder="company-a, company-b"
                />
              </label>
            </div>

            <div className="checkbox-row">
              <label className="inline-check">
                <input
                  type="checkbox"
                  checked={syncRemoteOnly}
                  onChange={(e) => setSyncRemoteOnly(e.target.checked)}
                />
                Remote only
              </label>
              <label className="inline-check">
                <input
                  type="checkbox"
                  checked={includeRemotive}
                  onChange={(e) => setIncludeRemotive(e.target.checked)}
                />
                Include Remotive remote feed
              </label>
              <label className="inline-check">
                <input
                  type="checkbox"
                  checked={includeAdzuna}
                  onChange={(e) => setIncludeAdzuna(e.target.checked)}
                />
                Search Adzuna India
                {providerCatalog?.providers && (() => {
                  const adz = providerCatalog.providers.find((p) => p.key === "adzuna");
                  return adz ? (
                    <span className={`badge ${adz.configured ? "badge-success" : "badge-muted"}`}>
                      {adz.configured ? "Configured" : "Needs API key"}
                    </span>
                  ) : null;
                })()}
              </label>
              <label className="inline-check">
                <input
                  type="checkbox"
                  checked={includeJooble}
                  onChange={(e) => setIncludeJooble(e.target.checked)}
                />
                Search Jooble India
                {providerCatalog?.providers && (() => {
                  const joo = providerCatalog.providers.find((p) => p.key === "jooble");
                  return joo ? (
                    <span className={`badge ${joo.configured ? "badge-success" : "badge-muted"}`}>
                      {joo.configured ? "Configured" : "Needs API key"}
                    </span>
                  ) : null;
                })()}
              </label>
            </div>

            {providerCatalog && (
              <p className="subtle small-text" data-testid="provider-readiness-note">
                Automatic workspace refresh:{" "}
                <strong>
                  {providerCatalog.automaticDiscoveryEnabled
                    ? `Enabled (every ${providerCatalog.intervalMinutes} min)`
                    : "Disabled"}
                </strong>
                . Adzuna &amp; Jooble require server credentials in <code>.env</code>; public ATS boards (Greenhouse, Lever, Ashby, SmartRecruiters, Remotive) work immediately.
              </p>
            )}

            <button
              type="button"
              className="btn"
              onClick={handleRunDiscovery}
              disabled={syncing}
              data-testid="sync-now-btn"
            >
              {syncing ? "Syncing Public Job Boards…" : "Sync Now"}
            </button>
          </div>

          {lastSyncSummary && (
            <div className="info-box" style={{ marginTop: 14 }} data-testid="sync-summary-box">
              <strong>Latest Sync Report ({lastSyncSummary.status})</strong>
              <p className="small-text">
                Received: {lastSyncSummary.received} · Added: {lastSyncSummary.added} · Updated:{" "}
                {lastSyncSummary.updated} · Duplicates skipped:{" "}
                {lastSyncSummary.duplicatesSkipped} · Total stored:{" "}
                {lastSyncSummary.totalStored}
              </p>
              {Array.isArray(lastSyncSummary.reports) &&
                lastSyncSummary.reports.length > 0 && (
                  <ul className="compact-bullets">
                    {lastSyncSummary.reports.map((rep, idx) => (
                      <li key={idx}>
                        <strong>
                          {rep.provider}/{rep.boardSlug}
                        </strong>
                        : {rep.succeeded ? `OK (${rep.fetchedCount} jobs)` : `Failed — ${rep.errorMessage}`}
                      </li>
                    ))}
                  </ul>
                )}
            </div>
          )}

          {runs.length > 0 && (
            <div style={{ marginTop: 16 }}>
              <h3>Recent Discovery Runs</h3>
              <ul className="compact-list">
                {runs.slice(0, 5).map((run) => (
                  <li key={run.id} className="compact-item">
                    <span className="small-text">
                      {formatDateTime(run.startedAtUtc)} · {run.status}
                    </span>
                    <span className="subtle small-text">
                      +{run.jobsAdded} added / {run.jobsFetched} fetched
                    </span>
                  </li>
                ))}
              </ul>
            </div>
          )}
        </section>
      </div>

      {/* Stored Jobs Browser */}
      <section className="panel" aria-labelledby="stored-jobs-heading">
        <div className="panel-header-row">
          <div>
            <h2 id="stored-jobs-heading">Discovered Jobs ({totalCount})</h2>
            <p className="hint">
              Search, filter, save, dismiss, or prepare applications from your local job catalog.
            </p>
          </div>
        </div>

        <div className="toolbar">
          <label className="field">
            Search
            <input
              className="control"
              value={filters.query}
              onChange={(e) =>
                setFilters((f) => ({ ...f, query: e.target.value, page: 1 }))
              }
              placeholder="Title, company, skill…"
              data-testid="discover-search-input"
            />
          </label>
          <label className="field">
            Location
            <input
              className="control"
              value={filters.location}
              onChange={(e) =>
                setFilters((f) => ({ ...f, location: e.target.value, page: 1 }))
              }
              placeholder="City or Remote"
            />
          </label>
          <label className="field">
            Provider
            <select
              className="control"
              value={filters.source}
              onChange={(e) =>
                setFilters((f) => ({ ...f, source: e.target.value, page: 1 }))
              }
              data-testid="discover-source-filter"
            >
              <option value="">All providers</option>
              {JOB_PROVIDERS.map((p) => (
                <option key={p.value} value={p.value}>
                  {p.label}
                </option>
              ))}
            </select>
          </label>
          <label className="field">
            Work Mode
            <select
              className="control"
              value={filters.workMode}
              onChange={(e) =>
                setFilters((f) => ({ ...f, workMode: e.target.value, page: 1 }))
              }
            >
              <option value="">Any mode</option>
              <option value="Remote">Remote</option>
              <option value="Hybrid">Hybrid</option>
              <option value="On-site">On-site</option>
            </select>
          </label>
          <label className="field">
            Employment Type
            <select
              className="control"
              value={filters.employmentType}
              onChange={(e) => setFilters((f) => ({ ...f, employmentType: e.target.value, page: 1 }))}
            >
              <option value="">Any type</option>
              <option value="Full-time">Full-time</option>
              <option value="Contract">Contract</option>
              <option value="Part-time">Part-time</option>
              <option value="Internship">Internship</option>
            </select>
          </label>
          <label className="field">
            Experience Level
            <select
              className="control"
              value={filters.experienceLevel}
              onChange={(e) => setFilters((f) => ({ ...f, experienceLevel: e.target.value, page: 1 }))}
            >
              <option value="">Any experience</option>
              <option value="Entry">Entry</option>
              <option value="Mid">Mid</option>
              <option value="Senior">Senior</option>
              <option value="Staff/Lead">Staff / Lead</option>
            </select>
          </label>
          <label className="inline-check">
            <input
              type="checkbox"
              checked={filters.includeDismissed}
              onChange={(e) =>
                setFilters((f) => ({
                  ...f,
                  includeDismissed: e.target.checked,
                  page: 1
                }))
              }
            />
            Include dismissed
          </label>
          <label className="inline-check">
            <input
              type="checkbox"
              checked={filters.includeStale}
              onChange={(e) =>
                setFilters((f) => ({
                  ...f,
                  includeStale: e.target.checked,
                  page: 1
                }))
              }
            />
            Include stale
          </label>
        </div>

        <ErrorBanner message={jobsError} onRetry={() => loadStoredJobs(filters)} />

        {loadingJobs && jobs.length === 0 ? (
          <LoadingState message="Loading discovered vacancies…" />
        ) : jobs.length === 0 ? (
          <EmptyState
            title="No stored jobs match your filters"
            description="Configure a job source and click Sync Now, or relax your search filters."
          />
        ) : (
          <>
            <div className="entry-list">
              {jobs.map((job) => (
                <article
                  key={job.id}
                  className="job-card"
                  data-testid={`discover-job-${job.id}`}
                >
                  <div className="job-main">
                    <div className="item-title-row">
                      <h3>{job.title}</h3>
                      <span className="badge badge-brand">{job.source}</span>
                      <span className="badge badge-muted">{job.sourceType || "Unclassified source"}</span>
                      <span className={`badge ${job.sourceVerificationStatus === "ATS_PROVIDER_DOMAIN_MATCH" ? "badge-success" : "badge-warning"}`}>{job.sourceVerificationStatus || "UNCLASSIFIED_SOURCE"}</span>
                      {job.workMode && job.workMode !== "Unknown" && (
                        <span className="badge badge-muted">{job.workMode}</span>
                      )}
                      {job.isStale && <span className="badge badge-warning">Stale</span>}
                      {job.isSaved && <span className="badge badge-success">Saved</span>}
                    </div>
                    <p className="subtle small-text">
                      {job.company} · {job.location || "Location unlisted"} ·{" "}
                      {job.employmentType || "Full-time"}
                      {job.compensationText ? ` · ${job.compensationText}` : ""}
                    </p>
                    {job.sourceTrustNote && <p className="subtle small-text">{job.sourceTrustNote}</p>}
                    {Array.isArray(job.skills) && job.skills.length > 0 && (
                      <div className="chip-group">
                        {job.skills.slice(0, 10).map((s) => (
                          <span key={s} className="chip">
                            {s}
                          </span>
                        ))}
                      </div>
                    )}
                    <div className="actions" style={{ marginTop: 8 }}>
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
                      <button
                        type="button"
                        className="btn ghost small"
                        onClick={() => setInspectJob(job)}
                      >
                        Description
                      </button>
                    </div>
                  </div>
                  <div className="job-actions">
                    <button
                      type="button"
                      className="btn secondary small"
                      onClick={() => handleToggleSave(job)}
                      data-testid={`save-job-btn-${job.id}`}
                    >
                      {job.isSaved ? "Unsave" : "Save"}
                    </button>
                    {!job.isDismissed && (
                      <button
                        type="button"
                        className="btn ghost small"
                        onClick={() => {
                          setDismissTarget(job);
                          setDismissReason("");
                        }}
                      >
                        Dismiss
                      </button>
                    )}
                    <button
                      type="button"
                      className="btn small"
                      onClick={() => handlePrepareApplication(job)}
                      data-testid={`prepare-app-btn-${job.id}`}
                    >
                      Prepare Application
                    </button>
                  </div>
                </article>
              ))}
            </div>

            <div className="pagination-bar">
              <span className="subtle small-text">
                Page {filters.page} of {totalPages} ({totalCount} total jobs)
              </span>
              <div className="actions">
                <button
                  type="button"
                  className="btn secondary small"
                  disabled={filters.page <= 1}
                  onClick={() =>
                    setFilters((f) => ({ ...f, page: Math.max(1, f.page - 1) }))
                  }
                >
                  Previous
                </button>
                <button
                  type="button"
                  className="btn secondary small"
                  disabled={filters.page >= totalPages}
                  onClick={() =>
                    setFilters((f) => ({ ...f, page: f.page + 1 }))
                  }
                >
                  Next
                </button>
              </div>
            </div>
          </>
        )}
      </section>

      <ConfirmModal
        open={Boolean(deleteSourceTarget)}
        title="Delete Job Source?"
        description={`Remove "${deleteSourceTarget?.displayName}" (${deleteSourceTarget?.provider}/${deleteSourceTarget?.boardSlug})? Previously discovered jobs remain stored.`}
        confirmLabel="Delete Source"
        tone="danger"
        busy={deletingSource}
        onConfirm={confirmDeleteSource}
        onCancel={() => setDeleteSourceTarget(null)}
      />

      <ConfirmModal
        open={Boolean(dismissTarget)}
        title="Dismiss Job Posting?"
        description={`Hide "${dismissTarget?.title}" at ${dismissTarget?.company} from active recommendations. You can restore it anytime from Saved Jobs → Dismissed.`}
        confirmLabel="Dismiss Job"
        onConfirm={handleConfirmDismiss}
        onCancel={() => setDismissTarget(null)}
      >
        <label className="field">
          Reason (optional)
          <input
            className="control"
            value={dismissReason}
            onChange={(e) => setDismissReason(e.target.value)}
            placeholder="e.g. Wrong timezone, requires relocation"
          />
        </label>
      </ConfirmModal>

      <TextPreviewModal
        open={Boolean(inspectJob)}
        title={inspectJob?.title || "Job Details"}
        subtitle={
          inspectJob ? `${inspectJob.company} · ${inspectJob.location}` : ""
        }
        content={inspectJob?.description}
        onClose={() => setInspectJob(null)}
      />
    </div>
  );
}
