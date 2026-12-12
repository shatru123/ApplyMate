"use client";

import { useCallback, useEffect, useState } from "react";
import {
  analyzeVacancy,
  draftCoverLetter,
  draftOutreach,
  draftScreeningQuestion,
  formatDateTime,
  generateProfileSummary,
  getAiStatus,
  getResumeSuggestions,
  saveScreeningAnswer
} from "../../lib/api";
import { EmptyState, ErrorBanner, LoadingState } from "../ToastAndModal";

const OUTREACH_TYPES = [
  { value: "RecruiterOutreach", label: "Recruiter Outreach" },
  { value: "FollowUp", label: "Post-Application Follow-Up" },
  { value: "ReferralRequest", label: "Referral Request" },
  { value: "ThankYou", label: "Post-Interview Thank You" }
];

export default function AssistantView({
  applications = [],
  jobs = [],
  resumes = [],
  onApplicationsChanged,
  onProfileChanged,
  onNavigate,
  notify
}) {
  const [tab, setTab] = useState("outreach");

  // AI status
  const [aiStatus, setAiStatus] = useState(null);
  const [loadingStatus, setLoadingStatus] = useState(false);
  const [statusError, setStatusError] = useState("");

  // Tab 1: Outreach & Cover letter
  const [outreachAppId, setOutreachAppId] = useState("");
  const [outreachJobId, setOutreachJobId] = useState("");
  const [draftType, setDraftType] = useState("RecruiterOutreach");
  const [recipientName, setRecipientName] = useState("");
  const [additionalContext, setAdditionalContext] = useState("");
  const [draftingOutreach, setDraftingOutreach] = useState(false);
  const [outreachResult, setOutreachResult] = useState(null);
  const [editedOutreachBody, setEditedOutreachBody] = useState("");
  const [coverLetterDraft, setCoverLetterDraft] = useState("");
  const [draftingCover, setDraftingCover] = useState(false);

  // Tab 2: Screening Question Assistant
  const [sqAppId, setSqAppId] = useState("");
  const [sqJobId, setSqJobId] = useState("");
  const [sqQuestion, setSqQuestion] = useState("");
  const [draftingSq, setDraftingSq] = useState(false);
  const [sqResult, setSqResult] = useState(null);
  const [sqApprovedAnswer, setSqApprovedAnswer] = useState("");
  const [savingSq, setSavingSq] = useState(false);

  // Tab 3: Vacancy Analysis & Resume Suggestions
  const [vacJobId, setVacJobId] = useState("");
  const [analyzingVacancy, setAnalyzingVacancy] = useState(false);
  const [vacancyResult, setVacancyResult] = useState(null);

  const [rsResumeId, setRsResumeId] = useState("");
  const [rsJobId, setRsJobId] = useState("");
  const [rsTargetRole, setRsTargetRole] = useState("");
  const [rsTone, setRsTone] = useState("Professional & concise");
  const [gettingSuggestions, setGettingSuggestions] = useState(false);
  const [resumeSuggestionsResult, setResumeSuggestionsResult] = useState(null);

  // Tab 4: Profile Summary Generator
  const [profTargetRole, setProfTargetRole] = useState("");
  const [profTone, setProfTone] = useState("Professional & concise");
  const [generatingProfSummary, setGeneratingProfSummary] = useState(false);
  const [profSummaryResult, setProfSummaryResult] = useState(null);

  const loadAiStatus = useCallback(async () => {
    setLoadingStatus(true);
    setStatusError("");
    try {
      const data = await getAiStatus();
      setAiStatus(data);
    } catch (err) {
      setStatusError(err.message);
    } finally {
      setLoadingStatus(false);
    }
  }, []);

  useEffect(() => {
    loadAiStatus();
  }, [loadAiStatus]);

  useEffect(() => {
    if (!outreachAppId && applications.length > 0) setOutreachAppId(applications[0].id);
    if (!sqAppId && applications.length > 0) setSqAppId(applications[0].id);
    if (!vacJobId && jobs.length > 0) setVacJobId(jobs[0].id);
  }, [applications, jobs, outreachAppId, sqAppId, vacJobId]);

  const handleDraftOutreach = async (e) => {
    e.preventDefault();
    if (!outreachAppId && !outreachJobId && !additionalContext.trim()) {
      notify("error", "Select an application or job, or provide additional context.");
      return;
    }
    setDraftingOutreach(true);
    try {
      const res = await draftOutreach({
        jobApplicationId: outreachAppId || null,
        jobPostingId: outreachAppId ? null : outreachJobId || null,
        draftType,
        recipientName: recipientName.trim() || null,
        additionalContext: additionalContext.trim() || null
      });
      setOutreachResult(res);
      setEditedOutreachBody(res?.draft?.body || "");
      await loadAiStatus();
      notify("success", "Outreach draft generated. Review carefully before sending.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setDraftingOutreach(false);
    }
  };

  const handleDraftCoverFromAssistant = async () => {
    if (!outreachAppId) {
      notify("error", "Select a prepared application to generate a cover letter.");
      return;
    }
    setDraftingCover(true);
    try {
      const res = await draftCoverLetter(outreachAppId);
      setCoverLetterDraft(res?.coverLetter || "");
      if (onApplicationsChanged) await onApplicationsChanged();
      await loadAiStatus();
      notify("success", "Cover letter drafted and saved to application.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setDraftingCover(false);
    }
  };

  const handleDraftScreening = async (e) => {
    e.preventDefault();
    if (!sqQuestion.trim()) {
      notify("error", "Enter a screening question first.");
      return;
    }
    setDraftingSq(true);
    try {
      const res = await draftScreeningQuestion({
        jobApplicationId: sqAppId || null,
        jobPostingId: sqAppId ? null : sqJobId || null,
        question: sqQuestion.trim()
      });
      setSqResult(res);
      setSqApprovedAnswer(res?.draft?.draftAnswer || "");
      await loadAiStatus();
      notify("success", "Grounded screening draft ready for your review.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setDraftingSq(false);
    }
  };

  const handleApproveAndSaveScreening = async () => {
    const targetAppId = sqAppId || sqResult?.jobApplicationId;
    if (!targetAppId) {
      notify("error", "Select a prepared Job Application to save this approved answer.");
      return;
    }
    if (!sqApprovedAnswer.trim()) {
      notify("error", "Approved answer cannot be empty.");
      return;
    }
    setSavingSq(true);
    try {
      await saveScreeningAnswer(targetAppId, {
        question: sqResult?.question || sqQuestion.trim(),
        approvedAnswer: sqApprovedAnswer.trim(),
        draftAnswer: sqResult?.draft?.draftAnswer || null,
        verifiedFactsUsed: sqResult?.draft?.verifiedFactsUsed || [],
        assumptionsOrMissing: sqResult?.draft?.assumptionsOrMissingInfo || []
      });
      if (onApplicationsChanged) await onApplicationsChanged();
      notify("success", "Approved screening answer saved to application.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setSavingSq(false);
    }
  };

  const handleAnalyzeVacancy = async () => {
    if (!vacJobId) {
      notify("error", "Select a job posting to analyze.");
      return;
    }
    setAnalyzingVacancy(true);
    try {
      const res = await analyzeVacancy(vacJobId);
      setVacancyResult(res);
      await loadAiStatus();
      notify("success", "Vacancy analysis complete.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setAnalyzingVacancy(false);
    }
  };

  const handleGetResumeSuggestions = async () => {
    setGettingSuggestions(true);
    try {
      const res = await getResumeSuggestions({
        jobPostingId: rsJobId || null,
        resumeDocumentId: rsResumeId || null,
        targetRole: rsTargetRole.trim() || null,
        tone: rsTone || null
      });
      setResumeSuggestionsResult(res);
      await loadAiStatus();
      notify("success", "Grounded resume suggestions generated.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setGettingSuggestions(false);
    }
  };

  const handleGenerateProfileSummary = async () => {
    setGeneratingProfSummary(true);
    try {
      const res = await generateProfileSummary({
        targetRole: profTargetRole.trim() || null,
        tone: profTone || null
      });
      setProfSummaryResult(res);
      if (onProfileChanged) await onProfileChanged();
      await loadAiStatus();
      notify("success", "Profile summary suggestion queued for review.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setGeneratingProfSummary(false);
    }
  };

  const cfg = aiStatus?.configuration;
  const usage = aiStatus?.usageSummary;

  return (
    <div className="view-stack" data-testid="view-assistant">
      {/* AI Status & Usage Summary */}
      <section className="panel" aria-labelledby="ai-status-heading">
        <div className="panel-header-row">
          <div>
            <h2 id="ai-status-heading">AI Copilot Status & Token Usage</h2>
            <p className="hint">
              Powered by server-side Gemini Interactions API. Grounded strictly in verified facts — never fabricates experience or submits automatically.
            </p>
          </div>
          <button
            type="button"
            className="btn secondary small"
            onClick={loadAiStatus}
            disabled={loadingStatus}
          >
            Refresh Status
          </button>
        </div>

        <ErrorBanner message={statusError} onRetry={loadAiStatus} />

        {loadingStatus && !aiStatus ? (
          <LoadingState message="Checking AI configuration and token telemetry…" />
        ) : aiStatus ? (
          <div className="stats-grid" data-testid="ai-status-cards">
            <div className="stat-card">
              <span className="stat-label">Gemini Provider</span>
              <strong className="stat-value small-val">
                {cfg?.configured ? "Configured" : "Not Configured"}
              </strong>
              <span className="stat-sub">
                {cfg?.model || "—"} ({cfg?.apiInterface || "Interactions API"})
              </span>
            </div>
            <div className="stat-card">
              <span className="stat-label">Total AI Calls</span>
              <strong className="stat-value" data-testid="ai-total-calls">
                {usage?.totalCalls ?? 0}
              </strong>
              <span className="stat-sub">
                {usage?.successfulCalls ?? 0} succeeded · {usage?.failedCalls ?? 0} failed
              </span>
            </div>
            <div className="stat-card">
              <span className="stat-label">Total Tokens</span>
              <strong className="stat-value" data-testid="ai-total-tokens">
                {usage?.totalTokens ?? 0}
              </strong>
              <span className="stat-sub">
                {usage?.lastCallAtUtc
                  ? `Last: ${formatDateTime(usage.lastCallAtUtc)}`
                  : "No calls logged yet"}
              </span>
            </div>
            <div className="stat-card">
              <span className="stat-label">Model Status</span>
              <strong className="stat-value small-val">
                {cfg?.modelCompatibility || "Ready"}
              </strong>
              <span className="stat-sub">{cfg?.endpoint || ""}</span>
            </div>
          </div>
        ) : null}
      </section>

      {/* 4 Working Tabs */}
      <section className="panel">
        <div className="subtab-bar" role="tablist" aria-label="AI Assistant tools">
          <button
            type="button"
            role="tab"
            aria-selected={tab === "outreach"}
            className={`subtab ${tab === "outreach" ? "active" : ""}`}
            onClick={() => setTab("outreach")}
            data-testid="assistant-tab-outreach"
          >
            Cover Letter & Outreach
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={tab === "screening"}
            className={`subtab ${tab === "screening" ? "active" : ""}`}
            onClick={() => setTab("screening")}
            data-testid="assistant-tab-screening"
          >
            Screening Questions
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={tab === "vacancy"}
            className={`subtab ${tab === "vacancy" ? "active" : ""}`}
            onClick={() => setTab("vacancy")}
            data-testid="assistant-tab-vacancy"
          >
            Vacancy & Resume Suggestions
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={tab === "summary"}
            className={`subtab ${tab === "summary" ? "active" : ""}`}
            onClick={() => setTab("summary")}
            data-testid="assistant-tab-summary"
          >
            Profile Summary Generator
          </button>
        </div>

        {/* Tab 1: Cover Letter & Outreach */}
        {tab === "outreach" && (
          <div className="view-stack" data-testid="assistant-panel-outreach">
            <form onSubmit={handleDraftOutreach} className="view-stack-sm">
              <div className="form-grid-3">
                <label className="field">
                  Application Context
                  <select
                    className="control"
                    value={outreachAppId}
                    onChange={(e) => setOutreachAppId(e.target.value)}
                  >
                    <option value="">None (use job or context)</option>
                    {applications.map((a) => (
                      <option key={a.id} value={a.id}>
                        {a.jobPosting?.title} — {a.jobPosting?.company} ({a.status})
                      </option>
                    ))}
                  </select>
                </label>

                <label className="field">
                  Or Job Posting
                  <select
                    className="control"
                    value={outreachJobId}
                    disabled={Boolean(outreachAppId)}
                    onChange={(e) => setOutreachJobId(e.target.value)}
                  >
                    <option value="">Select job…</option>
                    {jobs.map((j) => (
                      <option key={j.id} value={j.id}>
                        {j.title} — {j.company}
                      </option>
                    ))}
                  </select>
                </label>

                <label className="field">
                  Outreach Type
                  <select
                    className="control"
                    value={draftType}
                    onChange={(e) => setDraftType(e.target.value)}
                    data-testid="outreach-type-select"
                  >
                    {OUTREACH_TYPES.map((t) => (
                      <option key={t.value} value={t.value}>
                        {t.label}
                      </option>
                    ))}
                  </select>
                </label>
              </div>

              <div className="form-grid">
                <label className="field">
                  Recipient Name (optional)
                  <input
                    className="control"
                    value={recipientName}
                    onChange={(e) => setRecipientName(e.target.value)}
                    placeholder="e.g. Jordan Lee"
                  />
                </label>
                <label className="field">
                  Additional Context (optional)
                  <input
                    className="control"
                    value={additionalContext}
                    onChange={(e) => setAdditionalContext(e.target.value)}
                    placeholder="e.g. Applied 5 days ago, met at conference…"
                  />
                </label>
              </div>

              <div className="actions">
                <button
                  type="submit"
                  className="btn"
                  disabled={draftingOutreach}
                  data-testid="draft-outreach-btn"
                >
                  {draftingOutreach ? "Drafting Outreach…" : "Generate Outreach Draft"}
                </button>
                <button
                  type="button"
                  className="btn secondary"
                  disabled={draftingCover || !outreachAppId}
                  onClick={handleDraftCoverFromAssistant}
                  data-testid="assistant-draft-cover-btn"
                >
                  {draftingCover
                    ? "Drafting Cover Letter…"
                    : "Draft Cover Letter for Application"}
                </button>
              </div>
            </form>

            {outreachResult?.draft && (
              <div className="ai-subpanel" data-testid="outreach-result-box">
                <p>
                  <strong>Subject:</strong> {outreachResult.draft.subject}
                </p>
                <label className="field">
                  Editable Message Body
                  <textarea
                    className="control"
                    rows={7}
                    value={editedOutreachBody}
                    onChange={(e) => setEditedOutreachBody(e.target.value)}
                  />
                </label>
                {outreachResult.draft.verifiedFactsReferenced?.length > 0 && (
                  <p className="small-text subtle">
                    <strong>Verified facts referenced:</strong>{" "}
                    {outreachResult.draft.verifiedFactsReferenced.join(" · ")}
                  </p>
                )}
                {outreachResult.draft.reviewChecklist?.length > 0 && (
                  <div>
                    <strong className="small-text">Human Review Checklist:</strong>
                    <ul className="compact-bullets">
                      {outreachResult.draft.reviewChecklist.map((item, idx) => (
                        <li key={idx}>{item}</li>
                      ))}
                    </ul>
                  </div>
                )}
              </div>
            )}

            {coverLetterDraft && (
              <div className="ai-subpanel">
                <strong>Generated Cover Letter Draft</strong>
                <textarea
                  className="control"
                  rows={8}
                  value={coverLetterDraft}
                  onChange={(e) => setCoverLetterDraft(e.target.value)}
                />
              </div>
            )}
          </div>
        )}

        {/* Tab 2: Screening Question Assistant */}
        {tab === "screening" && (
          <div className="view-stack" data-testid="assistant-panel-screening">
            <form onSubmit={handleDraftScreening} className="view-stack-sm">
              <div className="form-grid">
                <label className="field">
                  Target Application (required to save answer)
                  <select
                    className="control"
                    value={sqAppId}
                    onChange={(e) => setSqAppId(e.target.value)}
                    data-testid="screening-app-select"
                  >
                    <option value="">Select application…</option>
                    {applications.map((a) => (
                      <option key={a.id} value={a.id}>
                        {a.jobPosting?.title} — {a.jobPosting?.company}
                      </option>
                    ))}
                  </select>
                </label>

                <label className="field">
                  Or Job Posting Context
                  <select
                    className="control"
                    value={sqJobId}
                    disabled={Boolean(sqAppId)}
                    onChange={(e) => setSqJobId(e.target.value)}
                  >
                    <option value="">Select job…</option>
                    {jobs.map((j) => (
                      <option key={j.id} value={j.id}>
                        {j.title} — {j.company}
                      </option>
                    ))}
                  </select>
                </label>
              </div>

              <label className="field">
                Screening Question
                <textarea
                  className="control"
                  rows={3}
                  value={sqQuestion}
                  onChange={(e) => setSqQuestion(e.target.value)}
                  placeholder="e.g. Describe your hands-on experience designing distributed microservices and PostgreSQL schemas."
                  data-testid="screening-question-input"
                />
              </label>

              <button
                type="submit"
                className="btn"
                disabled={draftingSq}
                data-testid="draft-screening-btn"
              >
                {draftingSq ? "Analyzing & Drafting…" : "Draft Grounded Answer"}
              </button>
            </form>

            {sqResult?.draft && (
              <div className="ai-subpanel" data-testid="screening-result-box">
                <div className="panel-header-row">
                  <strong>Question Intent: {sqResult.draft.questionIntent}</strong>
                  {sqResult.draft.requiresManualInput && (
                    <span className="badge badge-warning">
                      Manual Input Required
                    </span>
                  )}
                </div>

                {sqResult.draft.verifiedFactsUsed?.length > 0 && (
                  <div style={{ marginTop: 8 }}>
                    <span className="field-label-text">Verified Facts Used</span>
                    <ul className="compact-bullets">
                      {sqResult.draft.verifiedFactsUsed.map((fact, i) => (
                        <li key={i}>{fact}</li>
                      ))}
                    </ul>
                  </div>
                )}

                {sqResult.draft.assumptionsOrMissingInfo?.length > 0 && (
                  <div className="callout-banner warning" style={{ marginTop: 8 }}>
                    <div>
                      <strong>Assumptions / Missing Profile Information</strong>
                      <ul className="compact-bullets">
                        {sqResult.draft.assumptionsOrMissingInfo.map((gap, i) => (
                          <li key={i}>{gap}</li>
                        ))}
                      </ul>
                    </div>
                  </div>
                )}

                <label className="field">
                  Review & Edit Answer Before Saving
                  <textarea
                    className="control"
                    rows={5}
                    value={sqApprovedAnswer}
                    onChange={(e) => setSqApprovedAnswer(e.target.value)}
                    data-testid="screening-approved-input"
                  />
                </label>

                <button
                  type="button"
                  className="btn"
                  disabled={savingSq || !(sqAppId || sqResult.jobApplicationId)}
                  onClick={handleApproveAndSaveScreening}
                  data-testid="save-screening-answer-btn"
                >
                  {savingSq ? "Saving…" : "Approve & Save to Application"}
                </button>
              </div>
            )}
          </div>
        )}

        {/* Tab 3: Vacancy Analysis & Resume Suggestions */}
        {tab === "vacancy" && (
          <div className="two-col-grid" data-testid="assistant-panel-vacancy">
            <div className="entry-card">
              <h3>Vacancy Analysis</h3>
              <p className="hint">
                Extract structured required vs preferred skills, seniority, responsibilities, and ambiguities.
              </p>
              <label className="field">
                Select Job Posting
                <select
                  className="control"
                  value={vacJobId}
                  onChange={(e) => setVacJobId(e.target.value)}
                  data-testid="vacancy-job-select"
                >
                  <option value="">Select job…</option>
                  {jobs.map((j) => (
                    <option key={j.id} value={j.id}>
                      {j.title} — {j.company}
                    </option>
                  ))}
                </select>
              </label>
              <button
                type="button"
                className="btn secondary"
                disabled={analyzingVacancy || !vacJobId}
                onClick={handleAnalyzeVacancy}
                data-testid="analyze-vacancy-btn"
              >
                {analyzingVacancy ? "Analyzing…" : "Analyze Vacancy"}
              </button>

              {vacancyResult?.analysis && (
                <div className="info-box" style={{ marginTop: 12 }}>
                  <p className="small-text">{vacancyResult.analysis.roleSummary}</p>
                  <p className="small-text">
                    <strong>Seniority:</strong> {vacancyResult.analysis.seniorityLevel} ·{" "}
                    <strong>Min Years:</strong>{" "}
                    {vacancyResult.analysis.minYearsExperience ?? 0}
                  </p>
                  {vacancyResult.analysis.requiredSkills?.length > 0 && (
                    <div className="chip-group">
                      {vacancyResult.analysis.requiredSkills.map((s) => (
                        <span key={s} className="chip">
                          {s}
                        </span>
                      ))}
                    </div>
                  )}
                  {vacancyResult.analysis.uncertaintiesOrAmbiguities?.length > 0 && (
                    <ul className="compact-bullets">
                      {vacancyResult.analysis.uncertaintiesOrAmbiguities.map((u, i) => (
                        <li key={i}>{u}</li>
                      ))}
                    </ul>
                  )}
                </div>
              )}
            </div>

            <div className="entry-card">
              <h3>Resume Improvement Suggestions</h3>
              <p className="hint">
                Get grounded recommendations for your resume without fabricating metrics or employers.
              </p>
              <div className="form-grid">
                <label className="field">
                  Resume (optional)
                  <select
                    className="control"
                    value={rsResumeId}
                    onChange={(e) => setRsResumeId(e.target.value)}
                  >
                    <option value="">Primary / Latest Resume</option>
                    {resumes.map((r) => (
                      <option key={r.id} value={r.id}>
                        {r.versionLabel || r.fileName}
                      </option>
                    ))}
                  </select>
                </label>
                <label className="field">
                  Target Vacancy (optional)
                  <select
                    className="control"
                    value={rsJobId}
                    onChange={(e) => setRsJobId(e.target.value)}
                  >
                    <option value="">General review</option>
                    {jobs.map((j) => (
                      <option key={j.id} value={j.id}>
                        {j.title} — {j.company}
                      </option>
                    ))}
                  </select>
                </label>
              </div>
              <div className="form-grid">
                <label className="field">
                  Target Role
                  <input
                    className="control"
                    value={rsTargetRole}
                    onChange={(e) => setRsTargetRole(e.target.value)}
                    placeholder="e.g. Principal Engineer"
                  />
                </label>
                <label className="field">
                  Tone
                  <input
                    className="control"
                    value={rsTone}
                    onChange={(e) => setRsTone(e.target.value)}
                  />
                </label>
              </div>
              <button
                type="button"
                className="btn secondary"
                disabled={gettingSuggestions}
                onClick={handleGetResumeSuggestions}
                data-testid="resume-suggestions-btn"
              >
                {gettingSuggestions ? "Reviewing…" : "Generate Resume Suggestions"}
              </button>

              {resumeSuggestionsResult?.suggestions && (
                <div className="info-box" style={{ marginTop: 12 }}>
                  <p className="small-text">
                    {resumeSuggestionsResult.suggestions.summaryRecommendation}
                  </p>
                  {resumeSuggestionsResult.suggestions.bulletImprovements?.map((b, i) => (
                    <div key={i} className="small-text" style={{ marginTop: 6 }}>
                      <strong>[{b.section}]</strong> {b.suggestedImprovement}
                    </div>
                  ))}
                  {resumeSuggestionsResult.suggestions.missingEvidenceWarnings?.length >
                    0 && (
                    <ul className="compact-bullets warning-text">
                      {resumeSuggestionsResult.suggestions.missingEvidenceWarnings.map(
                        (w, i) => (
                          <li key={i}>{w}</li>
                        )
                      )}
                    </ul>
                  )}
                </div>
              )}
            </div>
          </div>
        )}

        {/* Tab 4: Profile Summary Generator */}
        {tab === "summary" && (
          <div className="view-stack" data-testid="assistant-panel-summary">
            <div className="form-grid">
              <label className="field">
                Target Role Focus (optional)
                <input
                  className="control"
                  value={profTargetRole}
                  onChange={(e) => setProfTargetRole(e.target.value)}
                  placeholder="e.g. Staff Backend Engineer"
                />
              </label>
              <label className="field">
                Tone
                <select
                  className="control"
                  value={profTone}
                  onChange={(e) => setProfTone(e.target.value)}
                >
                  <option value="Professional & concise">Professional & concise</option>
                  <option value="Technical & metric-focused">Technical & metric-focused</option>
                  <option value="Executive">Executive</option>
                </select>
              </label>
            </div>
            <div className="actions">
              <button
                type="button"
                className="btn"
                disabled={generatingProfSummary}
                onClick={handleGenerateProfileSummary}
                data-testid="assistant-generate-summary-btn"
              >
                {generatingProfSummary ? "Generating…" : "Generate Profile Summary"}
              </button>
              {onNavigate && (
                <button
                  type="button"
                  className="btn secondary"
                  onClick={() => onNavigate("profile")}
                >
                  Open Profile Suggestions Queue
                </button>
              )}
            </div>

            {profSummaryResult && (
              <div className="ai-subpanel">
                <p>
                  <strong>Headline Suggestion:</strong>{" "}
                  {profSummaryResult.headlineSuggestion}
                </p>
                <p>
                  <strong>Concise Summary:</strong> {profSummaryResult.conciseSummary}
                </p>
                <p>
                  <strong>Executive Pitch:</strong> {profSummaryResult.executivePitch}
                </p>
              </div>
            )}
          </div>
        )}
      </section>

      {/* Recent AI Usage Logs */}
      {aiStatus?.recentLogs?.length > 0 && (
        <section className="panel">
          <h3>Recent AI Calls</h3>
          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Workflow</th>
                  <th>Model</th>
                  <th>Status</th>
                  <th>Tokens</th>
                  <th>Latency</th>
                  <th>Timestamp</th>
                </tr>
              </thead>
              <tbody>
                {aiStatus.recentLogs.map((log) => (
                  <tr key={log.id}>
                    <td>{log.workflow}</td>
                    <td>{log.model}</td>
                    <td>
                      <span
                        className={`badge ${
                          log.success ? "badge-success" : "badge-danger"
                        }`}
                      >
                        {log.success ? "OK" : log.errorCategory || "Failed"}
                      </span>
                    </td>
                    <td>{log.totalTokens ?? "—"}</td>
                    <td>{log.latencyMs} ms</td>
                    <td>{formatDateTime(log.createdAtUtc)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}
    </div>
  );
}
