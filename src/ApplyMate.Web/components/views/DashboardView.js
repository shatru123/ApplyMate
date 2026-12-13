"use client";

import { STAGE_LABELS, formatDateTime } from "../../lib/api";
import { EmptyState, ErrorBanner, LoadingState } from "../ToastAndModal";

export default function DashboardView({
  loading,
  error,
  onRetry,
  profile,
  matches = [],
  applications = [],
  resumes = [],
  analytics,
  onNavigate,
  onOpenApplication
}) {
  if (loading && !profile) {
    return <LoadingState message="Loading your ApplyMate workspace dashboard…" />;
  }

  const completeness = profile?.completeness || {
    score: 0,
    completedSections: [],
    missingSections: [],
    nextRecommendedSteps: []
  };

  const submittedStages = new Set([
    "Applied",
    "Assessment",
    "RecruiterScreening",
    "Interview",
    "Offer",
    "Rejected"
  ]);
  const submittedCount = applications.filter(
    (a) => submittedStages.has(a.status) || Boolean(a.appliedAtUtc)
  ).length;

  const dueTasks = analytics?.dueTasks || [];
  const upcomingInterviews = analytics?.upcomingInterviews || [];
  const topMatches = matches.slice(0, 3);

  return (
    <div className="view-stack" data-testid="view-dashboard">
      <ErrorBanner message={error} onRetry={onRetry} />

      {profile?.pendingSuggestionsCount > 0 && (
        <div className="callout-banner warning" role="region" aria-label="Pending profile suggestions">
          <div>
            <strong>
              {profile.pendingSuggestionsCount} pending profile suggestion
              {profile.pendingSuggestionsCount === 1 ? "" : "s"} awaiting your review
            </strong>
            <p className="subtle small-text">
              Resume parsing or AI summary generation proposed updates. Review and approve them before applying.
            </p>
          </div>
          <button
            type="button"
            className="btn"
            onClick={() => onNavigate("profile")}
            data-testid="dashboard-review-suggestions-btn"
          >
            Review Suggestions
          </button>
        </div>
      )}

      <section className="stats-grid" aria-label="Workspace key metrics">
        <article className="stat-card">
          <span className="stat-label">Profile Completeness</span>
          <strong className="stat-value" data-testid="dash-completeness-score">
            {completeness.score}%
          </strong>
          <span className="stat-sub">
            {completeness.completedSections?.length || 0} of{" "}
            {(completeness.completedSections?.length || 0) +
              (completeness.missingSections?.length || 0)}{" "}
            sections ready
          </span>
        </article>
        <article className="stat-card">
          <span className="stat-label">Matched Roles</span>
          <strong className="stat-value" data-testid="dash-matches-count">
            {matches.length}
          </strong>
          <span className="stat-sub">
            {matches.filter((m) => m.score >= 70).length} strong matches (70%+)
          </span>
        </article>
        <article className="stat-card">
          <span className="stat-label">Applications</span>
          <strong className="stat-value" data-testid="dash-apps-count">
            {applications.length}
          </strong>
          <span className="stat-sub">{submittedCount} explicitly submitted</span>
        </article>
        <article className="stat-card">
          <span className="stat-label">Resume Versions</span>
          <strong className="stat-value" data-testid="dash-resumes-count">
            {resumes.length}
          </strong>
          <span className="stat-sub">
            {resumes.find((r) => r.isPrimary)?.versionLabel || "Upload a base resume"}
          </span>
        </article>
      </section>

      <div className="two-col-grid">
        <section className="panel" aria-labelledby="completeness-heading">
          <div className="panel-header-row">
            <div>
              <h2 id="completeness-heading">Profile Completeness & Onboarding</h2>
              <p className="hint">
                A complete verified profile powers accurate job matching, tailored resumes, and browser autofill.
              </p>
            </div>
            <button
              type="button"
              className="btn secondary"
              onClick={() => onNavigate("profile")}
              data-testid="dash-edit-profile-btn"
            >
              Edit Profile
            </button>
          </div>

          <div className="onboarding-checklist">
            <h3>Candidate setup checklist</h3>
            <div className="onboarding-step">
              <span className={`onboarding-check ${resumes.length > 0 ? "complete" : ""}`}>{resumes.length > 0 ? "✓" : "1"}</span>
              <div><strong>Upload your resume</strong><p className="hint">Build a verified candidate profile from your actual experience.</p></div>
              {resumes.length === 0 && <button type="button" className="btn ghost small" onClick={() => onNavigate("resumes")}>Upload</button>}
            </div>
            <div className="onboarding-step">
              <span className={`onboarding-check ${(profile?.skills?.length || 0) > 0 && Boolean(profile?.headline) ? "complete" : ""}`}>{(profile?.skills?.length || 0) > 0 && Boolean(profile?.headline) ? "✓" : "2"}</span>
              <div><strong>Review skills and target roles</strong><p className="hint">Keep skills, years of experience, preferred locations and job titles accurate.</p></div>
              {(!(profile?.skills?.length) || !profile?.headline) && <button type="button" className="btn ghost small" onClick={() => onNavigate("profile")}>Complete profile</button>}
            </div>
            <div className="onboarding-step">
              <span className={`onboarding-check ${matches.length > 0 ? "complete" : ""}`}>{matches.length > 0 ? "✓" : "3"}</span>
              <div><strong>Discover and review matching jobs</strong><p className="hint">Sync India-wide sources and check each employer's original vacancy page.</p></div>
              {matches.length === 0 && <button type="button" className="btn ghost small" onClick={() => onNavigate("discover")}>Discover jobs</button>}
            </div>
          </div>

          <div className="progress-wrap">
            <div className="progress-meta">
              <span>Verified Profile Progress</span>
              <strong>{completeness.score}%</strong>
            </div>
            <div
              className="progress-track"
              role="progressbar"
              aria-valuenow={completeness.score}
              aria-valuemin={0}
              aria-valuemax={100}
              aria-label="Profile completeness"
            >
              <div
                className="progress-fill"
                style={{ width: `${Math.min(100, Math.max(0, completeness.score))}%` }}
              />
            </div>
          </div>

          {completeness.completedSections?.length > 0 && (
            <div className="chip-group">
              {completeness.completedSections.map((sec) => (
                <span key={sec} className="badge badge-success">
                  ✓ {sec}
                </span>
              ))}
              {completeness.missingSections?.map((sec) => (
                <span key={sec} className="badge badge-muted">
                  ○ {sec}
                </span>
              ))}
            </div>
          )}

          <div className="checklist-block">
            <h3>Recommended Next Steps</h3>
            {(!completeness.nextRecommendedSteps || completeness.nextRecommendedSteps.length === 0) ? (
              <p className="subtle small-text">
                Your candidate profile covers all core sections! Keep your skills and employment accomplishments fresh.
              </p>
            ) : (
              <ul className="checklist">
                {completeness.nextRecommendedSteps.map((step, idx) => (
                  <li key={idx}>
                    <span className="checklist-dot" aria-hidden="true">•</span>
                    <span>{step}</span>
                  </li>
                ))}
              </ul>
            )}
          </div>
        </section>

        <section className="panel" aria-labelledby="quick-actions-heading">
          <h2 id="quick-actions-heading">Quick Actions</h2>
          <p className="hint">
            Jump straight into any workflow. All AI outputs stay in draft until you review and approve them.
          </p>
          <div className="quick-actions-grid">
            <button
              type="button"
              className="action-tile"
              onClick={() => onNavigate("resumes")}
              data-testid="quick-action-resumes"
            >
              <strong>Upload or Tailor Resume</strong>
              <span>Parse PDF/DOCX or build a vacancy-specific DOCX/PDF resume.</span>
            </button>
            <button
              type="button"
              className="action-tile"
              onClick={() => onNavigate("discover")}
              data-testid="quick-action-discover"
            >
              <strong>Discover Open Roles</strong>
              <span>Sync Greenhouse, Lever, Ashby, SmartRecruiters & Remotive boards.</span>
            </button>
            <button
              type="button"
              className="action-tile"
              onClick={() => onNavigate("recommended")}
              data-testid="quick-action-recommended"
            >
              <strong>Inspect Recommended Jobs</strong>
              <span>Review skill overlap, gaps, and AI match analysis.</span>
            </button>
            <button
              type="button"
              className="action-tile"
              onClick={() => onNavigate("applications")}
              data-testid="quick-action-applications"
            >
              <strong>Manage Applications</strong>
              <span>Track 12 stages, cover letters, screening answers & tasks.</span>
            </button>
            <button
              type="button"
              className="action-tile"
              onClick={() => onNavigate("assistant")}
              data-testid="quick-action-assistant"
            >
              <strong>AI Application Copilot</strong>
              <span>Draft outreach, screening answers & vacancy breakdowns.</span>
            </button>
            <button
              type="button"
              className="action-tile"
              onClick={() => onNavigate("interview")}
              data-testid="quick-action-interview"
            >
              <strong>Interview Practice</strong>
              <span>Generate STAR-structured questions & evaluate draft answers.</span>
            </button>
          </div>
        </section>
      </div>

      <div className="two-col-grid">
        <section className="panel" aria-labelledby="due-followups-heading">
          <div className="panel-header-row">
            <h2 id="due-followups-heading">Due Follow-Ups ({dueTasks.length})</h2>
            <button
              type="button"
              className="btn ghost"
              onClick={() => onNavigate("applications")}
            >
              View Pipeline
            </button>
          </div>
          {dueTasks.length === 0 ? (
            <EmptyState
              title="No due follow-up tasks"
              description="Add follow-up reminders inside any application record to stay on top of outreach."
            />
          ) : (
            <ul className="compact-list">
              {dueTasks.slice(0, 5).map((task, idx) => (
                <li key={task.taskId || `${task.jobApplicationId}-${idx}`} className="compact-item">
                  <div>
                    <div className="item-title-row">
                      <strong>{task.title}</strong>
                      {task.isOverdue && <span className="badge badge-danger">Overdue</span>}
                    </div>
                    <div className="subtle small-text">
                      {task.jobTitle} · {task.company} · Due {formatDateTime(task.dueAtUtc)}
                    </div>
                  </div>
                  <button
                    type="button"
                    className="btn secondary small"
                    onClick={() =>
                      onOpenApplication
                        ? onOpenApplication(task.jobApplicationId)
                        : onNavigate("applications")
                    }
                  >
                    Open
                  </button>
                </li>
              ))}
            </ul>
          )}
        </section>

        <section className="panel" aria-labelledby="upcoming-interviews-heading">
          <div className="panel-header-row">
            <h2 id="upcoming-interviews-heading">
              Upcoming Interviews ({upcomingInterviews.length})
            </h2>
            <button
              type="button"
              className="btn ghost"
              onClick={() => onNavigate("interview")}
            >
              Prep Studio
            </button>
          </div>
          {upcomingInterviews.length === 0 ? (
            <EmptyState
              title="No upcoming interviews scheduled"
              description="Set an interview date on an application to track it here and practice tailored questions."
            />
          ) : (
            <ul className="compact-list">
              {upcomingInterviews.slice(0, 5).map((iv) => (
                <li key={iv.jobApplicationId} className="compact-item">
                  <div>
                    <div className="item-title-row">
                      <strong>{iv.jobTitle}</strong>
                      <span className="badge badge-brand">
                        {STAGE_LABELS[iv.stage] || iv.stage}
                      </span>
                    </div>
                    <div className="subtle small-text">
                      {iv.company} · {formatDateTime(iv.interviewAtUtc)}
                      {iv.recruiterName ? ` · Recruiter: ${iv.recruiterName}` : ""}
                    </div>
                  </div>
                  <button
                    type="button"
                    className="btn secondary small"
                    onClick={() =>
                      onOpenApplication
                        ? onOpenApplication(iv.jobApplicationId)
                        : onNavigate("applications")
                    }
                  >
                    Review
                  </button>
                </li>
              ))}
            </ul>
          )}
        </section>
      </div>

      <section className="panel" aria-labelledby="top-matches-heading">
        <div className="panel-header-row">
          <div>
            <h2 id="top-matches-heading">Top Recommended Matches</h2>
            <p className="hint">
              Deterministic criteria alignment across skills, experience, title, and work mode (not a hiring probability).
            </p>
          </div>
          <button
            type="button"
            className="btn secondary"
            onClick={() => onNavigate("recommended")}
          >
            All Matches ({matches.length})
          </button>
        </div>

        {topMatches.length === 0 ? (
          <EmptyState
            title="No job matches computed yet"
            description="Configure public ATS job boards in Discover Jobs and run a sync to populate tailored matches."
            action={
              <button type="button" className="btn" onClick={() => onNavigate("discover")}>
                Go to Discover Jobs
              </button>
            }
          />
        ) : (
          <div className="compact-list">
            {topMatches.map((m) => (
              <div key={m.job.id} className="compact-item">
                <div>
                  <strong>{m.job.title}</strong>
                  <div className="subtle small-text">
                    {m.job.company} · {m.job.location || "Location unlisted"} ·{" "}
                    {m.matchedSkills?.length || 0} matched skill(s)
                  </div>
                </div>
                <div className="actions">
                  <span className="score-pill">{m.score}%</span>
                  <button
                    type="button"
                    className="btn secondary small"
                    onClick={() => onNavigate("recommended")}
                  >
                    Inspect
                  </button>
                </div>
              </div>
            ))}
          </div>
        )}
      </section>
    </div>
  );
}
