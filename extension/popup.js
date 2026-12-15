(function () {
  "use strict";

  const Core = globalThis.ApplyMateAutofill;
  const STORAGE_KEY = "applymateExtensionSettings";

  const state = {
    settings: {
      apiBaseUrl: Core.DEFAULT_API_BASE_URL,
      apiKey: "",
      previewBeforeFill: true
    },
    profile: null,
    applications: [],
    matchResult: null,
    activeTab: null,
    restrictedTabReason: "",
    lastPlan: null,
    lastMode: "preview",
    busy: false
  };

  const els = {
    refreshBtn: document.getElementById("refresh-btn"),
    settingsToggle: document.getElementById("settings-toggle"),
    settingsPanel: document.getElementById("settings-panel"),
    apiUrlInput: document.getElementById("api-url-input"),
    apiKeyInput: document.getElementById("api-key-input"),
    toggleKeyVisibility: document.getElementById("toggle-key-visibility"),
    prefPreview: document.getElementById("pref-preview"),
    settingsFeedback: document.getElementById("settings-feedback"),
    saveSettingsBtn: document.getElementById("save-settings-btn"),
    resetSettingsBtn: document.getElementById("reset-settings-btn"),
    connectionPill: document.getElementById("connection-pill"),
    apiOriginLabel: document.getElementById("api-origin-label"),
    candidateSummary: document.getElementById("candidate-summary"),
    apiErrorBanner: document.getElementById("api-error-banner"),
    atsBadge: document.getElementById("ats-badge"),
    pageTitleText: document.getElementById("page-title-text"),
    pageMetaText: document.getElementById("page-meta-text"),
    blockerAlert: document.getElementById("blocker-alert"),
    suggestedAppBanner: document.getElementById("suggested-app-banner"),
    suggestedAppTitle: document.getElementById("suggested-app-title"),
    suggestedAppReason: document.getElementById("suggested-app-reason"),
    useSuggestedBtn: document.getElementById("use-suggested-btn"),
    coverLetterSelect: document.getElementById("cover-letter-select"),
    coverLetterPreview: document.getElementById("cover-letter-preview"),
    confirmCoverLetter: document.getElementById("confirm-cover-letter"),
    confirmSummary: document.getElementById("confirm-summary"),
    allowOverwrite: document.getElementById("allow-overwrite"),
    overwriteWarning: document.getElementById("overwrite-warning"),
    previewBtn: document.getElementById("preview-btn"),
    fillBtn: document.getElementById("fill-btn"),
    actionStatus: document.getElementById("action-status"),
    reportCard: document.getElementById("report-card"),
    statPrimaryLabel: document.getElementById("stat-primary-label"),
    statPrimaryCount: document.getElementById("stat-primary-count"),
    statSkippedCount: document.getElementById("stat-skipped-count"),
    statManualCount: document.getElementById("stat-manual-count"),
    groupPrimaryTitle: document.getElementById("group-primary-title"),
    groupManualTitle: document.getElementById("group-manual-title"),
    groupSkippedTitle: document.getElementById("group-skipped-title"),
    listPrimary: document.getElementById("list-primary"),
    listManual: document.getElementById("list-manual"),
    listSkipped: document.getElementById("list-skipped")
  };

  function isRestrictedTabUrl(url) {
    if (!url) return false;
    const lower = String(url).toLowerCase();
    return (
      lower.startsWith("chrome://") ||
      lower.startsWith("chrome-extension://") ||
      lower.startsWith("edge://") ||
      lower.startsWith("about:") ||
      lower.startsWith("view-source:") ||
      lower.startsWith("https://chromewebstore.google.com") ||
      lower.startsWith("https://chrome.google.com/webstore")
    );
  }

  async function loadSettings() {
    if (!chrome?.storage?.local) return;
    const stored = await chrome.storage.local.get(STORAGE_KEY);
    const saved = stored?.[STORAGE_KEY];
    if (!saved || typeof saved !== "object") return;

    const urlCheck = Core.validateApiBaseUrl(saved.apiBaseUrl);
    state.settings = {
      apiBaseUrl: urlCheck.valid ? urlCheck.normalizedUrl : Core.DEFAULT_API_BASE_URL,
      apiKey: typeof saved.apiKey === "string" ? saved.apiKey : "",
      previewBeforeFill: saved.previewBeforeFill !== false
    };
  }

  async function saveSettings(nextSettings) {
    if (chrome?.storage?.local) {
      await chrome.storage.local.set({ [STORAGE_KEY]: nextSettings });
    }
    state.settings = { ...nextSettings };
  }

  function syncSettingsInputs() {
    els.apiUrlInput.value = state.settings.apiBaseUrl;
    els.apiKeyInput.value = state.settings.apiKey;
    els.prefPreview.checked = state.settings.previewBeforeFill;
    els.apiOriginLabel.textContent = state.settings.apiBaseUrl;
  }

  function setBusy(isBusy) {
    state.busy = isBusy;
    updateActionButtons();
  }

  function updateActionButtons() {
    const canInspect = Boolean(state.activeTab?.id && !state.restrictedTabReason);
    const hasProfile = Boolean(state.profile);
    const hasLoginOnlyGate =
      Boolean(state.lastPlan?.blockers?.hasLoginGate) &&
      (state.lastPlan?.summary?.readyCount || 0) === 0;

    els.refreshBtn.disabled = state.busy;
    els.previewBtn.disabled = state.busy || !canInspect;
    els.fillBtn.disabled = state.busy || !canInspect || !hasProfile || hasLoginOnlyGate;
    els.fillBtn.textContent = els.allowOverwrite.checked
      ? "Fill & overwrite matched fields"
      : "Fill empty fields";
  }

  async function fetchApplyMateWorkspace() {
    const urlCheck = Core.validateApiBaseUrl(state.settings.apiBaseUrl);
    if (!urlCheck.valid) {
      throw new Error(urlCheck.error);
    }

    const baseUrl = urlCheck.normalizedUrl;
    const headers = Core.buildApiHeaders(state.settings.apiKey);

    let profileResp;
    try {
      profileResp = await fetch(`${baseUrl}/api/v1/candidate/profile`, {
        method: "GET",
        headers
      });
    } catch {
      throw new Error(`ApplyMate API is unavailable at ${baseUrl}. Start Docker Compose or check Settings.`);
    }

    if (profileResp.status === 401 || profileResp.status === 403 || profileResp.status === 503) {
      let msg = "Workspace API key is missing or invalid (HTTP 401). Open Settings to paste your Chrome Extension Key (from ApplyMate Settings -> Generate Chrome Extension Key) or APPLYMATE_API_KEY.";
      try {
        const errPayload = await profileResp.json();
        if (errPayload?.error) msg = `${errPayload.error} Paste your key in extension Settings.`;
      } catch {
        // Keep helpful default message
      }
      throw new Error(msg);
    }
    if (!profileResp.ok) {
      throw new Error(`ApplyMate API returned HTTP ${profileResp.status} while loading your profile.`);
    }

    const profile = await profileResp.json();
    let applications = [];
    try {
      const appsResp = await fetch(`${baseUrl}/api/v1/applications`, {
        method: "GET",
        headers
      });
      if (appsResp.ok) {
        const payload = await appsResp.json();
        applications = Array.isArray(payload) ? payload : Array.isArray(payload?.items) ? payload.items : [];
      }
    } catch {
      applications = [];
    }

    return { profile, applications };
  }

  function renderConnectionState(errorMessage) {
    els.apiOriginLabel.textContent = state.settings.apiBaseUrl;
    if (errorMessage) {
      els.connectionPill.textContent = "Disconnected";
      els.connectionPill.className = "pill error";
      els.candidateSummary.textContent = "Connect to your local ApplyMate API to autofill fields.";
      els.apiErrorBanner.textContent = errorMessage;
      els.apiErrorBanner.classList.remove("hidden");
      return;
    }

    els.apiErrorBanner.classList.add("hidden");
    els.connectionPill.textContent = "Connected";
    els.connectionPill.className = "pill ok";

    const p = state.profile || {};
    const name = p.fullName || "Unnamed Candidate";
    const details = [name, p.email, p.headline].filter(Boolean).join(" • ");
    els.candidateSummary.textContent = details || "Profile loaded (complete your ApplyMate profile for more fields).";
  }

  function getSelectedCoverLetterText() {
    const selectedId = els.coverLetterSelect.value;
    if (!selectedId || !state.matchResult) return "";
    const app = state.matchResult.rankedApplications.find((a) => String(a.id) === String(selectedId));
    return app?.coverLetter || "";
  }

  function renderCoverLetterSelector() {
    const previousSelection = els.coverLetterSelect.value;
    const pageContext = state.lastPlan?.pageContext || {
      url: state.activeTab?.url || "",
      pageTitle: state.activeTab?.title || ""
    };

    const matchResult = Core.matchApplicationsToContext(state.applications, pageContext);
    state.matchResult = matchResult;

    while (els.coverLetterSelect.firstChild) {
      els.coverLetterSelect.removeChild(els.coverLetterSelect.firstChild);
    }

    const noneOption = document.createElement("option");
    noneOption.value = "";
    noneOption.textContent = "None (do not fill cover letter fields)";
    els.coverLetterSelect.appendChild(noneOption);

    for (const app of matchResult.rankedApplications) {
      const opt = document.createElement("option");
      opt.value = String(app.id);
      const roleLabel = [app.company, app.title].filter(Boolean).join(" — ") || "Tracked Application";
      const suffix = app.hasCoverLetter
        ? app.matchScore >= 40
          ? ` [${app.matchReason}]`
          : " [Cover letter ready]"
        : " (no cover letter saved)";
      opt.textContent = `${roleLabel}${suffix}`;
      opt.disabled = !app.hasCoverLetter;
      els.coverLetterSelect.appendChild(opt);
    }

    if (
      previousSelection &&
      matchResult.rankedApplications.some((a) => String(a.id) === previousSelection && a.hasCoverLetter)
    ) {
      els.coverLetterSelect.value = previousSelection;
    }

    const suggested = matchResult.suggestedApplication;
    if (suggested && suggested.hasCoverLetter) {
      els.suggestedAppTitle.textContent = `Suggested cover letter: ${[suggested.company, suggested.title]
        .filter(Boolean)
        .join(" — ")}`;
      els.suggestedAppReason.textContent = `${suggested.matchReason}. Click below to select and confirm filling it.`;
      els.suggestedAppBanner.classList.remove("hidden");
    } else {
      els.suggestedAppBanner.classList.add("hidden");
    }

    updateCoverLetterPreview();
  }

  function updateCoverLetterPreview() {
    const text = getSelectedCoverLetterText().trim();
    if (!text) {
      els.coverLetterPreview.textContent = "";
      els.coverLetterPreview.classList.add("hidden");
      return;
    }
    const truncated = text.length > 360 ? `${text.slice(0, 360)}…` : text;
    els.coverLetterPreview.textContent = truncated;
    els.coverLetterPreview.classList.remove("hidden");
  }

  function getExecutionOptions() {
    return {
      allowOverwrite: Boolean(els.allowOverwrite.checked),
      includeCoverLetter: Boolean(els.confirmCoverLetter.checked && getSelectedCoverLetterText().trim()),
      includeSummary: Boolean(els.confirmSummary.checked),
      coverLetterText: getSelectedCoverLetterText()
    };
  }

  async function runOnActiveTab(mode) {
    if (!state.activeTab?.id) {
      throw new Error("No active browser tab found.");
    }
    if (state.restrictedTabReason) {
      throw new Error(state.restrictedTabReason);
    }

    await chrome.scripting.executeScript({
      target: { tabId: state.activeTab.id },
      files: ["autofill-core.js"]
    });

    const options = getExecutionOptions();
    const profilePayload = state.profile || {};
    const results = await chrome.scripting.executeScript({
      target: { tabId: state.activeTab.id },
      func: (runMode, profile, execOptions) => {
        const core = globalThis.ApplyMateAutofill;
        if (!core) {
          throw new Error("ApplyMate autofill helper did not initialize on this page.");
        }
        return runMode === "apply"
          ? core.applyAutofillPlan(document, profile, execOptions)
          : core.buildAutofillPlan(document, profile, execOptions);
      },
      args: [mode, profilePayload, options]
    });

    const plan = results?.[0]?.result;
    if (!plan) {
      throw new Error("Unable to inspect form controls on this page.");
    }
    state.lastPlan = plan;
    state.lastMode = mode;
    return plan;
  }

  function renderPageContextAndBlockers(plan) {
    if (state.restrictedTabReason) {
      els.atsBadge.textContent = "Unsupported";
      els.atsBadge.className = "pill warn";
      els.pageTitleText.textContent = state.activeTab?.title || "Browser page";
      els.pageMetaText.textContent = state.restrictedTabReason;
      els.blockerAlert.classList.add("hidden");
      return;
    }

    const ctx = plan?.pageContext;
    if (!ctx) {
      els.atsBadge.textContent = "Ready";
      els.atsBadge.className = "pill";
      els.pageTitleText.textContent = state.activeTab?.title || "Active tab";
      els.pageMetaText.textContent = "Click Preview matches to inspect visible fields.";
      els.blockerAlert.classList.add("hidden");
      return;
    }

    els.atsBadge.textContent = ctx.atsType || "Generic";
    els.atsBadge.className = "pill";
    els.pageTitleText.textContent = ctx.jobTitleHint || ctx.heading || ctx.pageTitle || "Job Application Form";
    els.pageMetaText.textContent = [ctx.companyHint, ctx.hostname].filter(Boolean).join(" • ") || ctx.url;

    const blockerItems = plan.blockers?.items || [];
    if (blockerItems.length > 0) {
      while (els.blockerAlert.firstChild) {
        els.blockerAlert.removeChild(els.blockerAlert.firstChild);
      }
      const title = document.createElement("strong");
      title.textContent = "Manual security step detected";
      els.blockerAlert.appendChild(title);
      for (const item of blockerItems) {
        const p = document.createElement("div");
        p.textContent = item.message;
        p.style.marginTop = "3px";
        els.blockerAlert.appendChild(p);
      }
      els.blockerAlert.classList.remove("hidden");
    } else {
      els.blockerAlert.classList.add("hidden");
    }
  }

  function createFieldListItem(field, badgeLabel, badgeClass, detailText) {
    const li = document.createElement("li");
    li.className = "field-item";

    const head = document.createElement("div");
    head.className = "field-item-head";

    const labelSpan = document.createElement("span");
    labelSpan.textContent = field.label || field.fieldTitle || "Form field";
    head.appendChild(labelSpan);

    const badge = document.createElement("span");
    badge.className = `tag ${badgeClass}`;
    badge.textContent = badgeLabel;
    head.appendChild(badge);

    const sub = document.createElement("div");
    sub.className = "field-item-sub";
    sub.textContent = detailText;

    li.appendChild(head);
    li.appendChild(sub);
    return li;
  }

  function clearList(ul) {
    while (ul.firstChild) {
      ul.removeChild(ul.firstChild);
    }
  }

  function renderPlanReport(plan, mode) {
    if (!plan) {
      els.reportCard.classList.add("hidden");
      return;
    }

    const isApplyMode = mode === "apply";
    const primaryFields = plan.fields.filter((f) => f.status === (isApplyMode ? "filled" : "ready"));
    const skippedFields = plan.fields.filter((f) =>
      ["skipped_existing", "skipped_identical", "skipped_readonly"].includes(f.status)
    );
    const manualFields = plan.fields.filter((f) =>
      [
        "manual",
        "blocked",
        "needs_confirmation",
        "needs_manual_selection",
        "missing_profile_data",
        "unidentified"
      ].includes(f.status)
    );

    els.statPrimaryLabel.textContent = isApplyMode ? "Filled" : "Ready";
    els.statPrimaryCount.textContent = String(primaryFields.length);
    els.statSkippedCount.textContent = String(skippedFields.length);
    els.statManualCount.textContent = String(manualFields.length);

    els.groupPrimaryTitle.textContent = isApplyMode
      ? `Filled fields (${primaryFields.length})`
      : `Matched fields ready to fill (${primaryFields.length})`;
    els.groupManualTitle.textContent = `Needs manual action / missing profile data (${manualFields.length})`;
    els.groupSkippedTitle.textContent = `Skipped / already filled (${skippedFields.length})`;

    clearList(els.listPrimary);
    clearList(els.listManual);
    clearList(els.listSkipped);

    if (primaryFields.length === 0) {
      const li = document.createElement("li");
      li.className = "field-item";
      li.textContent = isApplyMode
        ? "No fields were modified."
        : "No fillable empty fields matched right now.";
      els.listPrimary.appendChild(li);
    } else {
      for (const field of primaryFields) {
        const previewVal = field.proposedDisplay || field.proposedValue || "";
        const truncatedVal = previewVal.length > 90 ? `${previewVal.slice(0, 90)}…` : previewVal;
        const badge = field.willOverwrite ? "OVERWRITE" : isApplyMode ? "Filled" : field.fieldTitle;
        const badgeClass = field.willOverwrite ? "warn" : "ready";
        els.listPrimary.appendChild(
          createFieldListItem(field, badge, badgeClass, `${field.reason}: "${truncatedVal}"`)
        );
      }
    }

    if (manualFields.length === 0) {
      const li = document.createElement("li");
      li.className = "field-item";
      li.textContent = "No manual gaps or blocked fields detected.";
      els.listManual.appendChild(li);
    } else {
      for (const field of manualFields) {
        let tagLabel = "Manual";
        let tagClass = "warn";
        if (field.status === "blocked") {
          tagLabel = "Blocked";
          tagClass = "danger";
        } else if (field.status === "missing_profile_data") {
          tagLabel = "Missing profile";
        } else if (field.status === "needs_manual_selection") {
          tagLabel = "Select manually";
        } else if (field.status === "needs_confirmation") {
          tagLabel = "Confirm";
        } else if (field.status === "unidentified") {
          tagLabel = "Unmatched";
          tagClass = "skip";
        }
        els.listManual.appendChild(createFieldListItem(field, tagLabel, tagClass, field.reason));
      }
    }

    if (skippedFields.length === 0) {
      const li = document.createElement("li");
      li.className = "field-item";
      li.textContent = "No pre-filled fields were skipped.";
      els.listSkipped.appendChild(li);
    } else {
      for (const field of skippedFields) {
        const valueNote = field.currentValue ? ` (kept "${field.currentValue.slice(0, 50)}")` : "";
        els.listSkipped.appendChild(
          createFieldListItem(field, "Protected", "skip", `${field.reason}${valueNote}`)
        );
      }
    }

    if (isApplyMode) {
      els.actionStatus.textContent =
        `${primaryFields.length} field(s) filled, ${skippedFields.length} protected/skipped, ` +
        `${manualFields.length} manual step(s) remaining. Review every field before you submit.`;
    } else {
      els.actionStatus.textContent =
        `Preview: ${primaryFields.length} ready to fill, ${skippedFields.length} already filled (protected), ` +
        `${manualFields.length} needing manual action or missing profile details.`;
    }

    els.reportCard.classList.remove("hidden");
  }

  async function refreshAll() {
    setBusy(true);
    els.actionStatus.textContent = "Loading local profile and scanning active tab…";

    try {
      const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
      state.activeTab = tab || null;
      state.restrictedTabReason = !tab
        ? "No active tab found."
        : isRestrictedTabUrl(tab.url)
          ? "Browser internal or store pages cannot be inspected by extensions. Open a job application page."
          : "";

      let apiError = "";
      try {
        const workspace = await fetchApplyMateWorkspace();
        state.profile = workspace.profile;
        state.applications = workspace.applications;
      } catch (err) {
        state.profile = null;
        state.applications = [];
        apiError = err.message || "Could not connect to ApplyMate API.";
      }

      renderConnectionState(apiError);

      if (!state.restrictedTabReason && state.settings.previewBeforeFill) {
        try {
          const plan = await runOnActiveTab("preview");
          renderPageContextAndBlockers(plan);
          renderCoverLetterSelector();
          renderPlanReport(plan, "preview");
        } catch (tabErr) {
          els.atsBadge.textContent = "Unavailable";
          els.atsBadge.className = "pill warn";
          els.pageTitleText.textContent = state.activeTab?.title || "Active tab";
          els.pageMetaText.textContent = tabErr.message || "Could not inspect this tab.";
          els.actionStatus.textContent = tabErr.message || "Could not inspect this tab.";
          els.reportCard.classList.add("hidden");
        }
      } else {
        renderPageContextAndBlockers(null);
        renderCoverLetterSelector();
        if (state.restrictedTabReason) {
          els.actionStatus.textContent = state.restrictedTabReason;
          els.reportCard.classList.add("hidden");
        } else {
          els.actionStatus.textContent = "Auto-preview is off. Click Preview matches to inspect fields.";
        }
      }
    } finally {
      setBusy(false);
    }
  }

  async function handlePreviewClick() {
    setBusy(true);
    els.actionStatus.textContent = "Scanning visible fields (no changes made)…";
    try {
      const plan = await runOnActiveTab("preview");
      renderPageContextAndBlockers(plan);
      renderCoverLetterSelector();
      renderPlanReport(plan, "preview");
    } catch (err) {
      els.actionStatus.textContent = err.message || "Could not preview this page.";
    } finally {
      setBusy(false);
    }
  }

  async function handleFillClick() {
    if (!state.profile) {
      els.actionStatus.textContent = "Local candidate profile is not loaded. Check API connection first.";
      return;
    }

    setBusy(true);
    els.actionStatus.textContent = "Filling approved fields (existing values and Submit untouched)…";
    try {
      const plan = await runOnActiveTab("apply");
      renderPageContextAndBlockers(plan);
      renderPlanReport(plan, "apply");
    } catch (err) {
      els.actionStatus.textContent = err.message || "Could not autofill this page.";
    } finally {
      setBusy(false);
    }
  }

  async function handleSaveSettings() {
    const urlCheck = Core.validateApiBaseUrl(els.apiUrlInput.value);
    if (!urlCheck.valid) {
      els.settingsFeedback.textContent = urlCheck.error;
      els.settingsFeedback.className = "alert error";
      els.settingsFeedback.classList.remove("hidden");
      return;
    }

    await saveSettings({
      apiBaseUrl: urlCheck.normalizedUrl,
      apiKey: els.apiKeyInput.value.trim(),
      previewBeforeFill: Boolean(els.prefPreview.checked)
    });

    syncSettingsInputs();
    els.settingsFeedback.textContent = urlCheck.usesDefaultPort
      ? "Settings saved."
      : "Settings saved. Note: manifest host permissions default to port 5080.";
    els.settingsFeedback.className = "alert info";
    els.settingsFeedback.classList.remove("hidden");
    await refreshAll();
  }

  async function handleResetSettings() {
    await saveSettings({
      apiBaseUrl: Core.DEFAULT_API_BASE_URL,
      apiKey: "",
      previewBeforeFill: true
    });
    syncSettingsInputs();
    els.settingsFeedback.textContent = "Reset to default http://localhost:5080.";
    els.settingsFeedback.className = "alert info";
    els.settingsFeedback.classList.remove("hidden");
    await refreshAll();
  }

  function wireEvents() {
    els.settingsToggle.addEventListener("click", () => {
      const willShow = els.settingsPanel.classList.contains("hidden");
      els.settingsPanel.classList.toggle("hidden", !willShow);
      els.settingsToggle.setAttribute("aria-expanded", String(willShow));
      els.settingsFeedback.classList.add("hidden");
    });

    els.toggleKeyVisibility.addEventListener("click", () => {
      const isPassword = els.apiKeyInput.type === "password";
      els.apiKeyInput.type = isPassword ? "text" : "password";
      els.toggleKeyVisibility.textContent = isPassword ? "Hide" : "Show";
      els.toggleKeyVisibility.setAttribute("aria-pressed", String(isPassword));
    });

    els.saveSettingsBtn.addEventListener("click", handleSaveSettings);
    els.resetSettingsBtn.addEventListener("click", handleResetSettings);
    els.refreshBtn.addEventListener("click", refreshAll);
    els.previewBtn.addEventListener("click", handlePreviewClick);
    els.fillBtn.addEventListener("click", handleFillClick);

    els.useSuggestedBtn.addEventListener("click", async () => {
      if (!state.matchResult?.suggestedApplicationId) return;
      els.coverLetterSelect.value = String(state.matchResult.suggestedApplicationId);
      els.confirmCoverLetter.checked = true;
      updateCoverLetterPreview();
      if (!state.restrictedTabReason) {
        await handlePreviewClick();
      }
    });

    els.coverLetterSelect.addEventListener("change", async () => {
      updateCoverLetterPreview();
      if (!els.coverLetterSelect.value) {
        els.confirmCoverLetter.checked = false;
      }
      if (!state.restrictedTabReason && state.settings.previewBeforeFill) {
        await handlePreviewClick();
      }
    });

    els.confirmCoverLetter.addEventListener("change", async () => {
      if (!state.restrictedTabReason && state.settings.previewBeforeFill) {
        await handlePreviewClick();
      }
    });

    els.confirmSummary.addEventListener("change", async () => {
      if (!state.restrictedTabReason && state.settings.previewBeforeFill) {
        await handlePreviewClick();
      }
    });

    els.allowOverwrite.addEventListener("change", async () => {
      els.overwriteWarning.classList.toggle("hidden", !els.allowOverwrite.checked);
      updateActionButtons();
      if (!state.restrictedTabReason && state.settings.previewBeforeFill) {
        await handlePreviewClick();
      }
    });
  }

  document.addEventListener("DOMContentLoaded", async () => {
    await loadSettings();
    syncSettingsInputs();
    wireEvents();
    await refreshAll();
  });
})();
