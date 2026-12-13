"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import {
  analyzeJobMatch,
  createApplication,
  dismissJob,
  getJobMatches,
  safeJsonParse,
  saveJob,
  unsaveJob
} from "../../lib/api";
import {
  ConfirmModal,
  EmptyState,
  ErrorBanner,
  LoadingState
} from "../ToastAndModal";

export default function RecommendedView({
  resumes = [],
  settings,
  refreshRevision = 0,
  onJobsChanged,
  onApplicationsChanged,
  onNavigate,
  notify
}) {
  const [matches, setMatches] = useState([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");

  const [minScore, setMinScore] = useState(0);
  const [search, setSearch] = useState("");
  const [includeDismissed, setIncludeDismissed] = useState(false);
  const [includeStale, setIncludeStale] = useState(false);

  const [analyzingId, setAnalyzingId] = useState(null);
  const [aiInsightsByJob, setAiInsightsByJob] = useState({});
  const [dismissTarget, setDismissTarget] = useState(null);
  const [dismissReason, setDismissReason] = useState("");

  const loadMatches = useCallback(async () => {
    setLoading(true);
    setError("");
    try {
      const data = await getJobMatches({
        minScore: minScore > 0 ? minScore : undefined,
        includeDismissed,
        includeStale
      });
      setMatches(Array.isArray(data) ? data : []);
    } catch (err) {
      setError(err.message);
    } finally {
      setLoading(false);
    }
  }, [minScore, includeDismissed, includeStale]);

  useEffect(() => {
    void refreshRevision;
    loadMatches();
  }, [loadMatches, refreshRevision]);

  const visibleMatches = useMemo(() => {
    const q = search.trim().toLowerCase();
    if (!q) return matches;
    return matches.filter((m) => {
      const j = m.job || {};
      const haystack = `${j.title || ""} ${j.company || ""} ${j.location || ""} ${j.description || ""} ${(m.matchedSkills || []).join(" ")}`.toLowerCase();
      return haystack.includes(q);
    });
  }, [matches, search]);

  const weights = settings?.matchingWeights || {
    requiredSkillWeight: 45,
    preferredSkillWeight: 15,
    experienceWeight: 15,
    titleWeight: 10,
    locationWeight: 5,
    remoteWeight: 5,
    employmentTypeWeight: 5
  };

  const handleToggleSave = async (job) => {
    try {
      if (job.isSaved) {
        await unsaveJob(job.id);
        notify("info", `Unsaved "${job.title}".`);
      } else {
        await saveJob(job.id);
        notify("success", `Saved "${job.title}".`);
      }
      await loadMatches();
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
      await loadMatches();
      if (onJobsChanged) await onJobsChanged();
      notify("info", "Job dismissed from recommendations.");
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
        notify("warning", "Application already exists for this role.");
        if (onNavigate) onNavigate("applications");
      } else {
        notify("error", err.message);
      }
    }
  };

  const handleAnalyzeMatch = async (jobId) => {
    setAnalyzingId(jobId);
    try {
      const insight = await analyzeJobMatch(jobId);
      setAiInsightsByJob((prev) => ({ ...prev, [jobId]: insight }));
      notify("success", "AI deep match analysis completed.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setAnalyzingId(null);
    }
  };

  return (
    <div className="view-stack" data-testid="view-recommended">
      <div className="callout-banner info" role="note">
        <div>
          <strong>Transparent Criteria Alignment — Not a Hiring Probability</strong>
          <p className="small-text subtle">
            Scores reflect transparent deterministic coverage of skills, experience, title, work mode, location, and employment type. Always verify missing requirements manually.
          </p>
        </div>
      </div>

      <section className="panel">
        <div className="panel-header-row">
          <div>
            <h2>Recommended Jobs ({visibleMatches.length})</h2>
            <p className="hint">Filter by minimum alignment score, search keywords, or toggle stale/dismissed records.</p>
          </div>
          <button
            type="button"
            className="btn secondary"
            onClick={loadMatches}
            disabled={loading}
          >
            Refresh Matches
          </button>
        </div>

        <div className="toolbar">
          <label className="field">
            Search Matches
            <input
              className="control"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Role, company, skill…"
              data-testid="recommended-search-input"
            />
          </label>

          <label className="field">
            Minimum Score ({minScore}%)
            <input
              type="range"
              min="0"
              max="95"
              step="5"
              value={minScore}
              onChange={(e) => setMinScore(Number(e.target.value))}
              aria-label="Minimum match score"
              data-testid="recommended-minscore-input"
            />
          </label>

          <label className="inline-check">
            <input
              type="checkbox"
              checked={includeDismissed}
              onChange={(e) => setIncludeDismissed(e.target.checked)}
            />
            Include dismissed
          </label>

          <label className="inline-check">
            <input
              type="checkbox"
              checked={includeStale}
              onChange={(e) => setIncludeStale(e.target.checked)}
            />
            Include stale
          </label>
        </div>

        <ErrorBanner message={error} onRetry={loadMatches} />

        {loading && matches.length === 0 ? (
          <LoadingState message="Calculating transparent match scores…" />
        ) : visibleMatches.length === 0 ? (
          <EmptyState
            title="No matching jobs found"
            description="Discover jobs from public ATS boards or lower your minimum score filter."
            action={
              onNavigate ? (
                <button
                  type="button"
                  className="btn"
                  onClick={() => onNavigate("discover")}
                >
                  Go to Discover Jobs
                </button>
              ) : null
            }
          />
        ) : (
          <div className="entry-list">
            {visibleMatches.map((match) => {
              const job = match.job;
              const breakdown = match.breakdown || {};
              const persistedAi = safeJsonParse(job.aiMatchAnalysisJson, null);
              const aiInsight = aiInsightsByJob[job.id] || persistedAi;

              const breakdownBars = [
                {
                  label: "Required Skills",
                  val: breakdown.requiredSkillsScore ?? 0,
                  max: weights.requiredSkillWeight || 45
                },
                {
                  label: "Preferred Skills",
                  val: breakdown.preferredSkillsScore ?? 0,
                  max: weights.preferredSkillWeight || 15
                },
                {
                  label: "Experience",
                  val: breakdown.experienceScore ?? 0,
                  max: weights.experienceWeight || 15
                },
                {
                  label: "Title Relevance",
                  val: breakdown.titleRelevanceScore ?? 0,
                  max: weights.titleWeight || 10
                },
                {
                  label: "Location",
                  val: breakdown.locationScore ?? 0,
                  max: weights.locationWeight || 5
                },
                {
                  label: "Remote / Mode",
                  val: breakdown.remoteScore ?? 0,
                  max: weights.remoteWeight || 5
                },
                {
                  label: "Employment Type",
                  val: breakdown.employmentTypeScore ?? 0,
                  max: weights.employmentTypeWeight || 5
                }
              ];

              return (
                <article
                  key={job.id}
                  className="match-card"
                  data-testid={`match-card-${job.id}`}
                >
                  <div className="panel-header-row">
                    <div>
                      <div className="item-title-row">
                        <h3>{job.title}</h3>
                        <span className="badge badge-brand">{job.source}</span>
                        <span className="badge badge-muted">{job.sourceType || "Unclassified source"}</span>
                        <span className={`badge ${job.sourceVerificationStatus === "ATS_PROVIDER_DOMAIN_MATCH" ? "badge-success" : "badge-warning"}`}>{job.sourceVerificationStatus || "UNCLASSIFIED_SOURCE"}</span>
                        {job.isSaved && (
                          <span className="badge badge-success">Saved</span>
                        )}
                        {job.isDismissed && (
                          <span className="badge badge-muted">Dismissed</span>
                        )}
                        {job.isStale && (
                          <span className="badge badge-warning">Stale</span>
                        )}
                      </div>
                      <p className="subtle small-text">
                        {job.company} · {job.location || "Location unlisted"} ·{" "}
                        {job.workMode || (job.isRemote ? "Remote" : "Unspecified")} ·{" "}
                        {job.employmentType || "Full-time"}
                      </p>
                      {job.sourceTrustNote && <p className="subtle small-text">{job.sourceTrustNote}</p>}
                    </div>

                    <div className="actions">
                      <span
                        className={`score-pill ${
                          match.score >= 70
                            ? "high"
                            : match.score >= 45
                            ? "mid"
                            : "low"
                        }`}
                        data-testid={`match-score-${job.id}`}
                      >
                        {match.score}%
                      </span>
                    </div>
                  </div>

                  <p className="small-text" style={{ marginTop: 8 }}>
                    {match.explanation}
                  </p>

                  {/* Compatibility badges */}
                  <div className="chip-group">
                    {match.experienceCompatibility && (
                      <span className="badge badge-muted">
                        Exp: {match.experienceCompatibility}
                      </span>
                    )}
                    {match.seniorityCompatibility && (
                      <span className="badge badge-muted">
                        Seniority: {match.seniorityCompatibility}
                      </span>
                    )}
                    {match.remoteCompatibility && (
                      <span className="badge badge-muted">
                        Work Mode: {match.remoteCompatibility}
                      </span>
                    )}
                    {match.locationCompatibility && (
                      <span className="badge badge-muted">
                        Location: {match.locationCompatibility}
                      </span>
                    )}
                    {match.noticePeriodCompatibility && (
                      <span className="badge badge-muted">
                        Notice: {match.noticePeriodCompatibility}
                      </span>
                    )}
                    {match.compensationCompatibility && (
                      <span className="badge badge-muted">
                        Comp: {match.compensationCompatibility}
                      </span>
                    )}
                  </div>

                  {/* Breakdown bars */}
                  <div className="breakdown-grid">
                    {breakdownBars.map((bar) => {
                      const pct =
                        bar.max > 0
                          ? Math.min(100, Math.round((bar.val / bar.max) * 100))
                          : 0;
                      return (
                        <div key={bar.label} className="breakdown-item">
                          <div className="breakdown-label">
                            <span>{bar.label}</span>
                            <span>
                              {bar.val}/{bar.max}
                            </span>
                          </div>
                          <div className="progress-track thin">
                            <div
                              className="progress-fill"
                              style={{ width: `${pct}%` }}
                            />
                          </div>
                        </div>
                      );
                    })}
                  </div>

                  {/* Skills & Signals */}
                  <div className="two-col-grid" style={{ marginTop: 10 }}>
                    <div>
                      <span className="field-label-text">Matched Skills</span>
                      <div className="chip-group">
                        {match.matchedSkills?.length ? (
                          match.matchedSkills.map((sk) => (
                            <span key={sk} className="chip chip-success">
                              ✓ {sk}
                            </span>
                          ))
                        ) : (
                          <span className="subtle small-text">
                            No required skill overlap detected
                          </span>
                        )}
                        {match.preferredMatchedSkills?.map((sk) => (
                          <span key={`pref-${sk}`} className="chip">
                            + {sk} (pref)
                          </span>
                        ))}
                      </div>
                    </div>

                    <div>
                      <span className="field-label-text">Missing / Unverified Skills</span>
                      <div className="chip-group">
                        {match.missingSkills?.length ? (
                          match.missingSkills.map((sk) => (
                            <span key={sk} className="chip chip-warning">
                              Gap: {sk}
                            </span>
                          ))
                        ) : (
                          <span className="subtle small-text">
                            No missing required skills detected
                          </span>
                        )}
                      </div>
                    </div>
                  </div>

                  {(match.recommendationReasons?.length > 0 ||
                    match.concerns?.length > 0 ||
                    match.verificationNeeded?.length > 0) && (
                    <div className="signals-grid">
                      {match.recommendationReasons?.length > 0 && (
                        <div className="signal-box">
                          <strong>Strengths</strong>
                          <ul className="compact-bullets">
                            {match.recommendationReasons.map((r, i) => (
                              <li key={i}>{r}</li>
                            ))}
                          </ul>
                        </div>
                      )}
                      {match.concerns?.length > 0 && (
                        <div className="signal-box warning">
                          <strong>Concerns</strong>
                          <ul className="compact-bullets">
                            {match.concerns.map((c, i) => (
                              <li key={i}>{c}</li>
                            ))}
                          </ul>
                        </div>
                      )}
                      {match.verificationNeeded?.length > 0 && (
                        <div className="signal-box info">
                          <strong>Verification Needed</strong>
                          <ul className="compact-bullets">
                            {match.verificationNeeded.map((v, i) => (
                              <li key={i}>{v}</li>
                            ))}
                          </ul>
                        </div>
                      )}
                    </div>
                  )}

                  {aiInsight?.candidateMatch && (
                    <div
                      className="ai-subpanel"
                      style={{ marginTop: 12 }}
                      data-testid={`ai-insight-${job.id}`}
                    >
                      <strong>AI Deep Match Analysis</strong>
                      <p className="small-text">
                        {aiInsight.candidateMatch.alignmentSummary}
                      </p>
                      {aiInsight.candidateMatch.recommendedNextStep && (
                        <p className="small-text">
                          <strong>Recommended Next Step:</strong>{" "}
                          {aiInsight.candidateMatch.recommendedNextStep}
                        </p>
                      )}
                      {aiInsight.disclaimer && (
                        <p className="subtle small-text">{aiInsight.disclaimer}</p>
                      )}
                    </div>
                  )}

                  <div className="panel-header-row" style={{ marginTop: 12 }}>
                    <div className="actions">
                      {job.url && (
                        <a
                          href={job.url}
                          target="_blank"
                          rel="noreferrer"
                          className="link-inline"
                        >
                          Open Original Vacancy ↗
                        </a>
                      )}
                    </div>
                    <div className="actions">
                      <button
                        type="button"
                        className="btn secondary small"
                        disabled={analyzingId === job.id}
                        onClick={() => handleAnalyzeMatch(job.id)}
                        data-testid={`analyze-match-btn-${job.id}`}
                      >
                        {analyzingId === job.id
                          ? "Analyzing…"
                          : "AI Deep Match Analysis"}
                      </button>
                      <button
                        type="button"
                        className="btn secondary small"
                        onClick={() => handleToggleSave(job)}
                        data-testid={`recommended-save-btn-${job.id}`}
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
                          data-testid={`recommended-dismiss-btn-${job.id}`}
                        >
                          Dismiss
                        </button>
                      )}
                      <button
                        type="button"
                        className="btn small"
                        onClick={() => handlePrepareApplication(job)}
                        data-testid={`recommended-prepare-btn-${job.id}`}
                      >
                        Prepare Application
                      </button>
                    </div>
                  </div>
                </article>
              );
            })}
          </div>
        )}
      </section>

      <ConfirmModal
        open={Boolean(dismissTarget)}
        title="Dismiss Recommended Role?"
        description={`Hide "${dismissTarget?.title}" at ${dismissTarget?.company} from recommendations.`}
        confirmLabel="Dismiss Role"
        onConfirm={handleConfirmDismiss}
        onCancel={() => setDismissTarget(null)}
      >
        <label className="field">
          Reason (optional)
          <input
            className="control"
            value={dismissReason}
            onChange={(e) => setDismissReason(e.target.value)}
            placeholder="e.g. Missing required visa sponsorship"
            data-testid="dismiss-reason-input"
          />
        </label>
      </ConfirmModal>
    </div>
  );
}
