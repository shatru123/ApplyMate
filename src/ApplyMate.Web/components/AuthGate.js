"use client";

import { useEffect, useState } from "react";
import {
  getAuthStatus,
  getCurrentAccount,
  loginAccount,
  registerAccount,
  resendEmailVerification,
  requestPasswordReset,
  resetPassword,
  verifyEmail
} from "../lib/api";
import WorkspaceShell from "./WorkspaceShell";

export default function AuthGate() {
  const [phase, setPhase] = useState("loading");
  const [authenticationRequired, setAuthenticationRequired] = useState(false);
  const [emailDeliveryConfigured, setEmailDeliveryConfigured] = useState(true);
  const [account, setAccount] = useState(null);
  const [mode, setMode] = useState("register");
  const [fullName, setFullName] = useState("");
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [confirmPassword, setConfirmPassword] = useState("");
  const [resetToken, setResetToken] = useState("");
  const [mfaChallenge, setMfaChallenge] = useState(false);
  const [mfaCode, setMfaCode] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");

  useEffect(() => {
    let active = true;
    const clearActionQuery = () => {
      window.history.replaceState({}, "", window.location.pathname);
    };

    (async () => {
      try {
        const params = new URLSearchParams(window.location.search);
        const verificationToken = params.get("verifyEmail");
        const passwordResetToken = params.get("resetPassword");

        if (verificationToken) {
          setAuthenticationRequired(true);
          try {
            const current = await verifyEmail(verificationToken);
            clearActionQuery();
            if (active && current?.userId) {
              setAccount(current);
              setPhase("workspace");
            }
          } catch (err) {
            clearActionQuery();
            if (active) {
              setMode("verification");
              setEmail("");
              setError(err.message || "This verification link is invalid or expired.");
              setPhase("auth");
            }
          }
          return;
        }

        if (passwordResetToken) {
          setAuthenticationRequired(true);
          setResetToken(passwordResetToken);
          setMode("reset");
          clearActionQuery();
          if (active) setPhase("auth");
          return;
        }

        const status = await getAuthStatus();
        if (!active) return;
        setAuthenticationRequired(Boolean(status?.authenticationRequired));
        setEmailDeliveryConfigured(Boolean(status?.registrationEnabled));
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

  const switchMode = (nextMode) => {
    setError("");
    setNotice("");
    setPassword("");
    setConfirmPassword("");
    setMfaChallenge(false);
    setMfaCode("");
    setMode(nextMode);
  };

  const submit = async (event) => {
    event.preventDefault();
    setError("");
    setNotice("");

    if (mode === "register" && password !== confirmPassword) {
      setError("Password and confirmation do not match.");
      return;
    }
    if (mode === "reset" && password !== confirmPassword) {
      setError("New password and confirmation do not match.");
      return;
    }

    setSubmitting(true);
    try {
      if (mode === "register") {
        const result = await registerAccount({
          fullName: fullName.trim(),
          email: email.trim(),
          password
        });
        setEmail(result?.email || email.trim());
        setPassword("");
        setConfirmPassword("");
        setMode("verification");
        setNotice(result?.message || "Check your inbox for a verification link.");
        return;
      }

      if (mode === "login") {
        const payload = { email: email.trim(), password };
        if (mfaChallenge && mfaCode.trim()) {
          if (/^\d{6}$/.test(mfaCode.trim())) payload.totpCode = mfaCode.trim();
          else payload.recoveryCode = mfaCode.trim();
        }
        const current = await loginAccount(payload);
        setMfaChallenge(false);
        setMfaCode("");
        setAccount(current);
        setPhase("workspace");
        return;
      }

      if (mode === "forgot") {
        const result = await requestPasswordReset(email.trim());
        setNotice(result?.message || "If a verified account exists for that address, password reset instructions will be sent.");
        return;
      }

      if (mode === "reset") {
        await resetPassword(resetToken, password);
        setPassword("");
        setConfirmPassword("");
        setResetToken("");
        setMode("login");
        setNotice("Your password has been reset. Sign in with your new password.");
      }
    } catch (err) {
      if (mode === "login" && ["MFA_REQUIRED", "MFA_INVALID", "MFA_LOCKED"].includes(err.code)) {
        setMfaChallenge(true);
        if (err.code === "MFA_REQUIRED") {
          setNotice("Enter the six-digit code from your authenticator app, or use one of your unused recovery codes.");
        } else {
          setError(err.code === "MFA_LOCKED"
            ? "Too many invalid codes. Account sign-in is temporarily locked for 10 minutes."
            : "The authenticator or recovery code is invalid or has already been used. Try another code.");
        }
      } else if (mode === "login" && err.code === "EMAIL_NOT_VERIFIED") {
        setMode("verification");
        setNotice("Verify your email address before signing in. You can request a new link below.");
      } else if (mode === "register" && err.code === "EMAIL_DELIVERY_FAILED") {
        setMode("verification");
        setNotice("Your account was created, but the email could not be delivered. Check the mail configuration and request another verification link.");
      } else {
        setError(err.message || "Unable to complete the account request.");
      }
    } finally {
      setSubmitting(false);
    }
  };

  const resendVerification = async (event) => {
    event.preventDefault();
    setSubmitting(true);
    setError("");
    setNotice("");
    try {
      const result = await resendEmailVerification(email.trim());
      setNotice(result?.message || "If the address belongs to an unverified account, a verification email will be sent.");
    } catch (err) {
      setError(err.message || "Unable to request a verification email.");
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

  const headings = {
    register: "Create your candidate account",
    login: mfaChallenge ? "Two-step verification" : "Welcome back",
    verification: "Verify your email address",
    forgot: "Reset your password",
    reset: "Choose a new password"
  };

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
        <h2>{headings[mode]}</h2>
        <p className="hint">
          {mode === "register" && "Create a private workspace for your resume, skills, job matches and applications."}
          {mode === "login" && (mfaChallenge ? "Your account has authenticator MFA enabled. Enter an authenticator code or a one-time recovery code." : "Sign in to continue to your candidate workspace.")}
          {mode === "verification" && "A verified email address is required before your candidate workspace can be opened."}
          {mode === "forgot" && "Enter the email address on your account. We will send a one-time reset link when a verified account exists."}
          {mode === "reset" && "Your reset link is valid for one hour and can only be used once."}
        </p>

        {mode === "register" && !emailDeliveryConfigured && (
          <p className="warning-text" role="status" data-testid="email-delivery-unavailable">
            Account registration is temporarily unavailable. Transactional email delivery must be configured by the service administrator.
          </p>
        )}

        {mode === "verification" ? (
          <form className="view-stack" onSubmit={resendVerification}>
            <label className="field">
              Email address
              <input className="control" type="email" value={email} onChange={(e) => setEmail(e.target.value)} autoComplete="email" required maxLength={254} data-testid="auth-email-input" />
            </label>
            {notice && <p className="hint" role="status" data-testid="auth-notice">{notice}</p>}
            {error && <p className="error-text" role="alert" data-testid="auth-error">{error}</p>}
            <button className="btn" type="submit" disabled={submitting || !email.trim() || !emailDeliveryConfigured} data-testid="resend-verification-btn">
              {submitting ? "Please wait…" : "Resend verification email"}
            </button>
          </form>
        ) : (
          <form className="view-stack" onSubmit={submit}>
            {mode === "register" && (
              <label className="field">
                Full name
                <input className="control" value={fullName} onChange={(e) => setFullName(e.target.value)} autoComplete="name" required maxLength={200} data-testid="auth-fullname-input" />
              </label>
            )}
            {mode !== "reset" && (
              <label className="field">
                Email address
                <input className="control" type="email" value={email} onChange={(e) => setEmail(e.target.value)} autoComplete="email" required maxLength={254} data-testid="auth-email-input" />
              </label>
            )}
            {mode === "register" || mode === "login" || mode === "reset" ? (
              <>
                <label className="field">
                  {mode === "reset" ? "New password" : "Password"}
                  <input className="control" type="password" value={password} onChange={(e) => setPassword(e.target.value)} autoComplete={mode === "login" ? "current-password" : "new-password"} required minLength={mode === "login" ? 1 : 12} maxLength={256} data-testid="auth-password-input" />
                  {mode !== "login" && <span className="hint">Use at least 12 characters.</span>}
                </label>
                {mode === "login" && mfaChallenge && (
                  <label className="field">
                    Authenticator code or recovery code
                    <input
                      className="control"
                      value={mfaCode}
                      onChange={(e) => setMfaCode(e.target.value)}
                      autoComplete="one-time-code"
                      autoCapitalize="characters"
                      maxLength={40}
                      required
                      data-testid="auth-mfa-code-input"
                    />
                  </label>
                )}
                {(mode === "register" || mode === "reset") && (
                  <label className="field">
                    Confirm password
                    <input className="control" type="password" value={confirmPassword} onChange={(e) => setConfirmPassword(e.target.value)} autoComplete="new-password" required minLength={12} maxLength={256} data-testid="auth-confirm-password-input" />
                  </label>
                )}
              </>
            ) : null}
            {notice && <p className="hint" role="status" data-testid="auth-notice">{notice}</p>}
            {error && <p className="error-text" role="alert" data-testid="auth-error">{error}</p>}
            <button className="btn" type="submit" disabled={submitting || ((mode === "register" || mode === "forgot") && !emailDeliveryConfigured)} data-testid="auth-submit-btn">
              {submitting ? "Please wait…" : mode === "register" ? "Create account" : mode === "login" ? (mfaChallenge ? "Verify and sign in" : "Sign in") : mode === "forgot" ? "Send reset link" : "Reset password"}
            </button>
          </form>
        )}

        <div className="auth-switch">
          {mode === "register" && (
            <>Already have an account?{" "}
              <button className="link-button" type="button" onClick={() => switchMode("login")} data-testid="auth-mode-switch">Sign in</button>
            </>
          )}
          {mode === "login" && (
            <>
              <p>New to ApplyMate?{" "}
                <button className="link-button" type="button" onClick={() => switchMode("register")} data-testid="auth-mode-switch">Create an account</button>
              </p>
              <button className="link-button" type="button" onClick={() => switchMode("forgot")} data-testid="forgot-password-link">Forgot password?</button>
              <button className="link-button" type="button" onClick={() => switchMode("verification")} data-testid="verification-mode-link">Resend verification email</button>
            </>
          )}
          {(mode === "verification" || mode === "forgot" || mode === "reset") && (
            <button className="link-button" type="button" onClick={() => switchMode("login")} data-testid="back-to-login-link">Back to sign in</button>
          )}
        </div>
        <p className="hint auth-footnote">
          Your candidate profile, resumes, discovered jobs and application records are stored in a workspace isolated from other accounts.
        </p>
      </section>
    </main>
  );
}
