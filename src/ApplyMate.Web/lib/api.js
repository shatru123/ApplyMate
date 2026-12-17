"use client";

export const API_BASE =
  (typeof process !== "undefined" && process.env.NEXT_PUBLIC_API_URL) ||
  "http://localhost:5080";

export const API_KEY_STORAGE_KEY = "applymate_api_key";

export const APPLICATION_STAGES = [
  "Discovered",
  "Interested",
  "Saved",
  "Preparing",
  "ReadyForReview",
  "Applied",
  "Assessment",
  "RecruiterScreening",
  "Interview",
  "Offer",
  "Rejected",
  "Withdrawn"
];

export const STAGE_LABELS = {
  Discovered: "Discovered",
  Interested: "Interested",
  Saved: "Saved",
  Preparing: "Preparing",
  ReadyForReview: "Ready for Review",
  Applied: "Applied",
  Assessment: "Assessment",
  RecruiterScreening: "Recruiter Screening",
  Interview: "Interview",
  Offer: "Offer",
  Rejected: "Rejected",
  Withdrawn: "Withdrawn"
};

export const JOB_PROVIDERS = [
  { value: "greenhouse", label: "Greenhouse", requiresSlug: true, placeholder: "e.g. stripe" },
  { value: "lever", label: "Lever", requiresSlug: true, placeholder: "e.g. netflix" },
  { value: "ashby", label: "Ashby", requiresSlug: true, placeholder: "e.g. linear" },
  { value: "smartrecruiters", label: "SmartRecruiters", requiresSlug: true, placeholder: "e.g. visa" },
  { value: "remotive", label: "Remotive (Global Remote)", requiresSlug: false, placeholder: "Optional slug (defaults to global)" },
  { value: "adzuna", label: "Adzuna (India-wide)", requiresSlug: false, placeholder: "Not required — India-wide feed" },
  { value: "jooble", label: "Jooble (India-wide)", requiresSlug: false, placeholder: "Not required — India-wide feed" }
];

export const INTERVIEW_CATEGORIES = [
  "Technical",
  "Behavioral",
  "SystemDesign",
  "Coding",
  "ResumeDeepDive",
  "VacancySpecific"
];

export function getStoredApiKey() {
  if (typeof window === "undefined") return "";
  try {
    return window.localStorage.getItem(API_KEY_STORAGE_KEY) || "";
  } catch {
    return "";
  }
}

export function setStoredApiKey(key) {
  if (typeof window === "undefined") return;
  try {
    const trimmed = (key || "").trim();
    if (trimmed) {
      window.localStorage.setItem(API_KEY_STORAGE_KEY, trimmed);
    } else {
      window.localStorage.removeItem(API_KEY_STORAGE_KEY);
    }
  } catch {
    // Ignore storage quota or restricted context errors
  }
}

function buildAuthHeaders(extraHeaders = {}) {
  const headers = { "X-ApplyMate-Request": "1", ...extraHeaders };
  const apiKey = getStoredApiKey();
  if (apiKey) {
    headers["X-ApplyMate-Key"] = apiKey;
  }
  return headers;
}

export function buildQueryString(params = {}) {
  const search = new URLSearchParams();
  Object.entries(params).forEach(([key, value]) => {
    if (value === undefined || value === null || value === "") return;
    search.set(key, String(value));
  });
  const qs = search.toString();
  return qs ? `?${qs}` : "";
}

async function parseErrorResponse(response) {
  let body = null;
  const contentType = response.headers.get("content-type") || "";
  if (contentType.includes("json")) {
    body = await response.json().catch(() => null);
  } else {
    const text = await response.text().catch(() => "");
    if (text) {
      try {
        body = JSON.parse(text);
      } catch {
        body = { error: text };
      }
    }
  }

  let message =
    body?.error ||
    body?.title ||
    body?.message ||
    `Request failed with status ${response.status}`;

  if (body?.validationErrors && typeof body.validationErrors === "object") {
    const details = Object.values(body.validationErrors).flat().filter(Boolean);
    if (details.length > 0 && !message.includes(details[0])) {
      message = `${message} (${details.join("; ")})`;
    }
  }

  const err = new Error(message);
  err.status = response.status;
  err.code = body?.code || null;
  err.correlationId = body?.correlationId || null;
  err.validationErrors = body?.validationErrors || null;
  return err;
}

export async function apiFetch(path, options = {}) {
  const isFormData =
    typeof FormData !== "undefined" && options.body instanceof FormData;
  const defaultHeaders =
    options.body && !isFormData ? { "Content-Type": "application/json" } : {};

  const headers = buildAuthHeaders({
    ...defaultHeaders,
    ...(options.headers || {})
  });

  const response = await fetch(`${API_BASE}${path}`, {
    ...options,
    credentials: "include",
    headers
  });

  if (!response.ok) {
    throw await parseErrorResponse(response);
  }

  if (response.status === 204) {
    return null;
  }

  const text = await response.text().catch(() => "");
  if (!text) return null;
  try {
    return JSON.parse(text);
  } catch {
    return text;
  }
}

export async function apiFetchWithHeaders(path, options = {}) {
  const headers = buildAuthHeaders(options.headers || {});
  const response = await fetch(`${API_BASE}${path}`, {
    ...options,
    credentials: "include",
    headers
  });

  if (!response.ok) {
    throw await parseErrorResponse(response);
  }

  const data = response.status === 204 ? null : await response.json().catch(() => null);
  return { data, headers: response.headers };
}

function extractFilenameFromDisposition(disposition, fallback) {
  if (!disposition) return fallback;
  const utf8Match = disposition.match(/filename\*=UTF-8''([^;]+)/i);
  if (utf8Match?.[1]) {
    try {
      return decodeURIComponent(utf8Match[1].replace(/["']/g, "").trim());
    } catch {
      return utf8Match[1].replace(/["']/g, "").trim();
    }
  }
  const plainMatch = disposition.match(/filename="?([^";]+)"?/i);
  return plainMatch?.[1]?.trim() || fallback;
}

export async function downloadFile(path, fallbackFilename = "download") {
  const headers = buildAuthHeaders();
  const response = await fetch(`${API_BASE}${path}`, {
    method: "GET",
    credentials: "include",
    headers
  });

  if (!response.ok) {
    throw await parseErrorResponse(response);
  }

  const blob = await response.blob();
  const disposition = response.headers.get("content-disposition");
  const filename = extractFilenameFromDisposition(disposition, fallbackFilename);

  if (typeof window !== "undefined" && typeof document !== "undefined") {
    const objectUrl = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = objectUrl;
    link.download = filename;
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(objectUrl), 1000);
  }

  return filename;
}

// Health & System
export const getHealth = () => apiFetch("/health");
export const getSecurityInfo = () => apiFetch("/api/v1/system/security");

// Candidate account & session
export const registerAccount = (payload) => apiFetch("/api/v1/auth/register", { method: "POST", body: JSON.stringify(payload) });
export const loginAccount = (payload) => apiFetch("/api/v1/auth/login", { method: "POST", body: JSON.stringify(payload) });
export const logoutAccount = () => apiFetch("/api/v1/auth/logout", { method: "POST" });
export const getCurrentAccount = () => apiFetch("/api/v1/auth/me");
export const getAuthStatus = () => apiFetch("/api/v1/auth/status");
export const createExtensionApiKey = () => apiFetch("/api/v1/auth/extension-key", { method: "POST" });
export const beginMfaEnrollment = (payload) => apiFetch("/api/v1/auth/mfa/enroll", {
  method: "POST",
  body: JSON.stringify(payload)
});
export const enableMfa = (code) => apiFetch("/api/v1/auth/mfa/enable", {
  method: "POST",
  body: JSON.stringify({ code })
});
export const disableMfa = (payload) => apiFetch("/api/v1/auth/mfa/disable", {
  method: "POST",
  body: JSON.stringify(payload)
});
export const rotateMfaRecoveryCodes = (payload) => apiFetch("/api/v1/auth/mfa/recovery-codes/rotate", {
  method: "POST",
  body: JSON.stringify(payload)
});
export const verifyEmail = (token) => apiFetch("/api/v1/auth/email/verify", {
  method: "POST",
  body: JSON.stringify({ token })
});
export const resendEmailVerification = (email) => apiFetch("/api/v1/auth/email/verification/resend", {
  method: "POST",
  body: JSON.stringify({ email })
});
export const requestPasswordReset = (email) => apiFetch("/api/v1/auth/password/forgot", {
  method: "POST",
  body: JSON.stringify({ email })
});
export const resetPassword = (token, newPassword) => apiFetch("/api/v1/auth/password/reset", {
  method: "POST",
  body: JSON.stringify({ token, newPassword })
});
export const changePassword = (payload) => apiFetch("/api/v1/auth/password/change", {
  method: "POST",
  body: JSON.stringify(payload)
});
export const deleteAccount = (payload) => apiFetch("/api/v1/auth/delete", {
  method: "POST",
  body: JSON.stringify(payload)
});

// Profile & Suggestions
export const getProfile = () => apiFetch("/api/v1/candidate/profile");
export const updateProfile = (payload) =>
  apiFetch("/api/v1/candidate/profile", {
    method: "PUT",
    body: JSON.stringify(payload)
  });
export const getSuggestions = () => apiFetch("/api/v1/candidate/suggestions");
export const reviewSuggestion = (id, payload) =>
  apiFetch(`/api/v1/candidate/suggestions/${id}/review`, {
    method: "POST",
    body: JSON.stringify(payload)
  });
export const generateProfileSummary = (payload = {}) =>
  apiFetch("/api/v1/candidate/profile/generate-summary", {
    method: "POST",
    body: JSON.stringify(payload)
  });

// Resumes & Tailoring
export const getResumes = () => apiFetch("/api/v1/resumes");
export const getResume = (id) => apiFetch(`/api/v1/resumes/${id}`);
export const uploadResume = (file, { versionLabel, targetRole, applyToProfile, makePrimary } = {}) => {
  const form = new FormData();
  form.append("file", file);
  if (versionLabel) form.append("versionLabel", versionLabel);
  if (targetRole) form.append("targetRole", targetRole);
  if (applyToProfile !== undefined) form.append("applyToProfile", String(Boolean(applyToProfile)));
  if (makePrimary !== undefined) form.append("makePrimary", String(Boolean(makePrimary)));

  const qs = buildQueryString({ versionLabel, targetRole, applyToProfile, makePrimary });
  return apiFetch(`/api/v1/resumes${qs}`, {
    method: "POST",
    body: form
  });
};
export const updateResumeMetadata = (id, payload) =>
  apiFetch(`/api/v1/resumes/${id}`, {
    method: "PATCH",
    body: JSON.stringify(payload)
  });
export const reparseResume = (id, applyToProfile = false) =>
  apiFetch(`/api/v1/resumes/${id}/reparse${buildQueryString({ applyToProfile })}`, {
    method: "POST"
  });
export const deleteResume = (id) =>
  apiFetch(`/api/v1/resumes/${id}`, { method: "DELETE" });
export const downloadResumeFile = (id, fileName = "resume") =>
  downloadFile(`/api/v1/resumes/${id}/download`, fileName);

export const getTailoredResumes = (jobPostingId) =>
  apiFetch(`/api/v1/resumes/tailored${buildQueryString({ jobPostingId })}`);
export const getTailoredResume = (id) =>
  apiFetch(`/api/v1/resumes/tailored/${id}`);
export const createTailoredResume = (payload) =>
  apiFetch("/api/v1/resumes/tailored", {
    method: "POST",
    body: JSON.stringify(payload)
  });
export const updateTailoredResume = (id, payload) =>
  apiFetch(`/api/v1/resumes/tailored/${id}`, {
    method: "PUT",
    body: JSON.stringify(payload)
  });
export const deleteTailoredResume = (id) =>
  apiFetch(`/api/v1/resumes/tailored/${id}`, { method: "DELETE" });
export const exportTailoredResume = (id, format = "pdf", fallbackName = `tailored-resume.${format}`) =>
  downloadFile(`/api/v1/resumes/tailored/${id}/export${buildQueryString({ format })}`, fallbackName);

// Jobs & Discovery
export const getJobProviders = () => apiFetch("/api/v1/jobs/providers");
export const getJobSources = () => apiFetch("/api/v1/jobs/sources");
export const createJobSource = (payload) =>
  apiFetch("/api/v1/jobs/sources", {
    method: "POST",
    body: JSON.stringify(payload)
  });
export const updateJobSource = (id, payload) =>
  apiFetch(`/api/v1/jobs/sources/${id}`, {
    method: "PUT",
    body: JSON.stringify(payload)
  });
export const deleteJobSource = (id) =>
  apiFetch(`/api/v1/jobs/sources/${id}`, { method: "DELETE" });
export const discoverJobs = (payload = { greenhouseBoards: [], leverBoards: [], useSavedSources: true }) =>
  apiFetch("/api/v1/jobs/discover", {
    method: "POST",
    body: JSON.stringify(payload)
  });
export const getDiscoveryRuns = (limit = 20) =>
  apiFetch(`/api/v1/jobs/discovery-runs${buildQueryString({ limit })}`);
export const getJobs = async (params = {}) => {
  const qs = buildQueryString(params);
  const { data, headers } = await apiFetchWithHeaders(`/api/v1/jobs${qs}`);
  const items = Array.isArray(data) ? data : [];
  const totalHeader = headers?.get ? headers.get("X-Total-Count") : null;
  const totalCount = totalHeader ? Number(totalHeader) : items.length;
  return { items, totalCount };
};
export const getJob = (id) => apiFetch(`/api/v1/jobs/${id}`);
export const saveJob = (id) =>
  apiFetch(`/api/v1/jobs/${id}/save`, { method: "POST" });
export const unsaveJob = (id) =>
  apiFetch(`/api/v1/jobs/${id}/save`, { method: "DELETE" });
export const dismissJob = (id, reason = "") =>
  apiFetch(`/api/v1/jobs/${id}/dismiss`, {
    method: "POST",
    body: JSON.stringify({ reason: reason || null })
  });
export const restoreJob = (id) =>
  apiFetch(`/api/v1/jobs/${id}/restore`, { method: "POST" });
export const getJobMatches = (params = {}) =>
  apiFetch(`/api/v1/jobs/matches${buildQueryString(params)}`);
export const analyzeJobMatch = (id) =>
  apiFetch(`/api/v1/jobs/${id}/analyze-match`, { method: "POST" });

// Applications
export const getApplications = (params = {}) =>
  apiFetch(`/api/v1/applications${buildQueryString(params)}`);
export const getApplicationStages = () =>
  apiFetch("/api/v1/applications/stages");
export const exportApplications = (format = "json", params = {}) =>
  downloadFile(
    `/api/v1/applications/export${buildQueryString({ format, ...params })}`,
    `applymate-applications.${format}`
  );
export const getApplicationDetail = (id) =>
  apiFetch(`/api/v1/applications/${id}`);
export const createApplication = (payload) =>
  apiFetch("/api/v1/applications", {
    method: "POST",
    body: JSON.stringify(payload)
  });
export const updateApplication = (id, payload) =>
  apiFetch(`/api/v1/applications/${id}`, {
    method: "PUT",
    body: JSON.stringify(payload)
  });
export const deleteApplication = (id) =>
  apiFetch(`/api/v1/applications/${id}`, { method: "DELETE" });
export const addFollowUpTask = (appId, payload) =>
  apiFetch(`/api/v1/applications/${appId}/tasks`, {
    method: "POST",
    body: JSON.stringify(payload)
  });
export const updateFollowUpTask = (taskId, payload) =>
  apiFetch(`/api/v1/applications/tasks/${taskId}`, {
    method: "PUT",
    body: JSON.stringify(payload)
  });
export const deleteFollowUpTask = (taskId) =>
  apiFetch(`/api/v1/applications/tasks/${taskId}`, { method: "DELETE" });
export const draftCoverLetter = (id) =>
  apiFetch(`/api/v1/applications/${id}/draft-cover-letter`, { method: "POST" });
export const saveScreeningAnswer = (id, payload) =>
  apiFetch(`/api/v1/applications/${id}/answers`, {
    method: "POST",
    body: JSON.stringify(payload)
  });

// AI Assistant
export const getAiStatus = () => apiFetch("/api/v1/ai/status");
export const analyzeVacancy = (jobPostingId) =>
  apiFetch("/api/v1/ai/vacancy-analysis", {
    method: "POST",
    body: JSON.stringify({ jobPostingId })
  });
export const getResumeSuggestions = (payload = {}) =>
  apiFetch("/api/v1/ai/resume-suggestions", {
    method: "POST",
    body: JSON.stringify(payload)
  });
export const draftScreeningQuestion = (payload) =>
  apiFetch("/api/v1/ai/screening-question", {
    method: "POST",
    body: JSON.stringify(payload)
  });
export const draftOutreach = (payload) =>
  apiFetch("/api/v1/ai/outreach-draft", {
    method: "POST",
    body: JSON.stringify(payload)
  });

// Interview Prep
export const getInterviewPrep = (params = {}) =>
  apiFetch(`/api/v1/interview-prep${buildQueryString(params)}`);
export const generateInterviewPrep = (payload) =>
  apiFetch("/api/v1/interview-prep/generate", {
    method: "POST",
    body: JSON.stringify(payload)
  });
export const createInterviewPrepItem = (payload) =>
  apiFetch("/api/v1/interview-prep", {
    method: "POST",
    body: JSON.stringify(payload)
  });
export const updateInterviewPrepItem = (id, payload) =>
  apiFetch(`/api/v1/interview-prep/${id}`, {
    method: "PUT",
    body: JSON.stringify(payload)
  });
export const deleteInterviewPrepItem = (id) =>
  apiFetch(`/api/v1/interview-prep/${id}`, { method: "DELETE" });
export const evaluateInterviewAnswer = (id, answer) =>
  apiFetch(`/api/v1/interview-prep/${id}/evaluate`, {
    method: "POST",
    body: JSON.stringify({ answer })
  });

// Analytics
export const getAnalyticsOverview = (params = {}) =>
  apiFetch(`/api/v1/analytics/overview${buildQueryString(params)}`);
export const exportAnalytics = (format = "json", params = {}) =>
  downloadFile(
    `/api/v1/analytics/export${buildQueryString({ format, ...params })}`,
    `applymate-analytics.${format}`
  );

// Settings & Data Management
export const getSettings = () => apiFetch("/api/v1/settings");
export const updateSettings = (payload) =>
  apiFetch("/api/v1/settings", {
    method: "PUT",
    body: JSON.stringify(payload)
  });
export const exportWorkspaceBackup = () =>
  downloadFile("/api/v1/data/export", "applymate-backup.json");
export const importWorkspaceBackup = (backupObj) =>
  apiFetch("/api/v1/data/import", {
    method: "POST",
    body: JSON.stringify(backupObj)
  });
export const runRetentionCleanup = () =>
  apiFetch("/api/v1/data/retention-cleanup", { method: "POST" });
export const resetWorkspace = (confirm, confirmationPhrase) =>
  apiFetch("/api/v1/data/reset", {
    method: "POST",
    body: JSON.stringify({ confirm, confirmationPhrase })
  });

// Formatting & JSON utilities
export function safeJsonParse(raw, fallback) {
  if (raw === null || raw === undefined || raw === "") return fallback;
  if (typeof raw !== "string") return raw;
  try {
    const parsed = JSON.parse(raw);
    return parsed ?? fallback;
  } catch {
    return fallback;
  }
}

export function formatDateTime(iso) {
  if (!iso) return "—";
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return String(iso);
  return date.toLocaleString(undefined, {
    year: "numeric",
    month: "short",
    day: "numeric",
    hour: "2-digit",
    minute: "2-digit"
  });
}

export function formatDate(iso) {
  if (!iso) return "—";
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return String(iso);
  return date.toLocaleDateString(undefined, {
    year: "numeric",
    month: "short",
    day: "numeric"
  });
}

export function toDateTimeLocalValue(iso) {
  if (!iso) return "";
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return "";
  const pad = (n) => String(n).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

export function fromDateTimeLocalValue(val) {
  if (!val) return null;
  const date = new Date(val);
  return Number.isNaN(date.getTime()) ? null : date.toISOString();
}

export function isValidOptionalHttpUrl(val) {
  const trimmed = (val || "").trim();
  if (!trimmed) return true;
  try {
    const u = new URL(trimmed);
    return u.protocol === "http:" || u.protocol === "https:";
  } catch {
    return false;
  }
}

export function isValidOptionalEmail(val) {
  const trimmed = (val || "").trim();
  if (!trimmed) return true;
  return /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(trimmed);
}
