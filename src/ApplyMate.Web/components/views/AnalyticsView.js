"use client";

import { useCallback, useEffect, useState } from "react";
import {
  APPLICATION_STAGES,
  JOB_PROVIDERS,
  STAGE_LABELS,
  exportAnalytics,
  formatDateTime,
  getAnalyticsOverview
} from "../../lib/api";
import { EmptyState, ErrorBanner, LoadingState } from "../ToastAndModal";

export default function AnalyticsView({
  onOpenApplication,
  notify
}) {
  const [fromDate, setFromDate] = useState("");
  const [toDate, setToDate] = useState("");
  const [source, setSource] = useState("");

  const [overview, setOverview] = useState(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");

  const loadOverview = useCallback(async () => {
    setLoading(true);
    setError("");
    try {
      const fromUtc = fromDate ? new Date(`${fromDate}T00:00:00Z`).toISOString() : undefined;
      const toUtc = toDate ? new Date(`${toDate}T23:59:59Z`).toISOString() : undefined;
      const data = await getAnalyticsOverview({
        fromUtc,
        toUtc,
        source: source || undefined
      });
      setOverview(data);
    } catch (err) {
      setError(err.message);
    } finally {
      setLoading(false);
    }
  }, [fromDate, toDate, source]);

  useEffect(() => {
    loadOverview();
  }, [loadOverview]);

  const handleExport = async (format) => {
    try {
      const fromUtc = fromDate ? new Date(`${fromDate}T00:00:00Z`).toISOString() : undefined;
      const toUtc = toDate ? new Date(`${toDate}T23:59:59Z`).toISOString() : undefined;
      await exportAnalytics(format, {
        fromUtc,
        toUtc,
        source: source || undefined
      });
      notify("success", `Analytics exported as ${format.toUpperCase()}.`);
    } catch (err) {
      notify("error", err.message);
    }
  };

  const defs = overview?.metricDefinitions || {};
  const rates = overview?.conversionRates || {
    savedToPreparedPct: 0,
    preparedToSubmittedPct: 0,
    submittedToInterviewPct: 0,
    interviewToOfferPct: 0
  };
  const stagesBreakdown = overview?.stagesBreakdown || {};
  const maxStageCount = Math.max(
    1,
    ...APPLICATION_STAGES.map((st) => stagesBreakdown[st] || 0)
  );

  return (
    <div className="view-stack" data-testid="view-analytics">
      <section className="panel">
        <div className="panel-header-row">
          <div>
            <h2>Job Search Analytics & Funnel</h2>
            <p className="hint">
              Explicit separation between prepared drafts and submitted applications, with transparent metric definitions.
            </p>
          </div>
          <div className="actions">
            <button
              type="button"
              className="btn secondary small"
              onClick={() => handleExport("json")}
              data-testid="analytics-export-json-btn"
            >
              Export JSON
            </button>
            <button
              type="button"
              className="btn secondary small"
              onClick={() => handleExport("csv")}
              data-testid="analytics-export-csv-btn"
            >
              Export CSV
            </button>
          </div>
        </div>

        <div className="toolbar">
          <label className="field">
            From Date (UTC)
            <input
              type="date"
              className="control"
              value={fromDate}
              onChange={(e) => setFromDate(e.target.value)}
              data-testid="analytics-from-input"
            />
          </label>
          <label className="field">
            To Date (UTC)
            <input
              type="date"
              className="control"
              value={toDate}
              onChange={(e) => setToDate(e.target.value)}
              data-testid="analytics-to-input"
            />
          </label>
          <label className="field">
            Job Source Filter
            <select
              className="control"
              value={source}
              onChange={(e) => setSource(e.target.value)}
              data-testid="analytics-source-select"
            >
              <option value="">All Sources</option>
              {JOB_PROVIDERS.map((p) => (
                <option key={p.value} value={p.value}>
                  {p.label}
                </option>
              ))}
            </select>
          </label>
          <button
            type="button"
            className="btn secondary"
            onClick={() => {
              setFromDate("");
              setToDate("");
              setSource("");
            }}
          >
            Reset Filters
          </button>
        </div>
      </section>

      <ErrorBanner message={error} onRetry={loadOverview} />

      {loading && !overview ? (
        <LoadingState message="Computing analytics funnel…" />
      ) : overview ? (
        <>
          {/* Headline KPI Cards */}
          <section className="stats-grid" data-testid="analytics-kpi-grid">
            <div className="stat-card">
              <span className="stat-label">Jobs Discovered</span>
              <strong className="stat-value" data-testid="metric-jobs-discovered">
                {overview.jobsDiscovered}
              </strong>
              <span className="stat-sub">
                {overview.jobsSaved} saved · {overview.jobsDismissed} dismissed
              </span>
            </div>
            <div className="stat-card">
              <span className="stat-label">Prepared (Pre-Submit)</span>
              <strong className="stat-value" data-testid="metric-apps-prepared">
                {overview.applicationsPrepared}
              </strong>
              <span className="stat-sub">
                {overview.applicationsReadyForReview} ready for review
              </span>
            </div>
            <div className="stat-card">
              <span className="stat-label">Explicitly Submitted</span>
              <strong className="stat-value" data-testid="metric-apps-submitted">
                {overview.applicationsSubmitted}
              </strong>
              <span className="stat-sub">
                {overview.assessments} assessments · {overview.screenings} screenings
              </span>
            </div>
            <div className="stat-card">
              <span className="stat-label">Interviews & Offers</span>
              <strong className="stat-value" data-testid="metric-interviews">
                {overview.interviewsReceived} / {overview.offersReceived}
              </strong>
              <span className="stat-sub">
                {overview.rejections} rejected · {overview.withdrawn} withdrawn
              </span>
            </div>
          </section>

          {/* Conversion Funnel with Metric Definitions */}
          <section className="panel" aria-labelledby="conversion-funnel-heading">
            <h2 id="conversion-funnel-heading">Conversion Funnel & Definitions</h2>
            <div className="stats-grid">
              <div className="stat-card">
                <span className="stat-label">Saved → Prepared</span>
                <strong className="stat-value">{rates.savedToPreparedPct}%</strong>
                {defs.savedToPreparedPct && (
                  <p className="subtle small-text">{defs.savedToPreparedPct}</p>
                )}
              </div>
              <div className="stat-card">
                <span className="stat-label">Prepared → Submitted</span>
                <strong className="stat-value">{rates.preparedToSubmittedPct}%</strong>
                {defs.preparedToSubmittedPct && (
                  <p className="subtle small-text">{defs.preparedToSubmittedPct}</p>
                )}
              </div>
              <div className="stat-card">
                <span className="stat-label">Submitted → Interview</span>
                <strong className="stat-value">{rates.submittedToInterviewPct}%</strong>
                {defs.submittedToInterviewPct && (
                  <p className="subtle small-text">{defs.submittedToInterviewPct}</p>
                )}
              </div>
              <div className="stat-card">
                <span className="stat-label">Interview → Offer</span>
                <strong className="stat-value">{rates.interviewToOfferPct}%</strong>
                {defs.interviewToOfferPct && (
                  <p className="subtle small-text">{defs.interviewToOfferPct}</p>
                )}
              </div>
            </div>
            {(defs.applicationsPrepared || defs.applicationsSubmitted) && (
              <div className="info-box" style={{ marginTop: 12 }}>
                {defs.applicationsPrepared && (
                  <p className="small-text">
                    <strong>Prepared Definition:</strong> {defs.applicationsPrepared}
                  </p>
                )}
                {defs.applicationsSubmitted && (
                  <p className="small-text">
                    <strong>Submitted Definition:</strong> {defs.applicationsSubmitted}
                  </p>
                )}
              </div>
            )}
          </section>

          {/* Stage Distribution & Activity */}
          <div className="two-col-grid">
            <section className="panel">
              <h3>12-Stage Pipeline Distribution</h3>
              <div className="breakdown-grid single">
                {APPLICATION_STAGES.map((stage) => {
                  const count = stagesBreakdown[stage] || 0;
                  const pct = Math.round((count / maxStageCount) * 100);
                  return (
                    <div key={stage} className="breakdown-item">
                      <div className="breakdown-label">
                        <span>{STAGE_LABELS[stage] || stage}</span>
                        <strong>{count}</strong>
                      </div>
                      <div className="progress-track thin">
                        <div className="progress-fill" style={{ width: `${pct}%` }} />
                      </div>
                    </div>
                  );
                })}
              </div>
            </section>

            <section className="panel">
              <h3>Activity Over Time</h3>
              {!overview.activityOverTime?.length ? (
                <EmptyState
                  title="No dated activity yet"
                  description="Sync jobs and start applications to populate daily activity."
                />
              ) : (
                <div className="table-wrap">
                  <table className="data-table">
                    <thead>
                      <tr>
                        <th>Date</th>
                        <th>Jobs Discovered</th>
                        <th>Apps Started</th>
                        <th>Submitted</th>
                      </tr>
                    </thead>
                    <tbody>
                      {overview.activityOverTime.slice(-14).map((pt) => (
                        <tr key={pt.date}>
                          <td>{pt.date}</td>
                          <td>{pt.jobsDiscovered}</td>
                          <td>{pt.applicationsStarted}</td>
                          <td>{pt.applicationsSubmitted}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </section>
          </div>

          {/* Source & Role Category Breakdowns */}
          <div className="two-col-grid">
            <section className="panel">
              <h3>Breakdown by Job Source</h3>
              {!overview.bySource?.length ? (
                <EmptyState title="No source activity" description="Run job discovery to see source performance." />
              ) : (
                <div className="table-wrap">
                  <table className="data-table">
                    <thead>
                      <tr>
                        <th>Source</th>
                        <th>Discovered</th>
                        <th>Saved</th>
                        <th>Apps</th>
                        <th>Submitted</th>
                        <th>Interviews</th>
                        <th>Offers</th>
                      </tr>
                    </thead>
                    <tbody>
                      {overview.bySource.map((row) => (
                        <tr key={row.source}>
                          <td>{row.source}</td>
                          <td>{row.jobsDiscovered}</td>
                          <td>{row.jobsSaved}</td>
                          <td>{row.applicationsTotal}</td>
                          <td>{row.applicationsSubmitted}</td>
                          <td>{row.interviewsReceived}</td>
                          <td>{row.offersReceived}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </section>

            <section className="panel">
              <h3>Breakdown by Role Category</h3>
              {!overview.byRoleCategory?.length ? (
                <EmptyState title="No role categories tracked" description="Set Role Category on applications to compare performance." />
              ) : (
                <div className="table-wrap">
                  <table className="data-table">
                    <thead>
                      <tr>
                        <th>Category</th>
                        <th>Total</th>
                        <th>Prepared</th>
                        <th>Submitted</th>
                        <th>Interviews</th>
                        <th>Offers</th>
                      </tr>
                    </thead>
                    <tbody>
                      {overview.byRoleCategory.map((row) => (
                        <tr key={row.roleCategory}>
                          <td>{row.roleCategory}</td>
                          <td>{row.total}</td>
                          <td>{row.prepared}</td>
                          <td>{row.submitted}</td>
                          <td>{row.interviewsReceived}</td>
                          <td>{row.offersReceived}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </section>
          </div>

          {/* Due Follow-ups & Upcoming Interviews */}
          <div className="two-col-grid">
            <section className="panel">
              <h3>
                Due Follow-Ups ({overview.followUpsDueCount} total ·{" "}
                {overview.overdueFollowUpsCount} overdue)
              </h3>
              {!overview.dueTasks?.length ? (
                <EmptyState title="All caught up!" description="No pending follow-up tasks." />
              ) : (
                <ul className="compact-list">
                  {overview.dueTasks.map((t, idx) => (
                    <li key={t.taskId || idx} className="compact-item">
                      <div>
                        <div className="item-title-row">
                          <strong>{t.title}</strong>
                          {t.isOverdue && <span className="badge badge-danger">Overdue</span>}
                        </div>
                        <span className="subtle small-text">
                          {t.jobTitle} · {t.company} · Due {formatDateTime(t.dueAtUtc)}
                        </span>
                      </div>
                      {onOpenApplication && (
                        <button
                          type="button"
                          className="btn secondary small"
                          onClick={() => onOpenApplication(t.jobApplicationId)}
                        >
                          Open
                        </button>
                      )}
                    </li>
                  ))}
                </ul>
              )}
            </section>

            <section className="panel">
              <h3>Upcoming Interviews ({overview.upcomingInterviewsCount})</h3>
              {!overview.upcomingInterviews?.length ? (
                <EmptyState title="No upcoming interviews" description="Schedule interviews inside application details." />
              ) : (
                <ul className="compact-list">
                  {overview.upcomingInterviews.map((iv) => (
                    <li key={iv.jobApplicationId} className="compact-item">
                      <div>
                        <strong>{iv.jobTitle}</strong>
                        <div className="subtle small-text">
                          {iv.company} · {formatDateTime(iv.interviewAtUtc)}
                        </div>
                      </div>
                      {onOpenApplication && (
                        <button
                          type="button"
                          className="btn secondary small"
                          onClick={() => onOpenApplication(iv.jobApplicationId)}
                        >
                          Open
                        </button>
                      )}
                    </li>
                  ))}
                </ul>
              )}
            </section>
          </div>
        </>
      ) : null}
    </div>
  );
}
