"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import {
  APPLICATION_STAGES,
  STAGE_LABELS,
  addFollowUpTask,
  createApplication,
  deleteApplication,
  deleteFollowUpTask,
  draftCoverLetter,
  exportApplications,
  formatDateTime,
  fromDateTimeLocalValue,
  getApplicationDetail,
  getApplicationStages,
  getApplications,
  getTailoredResumes,
  isValidOptionalEmail,
  safeJsonParse,
  toDateTimeLocalValue,
  updateApplication,
  updateFollowUpTask
} from "../../lib/api";
import {
  ConfirmModal,
  EmptyState,
  ErrorBanner,
  LoadingState
} from "../ToastAndModal";

export default function ApplicationsView({
  applications = [],
  resumes = [],
  jobs = [],
  selectedApplicationId,
  onSelectApplicationId,
  onApplicationsChanged,
  onNavigate,
  notify
}) {
  const [stageFilter, setStageFilter] = useState("All");
  const [searchQuery, setSearchQuery] = useState("");
  const [roleCategoryFilter, setRoleCategoryFilter] = useState("");

  const [filteredApps, setFilteredApps] = useState(applications);
  const [loadingList, setLoadingList] = useState(false);
  const [listError, setListError] = useState("");

  const [stagesMeta, setStagesMeta] = useState({
    stages: APPLICATION_STAGES,
    transitions: {}
  });
  const [tailoredResumes, setTailoredResumes] = useState([]);

  const [detail, setDetail] = useState(null);
  const [loadingDetail, setLoadingDetail] = useState(false);
  const [detailError, setDetailError] = useState("");

  // Editable application form state
  const [editForm, setEditForm] = useState(null);
  const [savingApp, setSavingApp] = useState(false);
  const [draftingCover, setDraftingCover] = useState(false);
  const [emailError, setEmailError] = useState("");

  // Stage transition confirmation for "Applied"
  const [pendingAppliedStage, setPendingAppliedStage] = useState(false);
  const [deleteTarget, setDeleteTarget] = useState(null);
  const [deletingApp, setDeletingApp] = useState(false);

  // Follow-up task creation state
  const [newTaskTitle, setNewTaskTitle] = useState("");
  const [newTaskDue, setNewTaskDue] = useState("");
  const [newTaskNotes, setNewTaskNotes] = useState("");
  const [addingTask, setAddingTask] = useState(false);

  // Quick create application state
  const [quickJobId, setQuickJobId] = useState("");
  const [creatingApp, setCreatingApp] = useState(false);

  const loadMetadata = useCallback(async () => {
    try {
      const [meta, tailored] = await Promise.all([
        getApplicationStages(),
        getTailoredResumes()
      ]);
      if (meta) setStagesMeta(meta);
      setTailoredResumes(Array.isArray(tailored) ? tailored : []);
    } catch {
      // Fall back cleanly to default stage constants
    }
  }, []);

  const fetchFiltered = useCallback(async () => {
    setLoadingList(true);
    setListError("");
    try {
      const list = await getApplications({
        stage: stageFilter === "All" ? undefined : stageFilter,
        query: searchQuery.trim() || undefined,
        roleCategory: roleCategoryFilter.trim() || undefined
      });
      setFilteredApps(Array.isArray(list) ? list : []);
    } catch (err) {
      setListError(err.message);
    } finally {
      setLoadingList(false);
    }
  }, [stageFilter, searchQuery, roleCategoryFilter]);

  useEffect(() => {
    loadMetadata();
  }, [loadMetadata]);

  useEffect(() => {
    fetchFiltered();
  }, [fetchFiltered, applications]);

  const activeId =
    selectedApplicationId &&
    filteredApps.some((a) => a.id === selectedApplicationId)
      ? selectedApplicationId
      : filteredApps[0]?.id || null;

  const loadDetail = useCallback(async (id) => {
    if (!id) {
      setDetail(null);
      setEditForm(null);
      return;
    }
    setLoadingDetail(true);
    setDetailError("");
    try {
      const data = await getApplicationDetail(id);
      setDetail(data);
      const app = data.application;
      setEditForm({
        status: app.status,
        notes: app.notes || "",
        coverLetter: app.coverLetter || "",
        resumeDocumentId: app.resumeDocumentId || "",
        tailoredResumeId: app.tailoredResumeId || "",
        followUpAtLocal: toDateTimeLocalValue(app.followUpAtUtc),
        interviewAtLocal: toDateTimeLocalValue(app.interviewAtUtc),
        recruiterName: app.recruiterName || "",
        recruiterEmail: app.recruiterEmail || "",
        recruiterNotes: app.recruiterNotes || "",
        compensationDetails: app.compensationDetails || "",
        roleCategory: app.roleCategory || ""
      });
      setEmailError("");
    } catch (err) {
      setDetailError(err.message);
    } finally {
      setLoadingDetail(false);
    }
  }, []);

  useEffect(() => {
    loadDetail(activeId);
  }, [activeId, loadDetail]);

  const stageCounts = useMemo(() => {
    const counts = { All: applications.length };
    for (const stage of APPLICATION_STAGES) {
      counts[stage] = applications.filter((a) => a.status === stage).length;
    }
    return counts;
  }, [applications]);

  const buildUpdatePayload = (nextStatus) => ({
    status: nextStatus || editForm.status,
    notes: editForm.notes,
    coverLetter: editForm.coverLetter,
    resumeDocumentId: editForm.resumeDocumentId || null,
    tailoredResumeId: editForm.tailoredResumeId || null,
    followUpAtUtc: fromDateTimeLocalValue(editForm.followUpAtLocal),
    interviewAtUtc: fromDateTimeLocalValue(editForm.interviewAtLocal),
    recruiterName: editForm.recruiterName || null,
    recruiterEmail: editForm.recruiterEmail || null,
    recruiterNotes: editForm.recruiterNotes || null,
    compensationDetails: editForm.compensationDetails || null,
    roleCategory: editForm.roleCategory || null
  });

  const handleSaveApplication = async (overrideStage = null) => {
    if (!detail?.application || !editForm) return;
    if (!isValidOptionalEmail(editForm.recruiterEmail)) {
      setEmailError("Please enter a valid recruiter email address.");
      notify("error", "Recruiter email address is invalid.");
      return;
    }
    setEmailError("");

    const targetStage = overrideStage || editForm.status;
    const isMovingToApplied =
      targetStage === "Applied" && detail.application.status !== "Applied";

    if (isMovingToApplied && overrideStage !== "CONFIRMED_APPLIED") {
      setPendingAppliedStage(true);
      return;
    }

    const finalStage =
      overrideStage === "CONFIRMED_APPLIED" ? "Applied" : targetStage;

    setSavingApp(true);
    try {
      await updateApplication(
        detail.application.id,
        buildUpdatePayload(finalStage)
      );
      setPendingAppliedStage(false);
      await loadDetail(detail.application.id);
      if (onApplicationsChanged) await onApplicationsChanged();
      await fetchFiltered();
      notify("success", `Application updated (${STAGE_LABELS[finalStage] || finalStage}).`);
    } catch (err) {
      notify("error", err.message);
    } finally {
      setSavingApp(false);
    }
  };

  const handleStageChangeAttempt = (nextStage) => {
    if (!detail?.application || !editForm) return;
    if (nextStage === editForm.status) return;
    if (nextStage === "Applied" && detail.application.status !== "Applied") {
      setPendingAppliedStage(true);
      return;
    }
    setEditForm((prev) => ({ ...prev, status: nextStage }));
    handleSaveApplication(nextStage);
  };

  const handleDraftCoverLetter = async () => {
    if (!detail?.application) return;
    setDraftingCover(true);
    try {
      const res = await draftCoverLetter(detail.application.id);
      const letter = res?.coverLetter || "";
      setEditForm((prev) => (prev ? { ...prev, coverLetter: letter } : prev));
      await loadDetail(detail.application.id);
      if (onApplicationsChanged) await onApplicationsChanged();
      notify("success", "Cover letter drafted. Review and edit before using.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setDraftingCover(false);
    }
  };

  const handleAddTask = async (e) => {
    e.preventDefault();
    if (!detail?.application) return;
    if (!newTaskTitle.trim()) {
      notify("error", "Enter a follow-up task title.");
      return;
    }
    setAddingTask(true);
    try {
      const dueIso = newTaskDue
        ? fromDateTimeLocalValue(newTaskDue)
        : new Date(Date.now() + 3 * 24 * 60 * 60 * 1000).toISOString();
      await addFollowUpTask(detail.application.id, {
        title: newTaskTitle.trim(),
        dueAtUtc: dueIso,
        notes: newTaskNotes.trim() || null
      });
      setNewTaskTitle("");
      setNewTaskDue("");
      setNewTaskNotes("");
      await loadDetail(detail.application.id);
      notify("success", "Follow-up task added.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setAddingTask(false);
    }
  };

  const handleToggleTask = async (task) => {
    try {
      await updateFollowUpTask(task.id, { isCompleted: !task.isCompleted });
      await loadDetail(detail.application.id);
    } catch (err) {
      notify("error", err.message);
    }
  };

  const handleDeleteTask = async (taskId) => {
    try {
      await deleteFollowUpTask(taskId);
      await loadDetail(detail.application.id);
      notify("info", "Follow-up task deleted.");
    } catch (err) {
      notify("error", err.message);
    }
  };

  const confirmDeleteApplication = async () => {
    if (!deleteTarget) return;
    setDeletingApp(true);
    try {
      await deleteApplication(deleteTarget.id);
      const removedId = deleteTarget.id;
      setDeleteTarget(null);
      if (selectedApplicationId === removedId && onSelectApplicationId) {
        onSelectApplicationId(null);
      }
      if (onApplicationsChanged) await onApplicationsChanged();
      await fetchFiltered();
      notify("success", "Application deleted.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setDeletingApp(false);
    }
  };

  const handleQuickCreate = async () => {
    if (!quickJobId) return;
    setCreatingApp(true);
    try {
      const primaryResume = resumes.find((r) => r.isPrimary) || resumes[0];
      const created = await createApplication({
        jobPostingId: quickJobId,
        resumeDocumentId: primaryResume?.id || null,
        notes: "Created from Applications pipeline.",
        coverLetter: ""
      });
      setQuickJobId("");
      if (onApplicationsChanged) await onApplicationsChanged();
      await fetchFiltered();
      if (onSelectApplicationId) onSelectApplicationId(created.id);
      notify("success", "Application record created.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setCreatingApp(false);
    }
  };

  const handleExport = async (format) => {
    try {
      await exportApplications(format, {
        stage: stageFilter === "All" ? undefined : stageFilter,
        query: searchQuery.trim() || undefined,
        roleCategory: roleCategoryFilter.trim() || undefined
      });
      notify("success", `Exported applications (${format.toUpperCase()}).`);
    } catch (err) {
      notify("error", err.message);
    }
  };

  const allowedNextStages = useMemo(() => {
    if (!detail?.application) return [];
    const current = detail.application.status;
    const fromDetail = Array.isArray(detail.allowedNextStages)
      ? detail.allowedNextStages
      : stagesMeta.transitions?.[current] || [];
    return [current, ...fromDetail.filter((s) => s !== current)];
  }, [detail, stagesMeta]);

  const savedAnswers = useMemo(() => {
    if (!detail?.application?.applicationAnswersJson) return [];
    const parsed = safeJsonParse(detail.application.applicationAnswersJson, []);
    return Array.isArray(parsed) ? parsed : [];
  }, [detail]);

  const availableJobsToStart = useMemo(() => {
    const existingJobIds = new Set(applications.map((a) => a.jobPostingId));
    return jobs.filter((j) => !existingJobIds.has(j.id));
  }, [jobs, applications]);

  return (
    <div className="view-stack" data-testid="view-applications">
      <section className="panel">
        <div className="panel-header-row">
          <div>
            <h2>Applications Pipeline ({applications.length})</h2>
            <p className="hint">
              Human-in-the-loop tracking across 12 lifecycle stages. Transitioning to Applied requires explicit confirmation.
            </p>
          </div>
          <div className="actions">
            <button
              type="button"
              className="btn secondary small"
              onClick={() => handleExport("json")}
              data-testid="export-apps-json-btn"
            >
              Export JSON
            </button>
            <button
              type="button"
              className="btn secondary small"
              onClick={() => handleExport("csv")}
              data-testid="export-apps-csv-btn"
            >
              Export CSV
            </button>
          </div>
        </div>

        {/* 12 Stage Filter Pills */}
        <div
          className="stage-pills"
          role="tablist"
          aria-label="Filter applications by stage"
          data-testid="stage-filter-pills"
        >
          {["All", ...APPLICATION_STAGES].map((stage) => (
            <button
              key={stage}
              type="button"
              role="tab"
              aria-selected={stageFilter === stage}
              className={`stage-pill ${stageFilter === stage ? "active" : ""}`}
              onClick={() => setStageFilter(stage)}
              data-testid={`stage-pill-${stage}`}
            >
              {stage === "All" ? "All" : STAGE_LABELS[stage] || stage} (
              {stageCounts[stage] ?? 0})
            </button>
          ))}
        </div>

        <div className="toolbar">
          <label className="field">
            Search Applications
            <input
              className="control"
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
              placeholder="Role, company, recruiter, notes…"
              data-testid="apps-search-input"
            />
          </label>
          <label className="field">
            Role Category
            <input
              className="control"
              value={roleCategoryFilter}
              onChange={(e) => setRoleCategoryFilter(e.target.value)}
              placeholder="e.g. Backend, Platform"
              data-testid="apps-category-input"
            />
          </label>
          {availableJobsToStart.length > 0 && (
            <div className="inline-add" style={{ flex: 1.5, minWidth: 240 }}>
              <select
                className="control"
                aria-label="Start application for discovered job"
                value={quickJobId}
                onChange={(e) => setQuickJobId(e.target.value)}
              >
                <option value="">Start new from discovered jobs…</option>
                {availableJobsToStart.map((j) => (
                  <option key={j.id} value={j.id}>
                    {j.title} — {j.company}
                  </option>
                ))}
              </select>
              <button
                type="button"
                className="btn secondary"
                disabled={!quickJobId || creatingApp}
                onClick={handleQuickCreate}
                data-testid="quick-create-app-btn"
              >
                Add
              </button>
            </div>
          )}
        </div>

        <ErrorBanner message={listError} onRetry={fetchFiltered} />

        {loadingList && filteredApps.length === 0 ? (
          <LoadingState message="Loading applications…" />
        ) : filteredApps.length === 0 ? (
          <EmptyState
            title="No applications match this filter"
            description="Prepare an application from Recommended Jobs or Discover Jobs, or clear your filters."
            action={
              onNavigate ? (
                <button
                  type="button"
                  className="btn"
                  onClick={() => onNavigate("recommended")}
                >
                  Browse Recommended Jobs
                </button>
              ) : null
            }
          />
        ) : (
          <div className="master-detail">
            {/* Applications List */}
            <div className="master-list" aria-label="Applications list">
              {filteredApps.map((app) => (
                <button
                  key={app.id}
                  type="button"
                  className={`list-select-card ${
                    app.id === activeId ? "active" : ""
                  }`}
                  onClick={() =>
                    onSelectApplicationId
                      ? onSelectApplicationId(app.id)
                      : loadDetail(app.id)
                  }
                  data-testid={`app-card-${app.id}`}
                >
                  <div className="panel-header-row">
                    <strong>{app.jobPosting?.title || "Job Application"}</strong>
                    <span className="badge badge-brand">
                      {STAGE_LABELS[app.status] || app.status}
                    </span>
                  </div>
                  <span className="subtle small-text">
                    {app.jobPosting?.company || "Unknown company"}
                    {app.roleCategory ? ` · ${app.roleCategory}` : ""}
                  </span>
                  <div className="chip-group" style={{ marginTop: 4 }}>
                    {app.coverLetter && (
                      <span className="chip chip-success">Cover letter</span>
                    )}
                    {app.interviewAtUtc && (
                      <span className="chip">
                        Interview: {formatDateTime(app.interviewAtUtc)}
                      </span>
                    )}
                  </div>
                </button>
              ))}
            </div>

            {/* Application Detail Editor */}
            <div className="detail-pane" data-testid="application-detail-pane">
              <ErrorBanner
                message={detailError}
                onRetry={() => activeId && loadDetail(activeId)}
              />

              {loadingDetail && !detail ? (
                <LoadingState message="Loading application details…" />
              ) : detail?.application && editForm ? (
                <div className="view-stack">
                  <div className="panel-header-row">
                    <div>
                      <div className="item-title-row">
                        <h3>
                          {detail.application.jobPosting?.title || "Application Detail"}
                        </h3>
                        {detail.application.jobPosting?.source && (
                          <span className="badge badge-brand">{detail.application.jobPosting.source}</span>
                        )}
                        {detail.application.jobPosting?.sourceType && (
                          <span className="badge badge-muted">{detail.application.jobPosting.sourceType}</span>
                        )}
                        {detail.application.jobPosting?.sourceVerificationStatus && (
                          <span className={`badge ${detail.application.jobPosting.sourceVerificationStatus === "ATS_PROVIDER_DOMAIN_MATCH" ? "badge-success" : "badge-warning"}`}>
                            {detail.application.jobPosting.sourceVerificationStatus}
                          </span>
                        )}
                      </div>
                      <p className="subtle small-text">
                        {detail.application.jobPosting?.company} ·{" "}
                        {detail.application.jobPosting?.location || "Location unlisted"}
                        {detail.application.appliedAtUtc
                          ? ` · Applied ${formatDateTime(detail.application.appliedAtUtc)}`
                          : ""}
                      </p>
                      {detail.application.jobPosting?.sourceTrustNote && (
                        <p className="subtle small-text">{detail.application.jobPosting.sourceTrustNote}</p>
                      )}
                      {detail.application.jobPosting?.url && (
                        <a
                          href={detail.application.jobPosting.url}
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
                        className="btn ghost danger-text small"
                        onClick={() => setDeleteTarget(detail.application)}
                        data-testid="delete-application-btn"
                      >
                        Delete Application
                      </button>
                    </div>
                  </div>

                  {/* Stage & Resume Controls */}
                  <div className="form-grid-3">
                    <label className="field">
                      Pipeline Stage (Valid Transitions)
                      <select
                        className="control"
                        value={detail.application.status}
                        onChange={(e) => handleStageChangeAttempt(e.target.value)}
                        data-testid="app-stage-select"
                      >
                        {allowedNextStages.map((stage) => (
                          <option key={stage} value={stage}>
                            {STAGE_LABELS[stage] || stage}
                          </option>
                        ))}
                      </select>
                    </label>

                    <label className="field">
                      Role Category
                      <input
                        className="control"
                        value={editForm.roleCategory}
                        onChange={(e) =>
                          setEditForm((f) => ({ ...f, roleCategory: e.target.value }))
                        }
                        placeholder="e.g. Backend, Fullstack"
                      />
                    </label>

                    <label className="field">
                      Attached Base Resume
                      <select
                        className="control"
                        value={editForm.resumeDocumentId}
                        onChange={(e) =>
                          setEditForm((f) => ({
                            ...f,
                            resumeDocumentId: e.target.value
                          }))
                        }
                      >
                        <option value="">None selected</option>
                        {resumes.map((r) => (
                          <option key={r.id} value={r.id}>
                            {r.versionLabel || r.fileName}
                          </option>
                        ))}
                      </select>
                    </label>
                  </div>

                  <div className="form-grid-3">
                    <label className="field">
                      Tailored Resume
                      <select
                        className="control"
                        value={editForm.tailoredResumeId}
                        onChange={(e) =>
                          setEditForm((f) => ({
                            ...f,
                            tailoredResumeId: e.target.value
                          }))
                        }
                      >
                        <option value="">None linked</option>
                        {tailoredResumes.map((tr) => (
                          <option key={tr.id} value={tr.id}>
                            {tr.title}
                          </option>
                        ))}
                      </select>
                    </label>

                    <label className="field">
                      Follow-Up Reminder
                      <input
                        type="datetime-local"
                        className="control"
                        value={editForm.followUpAtLocal}
                        onChange={(e) =>
                          setEditForm((f) => ({
                            ...f,
                            followUpAtLocal: e.target.value
                          }))
                        }
                      />
                    </label>

                    <label className="field">
                      Interview Date & Time
                      <input
                        type="datetime-local"
                        className="control"
                        value={editForm.interviewAtLocal}
                        onChange={(e) =>
                          setEditForm((f) => ({
                            ...f,
                            interviewAtLocal: e.target.value
                          }))
                        }
                      />
                    </label>
                  </div>

                  {/* Recruiter & Compensation */}
                  <div className="form-grid-3">
                    <label className="field">
                      Recruiter Name
                      <input
                        className="control"
                        value={editForm.recruiterName}
                        onChange={(e) =>
                          setEditForm((f) => ({ ...f, recruiterName: e.target.value }))
                        }
                        placeholder="Alex Rivera"
                      />
                    </label>
                    <label className="field">
                      Recruiter Email
                      <input
                        type="email"
                        className="control"
                        value={editForm.recruiterEmail}
                        onChange={(e) => {
                          setEmailError("");
                          setEditForm((f) => ({ ...f, recruiterEmail: e.target.value }));
                        }}
                        placeholder="recruiter@company.com"
                        aria-invalid={Boolean(emailError)}
                      />
                      {emailError && (
                        <span className="field-error" role="alert">
                          {emailError}
                        </span>
                      )}
                    </label>
                    <label className="field">
                      Compensation Details
                      <input
                        className="control"
                        value={editForm.compensationDetails}
                        onChange={(e) =>
                          setEditForm((f) => ({
                            ...f,
                            compensationDetails: e.target.value
                          }))
                        }
                        placeholder="$170k base + equity"
                      />
                    </label>
                  </div>

                  <label className="field">
                    Application Notes & Recruiter Context
                    <textarea
                      className="control"
                      rows={3}
                      value={editForm.notes}
                      onChange={(e) =>
                        setEditForm((f) => ({ ...f, notes: e.target.value }))
                      }
                      placeholder="Track interview takeaways, referral details, or submission reminders…"
                      data-testid="app-notes-input"
                    />
                  </label>

                  {/* Editable Cover Letter */}
                  <div>
                    <div className="panel-header-row">
                      <span className="field-label-text">
                        Cover Letter (Editable — Review before using)
                      </span>
                      <button
                        type="button"
                        className="btn secondary small"
                        onClick={handleDraftCoverLetter}
                        disabled={draftingCover}
                        data-testid="draft-cover-letter-btn"
                      >
                        {draftingCover
                          ? "Drafting Cover Letter…"
                          : "AI Draft Cover Letter"}
                      </button>
                    </div>
                    <textarea
                      className="control"
                      rows={8}
                      aria-label="Cover Letter"
                      value={editForm.coverLetter}
                      onChange={(e) =>
                        setEditForm((f) => ({ ...f, coverLetter: e.target.value }))
                      }
                      placeholder="Generate an AI draft or write your cover letter here…"
                      data-testid="app-cover-letter-input"
                    />
                  </div>

                  <div className="actions">
                    <button
                      type="button"
                      className="btn"
                      onClick={() => handleSaveApplication()}
                      disabled={savingApp}
                      data-testid="save-application-btn"
                    >
                      {savingApp ? "Saving…" : "Save Application Changes"}
                    </button>
                  </div>

                  <div className="section-divider" />

                  {/* Follow-up Tasks Checklist */}
                  <div>
                    <h4>Follow-Up Tasks ({detail.tasks?.length || 0})</h4>
                    <form onSubmit={handleAddTask} className="toolbar">
                      <label className="field">
                        Task Title
                        <input
                          className="control"
                          value={newTaskTitle}
                          onChange={(e) => setNewTaskTitle(e.target.value)}
                          placeholder="e.g. Send thank-you note"
                          data-testid="new-task-title-input"
                        />
                      </label>
                      <label className="field">
                        Due Date
                        <input
                          type="datetime-local"
                          className="control"
                          value={newTaskDue}
                          onChange={(e) => setNewTaskDue(e.target.value)}
                        />
                      </label>
                      <button
                        type="submit"
                        className="btn secondary"
                        disabled={addingTask}
                        data-testid="add-task-btn"
                      >
                        {addingTask ? "Adding…" : "Add Task"}
                      </button>
                    </form>

                    {detail.tasks?.length === 0 ? (
                      <p className="subtle small-text">No follow-up tasks yet.</p>
                    ) : (
                      <ul className="compact-list">
                        {detail.tasks.map((task) => (
                          <li key={task.id} className="compact-item">
                            <label className="inline-check">
                              <input
                                type="checkbox"
                                checked={task.isCompleted}
                                onChange={() => handleToggleTask(task)}
                              />
                              <span
                                style={{
                                  textDecoration: task.isCompleted
                                    ? "line-through"
                                    : "none"
                                }}
                              >
                                <strong>{task.title}</strong> · Due{" "}
                                {formatDateTime(task.dueAtUtc)}
                              </span>
                            </label>
                            <button
                              type="button"
                              className="btn ghost danger-text small"
                              onClick={() => handleDeleteTask(task.id)}
                            >
                              Delete
                            </button>
                          </li>
                        ))}
                      </ul>
                    )}
                  </div>

                  {/* Saved Screening Answers */}
                  {savedAnswers.length > 0 && (
                    <div>
                      <div className="section-divider" />
                      <h4>Saved Screening Answers ({savedAnswers.length})</h4>
                      <div className="entry-list">
                        {savedAnswers.map((ans, idx) => (
                          <div key={idx} className="entry-card">
                            <strong>Q: {ans.question}</strong>
                            <p className="small-text" style={{ marginTop: 6 }}>
                              {ans.approvedAnswer}
                            </p>
                            <span className="subtle small-text">
                              Saved {formatDateTime(ans.savedAtUtc)}
                            </span>
                          </div>
                        ))}
                      </div>
                    </div>
                  )}

                  {/* Timeline Events */}
                  <div>
                    <div className="section-divider" />
                    <h4>Activity Timeline ({detail.events?.length || 0})</h4>
                    {detail.events?.length === 0 ? (
                      <p className="subtle small-text">No events recorded yet.</p>
                    ) : (
                      <ul className="timeline-list">
                        {detail.events.map((ev) => (
                          <li key={ev.id} className="timeline-item">
                            <div>
                              <strong>{ev.eventType}</strong>: {ev.summary}
                            </div>
                            <span className="subtle small-text">
                              {formatDateTime(ev.createdAtUtc)}
                            </span>
                          </li>
                        ))}
                      </ul>
                    )}
                  </div>
                </div>
              ) : null}
            </div>
          </div>
        )}
      </section>

      <ConfirmModal
        open={pendingAppliedStage}
        title="Confirm Manual Application Submission"
        description="ApplyMate AI never submits applications automatically. Please confirm that you personally reviewed your resume, cover letter, and answers and manually submitted this application on the employer's site."
        confirmLabel="Confirm Submitted (Move to Applied)"
        busy={savingApp}
        onConfirm={() => handleSaveApplication("CONFIRMED_APPLIED")}
        onCancel={() => setPendingAppliedStage(false)}
      />

      <ConfirmModal
        open={Boolean(deleteTarget)}
        title="Delete Application Record?"
        description={`Delete your application tracking record for "${
          deleteTarget?.jobPosting?.title || "this job"
        }"? Events and follow-up tasks for this record will also be removed.`}
        confirmLabel="Delete Application"
        tone="danger"
        busy={deletingApp}
        onConfirm={confirmDeleteApplication}
        onCancel={() => setDeleteTarget(null)}
      />
    </div>
  );
}
