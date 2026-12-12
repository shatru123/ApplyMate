"use client";

import { useCallback, useEffect, useState } from "react";
import {
  generateProfileSummary,
  getSuggestions,
  isValidOptionalEmail,
  isValidOptionalHttpUrl,
  reviewSuggestion,
  safeJsonParse,
  updateProfile,
  formatDateTime
} from "../../lib/api";
import { EmptyState, ErrorBanner, LoadingState } from "../ToastAndModal";

const WORK_MODES = ["Remote", "Hybrid", "On-site"];
const EMPLOYMENT_TYPES = ["Full-time", "Contract", "Part-time", "Internship"];
const PROFICIENCY_LEVELS = ["Beginner", "Intermediate", "Advanced", "Expert"];

function normalizeEmployment(raw) {
  const arr = safeJsonParse(raw, []);
  if (!Array.isArray(arr)) return [];
  return arr.map((item) => ({
    company: item?.company || "",
    title: item?.title || "",
    location: item?.location || "",
    startDate: item?.startDate || "",
    endDate: item?.endDate || "",
    responsibilities: Array.isArray(item?.responsibilities)
      ? item.responsibilities.map(String)
      : [],
    achievements: Array.isArray(item?.achievements)
      ? item.achievements.map(String)
      : []
  }));
}

function normalizeEducation(raw) {
  const arr = safeJsonParse(raw, []);
  if (!Array.isArray(arr)) return [];
  return arr.map((item) => ({
    institution: item?.institution || "",
    degree: item?.degree || "",
    fieldOfStudy: item?.fieldOfStudy || "",
    startYear: item?.startYear || "",
    endYear: item?.endYear || ""
  }));
}

function normalizeProjects(raw) {
  const arr = safeJsonParse(raw, []);
  if (!Array.isArray(arr)) return [];
  return arr.map((item) => ({
    name: item?.name || "",
    description: item?.description || "",
    technologies: Array.isArray(item?.technologies)
      ? item.technologies.map(String)
      : [],
    url: item?.url || ""
  }));
}

function normalizeSkillDetails(raw) {
  const arr = safeJsonParse(raw, []);
  if (!Array.isArray(arr)) return [];
  return arr.map((item) => ({
    name: item?.name || "",
    proficiency: item?.proficiency || "Intermediate",
    years: item?.years ?? ""
  }));
}

function normalizeStringList(raw) {
  const arr = safeJsonParse(raw, []);
  if (!Array.isArray(arr)) return [];
  return arr.map((x) => (typeof x === "string" ? x : JSON.stringify(x)));
}

function formatSuggestionValue(rawJson) {
  const parsed = safeJsonParse(rawJson, rawJson);
  if (typeof parsed === "string") return parsed;
  if (Array.isArray(parsed)) {
    return parsed
      .map((item) =>
        typeof item === "string"
          ? item
          : item.title || item.company || item.name || item.degree || JSON.stringify(item)
      )
      .join(", ");
  }
  if (parsed && typeof parsed === "object") {
    return JSON.stringify(parsed, null, 2);
  }
  return String(parsed ?? "");
}

export default function ProfileView({
  profile,
  onProfileUpdated,
  notify,
  loadingProfile
}) {
  const [form, setForm] = useState(null);
  const [employment, setEmployment] = useState([]);
  const [education, setEducation] = useState([]);
  const [projects, setProjects] = useState([]);
  const [skillDetails, setSkillDetails] = useState([]);
  const [achievements, setAchievements] = useState([]);
  const [certifications, setCertifications] = useState([]);

  const [skillInput, setSkillInput] = useState("");
  const [locationInput, setLocationInput] = useState("");
  const [titleInput, setTitleInput] = useState("");
  const [achievementInput, setAchievementInput] = useState("");
  const [certInput, setCertInput] = useState("");

  const [activeSection, setActiveSection] = useState("contact");
  const [validationErrors, setValidationErrors] = useState({});
  const [saving, setSaving] = useState(false);

  const [suggestions, setSuggestions] = useState([]);
  const [loadingSuggestions, setLoadingSuggestions] = useState(false);
  const [suggestionsFilter, setSuggestionsFilter] = useState("Pending");
  const [suggestionError, setSuggestionError] = useState("");
  const [overrideMap, setOverrideMap] = useState({});
  const [reviewingId, setReviewingId] = useState(null);

  const [summaryTargetRole, setSummaryTargetRole] = useState("");
  const [summaryTone, setSummaryTone] = useState("Professional & concise");
  const [generatingSummary, setGeneratingSummary] = useState(false);
  const [generatedSummary, setGeneratedSummary] = useState(null);

  useEffect(() => {
    if (!profile) return;
    setForm({
      fullName: profile.fullName || "",
      email: profile.email || "",
      phone: profile.phone || "",
      headline: profile.headline || "",
      summary: profile.summary || "",
      yearsExperience: profile.yearsExperience ?? 0,
      skills: Array.isArray(profile.skills) ? profile.skills : [],
      locations: Array.isArray(profile.locations) ? profile.locations : [],
      remotePreferred: Boolean(profile.remotePreferred),
      noticePeriod: profile.noticePeriod || "",
      expectedSalary: profile.expectedSalary || "",
      preferredWorkModes: Array.isArray(profile.preferredWorkModes)
        ? profile.preferredWorkModes
        : ["Remote"],
      preferredJobTitles: Array.isArray(profile.preferredJobTitles)
        ? profile.preferredJobTitles
        : [],
      employmentTypes: Array.isArray(profile.employmentTypes)
        ? profile.employmentTypes
        : ["Full-time"],
      currentCompensation: profile.currentCompensation || "",
      workAuthorization: profile.workAuthorization || "",
      linkedInUrl: profile.linkedInUrl || "",
      gitHubUrl: profile.gitHubUrl || "",
      portfolioUrl: profile.portfolioUrl || ""
    });
    setEmployment(normalizeEmployment(profile.employmentHistoryJson));
    setEducation(normalizeEducation(profile.educationJson));
    setProjects(normalizeProjects(profile.projectsJson));
    setSkillDetails(normalizeSkillDetails(profile.skillDetailsJson));
    setAchievements(normalizeStringList(profile.achievementsJson));
    setCertifications(normalizeStringList(profile.certificationsJson));
  }, [profile]);

  const loadSuggestions = useCallback(async () => {
    setLoadingSuggestions(true);
    setSuggestionError("");
    try {
      const data = await getSuggestions();
      setSuggestions(Array.isArray(data) ? data : []);
    } catch (err) {
      setSuggestionError(err.message);
    } finally {
      setLoadingSuggestions(false);
    }
  }, []);

  useEffect(() => {
    loadSuggestions();
  }, [loadSuggestions]);

  if (loadingProfile && !form) {
    return <LoadingState message="Loading candidate profile…" />;
  }

  if (!form) {
    return <LoadingState message="Preparing profile workspace…" />;
  }

  const updateField = (key, value) => {
    setForm((prev) => ({ ...prev, [key]: value }));
    if (validationErrors[key]) {
      setValidationErrors((prev) => {
        const next = { ...prev };
        delete next[key];
        return next;
      });
    }
  };

  const toggleMultiOption = (key, option) => {
    setForm((prev) => {
      const current = prev[key] || [];
      const exists = current.includes(option);
      const next = exists
        ? current.filter((item) => item !== option)
        : [...current, option];
      return { ...prev, [key]: next };
    });
  };

  const addTag = (key, rawValue, resetFn) => {
    const clean = rawValue.trim();
    if (!clean) return;
    setForm((prev) => {
      const current = prev[key] || [];
      if (current.some((x) => x.toLowerCase() === clean.toLowerCase())) return prev;
      return { ...prev, [key]: [...current, clean] };
    });
    resetFn("");
  };

  const removeTag = (key, tag) => {
    setForm((prev) => ({
      ...prev,
      [key]: (prev[key] || []).filter((x) => x !== tag)
    }));
  };

  const validateForm = () => {
    const errs = {};
    if (!isValidOptionalEmail(form.email)) {
      errs.email = "Please enter a valid email address.";
    }
    const yrs = Number(form.yearsExperience);
    if (Number.isNaN(yrs) || yrs < 0 || yrs > 80) {
      errs.yearsExperience = "Years of experience must be between 0 and 80.";
    }
    if (!isValidOptionalHttpUrl(form.linkedInUrl)) {
      errs.linkedInUrl = "LinkedIn URL must start with http:// or https://.";
    }
    if (!isValidOptionalHttpUrl(form.gitHubUrl)) {
      errs.gitHubUrl = "GitHub URL must start with http:// or https://.";
    }
    if (!isValidOptionalHttpUrl(form.portfolioUrl)) {
      errs.portfolioUrl = "Portfolio URL must start with http:// or https://.";
    }
    setValidationErrors(errs);
    return Object.keys(errs).length === 0;
  };

  const handleSaveProfile = async (e) => {
    if (e) e.preventDefault();
    if (!validateForm()) {
      notify("error", "Please fix the highlighted profile validation errors before saving.");
      return;
    }

    setSaving(true);
    try {
      const payload = {
        ...form,
        yearsExperience: Number(form.yearsExperience) || 0,
        noticePeriod: form.noticePeriod || null,
        expectedSalary: form.expectedSalary || null,
        currentCompensation: form.currentCompensation || null,
        workAuthorization: form.workAuthorization || null,
        linkedInUrl: form.linkedInUrl || null,
        gitHubUrl: form.gitHubUrl || null,
        portfolioUrl: form.portfolioUrl || null,
        employmentHistoryJson: JSON.stringify(employment),
        educationJson: JSON.stringify(education),
        projectsJson: JSON.stringify(projects),
        skillDetailsJson: JSON.stringify(
          skillDetails.filter((s) => s.name.trim())
        ),
        achievementsJson: JSON.stringify(achievements.filter((a) => a.trim())),
        certificationsJson: JSON.stringify(certifications.filter((c) => c.trim()))
      };
      const updated = await updateProfile(payload);
      onProfileUpdated(updated);
      notify("success", "Candidate profile saved and verified.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setSaving(false);
    }
  };

  const handleGenerateSummary = async () => {
    setGeneratingSummary(true);
    try {
      const result = await generateProfileSummary({
        targetRole: summaryTargetRole.trim() || null,
        tone: summaryTone || null
      });
      setGeneratedSummary(result);
      await loadSuggestions();
      if (onProfileUpdated) {
        await onProfileUpdated();
      }
      notify(
        "success",
        "AI summary suggestion generated and queued for your review."
      );
    } catch (err) {
      notify("error", err.message);
    } finally {
      setGeneratingSummary(false);
    }
  };

  const handleReviewSuggestion = async (suggestion, approve) => {
    setReviewingId(suggestion.id);
    try {
      const overrideText = overrideMap[suggestion.id];
      let overrideValueJson = null;
      if (approve && overrideText !== undefined && overrideText.trim() !== "") {
        const trimmed = overrideText.trim();
        // If original suggestion was a plain string and user entered plain text, wrap as JSON string unless already JSON
        try {
          JSON.parse(trimmed);
          overrideValueJson = trimmed;
        } catch {
          overrideValueJson = JSON.stringify(trimmed);
        }
      }

      await reviewSuggestion(suggestion.id, {
        approve,
        overrideValueJson
      });
      await loadSuggestions();
      if (onProfileUpdated) {
        await onProfileUpdated();
      }
      notify(
        "success",
        approve
          ? `Approved suggestion for '${suggestion.fieldName}' and updated profile.`
          : `Rejected suggestion for '${suggestion.fieldName}'.`
      );
    } catch (err) {
      notify("error", err.message);
    } finally {
      setReviewingId(null);
    }
  };

  const visibleSuggestions = suggestions.filter((s) =>
    suggestionsFilter === "All" ? true : s.status === "Pending"
  );
  const pendingCount = suggestions.filter((s) => s.status === "Pending").length;

  const sections = [
    { id: "contact", label: "Contact & Links" },
    { id: "preferences", label: "Summary & Preferences" },
    { id: "skills", label: `Skills (${form.skills.length})` },
    { id: "experience", label: `Experience (${employment.length})` },
    { id: "education", label: `Education (${education.length})` },
    { id: "portfolio", label: "Projects & Certs" },
    { id: "suggestions", label: `Suggestions (${pendingCount})` }
  ];

  return (
    <div className="view-stack" data-testid="view-profile">
      <div className="panel">
        <div className="panel-header-row">
          <div>
            <h2>Candidate Verified Profile</h2>
            <p className="hint">
              Edit your facts visually below. No raw JSON needed. Profile completeness:{" "}
              <strong>{profile?.completeness?.score ?? 0}%</strong>
            </p>
          </div>
          <div className="actions">
            <button
              type="button"
              className="btn"
              onClick={handleSaveProfile}
              disabled={saving}
              data-testid="save-profile-btn"
            >
              {saving ? "Saving…" : "Save Verified Profile"}
            </button>
          </div>
        </div>

        <div className="subtab-bar" role="tablist" aria-label="Profile sections">
          {sections.map((sec) => (
            <button
              key={sec.id}
              type="button"
              role="tab"
              aria-selected={activeSection === sec.id}
              className={`subtab ${activeSection === sec.id ? "active" : ""}`}
              onClick={() => setActiveSection(sec.id)}
              data-testid={`profile-tab-${sec.id}`}
            >
              {sec.label}
            </button>
          ))}
        </div>

        <form onSubmit={handleSaveProfile} noValidate>
          {activeSection === "contact" && (
            <div className="form-grid" data-testid="profile-section-contact">
              <label className="field">
                Full Name
                <input
                  className="control"
                  value={form.fullName}
                  onChange={(e) => updateField("fullName", e.target.value)}
                  placeholder="Jane Doe"
                  data-testid="profile-fullname-input"
                />
              </label>

              <label className="field">
                Email Address
                <input
                  className="control"
                  type="email"
                  value={form.email}
                  onChange={(e) => updateField("email", e.target.value)}
                  placeholder="jane@example.com"
                  aria-invalid={Boolean(validationErrors.email)}
                  data-testid="profile-email-input"
                />
                {validationErrors.email && (
                  <span className="field-error" role="alert">
                    {validationErrors.email}
                  </span>
                )}
              </label>

              <label className="field">
                Phone Number
                <input
                  className="control"
                  value={form.phone}
                  onChange={(e) => updateField("phone", e.target.value)}
                  placeholder="+1 555-0100"
                />
              </label>

              <label className="field">
                Work Authorization
                <input
                  className="control"
                  value={form.workAuthorization}
                  onChange={(e) => updateField("workAuthorization", e.target.value)}
                  placeholder="e.g. US Citizen, EU Blue Card, Sponsorship needed"
                />
              </label>

              <label className="field">
                LinkedIn URL
                <input
                  className="control"
                  type="url"
                  value={form.linkedInUrl}
                  onChange={(e) => updateField("linkedInUrl", e.target.value)}
                  placeholder="https://linkedin.com/in/janedoe"
                  aria-invalid={Boolean(validationErrors.linkedInUrl)}
                  data-testid="profile-linkedin-input"
                />
                {validationErrors.linkedInUrl && (
                  <span className="field-error" role="alert">
                    {validationErrors.linkedInUrl}
                  </span>
                )}
              </label>

              <label className="field">
                GitHub URL
                <input
                  className="control"
                  type="url"
                  value={form.gitHubUrl}
                  onChange={(e) => updateField("gitHubUrl", e.target.value)}
                  placeholder="https://github.com/janedoe"
                  aria-invalid={Boolean(validationErrors.gitHubUrl)}
                />
                {validationErrors.gitHubUrl && (
                  <span className="field-error" role="alert">
                    {validationErrors.gitHubUrl}
                  </span>
                )}
              </label>

              <label className="field">
                Portfolio / Website URL
                <input
                  className="control"
                  type="url"
                  value={form.portfolioUrl}
                  onChange={(e) => updateField("portfolioUrl", e.target.value)}
                  placeholder="https://janedoe.dev"
                  aria-invalid={Boolean(validationErrors.portfolioUrl)}
                />
                {validationErrors.portfolioUrl && (
                  <span className="field-error" role="alert">
                    {validationErrors.portfolioUrl}
                  </span>
                )}
              </label>
            </div>
          )}

          {activeSection === "preferences" && (
            <div className="view-stack" data-testid="profile-section-preferences">
              <div className="form-grid">
                <label className="field">
                  Professional Headline
                  <input
                    className="control"
                    value={form.headline}
                    onChange={(e) => updateField("headline", e.target.value)}
                    placeholder="Senior Backend Engineer (.NET & Distributed Systems)"
                    data-testid="profile-headline-input"
                  />
                </label>

                <label className="field">
                  Years of Experience
                  <input
                    className="control"
                    type="number"
                    min="0"
                    max="80"
                    step="0.5"
                    value={form.yearsExperience}
                    onChange={(e) => updateField("yearsExperience", e.target.value)}
                    aria-invalid={Boolean(validationErrors.yearsExperience)}
                    data-testid="profile-years-input"
                  />
                  {validationErrors.yearsExperience && (
                    <span className="field-error" role="alert">
                      {validationErrors.yearsExperience}
                    </span>
                  )}
                </label>
              </div>

              <label className="field">
                Professional Summary
                <textarea
                  className="control"
                  rows={4}
                  value={form.summary}
                  onChange={(e) => updateField("summary", e.target.value)}
                  placeholder="Concise summary of verified experience and domain focus…"
                  data-testid="profile-summary-input"
                />
              </label>

              <div className="ai-subpanel">
                <div className="panel-header-row">
                  <div>
                    <h3>AI Summary Suggestion Helper</h3>
                    <p className="hint">
                      Drafts a grounded headline and summary from your verified profile and queues a reviewable suggestion.
                    </p>
                  </div>
                </div>
                <div className="toolbar">
                  <label className="field">
                    Target Role Focus (optional)
                    <input
                      className="control"
                      value={summaryTargetRole}
                      onChange={(e) => setSummaryTargetRole(e.target.value)}
                      placeholder="e.g. Staff Platform Engineer"
                      data-testid="summary-target-role-input"
                    />
                  </label>
                  <label className="field">
                    Tone
                    <select
                      className="control"
                      value={summaryTone}
                      onChange={(e) => setSummaryTone(e.target.value)}
                    >
                      <option value="Professional & concise">Professional & concise</option>
                      <option value="Technical & metric-focused">Technical & metric-focused</option>
                      <option value="Executive">Executive</option>
                    </select>
                  </label>
                  <button
                    type="button"
                    className="btn secondary"
                    onClick={handleGenerateSummary}
                    disabled={generatingSummary}
                    data-testid="generate-summary-btn"
                  >
                    {generatingSummary ? "Generating…" : "AI Generate Summary Suggestion"}
                  </button>
                </div>

                {generatedSummary && (
                  <div className="suggestion-preview" data-testid="generated-summary-box">
                    <p>
                      <strong>Suggested Headline:</strong>{" "}
                      {generatedSummary.headlineSuggestion || "—"}
                    </p>
                    <p>
                      <strong>Concise Summary:</strong>{" "}
                      {generatedSummary.conciseSummary || "—"}
                    </p>
                    {generatedSummary.executivePitch && (
                      <p>
                        <strong>Executive Pitch:</strong>{" "}
                        {generatedSummary.executivePitch}
                      </p>
                    )}
                    {generatedSummary.groundedFactsUsed?.length > 0 && (
                      <p className="small-text subtle">
                        Grounded facts used: {generatedSummary.groundedFactsUsed.join(" · ")}
                      </p>
                    )}
                    {generatedSummary.missingProfileDetails?.length > 0 && (
                      <p className="small-text warning-text">
                        Missing details: {generatedSummary.missingProfileDetails.join(" · ")}
                      </p>
                    )}
                  </div>
                )}
              </div>

              <div className="form-grid">
                <div>
                  <label className="field">
                    Preferred Locations
                    <div className="inline-add">
                      <input
                        className="control"
                        value={locationInput}
                        onChange={(e) => setLocationInput(e.target.value)}
                        onKeyDown={(e) => {
                          if (e.key === "Enter") {
                            e.preventDefault();
                            addTag("locations", locationInput, setLocationInput);
                          }
                        }}
                        placeholder="Add city or country (e.g. Remote, Austin)"
                      />
                      <button
                        type="button"
                        className="btn secondary"
                        onClick={() => addTag("locations", locationInput, setLocationInput)}
                      >
                        Add
                      </button>
                    </div>
                  </label>
                  <div className="chip-group">
                    {form.locations.map((loc) => (
                      <span key={loc} className="chip">
                        {loc}
                        <button
                          type="button"
                          className="chip-remove"
                          onClick={() => removeTag("locations", loc)}
                          aria-label={`Remove location ${loc}`}
                        >
                          ×
                        </button>
                      </span>
                    ))}
                  </div>
                </div>

                <div>
                  <label className="field">
                    Preferred Job Titles
                    <div className="inline-add">
                      <input
                        className="control"
                        value={titleInput}
                        onChange={(e) => setTitleInput(e.target.value)}
                        onKeyDown={(e) => {
                          if (e.key === "Enter") {
                            e.preventDefault();
                            addTag("preferredJobTitles", titleInput, setTitleInput);
                          }
                        }}
                        placeholder="e.g. Backend Engineer"
                      />
                      <button
                        type="button"
                        className="btn secondary"
                        onClick={() =>
                          addTag("preferredJobTitles", titleInput, setTitleInput)
                        }
                      >
                        Add
                      </button>
                    </div>
                  </label>
                  <div className="chip-group">
                    {form.preferredJobTitles.map((title) => (
                      <span key={title} className="chip">
                        {title}
                        <button
                          type="button"
                          className="chip-remove"
                          onClick={() => removeTag("preferredJobTitles", title)}
                          aria-label={`Remove job title ${title}`}
                        >
                          ×
                        </button>
                      </span>
                    ))}
                  </div>
                </div>
              </div>

              <div className="form-grid">
                <div>
                  <span className="field-label-text">Preferred Work Modes</span>
                  <div className="checkbox-row">
                    {WORK_MODES.map((mode) => (
                      <label key={mode} className="checkbox-pill">
                        <input
                          type="checkbox"
                          checked={form.preferredWorkModes.includes(mode)}
                          onChange={() => toggleMultiOption("preferredWorkModes", mode)}
                        />
                        {mode}
                      </label>
                    ))}
                  </div>
                </div>

                <div>
                  <span className="field-label-text">Employment Types</span>
                  <div className="checkbox-row">
                    {EMPLOYMENT_TYPES.map((type) => (
                      <label key={type} className="checkbox-pill">
                        <input
                          type="checkbox"
                          checked={form.employmentTypes.includes(type)}
                          onChange={() => toggleMultiOption("employmentTypes", type)}
                        />
                        {type}
                      </label>
                    ))}
                  </div>
                </div>
              </div>

              <div className="form-grid-3">
                <label className="field">
                  Notice Period
                  <input
                    className="control"
                    value={form.noticePeriod}
                    onChange={(e) => updateField("noticePeriod", e.target.value)}
                    placeholder="e.g. 30 days"
                  />
                </label>
                <label className="field">
                  Current Compensation
                  <input
                    className="control"
                    value={form.currentCompensation}
                    onChange={(e) => updateField("currentCompensation", e.target.value)}
                    placeholder="Optional"
                  />
                </label>
                <label className="field">
                  Expected Salary
                  <input
                    className="control"
                    value={form.expectedSalary}
                    onChange={(e) => updateField("expectedSalary", e.target.value)}
                    placeholder="e.g. $160,000"
                  />
                </label>
              </div>

              <label className="inline-check">
                <input
                  type="checkbox"
                  checked={form.remotePreferred}
                  onChange={(e) => updateField("remotePreferred", e.target.checked)}
                />
                Prioritize remote opportunities in job matching
              </label>
            </div>
          )}

          {activeSection === "skills" && (
            <div className="view-stack" data-testid="profile-section-skills">
              <div>
                <h3>Core Skills Tag Editor</h3>
                <p className="hint">
                  Add verified skills present in your experience. Press Enter or click Add Skill.
                </p>
                <div className="inline-add">
                  <input
                    className="control"
                    aria-label="Add skill"
                    value={skillInput}
                    onChange={(e) => setSkillInput(e.target.value)}
                    onKeyDown={(e) => {
                      if (e.key === "Enter") {
                        e.preventDefault();
                        addTag("skills", skillInput, setSkillInput);
                      }
                    }}
                    placeholder="e.g. C#, PostgreSQL, Kubernetes"
                    data-testid="add-skill-input"
                  />
                  <button
                    type="button"
                    className="btn secondary"
                    onClick={() => addTag("skills", skillInput, setSkillInput)}
                    data-testid="add-skill-btn"
                  >
                    Add Skill
                  </button>
                </div>
                <div className="chip-group" data-testid="skills-chip-list">
                  {form.skills.length === 0 ? (
                    <span className="subtle small-text">No skills added yet.</span>
                  ) : (
                    form.skills.map((skill) => (
                      <span key={skill} className="chip">
                        {skill}
                        <button
                          type="button"
                          className="chip-remove"
                          onClick={() => removeTag("skills", skill)}
                          aria-label={`Remove skill ${skill}`}
                        >
                          ×
                        </button>
                      </span>
                    ))
                  )}
                </div>
              </div>

              <div className="section-divider" />

              <div>
                <div className="panel-header-row">
                  <div>
                    <h3>Skill Proficiency Details</h3>
                    <p className="hint">
                      Optional structured proficiency and years per skill.
                    </p>
                  </div>
                  <button
                    type="button"
                    className="btn secondary"
                    onClick={() =>
                      setSkillDetails((prev) => [
                        ...prev,
                        { name: "", proficiency: "Advanced", years: "" }
                      ])
                    }
                    data-testid="add-skill-detail-btn"
                  >
                    + Add Proficiency Entry
                  </button>
                </div>
                {skillDetails.length === 0 ? (
                  <EmptyState
                    title="No proficiency rows added"
                    description="Click '+ Add Proficiency Entry' to specify depth and years for key skills."
                  />
                ) : (
                  <div className="entry-list">
                    {skillDetails.map((row, idx) => (
                      <div key={idx} className="entry-card">
                        <div className="form-grid-3">
                          <label className="field">
                            Skill Name
                            <input
                              className="control"
                              value={row.name}
                              onChange={(e) =>
                                setSkillDetails((prev) =>
                                  prev.map((x, i) =>
                                    i === idx ? { ...x, name: e.target.value } : x
                                  )
                                )
                              }
                              placeholder="e.g. TypeScript"
                            />
                          </label>
                          <label className="field">
                            Proficiency
                            <select
                              className="control"
                              value={row.proficiency}
                              onChange={(e) =>
                                setSkillDetails((prev) =>
                                  prev.map((x, i) =>
                                    i === idx
                                      ? { ...x, proficiency: e.target.value }
                                      : x
                                  )
                                )
                              }
                            >
                              {PROFICIENCY_LEVELS.map((lvl) => (
                                <option key={lvl} value={lvl}>
                                  {lvl}
                                </option>
                              ))}
                            </select>
                          </label>
                          <label className="field">
                            Years Used
                            <input
                              className="control"
                              type="number"
                              min="0"
                              max="50"
                              step="0.5"
                              value={row.years}
                              onChange={(e) =>
                                setSkillDetails((prev) =>
                                  prev.map((x, i) =>
                                    i === idx ? { ...x, years: e.target.value } : x
                                  )
                                )
                              }
                              placeholder="e.g. 4"
                            />
                          </label>
                        </div>
                        <button
                          type="button"
                          className="btn ghost danger-text small"
                          onClick={() =>
                            setSkillDetails((prev) => prev.filter((_, i) => i !== idx))
                          }
                        >
                          Remove Entry
                        </button>
                      </div>
                    ))}
                  </div>
                )}
              </div>
            </div>
          )}

          {activeSection === "experience" && (
            <div className="view-stack" data-testid="profile-section-experience">
              <div className="panel-header-row">
                <div>
                  <h3>Employment History</h3>
                  <p className="hint">
                    Structured roles and accomplishments used for tailored resumes and interview STAR hints.
                  </p>
                </div>
                <button
                  type="button"
                  className="btn secondary"
                  onClick={() =>
                    setEmployment((prev) => [
                      ...prev,
                      {
                        company: "",
                        title: "",
                        location: "",
                        startDate: "",
                        endDate: "",
                        responsibilities: [],
                        achievements: []
                      }
                    ])
                  }
                  data-testid="add-employment-btn"
                >
                  + Add Role
                </button>
              </div>

              {employment.length === 0 ? (
                <EmptyState
                  title="No employment entries yet"
                  description="Upload a resume or click '+ Add Role' to add your work history."
                />
              ) : (
                <div className="entry-list">
                  {employment.map((job, idx) => (
                    <div key={idx} className="entry-card" data-testid={`employment-card-${idx}`}>
                      <div className="panel-header-row">
                        <strong>
                          {job.title || job.company
                            ? `${job.title || "Role"} @ ${job.company || "Company"}`
                            : `Role #${idx + 1}`}
                        </strong>
                        <button
                          type="button"
                          className="btn ghost danger-text small"
                          onClick={() =>
                            setEmployment((prev) => prev.filter((_, i) => i !== idx))
                          }
                        >
                          Remove Role
                        </button>
                      </div>

                      <div className="form-grid">
                        <label className="field">
                          Job Title
                          <input
                            className="control"
                            value={job.title}
                            onChange={(e) =>
                              setEmployment((prev) =>
                                prev.map((x, i) =>
                                  i === idx ? { ...x, title: e.target.value } : x
                                )
                              )
                            }
                            placeholder="Senior Software Engineer"
                          />
                        </label>
                        <label className="field">
                          Company
                          <input
                            className="control"
                            value={job.company}
                            onChange={(e) =>
                              setEmployment((prev) =>
                                prev.map((x, i) =>
                                  i === idx ? { ...x, company: e.target.value } : x
                                )
                              )
                            }
                            placeholder="Acme Corp"
                          />
                        </label>
                        <label className="field">
                          Location
                          <input
                            className="control"
                            value={job.location}
                            onChange={(e) =>
                              setEmployment((prev) =>
                                prev.map((x, i) =>
                                  i === idx ? { ...x, location: e.target.value } : x
                                )
                              )
                            }
                            placeholder="Remote / New York"
                          />
                        </label>
                        <div className="form-grid">
                          <label className="field">
                            Start Date
                            <input
                              className="control"
                              value={job.startDate}
                              onChange={(e) =>
                                setEmployment((prev) =>
                                  prev.map((x, i) =>
                                    i === idx ? { ...x, startDate: e.target.value } : x
                                  )
                                )
                              }
                              placeholder="Jan 2022"
                            />
                          </label>
                          <label className="field">
                            End Date
                            <input
                              className="control"
                              value={job.endDate}
                              onChange={(e) =>
                                setEmployment((prev) =>
                                  prev.map((x, i) =>
                                    i === idx ? { ...x, endDate: e.target.value } : x
                                  )
                                )
                              }
                              placeholder="Present"
                            />
                          </label>
                        </div>
                      </div>

                      <label className="field">
                        Responsibilities (one bullet per line)
                        <textarea
                          className="control"
                          rows={3}
                          value={(job.responsibilities || []).join("\n")}
                          onChange={(e) =>
                            setEmployment((prev) =>
                              prev.map((x, i) =>
                                i === idx
                                  ? {
                                      ...x,
                                      responsibilities: e.target.value
                                        .split("\n")
                                        .map((l) => l.trimStart())
                                        .filter((l, li, arr) => l.length > 0 || li === arr.length - 1)
                                    }
                                  : x
                              )
                            )
                          }
                          placeholder="Built event-driven APIs using .NET and PostgreSQL"
                        />
                      </label>

                      <label className="field">
                        Key Achievements (one bullet per line)
                        <textarea
                          className="control"
                          rows={2}
                          value={(job.achievements || []).join("\n")}
                          onChange={(e) =>
                            setEmployment((prev) =>
                              prev.map((x, i) =>
                                i === idx
                                  ? {
                                      ...x,
                                      achievements: e.target.value
                                        .split("\n")
                                        .map((l) => l.trimStart())
                                        .filter((l, li, arr) => l.length > 0 || li === arr.length - 1)
                                    }
                                  : x
                              )
                            )
                          }
                          placeholder="Reduced p95 latency by 35% via query indexing"
                        />
                      </label>
                    </div>
                  ))}
                </div>
              )}
            </div>
          )}

          {activeSection === "education" && (
            <div className="view-stack" data-testid="profile-section-education">
              <div className="panel-header-row">
                <div>
                  <h3>Education History</h3>
                  <p className="hint">Add degrees, bootcamps, or academic credentials.</p>
                </div>
                <button
                  type="button"
                  className="btn secondary"
                  onClick={() =>
                    setEducation((prev) => [
                      ...prev,
                      {
                        institution: "",
                        degree: "",
                        fieldOfStudy: "",
                        startYear: "",
                        endYear: ""
                      }
                    ])
                  }
                  data-testid="add-education-btn"
                >
                  + Add Education
                </button>
              </div>

              {education.length === 0 ? (
                <EmptyState
                  title="No education entries yet"
                  description="Click '+ Add Education' to add your academic background."
                />
              ) : (
                <div className="entry-list">
                  {education.map((edu, idx) => (
                    <div key={idx} className="entry-card">
                      <div className="panel-header-row">
                        <strong>{edu.degree || edu.institution || `Education #${idx + 1}`}</strong>
                        <button
                          type="button"
                          className="btn ghost danger-text small"
                          onClick={() =>
                            setEducation((prev) => prev.filter((_, i) => i !== idx))
                          }
                        >
                          Remove
                        </button>
                      </div>
                      <div className="form-grid">
                        <label className="field">
                          Institution
                          <input
                            className="control"
                            value={edu.institution}
                            onChange={(e) =>
                              setEducation((prev) =>
                                prev.map((x, i) =>
                                  i === idx ? { ...x, institution: e.target.value } : x
                                )
                              )
                            }
                            placeholder="State University"
                          />
                        </label>
                        <label className="field">
                          Degree
                          <input
                            className="control"
                            value={edu.degree}
                            onChange={(e) =>
                              setEducation((prev) =>
                                prev.map((x, i) =>
                                  i === idx ? { ...x, degree: e.target.value } : x
                                )
                              )
                            }
                            placeholder="B.S."
                          />
                        </label>
                        <label className="field">
                          Field of Study
                          <input
                            className="control"
                            value={edu.fieldOfStudy}
                            onChange={(e) =>
                              setEducation((prev) =>
                                prev.map((x, i) =>
                                  i === idx ? { ...x, fieldOfStudy: e.target.value } : x
                                )
                              )
                            }
                            placeholder="Computer Science"
                          />
                        </label>
                        <div className="form-grid">
                          <label className="field">
                            Start Year
                            <input
                              className="control"
                              value={edu.startYear}
                              onChange={(e) =>
                                setEducation((prev) =>
                                  prev.map((x, i) =>
                                    i === idx ? { ...x, startYear: e.target.value } : x
                                  )
                                )
                              }
                              placeholder="2016"
                            />
                          </label>
                          <label className="field">
                            End Year
                            <input
                              className="control"
                              value={edu.endYear}
                              onChange={(e) =>
                                setEducation((prev) =>
                                  prev.map((x, i) =>
                                    i === idx ? { ...x, endYear: e.target.value } : x
                                  )
                                )
                              }
                              placeholder="2020"
                            />
                          </label>
                        </div>
                      </div>
                    </div>
                  ))}
                </div>
              )}
            </div>
          )}

          {activeSection === "portfolio" && (
            <div className="view-stack" data-testid="profile-section-portfolio">
              <div>
                <div className="panel-header-row">
                  <div>
                    <h3>Projects</h3>
                    <p className="hint">Highlight technical or domain projects.</p>
                  </div>
                  <button
                    type="button"
                    className="btn secondary"
                    onClick={() =>
                      setProjects((prev) => [
                        ...prev,
                        { name: "", description: "", technologies: [], url: "" }
                      ])
                    }
                    data-testid="add-project-btn"
                  >
                    + Add Project
                  </button>
                </div>

                {projects.length === 0 ? (
                  <EmptyState
                    title="No projects added"
                    description="Add notable side projects or open-source work."
                  />
                ) : (
                  <div className="entry-list">
                    {projects.map((proj, idx) => (
                      <div key={idx} className="entry-card">
                        <div className="panel-header-row">
                          <strong>{proj.name || `Project #${idx + 1}`}</strong>
                          <button
                            type="button"
                            className="btn ghost danger-text small"
                            onClick={() =>
                              setProjects((prev) => prev.filter((_, i) => i !== idx))
                            }
                          >
                            Remove
                          </button>
                        </div>
                        <div className="form-grid">
                          <label className="field">
                            Project Name
                            <input
                              className="control"
                              value={proj.name}
                              onChange={(e) =>
                                setProjects((prev) =>
                                  prev.map((x, i) =>
                                    i === idx ? { ...x, name: e.target.value } : x
                                  )
                                )
                              }
                            />
                          </label>
                          <label className="field">
                            Technologies (comma-separated)
                            <input
                              className="control"
                              value={(proj.technologies || []).join(", ")}
                              onChange={(e) =>
                                setProjects((prev) =>
                                  prev.map((x, i) =>
                                    i === idx
                                      ? {
                                          ...x,
                                          technologies: e.target.value
                                            .split(",")
                                            .map((t) => t.trim())
                                            .filter(Boolean)
                                        }
                                      : x
                                  )
                                )
                              }
                              placeholder="React, Go, Redis"
                            />
                          </label>
                        </div>
                        <label className="field">
                          Description
                          <textarea
                            className="control"
                            rows={2}
                            value={proj.description}
                            onChange={(e) =>
                              setProjects((prev) =>
                                prev.map((x, i) =>
                                  i === idx ? { ...x, description: e.target.value } : x
                                )
                              )
                            }
                          />
                        </label>
                      </div>
                    ))}
                  </div>
                )}
              </div>

              <div className="section-divider" />

              <div className="form-grid">
                <div>
                  <h3>Achievements & Awards</h3>
                  <div className="inline-add">
                    <input
                      className="control"
                      aria-label="Add achievement"
                      value={achievementInput}
                      onChange={(e) => setAchievementInput(e.target.value)}
                      placeholder="e.g. AWS Architecture Hackathon Winner"
                      onKeyDown={(e) => {
                        if (e.key === "Enter") {
                          e.preventDefault();
                          if (achievementInput.trim()) {
                            setAchievements((prev) => [...prev, achievementInput.trim()]);
                            setAchievementInput("");
                          }
                        }
                      }}
                    />
                    <button
                      type="button"
                      className="btn secondary"
                      onClick={() => {
                        if (!achievementInput.trim()) return;
                        setAchievements((prev) => [...prev, achievementInput.trim()]);
                        setAchievementInput("");
                      }}
                    >
                      Add
                    </button>
                  </div>
                  <ul className="compact-list">
                    {achievements.map((item, idx) => (
                      <li key={idx} className="compact-item">
                        <span>{item}</span>
                        <button
                          type="button"
                          className="btn ghost danger-text small"
                          onClick={() =>
                            setAchievements((prev) => prev.filter((_, i) => i !== idx))
                          }
                        >
                          Remove
                        </button>
                      </li>
                    ))}
                  </ul>
                </div>

                <div>
                  <h3>Certifications & Licenses</h3>
                  <div className="inline-add">
                    <input
                      className="control"
                      aria-label="Add certification"
                      value={certInput}
                      onChange={(e) => setCertInput(e.target.value)}
                      placeholder="e.g. AWS Certified Solutions Architect"
                      onKeyDown={(e) => {
                        if (e.key === "Enter") {
                          e.preventDefault();
                          if (certInput.trim()) {
                            setCertifications((prev) => [...prev, certInput.trim()]);
                            setCertInput("");
                          }
                        }
                      }}
                    />
                    <button
                      type="button"
                      className="btn secondary"
                      onClick={() => {
                        if (!certInput.trim()) return;
                        setCertifications((prev) => [...prev, certInput.trim()]);
                        setCertInput("");
                      }}
                    >
                      Add
                    </button>
                  </div>
                  <ul className="compact-list">
                    {certifications.map((item, idx) => (
                      <li key={idx} className="compact-item">
                        <span>{item}</span>
                        <button
                          type="button"
                          className="btn ghost danger-text small"
                          onClick={() =>
                            setCertifications((prev) => prev.filter((_, i) => i !== idx))
                          }
                        >
                          Remove
                        </button>
                      </li>
                    ))}
                  </ul>
                </div>
              </div>
            </div>
          )}

          {activeSection === "suggestions" && (
            <div className="view-stack" data-testid="profile-section-suggestions">
              <div className="panel-header-row">
                <div>
                  <h3>Pending Suggestions Queue</h3>
                  <p className="hint">
                    Resume uploads and AI generators queue proposed profile updates here. Nothing changes until you approve.
                  </p>
                </div>
                <div className="actions">
                  <select
                    className="control compact-select"
                    aria-label="Filter suggestions"
                    value={suggestionsFilter}
                    onChange={(e) => setSuggestionsFilter(e.target.value)}
                  >
                    <option value="Pending">Pending ({pendingCount})</option>
                    <option value="All">All ({suggestions.length})</option>
                  </select>
                  <button
                    type="button"
                    className="btn secondary"
                    onClick={loadSuggestions}
                    disabled={loadingSuggestions}
                  >
                    Refresh
                  </button>
                </div>
              </div>

              <ErrorBanner message={suggestionError} onRetry={loadSuggestions} />

              {loadingSuggestions ? (
                <LoadingState message="Loading suggestions queue…" />
              ) : visibleSuggestions.length === 0 ? (
                <EmptyState
                  title="No matching profile suggestions"
                  description="Upload a resume with 'Apply to profile' unchecked or generate an AI summary suggestion to review changes here."
                />
              ) : (
                <div className="entry-list">
                  {visibleSuggestions.map((s) => (
                    <article
                      key={s.id}
                      className="entry-card"
                      data-testid={`suggestion-card-${s.id}`}
                    >
                      <div className="panel-header-row">
                        <div className="item-title-row">
                          <strong>Field: {s.fieldName}</strong>
                          <span
                            className={`badge ${
                              s.status === "Approved"
                                ? "badge-success"
                                : s.status === "Rejected"
                                ? "badge-danger"
                                : "badge-warning"
                            }`}
                          >
                            {s.status}
                          </span>
                        </div>
                        <span className="subtle small-text">
                          {formatDateTime(s.createdAtUtc)}
                        </span>
                      </div>

                      {s.rationale && <p className="small-text">{s.rationale}</p>}
                      {s.confidenceNote && (
                        <p className="subtle small-text">{s.confidenceNote}</p>
                      )}

                      <div className="suggestion-value-box">
                        <span className="field-label-text">Proposed Value</span>
                        <pre className="inline-pre">
                          {formatSuggestionValue(s.suggestedValueJson)}
                        </pre>
                      </div>

                      {s.status === "Pending" && (
                        <>
                          <label className="field">
                            Optional Override Value before Approving
                            <input
                              className="control"
                              value={overrideMap[s.id] ?? ""}
                              onChange={(e) =>
                                setOverrideMap((prev) => ({
                                  ...prev,
                                  [s.id]: e.target.value
                                }))
                              }
                              placeholder="Leave blank to accept suggested value as shown"
                            />
                          </label>
                          <div className="actions">
                            <button
                              type="button"
                              className="btn"
                              disabled={reviewingId === s.id}
                              onClick={() => handleReviewSuggestion(s, true)}
                              data-testid={`approve-suggestion-${s.id}`}
                            >
                              {reviewingId === s.id ? "Applying…" : "Approve & Apply"}
                            </button>
                            <button
                              type="button"
                              className="btn secondary"
                              disabled={reviewingId === s.id}
                              onClick={() => handleReviewSuggestion(s, false)}
                              data-testid={`reject-suggestion-${s.id}`}
                            >
                              Reject
                            </button>
                          </div>
                        </>
                      )}
                    </article>
                  ))}
                </div>
              )}
            </div>
          )}
        </form>
      </div>
    </div>
  );
}
