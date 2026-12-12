"use client";

import { useCallback, useEffect, useState } from "react";
import {
  createTailoredResume,
  deleteResume,
  deleteTailoredResume,
  downloadResumeFile,
  exportTailoredResume,
  formatDateTime,
  getResume,
  getTailoredResumes,
  reparseResume,
  safeJsonParse,
  updateResumeMetadata,
  updateTailoredResume,
  uploadResume
} from "../../lib/api";
import {
  ConfirmModal,
  EmptyState,
  ErrorBanner,
  LoadingState,
  TextPreviewModal
} from "../ToastAndModal";

export default function ResumesView({
  resumes = [],
  jobs = [],
  loading,
  error,
  onRetry,
  onResumesChanged,
  onProfileChanged,
  notify
}) {
  const [selectedFile, setSelectedFile] = useState(null);
  const [versionLabel, setVersionLabel] = useState("");
  const [targetRole, setTargetRole] = useState("");
  const [makePrimary, setMakePrimary] = useState(true);
  const [applyToProfile, setApplyToProfile] = useState(false);
  const [uploading, setUploading] = useState(false);
  const [lastUploadResult, setLastUploadResult] = useState(null);

  const [editingMetaId, setEditingMetaId] = useState(null);
  const [metaDraft, setMetaDraft] = useState({ versionLabel: "", targetRole: "" });
  const [busyId, setBusyId] = useState(null);

  const [previewDetail, setPreviewDetail] = useState(null);
  const [previewOpen, setPreviewOpen] = useState(false);
  const [deleteTarget, setDeleteTarget] = useState(null);
  const [deleting, setDeleting] = useState(false);

  // Tailored Resume Studio state
  const [tailoredList, setTailoredList] = useState([]);
  const [loadingTailored, setLoadingTailored] = useState(false);
  const [tailoredError, setTailoredError] = useState("");
  const [selectedJobId, setSelectedJobId] = useState("");
  const [selectedSourceResumeId, setSelectedSourceResumeId] = useState("");
  const [generatingTailored, setGeneratingTailored] = useState(false);

  const [activeTailoredId, setActiveTailoredId] = useState(null);
  const [editTitle, setEditTitle] = useState("");
  const [editMarkdown, setEditMarkdown] = useState("");
  const [savingTailored, setSavingTailored] = useState(false);
  const [deleteTailoredTarget, setDeleteTailoredTarget] = useState(null);

  const loadTailored = useCallback(async () => {
    setLoadingTailored(true);
    setTailoredError("");
    try {
      const list = await getTailoredResumes();
      const arr = Array.isArray(list) ? list : [];
      setTailoredList(arr);
      if (arr.length > 0 && !activeTailoredId) {
        setActiveTailoredId(arr[0].id);
      }
    } catch (err) {
      setTailoredError(err.message);
    } finally {
      setLoadingTailored(false);
    }
  }, [activeTailoredId]);

  useEffect(() => {
    loadTailored();
  }, [loadTailored]);

  useEffect(() => {
    if (!selectedJobId && jobs.length > 0) {
      setSelectedJobId(jobs[0].id);
    }
  }, [jobs, selectedJobId]);

  const activeTailored =
    tailoredList.find((t) => t.id === activeTailoredId) || null;

  useEffect(() => {
    if (activeTailored) {
      setEditTitle(activeTailored.title || "");
      setEditMarkdown(activeTailored.renderedMarkdown || "");
    } else {
      setEditTitle("");
      setEditMarkdown("");
    }
  }, [activeTailored]);

  const handleUpload = async (e) => {
    e.preventDefault();
    if (!selectedFile) {
      notify("error", "Please choose a PDF or DOCX resume file to upload.");
      return;
    }
    setUploading(true);
    try {
      const res = await uploadResume(selectedFile, {
        versionLabel: versionLabel.trim() || undefined,
        targetRole: targetRole.trim() || undefined,
        makePrimary,
        applyToProfile
      });
      setLastUploadResult(res);
      setSelectedFile(null);
      setVersionLabel("");
      setTargetRole("");
      const inputEl = document.getElementById("resume-file-input");
      if (inputEl) inputEl.value = "";
      if (onResumesChanged) await onResumesChanged();
      if (onProfileChanged && res?.profile) onProfileChanged(res.profile);
      notify(
        "success",
        res?.warning ||
          `Uploaded '${res?.fileName}'. ${res?.suggestionsCreated || 0} profile suggestion(s) created.`
      );
    } catch (err) {
      notify("error", err.message);
    } finally {
      setUploading(false);
    }
  };

  const handleSetPrimary = async (id) => {
    setBusyId(id);
    try {
      await updateResumeMetadata(id, { isPrimary: true });
      if (onResumesChanged) await onResumesChanged();
      notify("success", "Primary resume updated.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setBusyId(null);
    }
  };

  const handleSaveMetadata = async (id) => {
    setBusyId(id);
    try {
      await updateResumeMetadata(id, {
        versionLabel: metaDraft.versionLabel.trim() || null,
        targetRole: metaDraft.targetRole.trim() || null
      });
      setEditingMetaId(null);
      if (onResumesChanged) await onResumesChanged();
      notify("success", "Resume metadata updated.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setBusyId(null);
    }
  };

  const handlePreview = async (id) => {
    setBusyId(id);
    try {
      const detail = await getResume(id);
      setPreviewDetail(detail);
      setPreviewOpen(true);
    } catch (err) {
      notify("error", err.message);
    } finally {
      setBusyId(null);
    }
  };

  const handleReparse = async (id) => {
    setBusyId(id);
    try {
      const res = await reparseResume(id, applyToProfile);
      setLastUploadResult(res);
      if (onResumesChanged) await onResumesChanged();
      if (onProfileChanged && res?.profile) onProfileChanged(res.profile);
      notify("success", `Re-parsed resume (${res?.parseSource || "completed"}).`);
    } catch (err) {
      notify("error", err.message);
    } finally {
      setBusyId(null);
    }
  };

  const handleDownload = async (resume) => {
    try {
      await downloadResumeFile(resume.id, resume.fileName || "resume");
      notify("info", `Downloading ${resume.fileName}…`);
    } catch (err) {
      notify("error", err.message);
    }
  };

  const confirmDeleteResume = async () => {
    if (!deleteTarget) return;
    setDeleting(true);
    try {
      await deleteResume(deleteTarget.id);
      setDeleteTarget(null);
      if (onResumesChanged) await onResumesChanged();
      notify("success", "Resume version deleted.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setDeleting(false);
    }
  };

  const handleGenerateTailored = async () => {
    if (!selectedJobId) {
      notify("error", "Select a job posting to generate a tailored resume.");
      return;
    }
    setGeneratingTailored(true);
    try {
      const created = await createTailoredResume({
        jobPostingId: selectedJobId,
        sourceResumeDocumentId: selectedSourceResumeId || null
      });
      await loadTailored();
      setActiveTailoredId(created.id);
      notify("success", "Tailored resume generated. Review warnings and suggestions before exporting.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setGeneratingTailored(false);
    }
  };

  const handleSaveTailored = async () => {
    if (!activeTailored) return;
    if (!editTitle.trim()) {
      notify("error", "Tailored resume title cannot be empty.");
      return;
    }
    setSavingTailored(true);
    try {
      const updated = await updateTailoredResume(activeTailored.id, {
        title: editTitle.trim(),
        renderedMarkdown: editMarkdown
      });
      setTailoredList((prev) =>
        prev.map((item) => (item.id === updated.id ? updated : item))
      );
      notify("success", "Tailored resume saved.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setSavingTailored(false);
    }
  };

  const confirmDeleteTailored = async () => {
    if (!deleteTailoredTarget) return;
    setDeleting(true);
    try {
      await deleteTailoredResume(deleteTailoredTarget.id);
      const removedId = deleteTailoredTarget.id;
      setDeleteTailoredTarget(null);
      setTailoredList((prev) => {
        const next = prev.filter((t) => t.id !== removedId);
        if (activeTailoredId === removedId) {
          setActiveTailoredId(next[0]?.id || null);
        }
        return next;
      });
      notify("success", "Tailored resume deleted.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setDeleting(false);
    }
  };

  const handleExportTailored = async (format) => {
    if (!activeTailored) return;
    try {
      await exportTailoredResume(
        activeTailored.id,
        format,
        `${(activeTailored.title || "tailored-resume").replace(/[^a-z0-9-_]+/gi, "-")}.${format}`
      );
      notify("success", `Exported ${format.toUpperCase()} document.`);
    } catch (err) {
      notify("error", err.message);
    }
  };

  const vacancyAnalysis = activeTailored
    ? safeJsonParse(activeTailored.vacancyAnalysisJson, {})
    : {};
  const improvements = activeTailored
    ? safeJsonParse(activeTailored.improvementSuggestionsJson, [])
    : [];
  const tailoredContent = activeTailored
    ? safeJsonParse(activeTailored.contentJson, {})
    : {};
  const missingWarnings = Array.isArray(tailoredContent?.missingRequirementsWarnings)
    ? tailoredContent.missingRequirementsWarnings
    : [];

  return (
    <div className="view-stack" data-testid="view-resumes">
      <ErrorBanner message={error} onRetry={onRetry} />

      <div className="two-col-grid">
        <section className="panel" aria-labelledby="upload-resume-heading">
          <h2 id="upload-resume-heading">Upload Base Resume (PDF / DOCX)</h2>
          <p className="hint">
            Extracts text locally and builds structured profile suggestions. Existing verified facts are protected unless you check &ldquo;Apply directly to profile&rdquo;.
          </p>

          <form onSubmit={handleUpload} className="view-stack-sm">
            <label className="field">
              Resume File (.pdf or .docx)
              <input
                id="resume-file-input"
                type="file"
                accept=".pdf,.docx"
                className="control"
                onChange={(e) => setSelectedFile(e.target.files?.[0] || null)}
                data-testid="resume-file-input"
              />
            </label>

            <div className="form-grid">
              <label className="field">
                Version Label
                <input
                  className="control"
                  value={versionLabel}
                  onChange={(e) => setVersionLabel(e.target.value)}
                  placeholder="e.g. Platform Engineering v2"
                  data-testid="resume-version-label-input"
                />
              </label>
              <label className="field">
                Target Role
                <input
                  className="control"
                  value={targetRole}
                  onChange={(e) => setTargetRole(e.target.value)}
                  placeholder="e.g. Senior Backend Engineer"
                  data-testid="resume-target-role-input"
                />
              </label>
            </div>

            <div className="checkbox-row">
              <label className="inline-check">
                <input
                  type="checkbox"
                  checked={makePrimary}
                  onChange={(e) => setMakePrimary(e.target.checked)}
                  data-testid="resume-make-primary-checkbox"
                />
                Make Primary Resume
              </label>
              <label className="inline-check">
                <input
                  type="checkbox"
                  checked={applyToProfile}
                  onChange={(e) => setApplyToProfile(e.target.checked)}
                  data-testid="resume-apply-profile-checkbox"
                />
                Apply parsed facts directly to profile
              </label>
            </div>

            <button
              type="submit"
              className="btn"
              disabled={uploading}
              data-testid="upload-resume-btn"
            >
              {uploading ? "Uploading & Parsing…" : "Upload & Parse Resume"}
            </button>
          </form>

          {lastUploadResult && (
            <div className="callout-banner info" style={{ marginTop: 14 }}>
              <div>
                <strong>
                  Last Upload: {lastUploadResult.fileName} ({lastUploadResult.parseSource})
                </strong>
                <p className="small-text subtle">
                  Status: {lastUploadResult.parseStatus} ·{" "}
                  {lastUploadResult.extractedCharacters} characters extracted ·{" "}
                  {lastUploadResult.suggestionsCreated} suggestion(s) queued.
                </p>
                {lastUploadResult.warning && (
                  <p className="small-text warning-text">{lastUploadResult.warning}</p>
                )}
              </div>
            </div>
          )}
        </section>

        <section className="panel" aria-labelledby="resume-versions-heading">
          <div className="panel-header-row">
            <div>
              <h2 id="resume-versions-heading">Resume Versions ({resumes.length})</h2>
              <p className="hint">Manage multiple tailored base versions and inspect extracted text.</p>
            </div>
          </div>

          {loading && resumes.length === 0 ? (
            <LoadingState message="Loading resume versions…" />
          ) : resumes.length === 0 ? (
            <EmptyState
              title="No resumes uploaded yet"
              description="Upload a PDF or DOCX resume to extract your skills, history, and generate tailored resumes."
            />
          ) : (
            <div className="entry-list">
              {resumes.map((r) => (
                <article
                  key={r.id}
                  className="entry-card"
                  data-testid={`resume-card-${r.id}`}
                >
                  <div className="panel-header-row">
                    <div>
                      <div className="item-title-row">
                        <strong>{r.versionLabel || r.fileName}</strong>
                        {r.isPrimary && (
                          <span className="badge badge-success">Primary</span>
                        )}
                        <span className="badge badge-muted">{r.parseSource}</span>
                      </div>
                      <div className="subtle small-text">
                        {r.fileName} · {Math.max(1, Math.round((r.sizeBytes || 0) / 1024))} KB ·{" "}
                        {formatDateTime(r.uploadedAtUtc)}
                        {r.targetRole ? ` · Target: ${r.targetRole}` : ""}
                      </div>
                      {r.parseWarning && (
                        <p className="small-text warning-text">{r.parseWarning}</p>
                      )}
                    </div>
                  </div>

                  {editingMetaId === r.id ? (
                    <div className="form-grid" style={{ marginTop: 8 }}>
                      <label className="field">
                        Version Label
                        <input
                          className="control"
                          value={metaDraft.versionLabel}
                          onChange={(e) =>
                            setMetaDraft((p) => ({ ...p, versionLabel: e.target.value }))
                          }
                        />
                      </label>
                      <label className="field">
                        Target Role
                        <input
                          className="control"
                          value={metaDraft.targetRole}
                          onChange={(e) =>
                            setMetaDraft((p) => ({ ...p, targetRole: e.target.value }))
                          }
                        />
                      </label>
                      <div className="actions">
                        <button
                          type="button"
                          className="btn small"
                          disabled={busyId === r.id}
                          onClick={() => handleSaveMetadata(r.id)}
                        >
                          Save
                        </button>
                        <button
                          type="button"
                          className="btn secondary small"
                          onClick={() => setEditingMetaId(null)}
                        >
                          Cancel
                        </button>
                      </div>
                    </div>
                  ) : (
                    <div className="actions" style={{ marginTop: 10 }}>
                      {!r.isPrimary && (
                        <button
                          type="button"
                          className="btn secondary small"
                          disabled={busyId === r.id}
                          onClick={() => handleSetPrimary(r.id)}
                          data-testid={`set-primary-${r.id}`}
                        >
                          Set Primary
                        </button>
                      )}
                      <button
                        type="button"
                        className="btn secondary small"
                        disabled={busyId === r.id}
                        onClick={() => handlePreview(r.id)}
                        data-testid={`preview-resume-${r.id}`}
                      >
                        Preview Text
                      </button>
                      <button
                        type="button"
                        className="btn secondary small"
                        disabled={busyId === r.id}
                        onClick={() => handleReparse(r.id)}
                      >
                        Re-parse
                      </button>
                      <button
                        type="button"
                        className="btn ghost small"
                        onClick={() => {
                          setEditingMetaId(r.id);
                          setMetaDraft({
                            versionLabel: r.versionLabel || "",
                            targetRole: r.targetRole || ""
                          });
                        }}
                      >
                        Edit Meta
                      </button>
                      <button
                        type="button"
                        className="btn ghost small"
                        onClick={() => handleDownload(r)}
                      >
                        Download
                      </button>
                      <button
                        type="button"
                        className="btn ghost danger-text small"
                        onClick={() => setDeleteTarget(r)}
                        data-testid={`delete-resume-${r.id}`}
                      >
                        Delete
                      </button>
                    </div>
                  )}
                </article>
              ))}
            </div>
          )}
        </section>
      </div>

      {/* Tailored Resume Studio */}
      <section className="panel" aria-labelledby="tailored-studio-heading" data-testid="tailored-resume-studio">
        <div className="panel-header-row">
          <div>
            <h2 id="tailored-studio-heading">Tailored Resume Studio</h2>
            <p className="hint">
              Create vacancy-specific resumes grounded strictly in your verified profile. Edit markdown, review missing requirement warnings, and export ATS-friendly DOCX or PDF.
            </p>
          </div>
        </div>

        <div className="toolbar">
          <label className="field">
            Target Vacancy
            <select
              className="control"
              value={selectedJobId}
              onChange={(e) => setSelectedJobId(e.target.value)}
              data-testid="tailored-job-select"
            >
              <option value="">Select a discovered job…</option>
              {jobs.map((j) => (
                <option key={j.id} value={j.id}>
                  {j.title} — {j.company} ({j.location || "Remote/Unlisted"})
                </option>
              ))}
            </select>
          </label>

          <label className="field">
            Source Base Resume (optional)
            <select
              className="control"
              value={selectedSourceResumeId}
              onChange={(e) => setSelectedSourceResumeId(e.target.value)}
              data-testid="tailored-source-resume-select"
            >
              <option value="">Default (Primary / Latest)</option>
              {resumes.map((r) => (
                <option key={r.id} value={r.id}>
                  {r.versionLabel || r.fileName} {r.isPrimary ? "(Primary)" : ""}
                </option>
              ))}
            </select>
          </label>

          <button
            type="button"
            className="btn"
            onClick={handleGenerateTailored}
            disabled={generatingTailored || !selectedJobId}
            data-testid="generate-tailored-btn"
          >
            {generatingTailored ? "Generating…" : "Generate Tailored Resume"}
          </button>
        </div>

        <ErrorBanner message={tailoredError} onRetry={loadTailored} />

        {loadingTailored && tailoredList.length === 0 ? (
          <LoadingState message="Loading tailored resumes…" />
        ) : tailoredList.length === 0 ? (
          <EmptyState
            title="No tailored resumes generated yet"
            description="Select a vacancy above and click 'Generate Tailored Resume' to build a grounded version."
          />
        ) : (
          <div className="master-detail">
            <div className="master-list">
              <h3>Saved Tailored Versions ({tailoredList.length})</h3>
              <div className="entry-list">
                {tailoredList.map((tr) => (
                  <button
                    key={tr.id}
                    type="button"
                    className={`list-select-card ${
                      tr.id === activeTailored?.id ? "active" : ""
                    }`}
                    onClick={() => setActiveTailoredId(tr.id)}
                    data-testid={`tailored-item-${tr.id}`}
                  >
                    <strong>{tr.title}</strong>
                    <span className="subtle small-text">
                      {tr.company} · Updated {formatDateTime(tr.updatedAtUtc)}
                    </span>
                  </button>
                ))}
              </div>
            </div>

            {activeTailored && (
              <div className="detail-pane" data-testid="tailored-editor-pane">
                <div className="panel-header-row">
                  <h3>{activeTailored.title}</h3>
                  <div className="actions">
                    <button
                      type="button"
                      className="btn secondary small"
                      onClick={() => handleExportTailored("docx")}
                      data-testid="export-tailored-docx-btn"
                    >
                      Export DOCX
                    </button>
                    <button
                      type="button"
                      className="btn secondary small"
                      onClick={() => handleExportTailored("pdf")}
                      data-testid="export-tailored-pdf-btn"
                    >
                      Export PDF
                    </button>
                    <button
                      type="button"
                      className="btn ghost danger-text small"
                      onClick={() => setDeleteTailoredTarget(activeTailored)}
                    >
                      Delete
                    </button>
                  </div>
                </div>

                {missingWarnings.length > 0 && (
                  <div className="callout-banner warning" data-testid="tailored-warnings-box">
                    <div>
                      <strong>Missing Requirement Warnings (Do Not Fabricate)</strong>
                      <ul className="compact-bullets">
                        {missingWarnings.map((w, idx) => (
                          <li key={idx}>{w}</li>
                        ))}
                      </ul>
                    </div>
                  </div>
                )}

                {vacancyAnalysis?.roleSummary && (
                  <div className="info-box">
                    <strong>Vacancy Analysis</strong>
                    <p className="small-text">{vacancyAnalysis.roleSummary}</p>
                    <div className="chip-group">
                      {vacancyAnalysis.seniorityLevel && (
                        <span className="badge badge-brand">
                          Seniority: {vacancyAnalysis.seniorityLevel}
                        </span>
                      )}
                      {Array.isArray(vacancyAnalysis.requiredSkills) &&
                        vacancyAnalysis.requiredSkills.map((sk) => (
                          <span key={sk} className="chip">
                            Req: {sk}
                          </span>
                        ))}
                    </div>
                  </div>
                )}

                {Array.isArray(improvements) && improvements.length > 0 && (
                  <div className="info-box">
                    <strong>Improvement Suggestions (Review Before Applying)</strong>
                    <ul className="compact-bullets">
                      {improvements.map((imp, idx) => (
                        <li key={idx}>
                          {typeof imp === "string"
                            ? imp
                            : `${imp.section ? `[${imp.section}] ` : ""}${
                                imp.suggestedImprovement || imp.currentObservation
                              }`}
                        </li>
                      ))}
                    </ul>
                  </div>
                )}

                <label className="field">
                  Document Title
                  <input
                    className="control"
                    value={editTitle}
                    onChange={(e) => setEditTitle(e.target.value)}
                    data-testid="tailored-title-input"
                  />
                </label>

                <label className="field">
                  Rendered Resume Markdown
                  <textarea
                    className="control mono-textarea"
                    rows={14}
                    value={editMarkdown}
                    onChange={(e) => setEditMarkdown(e.target.value)}
                    data-testid="tailored-markdown-input"
                  />
                </label>

                <div className="actions">
                  <button
                    type="button"
                    className="btn"
                    onClick={handleSaveTailored}
                    disabled={savingTailored}
                    data-testid="save-tailored-btn"
                  >
                    {savingTailored ? "Saving…" : "Save Tailored Resume"}
                  </button>
                </div>
              </div>
            )}
          </div>
        )}
      </section>

      <TextPreviewModal
        open={previewOpen}
        title={previewDetail?.versionLabel || previewDetail?.fileName || "Resume Preview"}
        subtitle={
          previewDetail
            ? `${previewDetail.fileName} · Parse Source: ${previewDetail.parseSource} · Uploaded ${formatDateTime(previewDetail.uploadedAtUtc)}`
            : ""
        }
        content={previewDetail?.extractedText}
        onClose={() => setPreviewOpen(false)}
      />

      <ConfirmModal
        open={Boolean(deleteTarget)}
        title="Delete Resume Version?"
        description={`This will permanently remove "${
          deleteTarget?.versionLabel || deleteTarget?.fileName
        }" from local storage.`}
        confirmLabel="Delete Resume"
        tone="danger"
        busy={deleting}
        onConfirm={confirmDeleteResume}
        onCancel={() => setDeleteTarget(null)}
      />

      <ConfirmModal
        open={Boolean(deleteTailoredTarget)}
        title="Delete Tailored Resume?"
        description={`Remove tailored resume "${deleteTailoredTarget?.title}"?`}
        confirmLabel="Delete Tailored Resume"
        tone="danger"
        busy={deleting}
        onConfirm={confirmDeleteTailored}
        onCancel={() => setDeleteTailoredTarget(null)}
      />
    </div>
  );
}
