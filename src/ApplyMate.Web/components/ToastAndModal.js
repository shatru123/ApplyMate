"use client";

import { useEffect, useId, useState } from "react";

export function ToastContainer({ toasts = [], onDismiss }) {
  if (!toasts.length) return null;

  return (
    <div className="toast-stack" aria-live="polite" aria-label="Notifications">
      {toasts.map((toast) => (
        <div
          key={toast.id}
          role={toast.tone === "error" ? "alert" : "status"}
          className={`toast toast-${toast.tone || "info"}`}
          data-testid={`toast-${toast.tone || "info"}`}
        >
          <div className="toast-content">
            {toast.title && <strong className="toast-title">{toast.title}</strong>}
            <span className="toast-message">{toast.message}</span>
          </div>
          <button
            type="button"
            className="toast-close"
            onClick={() => onDismiss(toast.id)}
            aria-label="Dismiss notification"
          >
            ✕
          </button>
        </div>
      ))}
    </div>
  );
}

export function ConfirmModal({
  open,
  title,
  description,
  confirmLabel = "Confirm",
  cancelLabel = "Cancel",
  tone = "primary",
  requirePhrase = "",
  busy = false,
  onConfirm,
  onCancel,
  children
}) {
  const titleId = useId();
  const descId = useId();
  const [phraseInput, setPhraseInput] = useState("");

  useEffect(() => {
    if (!open) {
      setPhraseInput("");
      return;
    }
    const handleKeyDown = (event) => {
      if (event.key === "Escape" && !busy) {
        onCancel();
      }
    };
    window.addEventListener("keydown", handleKeyDown);
    return () => window.removeEventListener("keydown", handleKeyDown);
  }, [open, busy, onCancel]);

  if (!open) return null;

  const phraseMatches = !requirePhrase || phraseInput.trim() === requirePhrase;

  return (
    <div
      className="modal-backdrop"
      role="presentation"
      onClick={(e) => {
        if (e.target === e.currentTarget && !busy) onCancel();
      }}
    >
      <div
        className="modal-card"
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        aria-describedby={description ? descId : undefined}
        data-testid="confirm-modal"
      >
        <div className="modal-header">
          <h3 id={titleId}>{title}</h3>
          <button
            type="button"
            className="btn-icon"
            onClick={onCancel}
            disabled={busy}
            aria-label="Close modal"
          >
            ✕
          </button>
        </div>
        {description && (
          <p id={descId} className="modal-description">
            {description}
          </p>
        )}
        {children}
        {requirePhrase && (
          <label className="field">
            Type <code>{requirePhrase}</code> to confirm
            <input
              type="text"
              className="control"
              value={phraseInput}
              onChange={(e) => setPhraseInput(e.target.value)}
              placeholder={requirePhrase}
              autoFocus
              data-testid="confirm-phrase-input"
            />
          </label>
        )}
        <div className="modal-actions">
          <button
            type="button"
            className="btn secondary"
            onClick={onCancel}
            disabled={busy}
            data-testid="modal-cancel-btn"
          >
            {cancelLabel}
          </button>
          <button
            type="button"
            className={`btn ${tone === "danger" ? "danger" : ""}`}
            onClick={() => onConfirm(phraseInput)}
            disabled={busy || !phraseMatches}
            data-testid="modal-confirm-btn"
          >
            {busy ? "Working…" : confirmLabel}
          </button>
        </div>
      </div>
    </div>
  );
}

export function TextPreviewModal({ open, title, subtitle, content, onClose, children }) {
  const titleId = useId();

  useEffect(() => {
    if (!open) return;
    const handleKeyDown = (event) => {
      if (event.key === "Escape") onClose();
    };
    window.addEventListener("keydown", handleKeyDown);
    return () => window.removeEventListener("keydown", handleKeyDown);
  }, [open, onClose]);

  if (!open) return null;

  return (
    <div
      className="modal-backdrop"
      role="presentation"
      onClick={(e) => {
        if (e.target === e.currentTarget) onClose();
      }}
    >
      <div
        className="modal-card modal-wide"
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        data-testid="preview-modal"
      >
        <div className="modal-header">
          <div>
            <h3 id={titleId}>{title}</h3>
            {subtitle && <p className="subtle small-text">{subtitle}</p>}
          </div>
          <button
            type="button"
            className="btn-icon"
            onClick={onClose}
            aria-label="Close preview"
          >
            ✕
          </button>
        </div>
        {children}
        {content !== undefined && (
          <pre className="code-preview">{content || "No extracted text available."}</pre>
        )}
        <div className="modal-actions">
          <button type="button" className="btn secondary" onClick={onClose}>
            Close
          </button>
        </div>
      </div>
    </div>
  );
}

export function LoadingState({ message = "Loading workspace data…" }) {
  return (
    <div className="state-box" role="status" aria-live="polite" data-testid="loading-state">
      <span className="spinner" aria-hidden="true" />
      <span>{message}</span>
    </div>
  );
}

export function EmptyState({ title = "Nothing here yet", description, action }) {
  return (
    <div className="empty-state" data-testid="empty-state">
      <h4>{title}</h4>
      {description && <p>{description}</p>}
      {action && <div className="empty-action">{action}</div>}
    </div>
  );
}

export function ErrorBanner({ message, onRetry }) {
  if (!message) return null;
  return (
    <div className="error-banner" role="alert" data-testid="error-banner">
      <div>
        <strong>Something went wrong</strong>
        <p>{message}</p>
      </div>
      {onRetry && (
        <button type="button" className="btn secondary" onClick={onRetry}>
          Retry
        </button>
      )}
    </div>
  );
}
