"use client";

import { useCallback, useEffect, useState } from "react";
import {
  beginMfaEnrollment,
  changePassword,
  createExtensionApiKey,
  deleteAccount,
  disableMfa,
  enableMfa,
  getAuthStatus,
  getCurrentAccount,
  exportWorkspaceBackup,
  formatDateTime,
  getSecurityInfo,
  getSettings,
  getStoredApiKey,
  importWorkspaceBackup,
  resetWorkspace,
  rotateMfaRecoveryCodes,
  runRetentionCleanup,
  setStoredApiKey,
  updateSettings
} from "../../lib/api";
import { ConfirmModal, ErrorBanner, LoadingState } from "../ToastAndModal";

export default function SettingsView({
  account = null,
  authenticationRequired = false,
  onSettingsUpdated,
  onWorkspaceReset,
  onAuthKeyChanged,
  notify
}) {
  const [settings, setSettings] = useState(null);
  const [securityInfo, setSecurityInfo] = useState(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");

  const [weights, setWeights] = useState({
    requiredSkillWeight: 45,
    preferredSkillWeight: 15,
    experienceWeight: 15,
    titleWeight: 10,
    locationWeight: 5,
    remoteWeight: 5,
    employmentTypeWeight: 5,
    minimumScoreFilter: 0
  });
  const [retentionDays, setRetentionDays] = useState(180);
  const [autoMarkStaleAfterDays, setAutoMarkStaleAfterDays] = useState(30);
  const [preferInteractionsApi, setPreferInteractionsApi] = useState(true);
  const [savingSettings, setSavingSettings] = useState(false);

  const [apiKeyInput, setApiKeyInput] = useState("");
  const [generatedExtensionKey, setGeneratedExtensionKey] = useState("");
  const [generatingExtensionKey, setGeneratingExtensionKey] = useState(false);

  const [currentPassword, setCurrentPassword] = useState("");
  const [newPassword, setNewPassword] = useState("");
  const [confirmNewPassword, setConfirmNewPassword] = useState("");
  const [changingPassword, setChangingPassword] = useState(false);

  const [mfaAvailable, setMfaAvailable] = useState(false);
  const [mfaEnabled, setMfaEnabled] = useState(Boolean(account?.mfaEnabled));
  const [mfaRecoveryCodesRemaining, setMfaRecoveryCodesRemaining] = useState(account?.mfaRecoveryCodesRemaining || 0);
  const [mfaCurrentPassword, setMfaCurrentPassword] = useState("");
  const [mfaSetup, setMfaSetup] = useState(null);
  const [mfaSetupCode, setMfaSetupCode] = useState("");
  const [mfaFactorCode, setMfaFactorCode] = useState("");
  const [mfaRecoveryCodes, setMfaRecoveryCodes] = useState([]);
  const [mfaBusy, setMfaBusy] = useState(false);

  const [restoreJsonText, setRestoreJsonText] = useState("");
  const [importing, setImporting] = useState(false);
  const [importResult, setImportResult] = useState(null);

  const [cleaningRetention, setCleaningRetention] = useState(false);
  const [cleanupResult, setCleanupResult] = useState(null);

  const [resetModalOpen, setResetModalOpen] = useState(false);
  const [resetting, setResetting] = useState(false);

  const [deleteAccountPassword, setDeleteAccountPassword] = useState("");
  const [deleteAccountPhrase, setDeleteAccountPhrase] = useState("");
  const [deletingAccount, setDeletingAccount] = useState(false);

  const loadSettingsAndSecurity = useCallback(async () => {
    setLoading(true);
    setError("");
    try {
      const [s, sec, authStatus, currentAccount] = await Promise.all([
        getSettings(),
        getSecurityInfo().catch(() => null),
        getAuthStatus().catch(() => null),
        account ? getCurrentAccount().catch(() => null) : Promise.resolve(null)
      ]);
      setSettings(s);
      setSecurityInfo(sec);
      setMfaAvailable(Boolean(authStatus?.mfaAvailable));
      setMfaEnabled(Boolean(currentAccount?.mfaEnabled ?? account?.mfaEnabled));
      setMfaRecoveryCodesRemaining(
        Number(currentAccount?.mfaRecoveryCodesRemaining ?? account?.mfaRecoveryCodesRemaining ?? 0)
      );
      if (s?.matchingWeights) {
        setWeights(s.matchingWeights);
      }
      if (s?.retentionDays !== undefined) setRetentionDays(s.retentionDays);
      if (s?.autoMarkStaleAfterDays !== undefined) {
        setAutoMarkStaleAfterDays(s.autoMarkStaleAfterDays);
      }
      if (s?.preferInteractionsApi !== undefined) {
        setPreferInteractionsApi(Boolean(s.preferInteractionsApi));
      }
      setApiKeyInput(getStoredApiKey());
    } catch (err) {
      setError(err.message);
    } finally {
      setLoading(false);
    }
  }, [account]);

  useEffect(() => {
    loadSettingsAndSecurity();
  }, [loadSettingsAndSecurity]);

  const weightSum =
    Number(weights.requiredSkillWeight || 0) +
    Number(weights.preferredSkillWeight || 0) +
    Number(weights.experienceWeight || 0) +
    Number(weights.titleWeight || 0) +
    Number(weights.locationWeight || 0) +
    Number(weights.remoteWeight || 0) +
    Number(weights.employmentTypeWeight || 0);

  const handleSaveSettings = async (e) => {
    e.preventDefault();
    if (weightSum <= 0) {
      notify("error", "Matching weights must sum to greater than 0.");
      return;
    }
    if (retentionDays < 1 || retentionDays > 3650) {
      notify("error", "Retention days must be between 1 and 3650.");
      return;
    }
    if (autoMarkStaleAfterDays < 1 || autoMarkStaleAfterDays > 365) {
      notify("error", "Auto-mark stale days must be between 1 and 365.");
      return;
    }
    setSavingSettings(true);
    try {
      const updated = await updateSettings({
        matchingWeights: {
          requiredSkillWeight: Number(weights.requiredSkillWeight) || 0,
          preferredSkillWeight: Number(weights.preferredSkillWeight) || 0,
          experienceWeight: Number(weights.experienceWeight) || 0,
          titleWeight: Number(weights.titleWeight) || 0,
          locationWeight: Number(weights.locationWeight) || 0,
          remoteWeight: Number(weights.remoteWeight) || 0,
          employmentTypeWeight: Number(weights.employmentTypeWeight) || 0,
          minimumScoreFilter: Number(weights.minimumScoreFilter) || 0
        },
        retentionDays: Number(retentionDays),
        autoMarkStaleAfterDays: Number(autoMarkStaleAfterDays),
        preferInteractionsApi
      });
      setSettings(updated);
      if (onSettingsUpdated) onSettingsUpdated(updated);
      notify("success", "Workspace matching and retention settings saved.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setSavingSettings(false);
    }
  };

  const handleSaveApiKey = async () => {
    setStoredApiKey(apiKeyInput);
    if (onAuthKeyChanged) await onAuthKeyChanged();
    await loadSettingsAndSecurity();
    notify(
      "success",
      apiKeyInput.trim()
        ? "Workspace API key saved in local browser storage."
        : "Workspace API key cleared."
    );
  };

  const handleGenerateExtensionKey = async () => {
    setGeneratingExtensionKey(true);
    setGeneratedExtensionKey("");
    try {
      const result = await createExtensionApiKey();
      setGeneratedExtensionKey(result?.apiKey || "");
      notify("success", "A new workspace-scoped extension key was created. The previous key has been invalidated.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setGeneratingExtensionKey(false);
    }
  };

  const handleChangePassword = async (event) => {
    event.preventDefault();
    if (newPassword.length < 12 || newPassword.length > 256) {
      notify("error", "New password must contain between 12 and 256 characters.");
      return;
    }
    if (newPassword !== confirmNewPassword) {
      notify("error", "New password and confirmation do not match.");
      return;
    }

    setChangingPassword(true);
    try {
      await changePassword({ currentPassword, newPassword });
      setCurrentPassword("");
      setNewPassword("");
      setConfirmNewPassword("");
      notify("success", "Password updated. Other browser sessions and your Chrome extension key have been revoked.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setChangingPassword(false);
    }
  };

  const handleBeginMfaEnrollment = async (event) => {
    event.preventDefault();
    if (!mfaCurrentPassword) {
      notify("error", "Enter your current password to start MFA setup.");
      return;
    }

    setMfaBusy(true);
    setMfaRecoveryCodes([]);
    try {
      const enrollment = await beginMfaEnrollment({ currentPassword: mfaCurrentPassword });
      setMfaSetup(enrollment);
      setMfaSetupCode("");
      notify("info", "Add the ApplyMate key to your authenticator app, then enter its six-digit code.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setMfaBusy(false);
    }
  };

  const handleEnableMfa = async (event) => {
    event.preventDefault();
    setMfaBusy(true);
    try {
      const result = await enableMfa(mfaSetupCode.trim());
      setMfaEnabled(true);
      setMfaRecoveryCodes(result?.recoveryCodes || []);
      setMfaRecoveryCodesRemaining(result?.recoveryCodes?.length || 0);
      setMfaSetup(null);
      setMfaSetupCode("");
      setMfaCurrentPassword("");
      notify("success", "Authenticator MFA is enabled. Save your recovery codes now; they are shown only once.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setMfaBusy(false);
    }
  };

  const getMfaFactorPayload = () => {
    const value = mfaFactorCode.trim();
    const isTotp = /^\d{6}$/.test(value);
    return {
      currentPassword: mfaCurrentPassword,
      code: isTotp ? value : "",
      recoveryCode: isTotp ? null : value
    };
  };

  const handleDisableMfa = async (event) => {
    event.preventDefault();
    if (!mfaCurrentPassword || !mfaFactorCode.trim()) {
      notify("error", "Enter your current password and an authenticator or recovery code.");
      return;
    }
    setMfaBusy(true);
    try {
      await disableMfa(getMfaFactorPayload());
      setMfaEnabled(false);
      setMfaRecoveryCodesRemaining(0);
      setMfaCurrentPassword("");
      setMfaFactorCode("");
      setMfaRecoveryCodes([]);
      notify("success", "Authenticator MFA has been disabled.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setMfaBusy(false);
    }
  };

  const handleRotateMfaRecoveryCodes = async (event) => {
    event.preventDefault();
    if (!mfaCurrentPassword || !mfaFactorCode.trim()) {
      notify("error", "Enter your current password and an authenticator or recovery code.");
      return;
    }
    setMfaBusy(true);
    try {
      const result = await rotateMfaRecoveryCodes(getMfaFactorPayload());
      setMfaRecoveryCodes(result?.recoveryCodes || []);
      setMfaRecoveryCodesRemaining(result?.recoveryCodes?.length || 0);
      setMfaCurrentPassword("");
      setMfaFactorCode("");
      notify("success", "Recovery codes rotated. Save the new codes and discard any previous set.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setMfaBusy(false);
    }
  };

  const handleDownloadBackup = async () => {
    try {
      await exportWorkspaceBackup();
      notify("success", "Workspace JSON backup downloaded.");
    } catch (err) {
      notify("error", err.message);
    }
  };

  const handleBackupFileSelected = async (e) => {
    const file = e.target.files?.[0];
    if (!file) return;
    try {
      const text = await file.text();
      setRestoreJsonText(text);
      notify("info", `Loaded backup file "${file.name}". Review and click Restore Backup.`);
    } catch {
      notify("error", "Failed to read selected JSON file.");
    } finally {
      e.target.value = "";
    }
  };

  const handleRestoreBackup = async () => {
    if (!restoreJsonText.trim()) {
      notify("error", "Select or paste a JSON backup file before restoring.");
      return;
    }
    let parsed;
    try {
      parsed = JSON.parse(restoreJsonText);
    } catch {
      notify("error", "Backup content is not valid JSON.");
      return;
    }
    setImporting(true);
    try {
      const result = await importWorkspaceBackup(parsed);
      setImportResult(result);
      if (onWorkspaceReset) await onWorkspaceReset();
      notify("success", "Workspace backup imported successfully.");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setImporting(false);
    }
  };

  const handleRunCleanup = async () => {
    setCleaningRetention(true);
    try {
      const result = await runRetentionCleanup();
      setCleanupResult(result);
      if (onWorkspaceReset) await onWorkspaceReset();
      notify(
        "success",
        `Cleanup complete: ${result.jobsMarkedStale} marked stale, ${result.jobPostingsDeleted} expired jobs deleted.`
      );
    } catch (err) {
      notify("error", err.message);
    } finally {
      setCleaningRetention(false);
    }
  };

  const handleConfirmReset = async (phrase) => {
    setResetting(true);
    try {
      const result = await resetWorkspace(true, phrase);
      setResetModalOpen(false);
      if (onWorkspaceReset) await onWorkspaceReset();
      await loadSettingsAndSecurity();
      notify(
        "success",
        `All local workspace data cleared (${result?.deletedFilesCount ?? 0} resume files removed).`
      );
    } catch (err) {
      notify("error", err.message);
    } finally {
      setResetting(false);
    }
  };

  const handleDeleteAccount = async (e) => {
    e.preventDefault();
    if (!deleteAccountPassword) {
      notify("error", "Enter your current password to delete your account.");
      return;
    }
    if (deleteAccountPhrase !== "DELETE MY ACCOUNT") {
      notify("error", "Type DELETE MY ACCOUNT exactly to confirm deletion.");
      return;
    }
    setDeletingAccount(true);
    try {
      await deleteAccount({
        currentPassword: deleteAccountPassword,
        confirmationPhrase: deleteAccountPhrase
      });
      notify("success", "Account and workspace permanently deleted.");
      if (typeof window !== "undefined") window.location.assign("/");
    } catch (err) {
      notify("error", err.message);
    } finally {
      setDeletingAccount(false);
    }
  };

  if (loading && !settings) {
    return <LoadingState message="Loading workspace settings…" />;
  }

  return (
    <div className="view-stack" data-testid="view-settings">
      <ErrorBanner message={error} onRetry={loadSettingsAndSecurity} />

      <div className="two-col-grid">
        {/* Matching Weights & Retention */}
        <section className="panel" aria-labelledby="matching-settings-heading">
          <h2 id="matching-settings-heading">Matching Weights & Retention</h2>
          <p className="hint">
            Tune deterministic matching weights (total current sum:{" "}
            <strong>{weightSum}</strong>) and automated stale/retention policies.
          </p>

          <form onSubmit={handleSaveSettings} className="view-stack-sm">
            <div className="form-grid">
              <label className="field">
                Required Skills Weight
                <input
                  type="number"
                  min="0"
                  max="100"
                  className="control"
                  value={weights.requiredSkillWeight}
                  onChange={(e) =>
                    setWeights((w) => ({
                      ...w,
                      requiredSkillWeight: Number(e.target.value)
                    }))
                  }
                  data-testid="weight-required-input"
                />
              </label>
              <label className="field">
                Preferred Skills Weight
                <input
                  type="number"
                  min="0"
                  max="100"
                  className="control"
                  value={weights.preferredSkillWeight}
                  onChange={(e) =>
                    setWeights((w) => ({
                      ...w,
                      preferredSkillWeight: Number(e.target.value)
                    }))
                  }
                />
              </label>
              <label className="field">
                Experience Weight
                <input
                  type="number"
                  min="0"
                  max="100"
                  className="control"
                  value={weights.experienceWeight}
                  onChange={(e) =>
                    setWeights((w) => ({
                      ...w,
                      experienceWeight: Number(e.target.value)
                    }))
                  }
                />
              </label>
              <label className="field">
                Title Relevance Weight
                <input
                  type="number"
                  min="0"
                  max="100"
                  className="control"
                  value={weights.titleWeight}
                  onChange={(e) =>
                    setWeights((w) => ({
                      ...w,
                      titleWeight: Number(e.target.value)
                    }))
                  }
                />
              </label>
              <label className="field">
                Location Weight
                <input
                  type="number"
                  min="0"
                  max="100"
                  className="control"
                  value={weights.locationWeight}
                  onChange={(e) =>
                    setWeights((w) => ({
                      ...w,
                      locationWeight: Number(e.target.value)
                    }))
                  }
                />
              </label>
              <label className="field">
                Remote / Work Mode Weight
                <input
                  type="number"
                  min="0"
                  max="100"
                  className="control"
                  value={weights.remoteWeight}
                  onChange={(e) =>
                    setWeights((w) => ({
                      ...w,
                      remoteWeight: Number(e.target.value)
                    }))
                  }
                />
              </label>
              <label className="field">
                Employment Type Weight
                <input
                  type="number"
                  min="0"
                  max="100"
                  className="control"
                  value={weights.employmentTypeWeight}
                  onChange={(e) =>
                    setWeights((w) => ({
                      ...w,
                      employmentTypeWeight: Number(e.target.value)
                    }))
                  }
                />
              </label>
              <label className="field">
                Default Minimum Score Filter (%)
                <input
                  type="number"
                  min="0"
                  max="100"
                  className="control"
                  value={weights.minimumScoreFilter}
                  onChange={(e) =>
                    setWeights((w) => ({
                      ...w,
                      minimumScoreFilter: Number(e.target.value)
                    }))
                  }
                />
              </label>
            </div>

            <div className="form-grid">
              <label className="field">
                Retention Days (1–3650)
                <input
                  type="number"
                  min="1"
                  max="3650"
                  className="control"
                  value={retentionDays}
                  onChange={(e) => setRetentionDays(Number(e.target.value))}
                />
              </label>
              <label className="field">
                Auto-Mark Stale After Days (1–365)
                <input
                  type="number"
                  min="1"
                  max="365"
                  className="control"
                  value={autoMarkStaleAfterDays}
                  onChange={(e) => setAutoMarkStaleAfterDays(Number(e.target.value))}
                />
              </label>
            </div>

            <label className="inline-check">
              <input
                type="checkbox"
                checked={preferInteractionsApi}
                onChange={(e) => setPreferInteractionsApi(e.target.checked)}
              />
              Prefer Gemini Interactions API (recommended)
            </label>

            <button
              type="submit"
              className="btn"
              disabled={savingSettings}
              data-testid="save-settings-btn"
            >
              {savingSettings ? "Saving…" : "Save Settings"}
            </button>
          </form>
        </section>

        {/* Workspace Security */}
        <section className="panel" aria-labelledby="security-heading">
          <h2 id="security-heading">Workspace Security & API Key</h2>
          {account ? (
            <div className="info-box" data-testid="signed-in-account-box">
              <strong>Signed-in Account:</strong> {account.email}
              <div className="subtle small-text">Email status: {account.emailVerifiedAtUtc ? "Verified" : "Pending verification"}</div>
              <div className="subtle small-text">Workspace ID: {account.workspaceId}</div>
            </div>
          ) : (
            <p className="hint">
              {authenticationRequired
                ? "Sign in with your candidate account to manage Chrome extension keys and passwords."
                : "Running in local compatibility mode (APPLYMATE_REQUIRE_AUTHENTICATION=false). Extension key generation and password management become active when account authentication is enabled."}
            </p>
          )}
          <p className="hint">
            Your candidate account is isolated from other workspaces. Generate a workspace-scoped key when connecting the Chrome extension; only a hash is stored by the API.
          </p>
          <div className="actions">
            <button type="button" className="btn secondary" onClick={handleGenerateExtensionKey} disabled={generatingExtensionKey}>
              {generatingExtensionKey ? "Generating…" : "Generate Chrome Extension Key"}
            </button>
          </div>
          {generatedExtensionKey && (
            <div className="view-stack-sm">
              <label className="field">
                New extension key — copy it now
                <textarea className="control" rows={3} readOnly value={generatedExtensionKey} />
              </label>
              <div className="actions">
                <button type="button" className="btn secondary" onClick={() => navigator.clipboard?.writeText(generatedExtensionKey).then(() => notify("success", "Extension key copied."), () => notify("error", "Clipboard access was blocked."))}>
                  Copy extension key
                </button>
              </div>
              <p className="hint">Paste this key into the ApplyMate Chrome extension settings. It is shown only once; generating another key invalidates it.</p>
            </div>
          )}

          <label className="field">
            Workspace API Key (optional)
            <input
              type="password"
              className="control"
              value={apiKeyInput}
              onChange={(e) => setApiKeyInput(e.target.value)}
              placeholder="Optional workspace key"
              data-testid="workspace-api-key-input"
            />
          </label>
          <div className="actions">
            <button
              type="button"
              className="btn secondary"
              onClick={handleSaveApiKey}
              data-testid="save-api-key-btn"
            >
              Save API Key
            </button>
            <button
              type="button"
              className="btn ghost"
              onClick={() => {
                setApiKeyInput("");
                setStoredApiKey("");
                if (onAuthKeyChanged) onAuthKeyChanged();
                notify("info", "API key cleared.");
              }}
            >
              Clear
            </button>
          </div>

          <div className="divider" />
          <div className="view-stack-sm" data-testid="mfa-settings-section">
            <h3>Authenticator-app MFA</h3>
            <p className="hint">
              Add a second sign-in factor with a compatible authenticator app. Your secret is encrypted before it is stored; recovery codes are shown once and can each be used only once.
            </p>

            {!account && (
              <p className="hint">Sign in with a candidate account to configure authenticator MFA.</p>
            )}

            {account && !mfaAvailable && (
              <p className="warning-text" role="status" data-testid="mfa-unavailable">
                MFA is not configured on this server. The administrator must set APPLYMATE_MFA_ENCRYPTION_KEY to a stable Base64-encoded 32-byte key before candidates can enable MFA.
              </p>
            )}

            {account && mfaAvailable && !mfaEnabled && !mfaSetup && (
              <form className="view-stack-sm" onSubmit={handleBeginMfaEnrollment}>
                <label className="field">
                  Current password to begin setup
                  <input
                    className="control"
                    type="password"
                    autoComplete="current-password"
                    value={mfaCurrentPassword}
                    onChange={(e) => setMfaCurrentPassword(e.target.value)}
                    required
                    maxLength={256}
                    data-testid="mfa-current-password"
                  />
                </label>
                <button type="submit" className="btn secondary" disabled={mfaBusy || !mfaCurrentPassword} data-testid="mfa-begin-btn">
                  {mfaBusy ? "Preparing…" : "Set up authenticator app"}
                </button>
              </form>
            )}

            {account && mfaSetup && (
              <div className="info-box view-stack-sm" data-testid="mfa-enrollment-panel">
                <strong>1. Add ApplyMate to your authenticator app</strong>
                <p className="hint">Scan the provisioning URI when your authenticator supports it, or enter this secret manually. This setup expires at {formatDateTime(mfaSetup.expiresAtUtc)}.</p>
                <label className="field">
                  Manual setup key
                  <textarea className="control" rows={2} readOnly value={mfaSetup.manualEntryKey} data-testid="mfa-manual-key" />
                </label>
                <p className="small-text">
                  <a href={mfaSetup.authenticatorUri}>Open authenticator setup link</a>
                </p>
                <strong>2. Confirm ownership</strong>
                <form className="view-stack-sm" onSubmit={handleEnableMfa}>
                  <label className="field">
                    Six-digit authenticator code
                    <input
                      className="control"
                      value={mfaSetupCode}
                      onChange={(e) => setMfaSetupCode(e.target.value)}
                      autoComplete="one-time-code"
                      inputMode="numeric"
                      pattern="[0-9]{6}"
                      minLength={6}
                      maxLength={6}
                      required
                      data-testid="mfa-setup-code"
                    />
                  </label>
                  <button type="submit" className="btn" disabled={mfaBusy || !/^\d{6}$/.test(mfaSetupCode.trim())} data-testid="mfa-enable-btn">
                    {mfaBusy ? "Verifying…" : "Enable MFA"}
                  </button>
                </form>
              </div>
            )}

            {account && mfaEnabled && (
              <div className="view-stack-sm" data-testid="mfa-enabled-panel">
                <p className="success-text" role="status">
                  Authenticator MFA is enabled. {mfaRecoveryCodesRemaining} recovery codes remain unused.
                </p>
                <form className="view-stack-sm" onSubmit={handleRotateMfaRecoveryCodes}>
                  <label className="field">
                    Current password
                    <input
                      className="control"
                      type="password"
                      autoComplete="current-password"
                      value={mfaCurrentPassword}
                      onChange={(e) => setMfaCurrentPassword(e.target.value)}
                      required
                      maxLength={256}
                      data-testid="mfa-action-password"
                    />
                  </label>
                  <label className="field">
                    Authenticator code or unused recovery code
                    <input
                      className="control"
                      value={mfaFactorCode}
                      onChange={(e) => setMfaFactorCode(e.target.value)}
                      autoComplete="one-time-code"
                      autoCapitalize="characters"
                      maxLength={40}
                      required
                      data-testid="mfa-action-code"
                    />
                  </label>
                  <div className="actions">
                    <button type="submit" className="btn secondary" disabled={mfaBusy || !mfaCurrentPassword || !mfaFactorCode.trim()} data-testid="mfa-rotate-codes-btn">
                      {mfaBusy ? "Updating…" : "Replace recovery codes"}
                    </button>
                    <button type="button" className="btn danger" disabled={mfaBusy || !mfaCurrentPassword || !mfaFactorCode.trim()} onClick={handleDisableMfa} data-testid="mfa-disable-btn">
                      Disable MFA
                    </button>
                  </div>
                </form>
              </div>
            )}

            {mfaRecoveryCodes.length > 0 && (
              <div className="info-box view-stack-sm" data-testid="mfa-recovery-codes">
                <strong>Save these recovery codes now</strong>
                <p className="hint">Each code works once. This list will not be displayed again after you leave this screen. Keep it somewhere private and separate from your password.</p>
                <textarea className="control" rows={6} readOnly value={mfaRecoveryCodes.join("\n")} />
                <button
                  type="button"
                  className="btn secondary"
                  onClick={() => navigator.clipboard?.writeText(mfaRecoveryCodes.join("\n")).then(() => notify("success", "Recovery codes copied."), () => notify("error", "Clipboard access was blocked."))}
                >
                  Copy recovery codes
                </button>
              </div>
            )}
          </div>

          <div className="divider" />
          <div className="view-stack-sm">
            <h3>Change account password</h3>
            <p className="hint">
              Your current password is required. Changing it signs out other browser sessions and revokes the existing Chrome extension key.
            </p>
            <form className="view-stack-sm" onSubmit={handleChangePassword}>
              <label className="field">
                Current password
                <input
                  className="control"
                  type="password"
                  autoComplete="current-password"
                  value={currentPassword}
                  onChange={(e) => setCurrentPassword(e.target.value)}
                  required
                  maxLength={256}
                  data-testid="change-password-current"
                />
              </label>
              <label className="field">
                New password
                <input
                  className="control"
                  type="password"
                  autoComplete="new-password"
                  value={newPassword}
                  onChange={(e) => setNewPassword(e.target.value)}
                  required
                  minLength={12}
                  maxLength={256}
                  data-testid="change-password-new"
                />
              </label>
              <label className="field">
                Confirm new password
                <input
                  className="control"
                  type="password"
                  autoComplete="new-password"
                  value={confirmNewPassword}
                  onChange={(e) => setConfirmNewPassword(e.target.value)}
                  required
                  minLength={12}
                  maxLength={256}
                  data-testid="change-password-confirm"
                />
              </label>
              <button
                type="submit"
                className="btn"
                disabled={changingPassword || !currentPassword || !newPassword || !confirmNewPassword}
                data-testid="change-password-btn"
              >
                {changingPassword ? "Updating…" : "Update password"}
              </button>
            </form>
          </div>

          {account && (
            <>
              <div className="divider" />
              <div className="view-stack-sm" data-testid="delete-account-section">
                <h3 className="danger-text">Delete Candidate Account &amp; Workspace</h3>
                <p className="hint">
                  Permanently deletes your login account, candidate profile, uploaded resumes, tailored exports, discovered jobs, applications, and interview prep data.
                </p>
                <form className="view-stack-sm" onSubmit={handleDeleteAccount}>
                  <label className="field">
                    Current password
                    <input
                      className="control"
                      type="password"
                      autoComplete="current-password"
                      value={deleteAccountPassword}
                      onChange={(e) => setDeleteAccountPassword(e.target.value)}
                      required
                      maxLength={256}
                      data-testid="delete-account-password"
                    />
                  </label>
                  <label className="field">
                    Type DELETE MY ACCOUNT to confirm
                    <input
                      className="control"
                      value={deleteAccountPhrase}
                      onChange={(e) => setDeleteAccountPhrase(e.target.value)}
                      placeholder="DELETE MY ACCOUNT"
                      required
                      data-testid="delete-account-phrase"
                    />
                  </label>
                  <button
                    type="submit"
                    className="btn danger"
                    disabled={
                      deletingAccount ||
                      !deleteAccountPassword ||
                      deleteAccountPhrase !== "DELETE MY ACCOUNT"
                    }
                    data-testid="delete-account-btn"
                  >
                    {deletingAccount ? "Deleting Account…" : "Permanently Delete Account"}
                  </button>
                </form>
              </div>
            </>
          )}

          {securityInfo && (
            <div className="info-box" style={{ marginTop: 16 }}>
              <strong>Backend Security Snapshot</strong>
              <ul className="compact-bullets">
                <li>Local-only mode: {String(securityInfo.localOnlyMode)}</li>
                <li>
                  Account Auth Required:{" "}
                  <strong>{String(securityInfo.authenticationRequired ?? false)}</strong>
                </li>
                <li>
                  Workspace Auth Enabled:{" "}
                  <strong>{String(securityInfo.workspaceAuthEnabled)}</strong>
                </li>
                <li>
                  Gemini Configured:{" "}
                  <strong>{String(securityInfo.gemini?.configured)}</strong> (
                  {securityInfo.gemini?.model || "—"})
                </li>
                {securityInfo.jobDiscovery && (
                  <li>
                    India Feeds &amp; Auto Sync: Adzuna={String(securityInfo.jobDiscovery.adzunaConfigured)} · Jooble={String(securityInfo.jobDiscovery.joobleConfigured)} · Auto={String(securityInfo.jobDiscovery.automaticEnabled)} ({securityInfo.jobDiscovery.intervalMinutes}m)
                  </li>
                )}
                <li>Environment: {securityInfo.environment}</li>
              </ul>
            </div>
          )}
        </section>
      </div>

      {/* Data Management: Export, Restore, Cleanup, Reset */}
      <section className="panel" aria-labelledby="data-mgmt-heading">
        <h2 id="data-mgmt-heading">Data Management, Backup & Reset</h2>
        <p className="hint">
          Export all local profile, resume metadata, jobs, applications, and interview prep as JSON, restore a backup, clean expired postings, or reset the workspace.
        </p>

        <div className="actions" style={{ marginBottom: 18 }}>
          <button
            type="button"
            className="btn secondary"
            onClick={handleDownloadBackup}
            data-testid="download-backup-btn"
          >
            Download Backup JSON
          </button>
          <button
            type="button"
            className="btn secondary"
            onClick={handleRunCleanup}
            disabled={cleaningRetention}
            data-testid="run-cleanup-btn"
          >
            {cleaningRetention ? "Cleaning…" : "Run Retention Cleanup"}
          </button>
          <button
            type="button"
            className="btn danger"
            onClick={() => setResetModalOpen(true)}
            data-testid="open-reset-modal-btn"
          >
            Reset All Local Data
          </button>
        </div>

        {cleanupResult && (
          <div className="info-box" style={{ marginBottom: 16 }}>
            <strong>Retention Cleanup Results:</strong> {cleanupResult.jobsMarkedStale} job(s) marked stale ·{" "}
            {cleanupResult.jobPostingsDeleted} expired posting(s) deleted ·{" "}
            {cleanupResult.aiUsageLogsDeleted} old AI log(s) deleted (cutoff:{" "}
            {formatDateTime(cleanupResult.retentionCutoffUtc)}).
          </div>
        )}

        <div className="entry-card">
          <h3>Restore Workspace Backup JSON</h3>
          <label className="field">
            Upload Backup File (.json)
            <input
              type="file"
              accept=".json,application/json"
              className="control"
              onChange={handleBackupFileSelected}
            />
          </label>
          <label className="field">
            Or Paste Backup JSON
            <textarea
              className="control mono-textarea"
              rows={5}
              value={restoreJsonText}
              onChange={(e) => setRestoreJsonText(e.target.value)}
              placeholder='{"schemaVersion":"1.0", ...}'
              data-testid="restore-json-input"
            />
          </label>
          <button
            type="button"
            className="btn"
            onClick={handleRestoreBackup}
            disabled={importing}
            data-testid="restore-backup-btn"
          >
            {importing ? "Importing…" : "Restore Backup JSON"}
          </button>

          {importResult && (
            <div className="info-box" style={{ marginTop: 12 }}>
              <strong>Backup Restored:</strong> Sources +{importResult.jobSourcesUpserted} ·
              Resumes +{importResult.resumesUpserted} · Jobs +{importResult.jobPostingsUpserted} ·
              Applications +{importResult.applicationsUpserted} · Prep +{importResult.interviewPrepItemsUpserted}
            </div>
          )}
        </div>
      </section>

      <ConfirmModal
        open={resetModalOpen}
        title="Reset All Local Data?"
        description="This permanently deletes your candidate profile, uploaded resumes, tailored resumes, job sources, discovered jobs, applications, tasks, and interview prep data from local storage."
        confirmLabel="Permanently Delete Everything"
        tone="danger"
        requirePhrase="DELETE ALL LOCAL DATA"
        busy={resetting}
        onConfirm={handleConfirmReset}
        onCancel={() => setResetModalOpen(false)}
      />
    </div>
  );
}
