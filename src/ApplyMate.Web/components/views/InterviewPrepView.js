"use client";

import { useCallback, useEffect, useState } from "react";
import {
  INTERVIEW_CATEGORIES,
  createInterviewPrepItem,
  deleteInterviewPrepItem,
  evaluateInterviewAnswer,
  generateInterviewPrep,
  getInterviewPrep,
  safeJsonParse,
  updateInterviewPrepItem
} from "../../lib/api";
import {
  ConfirmModal,
  EmptyState,
  ErrorBanner,
  LoadingState
} from "../ToastAndModal";

export default function InterviewPrepView({
  applications = [],
  jobs = [],
  notify
}) {
  const [filterAppId, setFilterAppId] = useState("");
  const [filterJobId, setFilterJobId] = useState("");
  const [filterCategory, setFilterCategory] = useState("All");

  const [items, setItems] = useState([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");

  // Generator state
  const [genCategories, setGenCategories] = useState([
    "Technical",
    "Behavioral",
    "SystemDesign"
  ]);
  const [countPerCategory, setCountPerCategory] = useState(2);
  const [generating, setGenerating] = useState(false);

  // Custom question form state
  const [customCategory, setCustomCategory] = useState("Technical");
  const [customQuestion, setCustomQuestion] = useState("");
  const [customDraft, setCustomDraft] = useState("");
  const [customNotes, setCustomNotes] = useState("");
  const [creatingCustom, setCreatingCustom] = useState(false);

  // Item edits & evaluation state
  const [draftEdits, setDraftEdits] = useState({});
  const [noteEdits, setNoteEdits] = useState({});
  const [savingId, setSavingId] = useState(null);
  const [evaluatingId, setEvaluatingId] = useState(null);
  const [evaluationsById, setEvaluationsById] = useState({});
  const [deleteTarget, setDeleteTarget] = useState(null);
  const [deleting, setDeleting] = useState(false);

  const loadItems = useCallback(async () => {
    setLoading(true);
    setError("");
    try {
      const data = await getInterviewPrep({
        applicationId: filterAppId || undefined,
        jobPostingId: filterAppId ? undefined : filterJobId || undefined,
        category: filterCategory === "All" ? undefined : filterCategory
      });
      const list = Array.isArray(data) ? data : [];
      setItems(list);
      const nextDrafts = {};
      const nextNotes = {};
      for (const item of list) {
        nextDrafts[item.id] = item.candidateDraftAnswer || "";
        nextNotes[item.id] = item.notes || "";
      }
      setDraftEdits(nextDrafts);
      setNoteEdits(nextNotes);
    } catch (err) {
      setError(err.message);
    } finally {
      setLoading(false);
    }
  }, [filterAppId, filterJobId, filterCategory]);

  useEffect(() => {
    loadItems();
  }, [loadItems]);

  useEffect(() => {
    if (!filterAppId && !filterJobId) {
      if (applications.length > 0) {
        setFilterAppId(applications[0].id);
      } else if (jobs.length > 0) {
        setFilterJobId(jobs[0].id);
      }
    }
  }, [applications, jobs, filterAppId, filterJobId]);

  const toggleCategory = (cat) => {
    setGenCategories((prev) =>
      prev.includes(cat) ? prev.filter((c) => c !== cat) : [...prev, cat]
    );
  };

  const handleGenerate = async () => {
    if (!filterAppId && !filterJobId) {
      notify("error", "Select an application or job posting first.");
      return;
    }
    if (genCategories.length === 0) {
      notify("error", "Select at least one question category.");
      return;
    }
    setGenerating(true);
    try {
      const res = await generateInterviewPrep({
        jobApplicationId: filterAppId || null,
        jobPostingId: filterAppId ? null : filterJobId || null,
        categories: genCategories,
        countPerCategory: Number(countPerCategory) || 2
      });
      await loadItems();
      notify(
        "success",
        `Generated ${res?.count ?? 0} interview question(s) (${res?.source || "Ready"}).`
      );
    } catch (err) {
      notify("error", err.message);
    } finally {
      setGenerating(false);
    }
  };

  const handleAddCustom = async (e) => {
    e.preventDefault();
    if (!customQuestion.trim()) {
      notify("error", "Enter a custom interview question.");
      return;
    }
    setCreatingCustom(true);
    try {
      await createInterviewPrepItem({
        jobApplicationId: filterAppId || null,
        jobPostingId: filterAppId ? null : filterJobId || null,
        category: customCategory,
        question: customQuestion.trim(),
        candidateDraftAnswer: customDraft.trim() || null,
        notes: customNotes.trim() || null
      });
      setCustomQuestion("");
      setCustomDraft("");
      setCustomNotes("");
      await loadItems();
      notify("success", "Custom interview question added.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setCreatingCustom(false);
    }
  };

  const handleSaveItem = async (id) => {
    setSavingId(id);
    try {
      const updated = await updateInterviewPrepItem(id, {
        candidateDraftAnswer: draftEdits[id] ?? "",
        notes: noteEdits[id] ?? "",
        isSaved: true
      });
      setItems((prev) => prev.map((it) => (it.id === id ? updated : it)));
      notify("success", "Practice answer and notes saved.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setSavingId(null);
    }
  };

  const handleEvaluate = async (item) => {
    const answerText = (draftEdits[item.id] ?? item.candidateDraftAnswer ?? "").trim();
    if (!answerText) {
      notify("error", "Write your practice answer before requesting AI evaluation.");
      return;
    }
    setEvaluatingId(item.id);
    try {
      const result = await evaluateInterviewAnswer(item.id, answerText);
      setEvaluationsById((prev) => ({ ...prev, [item.id]: result }));
      if (result?.item) {
        setItems((prev) => prev.map((it) => (it.id === item.id ? result.item : it)));
      }
      notify("success", `Answer evaluated (${result?.scoreOutOfTen ?? "—"}/10).`);
    } catch (err) {
      notify("error", err.message);
    } finally {
      setEvaluatingId(null);
    }
  };

  const confirmDelete = async () => {
    if (!deleteTarget) return;
    setDeleting(true);
    try {
      await deleteInterviewPrepItem(deleteTarget.id);
      setDeleteTarget(null);
      await loadItems();
      notify("success", "Interview prep question deleted.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setDeleting(false);
    }
  };

  return (
    <div className="view-stack" data-testid="view-interview">
      <div className="two-col-grid">
        {/* Generate Tailored Questions */}
        <section className="panel" aria-labelledby="interview-generate-heading">
          <h2 id="interview-generate-heading">Interview Preparation Studio</h2>
          <p className="hint">
            Generate STAR-guided questions tailored to a target role and your verified resume/profile facts.
          </p>

          <div className="form-grid">
            <label className="field">
              Target Application
              <select
                className="control"
                value={filterAppId}
                onChange={(e) => {
                  setFilterAppId(e.target.value);
                  if (e.target.value) setFilterJobId("");
                }}
                data-testid="interview-app-select"
              >
                <option value="">All / Use job posting</option>
                {applications.map((a) => (
                  <option key={a.id} value={a.id}>
                    {a.jobPosting?.title} — {a.jobPosting?.company}
                  </option>
                ))}
              </select>
            </label>

            <label className="field">
              Or Target Job Posting
              <select
                className="control"
                value={filterJobId}
                disabled={Boolean(filterAppId)}
                onChange={(e) => setFilterJobId(e.target.value)}
                data-testid="interview-job-select"
              >
                <option value="">All jobs</option>
                {jobs.map((j) => (
                  <option key={j.id} value={j.id}>
                    {j.title} — {j.company}
                  </option>
                ))}
              </select>
            </label>
          </div>

          <div className="field">
            <span className="field-label-text">Question Categories</span>
            <div className="checkbox-row">
              {INTERVIEW_CATEGORIES.map((cat) => (
                <label key={cat} className="checkbox-pill">
                  <input
                    type="checkbox"
                    checked={genCategories.includes(cat)}
                    onChange={() => toggleCategory(cat)}
                  />
                  {cat}
                </label>
              ))}
            </div>
          </div>

          <div className="toolbar">
            <label className="field">
              Questions Per Category
              <input
                type="number"
                min="1"
                max="5"
                className="control"
                value={countPerCategory}
                onChange={(e) => setCountPerCategory(Number(e.target.value))}
              />
            </label>
            <button
              type="button"
              className="btn"
              onClick={handleGenerate}
              disabled={generating || (!filterAppId && !filterJobId)}
              data-testid="generate-interview-btn"
            >
              {generating ? "Generating…" : "Generate Questions"}
            </button>
          </div>
        </section>

        {/* Add Custom Question */}
        <section className="panel" aria-labelledby="custom-question-heading">
          <h2 id="custom-question-heading">Add Custom Prep Question</h2>
          <p className="hint">
            Add company-specific prompts or recruiter screen questions to practice and evaluate.
          </p>
          <form onSubmit={handleAddCustom} className="view-stack-sm">
            <label className="field">
              Category
              <select
                className="control"
                value={customCategory}
                onChange={(e) => setCustomCategory(e.target.value)}
              >
                {INTERVIEW_CATEGORIES.map((c) => (
                  <option key={c} value={c}>
                    {c}
                  </option>
                ))}
              </select>
            </label>
            <label className="field">
              Question Prompt
              <textarea
                className="control"
                rows={2}
                value={customQuestion}
                onChange={(e) => setCustomQuestion(e.target.value)}
                placeholder="e.g. Walk me through a production incident you debugged end-to-end."
                data-testid="custom-question-input"
              />
            </label>
            <label className="field">
              Initial Draft Answer (optional)
              <textarea
                className="control"
                rows={2}
                value={customDraft}
                onChange={(e) => setCustomDraft(e.target.value)}
              />
            </label>
            <button
              type="submit"
              className="btn secondary"
              disabled={creatingCustom}
              data-testid="add-custom-question-btn"
            >
              {creatingCustom ? "Adding…" : "+ Add Custom Question"}
            </button>
          </form>
        </section>
      </div>

      {/* Practice List */}
      <section className="panel">
        <div className="panel-header-row">
          <div>
            <h2>Practice Questions ({items.length})</h2>
            <p className="hint">
              Review STAR hints grounded in your profile, draft your responses, and evaluate with AI feedback.
            </p>
          </div>
          <div className="actions">
            <select
              className="control compact-select"
              aria-label="Filter by category"
              value={filterCategory}
              onChange={(e) => setFilterCategory(e.target.value)}
              data-testid="interview-category-filter"
            >
              <option value="All">All Categories</option>
              {INTERVIEW_CATEGORIES.map((c) => (
                <option key={c} value={c}>
                  {c}
                </option>
              ))}
            </select>
          </div>
        </div>

        <ErrorBanner message={error} onRetry={loadItems} />

        {loading && items.length === 0 ? (
          <LoadingState message="Loading interview preparation questions…" />
        ) : items.length === 0 ? (
          <EmptyState
            title="No interview prep questions yet"
            description="Select a job or application above and click 'Generate Questions', or add a custom prompt."
          />
        ) : (
          <div className="entry-list">
            {items.map((item) => {
              const star = safeJsonParse(item.starOutlineJson, {});
              const evaluation = evaluationsById[item.id];
              const savedFeedback = safeJsonParse(item.evaluationFeedback, null);
              const evalDisplay = evaluation || savedFeedback;

              return (
                <article
                  key={item.id}
                  className="entry-card"
                  data-testid={`interview-item-${item.id}`}
                >
                  <div className="panel-header-row">
                    <div className="item-title-row">
                      <span className="badge badge-brand">{item.category}</span>
                      {(evaluation?.scoreOutOfTen ?? item.evaluationScore) !== null &&
                        (evaluation?.scoreOutOfTen ?? item.evaluationScore) !==
                          undefined && (
                          <span className="badge badge-success">
                            Score:{" "}
                            {evaluation?.scoreOutOfTen ?? item.evaluationScore}/10
                          </span>
                        )}
                    </div>
                    <button
                      type="button"
                      className="btn ghost danger-text small"
                      onClick={() => setDeleteTarget(item)}
                      data-testid={`delete-interview-${item.id}`}
                    >
                      Delete
                    </button>
                  </div>

                  <h3 style={{ margin: "8px 0" }}>{item.question}</h3>
                  {star?.rationale && (
                    <p className="subtle small-text">{star.rationale}</p>
                  )}

                  {(star?.starSituationHint ||
                    star?.starTaskHint ||
                    star?.starActionHint ||
                    star?.starResultHint) && (
                    <div className="star-grid">
                      {star.starSituationHint && (
                        <div>
                          <strong>Situation:</strong> {star.starSituationHint}
                        </div>
                      )}
                      {star.starTaskHint && (
                        <div>
                          <strong>Task:</strong> {star.starTaskHint}
                        </div>
                      )}
                      {star.starActionHint && (
                        <div>
                          <strong>Action:</strong> {star.starActionHint}
                        </div>
                      )}
                      {star.starResultHint && (
                        <div>
                          <strong>Result:</strong> {star.starResultHint}
                        </div>
                      )}
                    </div>
                  )}

                  {Array.isArray(star?.groundedCandidateFacts) &&
                    star.groundedCandidateFacts.length > 0 && (
                      <div className="chip-group" style={{ marginTop: 8 }}>
                        {star.groundedCandidateFacts.map((fact, idx) => (
                          <span key={idx} className="chip chip-success">
                            Fact: {fact}
                          </span>
                        ))}
                      </div>
                    )}

                  {Array.isArray(star?.gapsToVerify) &&
                    star.gapsToVerify.length > 0 && (
                      <p className="small-text warning-text" style={{ marginTop: 6 }}>
                        Verify: {star.gapsToVerify.join(" · ")}
                      </p>
                    )}

                  <label className="field">
                    Your Practice Answer
                    <textarea
                      className="control"
                      rows={4}
                      value={draftEdits[item.id] ?? ""}
                      onChange={(e) =>
                        setDraftEdits((prev) => ({
                          ...prev,
                          [item.id]: e.target.value
                        }))
                      }
                      placeholder="Draft your STAR response here using real examples…"
                      data-testid={`interview-answer-input-${item.id}`}
                    />
                  </label>

                  <label className="field">
                    Notes
                    <input
                      className="control"
                      value={noteEdits[item.id] ?? ""}
                      onChange={(e) =>
                        setNoteEdits((prev) => ({
                          ...prev,
                          [item.id]: e.target.value
                        }))
                      }
                      placeholder="Key metrics or reminders to mention"
                    />
                  </label>

                  <div className="actions">
                    <button
                      type="button"
                      className="btn secondary"
                      disabled={savingId === item.id}
                      onClick={() => handleSaveItem(item.id)}
                      data-testid={`save-interview-answer-${item.id}`}
                    >
                      {savingId === item.id ? "Saving…" : "Save Practice Answer"}
                    </button>
                    <button
                      type="button"
                      className="btn"
                      disabled={evaluatingId === item.id}
                      onClick={() => handleEvaluate(item)}
                      data-testid={`evaluate-interview-${item.id}`}
                    >
                      {evaluatingId === item.id
                        ? "Evaluating…"
                        : "Evaluate Answer with AI"}
                    </button>
                  </div>

                  {evalDisplay && (
                    <div
                      className="ai-subpanel"
                      style={{ marginTop: 12 }}
                      data-testid={`interview-eval-${item.id}`}
                    >
                      <strong>
                        AI Evaluation ({evalDisplay.scoreOutOfTen ?? item.evaluationScore}/10)
                      </strong>
                      {Array.isArray(evalDisplay.strengths) &&
                        evalDisplay.strengths.length > 0 && (
                          <div style={{ marginTop: 6 }}>
                            <span className="field-label-text">Strengths</span>
                            <ul className="compact-bullets">
                              {evalDisplay.strengths.map((s, i) => (
                                <li key={i}>{s}</li>
                              ))}
                            </ul>
                          </div>
                        )}
                      {Array.isArray(evalDisplay.gapsOrRisks) &&
                        evalDisplay.gapsOrRisks.length > 0 && (
                          <div style={{ marginTop: 6 }}>
                            <span className="field-label-text">Gaps / Risks</span>
                            <ul className="compact-bullets">
                              {evalDisplay.gapsOrRisks.map((g, i) => (
                                <li key={i}>{g}</li>
                              ))}
                            </ul>
                          </div>
                        )}
                      {evalDisplay.improvedStarOutline && (
                        <p className="small-text" style={{ marginTop: 6 }}>
                          <strong>Improved STAR Outline:</strong>{" "}
                          {evalDisplay.improvedStarOutline}
                        </p>
                      )}
                      {evalDisplay.likelyFollowUpQuestion && (
                        <p className="small-text" style={{ marginTop: 4 }}>
                          <strong>Likely Follow-Up:</strong>{" "}
                          {evalDisplay.likelyFollowUpQuestion}
                        </p>
                      )}
                    </div>
                  )}
                </article>
              );
            })}
          </div>
        )}
      </section>

      <ConfirmModal
        open={Boolean(deleteTarget)}
        title="Delete Interview Question?"
        description={`Remove "${deleteTarget?.question}" and your saved notes?`}
        confirmLabel="Delete Question"
        tone="danger"
        busy={deleting}
        onConfirm={confirmDelete}
        onCancel={() => setDeleteTarget(null)}
      />
    </div>
  );
}
