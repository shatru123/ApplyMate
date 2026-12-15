"use client";

import { useEffect, useState } from "react";
import {
  getAuthStatus,
  getCurrentAccount,
  loginAccount,
  registerAccount
} from "../lib/api";
import WorkspaceShell from "./WorkspaceShell";

export default function AuthGate() {
  const [phase, setPhase] = useState("loading");
  const [authenticationRequired, setAuthenticationRequired] = useState(false);
  const [account, setAccount] = useState(null);
  const [mode, setMode] = useState("register");
  const [fullName, setFullName] = useState("");
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [confirmPassword, setConfirmPassword] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState("");

  useEffect(() => {
    let active = true;
    (async () => {
      try {
        const status = await getAuthStatus();
        if (!active) return;
        setAuthenticationRequired(Boolean(status?.authenticationRequired));
        try {
          const current = await getCurrentAccount();
          if (active && current?.userId) {
            setAccount(current);
            setPhase("workspace");
            return;
          }
        } catch {
          // An unauthenticated request is expected before sign-in.
        }
        if (active) setPhase(status?.authenticationRequired ? "auth" : "workspace");
      } catch (err) {
        if (!active) return;
        setError(err.message || "Unable to connect to ApplyMate.");
        setPhase("error");
      }
    })();
    return () => { active = false; };
  }, []);

  const submit = async (event) => {
    event.preventDefault();
    setError("");
    if (mode === "register" && password !== confirmPassword) {
      setError("Password and confirmation do not match.");
      return;
    }
    setSubmitting(true);
    try {
      const payload = mode === "register"
        ? { fullName: fullName.trim(), email: email.trim(), password }
        : { email: email.trim(), password };
      const current = mode === "register"
        ? await registerAccount(payload)
        : await loginAccount(payload);
      setAccount(current);
      setPhase("workspace");
    } catch (err) {
      setError(err.message || "Unable to authenticate.");
    } finally {
      setSubmitting(false);
    }
  };

  if (phase === "loading") {
    return <main className="auth-page"><section className="panel auth-panel"><p>Checking your ApplyMate workspace…</p></section></main>;
  }

  if (phase === "error") {
    return (
      <main className="auth-page">
        <section className="panel auth-panel">
          <h1>ApplyMate AI</h1>
          <p className="error-text">{error}</p>
          <button className="btn" onClick={() => window.location.reload()}>Retry connection</button>
        </section>
      </main>
    );
  }

  if (!authenticationRequired || account) {
    return (
      <WorkspaceShell
        key={account?.workspaceId || "local-workspace"}
        account={account}
        authenticationRequired={authenticationRequired}
      />
    );
  }

  return (
    <main className="auth-page" data-testid="auth-gate">
      <section className="panel auth-panel" aria-labelledby="auth-heading">
        <div className="auth-brand">
          <span className="auth-mark">AM</span>
          <div>
            <h1 id="auth-heading">ApplyMate AI</h1>
            <p className="hint">Your personal job-search workspace</p>
          </div>
        </div>
        <h2>{mode === "register" ? "Create your candidate account" : "Welcome back"}</h2>
        <p className="hint">
          {mode === "register"
            ? "Create a private workspace for your resume, skills, job matches and applications."
            : "Sign in to continue to your candidate workspace."}
        </p>
        <form className="view-stack" onSubmit={submit}>
          {mode === "register" && (
            <label className="field">
              Full name
              <input className="control" value={fullName} onChange={(e) => setFullName(e.target.value)} autoComplete="name" required maxLength={200} data-testid="auth-fullname-input" />
            </label>
          )}
          <label className="field">
            Email address
            <input className="control" type="email" value={email} onChange={(e) => setEmail(e.target.value)} autoComplete="email" required maxLength={254} data-testid="auth-email-input" />
          </label>
          <label className="field">
            Password
            <input className="control" type="password" value={password} onChange={(e) => setPassword(e.target.value)} autoComplete={mode === "register" ? "new-password" : "current-password"} required minLength={mode === "register" ? 12 : 1} maxLength={256} data-testid="auth-password-input" />
            {mode === "register" && <span className="hint">Use at least 12 characters.</span>}
          </label>
          {mode === "register" && (
            <label className="field">
              Confirm password
              <input className="control" type="password" value={confirmPassword} onChange={(e) => setConfirmPassword(e.target.value)} autoComplete="new-password" required minLength={12} maxLength={256} data-testid="auth-confirm-password-input" />
            </label>
          )}
          {error && <p className="error-text" role="alert" data-testid="auth-error">{error}</p>}
          <button className="btn" type="submit" disabled={submitting} data-testid="auth-submit-btn">
            {submitting ? "Please wait…" : mode === "register" ? "Create account" : "Sign in"}
          </button>
        </form>
        <p className="auth-switch">
          {mode === "register" ? "Already have an account?" : "New to ApplyMate?"}{" "}
          <button className="link-button" type="button" onClick={() => { setError(""); setConfirmPassword(""); setMode(mode === "register" ? "login" : "register"); }} data-testid="auth-mode-switch">
            {mode === "register" ? "Sign in" : "Create an account"}
          </button>
        </p>
        <p className="hint auth-footnote">
          Your candidate profile, resumes, discovered jobs and application records are stored in a workspace isolated from other accounts.
        </p>
      </section>
    </main>
  );
}
