(function (root, factory) {
  const api = factory();
  if (typeof module === "object" && module.exports) {
    module.exports = api;
  }
  if (root) {
    root.ApplyMateAutofill = api;
  }
})(typeof globalThis !== "undefined" ? globalThis : this, function () {
  "use strict";

  const DEFAULT_API_BASE_URL = "http://localhost:5080";
  const ALLOWED_LOCAL_HOSTS = new Set(["localhost", "127.0.0.1"]);
  const SENSITIVE_QUERY_KEYS = new Set([
    "token",
    "access_token",
    "refresh_token",
    "auth",
    "code",
    "key",
    "api_key",
    "apikey",
    "secret",
    "signature",
    "sig",
    "session",
    "state"
  ]);

  const FIELD_TITLES = {
    email: "Email",
    phone: "Phone",
    firstName: "First Name",
    lastName: "Last Name",
    fullName: "Full Name",
    linkedInUrl: "LinkedIn URL",
    gitHubUrl: "GitHub URL",
    portfolioUrl: "Portfolio / Website URL",
    expectedSalary: "Expected Salary",
    noticePeriod: "Notice Period / Availability",
    yearsExperience: "Years of Experience",
    workAuthorization: "Work Authorization",
    headline: "Headline / Current Title",
    location: "Location / City",
    coverLetter: "Cover Letter",
    summary: "Profile Summary"
  };

  const COUNTRY_ALIASES = [
    ["us", "usa", "united states", "united states of america", "u s", "u s a"],
    ["uk", "gb", "gbr", "united kingdom", "great britain", "england"],
    ["ind", "india"],
    ["can", "canada"],
    ["de", "deu", "germany", "deutschland"],
    ["au", "aus", "australia"],
    ["sg", "sgp", "singapore"],
    ["fr", "fra", "france"],
    ["nl", "nld", "netherlands", "the netherlands"],
    ["ie", "irl", "ireland"],
    ["remote", "worldwide", "anywhere"]
  ];

  const US_STATE_CODES = new Set([
    "AL", "AK", "AZ", "AR", "CA", "CO", "CT", "DE", "FL", "GA",
    "HI", "ID", "IL", "IN", "IA", "KS", "KY", "LA", "ME", "MD",
    "MA", "MI", "MN", "MS", "MO", "MT", "NE", "NV", "NH", "NJ",
    "NM", "NY", "NC", "ND", "OH", "OK", "OR", "PA", "RI", "SC",
    "SD", "TN", "TX", "UT", "VT", "VA", "WA", "WV", "WI", "WY", "DC"
  ]);

  function validateApiBaseUrl(rawUrl) {
    const trimmed = String(rawUrl || "").trim();
    if (!trimmed) {
      return { valid: true, normalizedUrl: DEFAULT_API_BASE_URL, usesDefaultPort: true };
    }

    let parsed;
    try {
      parsed = new URL(trimmed);
    } catch {
      return {
        valid: false,
        error: "Enter a valid local URL such as http://localhost:5080 or http://127.0.0.1:5080."
      };
    }

    if (parsed.protocol !== "http:") {
      return {
        valid: false,
        error: "API URL must use http:// on localhost or 127.0.0.1."
      };
    }

    if (parsed.username || parsed.password) {
      return {
        valid: false,
        error: "API URL must not contain embedded credentials."
      };
    }

    const hostname = parsed.hostname.toLowerCase();
    if (!ALLOWED_LOCAL_HOSTS.has(hostname)) {
      return {
        valid: false,
        error: "For security, API URL is restricted to localhost or 127.0.0.1."
      };
    }

    if (parsed.search || parsed.hash || (parsed.pathname && parsed.pathname !== "/")) {
      return {
        valid: false,
        error: "API base URL must be an origin only (for example http://localhost:5080)."
      };
    }

    const effectivePort = parsed.port || "80";
    return {
      valid: true,
      normalizedUrl: parsed.origin,
      usesDefaultPort: effectivePort === "5080"
    };
  }

  function buildApiHeaders(apiKey) {
    const headers = { Accept: "application/json" };
    const trimmedKey = String(apiKey || "").trim();
    if (trimmedKey) {
      headers["X-ApplyMate-Key"] = trimmedKey;
    }
    return headers;
  }

  function normalizeText(value) {
    return String(value || "")
      .replace(/([a-z0-9])([A-Z])/g, "$1 $2")
      .replace(/[_.\-\[\]\/]+/g, " ")
      .toLowerCase()
      .replace(/[^a-z0-9+\s]/g, " ")
      .replace(/\s+/g, " ")
      .trim();
  }

  function sanitizePageUrl(rawUrl) {
    if (!rawUrl) return "";
    try {
      const parsed = new URL(String(rawUrl));
      if (parsed.protocol !== "http:" && parsed.protocol !== "https:") {
        return "";
      }
      parsed.username = "";
      parsed.password = "";
      parsed.hash = "";
      const safeParams = [];
      for (const [key, val] of parsed.searchParams.entries()) {
        if (!SENSITIVE_QUERY_KEYS.has(key.toLowerCase())) {
          safeParams.push([key, val]);
        }
      }
      parsed.search = "";
      for (const [key, val] of safeParams) {
        parsed.searchParams.append(key, val);
      }
      return parsed.toString();
    } catch {
      return "";
    }
  }

  function extractUrlPathAndSlug(rawUrl) {
    if (!rawUrl) return { host: "", pathSegments: [], slug: "" };
    try {
      const parsed = new URL(rawUrl);
      const segments = parsed.pathname
        .split("/")
        .map((s) => s.trim())
        .filter(Boolean);
      return {
        host: parsed.hostname.toLowerCase(),
        pathSegments: segments,
        slug: segments[0] || ""
      };
    } catch {
      return { host: "", pathSegments: [], slug: "" };
    }
  }

  function detectAtsType(url, doc) {
    const host = extractUrlPathAndSlug(url).host;
    if (host.includes("greenhouse.io")) return "Greenhouse";
    if (host.includes("lever.co")) return "Lever";
    if (host.includes("ashbyhq.com")) return "Ashby";
    if (host.includes("myworkdayjobs.com") || host.includes("workday.com")) return "Workday";
    if (host.includes("smartrecruiters.com")) return "SmartRecruiters";

    if (doc && typeof doc.querySelector === "function") {
      if (
        doc.querySelector('#greenhouse_app, form[action*="greenhouse"], input[name^="job_application"]')
      ) {
        return "Greenhouse";
      }
      if (
        doc.querySelector('form[action*="lever.co"], .application-form input[name="urls[LinkedIn]"]')
      ) {
        return "Lever";
      }
      if (
        doc.querySelector('form[action*="ashby"], input[name^="_systemfield_"], [class*="ashby-"]')
      ) {
        return "Ashby";
      }
      if (
        doc.querySelector('[data-automation-id*="legalNameSection"], [data-automation-id*="addressSection"]')
      ) {
        return "Workday";
      }
    }

    return "Generic";
  }

  function inferHintsFromMetadata(pageTitle, heading, url, atsType) {
    let companyHint = "";
    let jobTitleHint = "";

    const { host, pathSegments } = extractUrlPathAndSlug(url);
    if (atsType === "Greenhouse" || atsType === "Lever" || atsType === "Ashby") {
      if (pathSegments[0] && !["jobs", "apply", "embed", "v1"].includes(pathSegments[0].toLowerCase())) {
        companyHint = pathSegments[0].replace(/[-_]+/g, " ");
      }
    } else if (atsType === "Workday" && host) {
      const firstSubdomain = host.split(".")[0];
      if (firstSubdomain && !firstSubdomain.startsWith("wd")) {
        companyHint = firstSubdomain.replace(/[-_]+/g, " ");
      }
    }

    const cleanHeading = String(heading || "")
      .replace(/^apply\s+(for|to)\s+/i, "")
      .replace(/^application\s+for\s+/i, "")
      .trim();
    if (cleanHeading) {
      jobTitleHint = cleanHeading;
    }

    const cleanTitle = String(pageTitle || "")
      .replace(/\s*[-|]\s*(greenhouse|lever|ashby|workday|smartrecruiters).*$/i, "")
      .trim();
    if (cleanTitle) {
      const atMatch = cleanTitle.match(/^(.+?)\s+at\s+(.+)$/i);
      if (atMatch) {
        if (!jobTitleHint) jobTitleHint = atMatch[1].trim();
        if (!companyHint) companyHint = atMatch[2].trim();
      } else {
        const parts = cleanTitle.split(/\s+[|\-–—]\s+/).map((p) => p.trim()).filter(Boolean);
        if (parts.length >= 2) {
          if (!jobTitleHint) jobTitleHint = parts[0];
          if (!companyHint) companyHint = parts[parts.length - 1];
        } else if (!jobTitleHint) {
          jobTitleHint = cleanTitle;
        }
      }
    }

    return {
      companyHint: companyHint.slice(0, 120),
      jobTitleHint: jobTitleHint.slice(0, 160)
    };
  }

  function extractSafePageContext(doc, urlOverride) {
    const rawUrl = urlOverride || doc?.location?.href || "";
    const url = sanitizePageUrl(rawUrl);
    const canonicalHref = doc?.querySelector?.('link[rel="canonical"]')?.getAttribute?.("href") || "";
    const canonicalUrl = sanitizePageUrl(canonicalHref);
    const pageTitle = String(doc?.title || "").trim().slice(0, 200);
    const h1 = doc?.querySelector?.("h1");
    const heading = String(h1?.textContent || "").trim().slice(0, 200);
    const ogSiteName = String(
      doc?.querySelector?.('meta[property="og:site_name"]')?.getAttribute?.("content") || ""
    )
      .trim()
      .slice(0, 120);
    const atsType = detectAtsType(url || canonicalUrl, doc);
    const hints = inferHintsFromMetadata(pageTitle, heading, url || canonicalUrl, atsType);

    return {
      url,
      canonicalUrl,
      hostname: extractUrlPathAndSlug(url || canonicalUrl).host,
      atsType,
      pageTitle,
      heading,
      companyHint: hints.companyHint || ogSiteName,
      jobTitleHint: hints.jobTitleHint
    };
  }

  function tokenizeMeaningful(value) {
    const stopWords = new Set([
      "the",
      "and",
      "for",
      "with",
      "at",
      "in",
      "of",
      "to",
      "a",
      "an",
      "job",
      "jobs",
      "apply",
      "application",
      "careers"
    ]);
    return normalizeText(value)
      .split(" ")
      .filter((token) => token.length >= 2 && !stopWords.has(token));
  }

  function normalizeComparableUrl(rawUrl) {
    const clean = sanitizePageUrl(rawUrl);
    if (!clean) return "";
    try {
      const parsed = new URL(clean);
      const host = parsed.hostname.toLowerCase().replace(/^www\./, "");
      const path = parsed.pathname.replace(/\/+$/, "");
      return `${host}${path}`.toLowerCase();
    } catch {
      return "";
    }
  }

  function matchApplicationsToContext(applications, pageContext) {
    const list = Array.isArray(applications)
      ? applications
      : Array.isArray(applications?.items)
        ? applications.items
        : [];

    const contextUrl = normalizeComparableUrl(pageContext?.url);
    const contextCanonical = normalizeComparableUrl(pageContext?.canonicalUrl);
    const rawFullUrl = String(pageContext?.url || "").toLowerCase();
    const companyNorm = normalizeText(pageContext?.companyHint || "");
    const titleTokens = tokenizeMeaningful(
      [pageContext?.jobTitleHint, pageContext?.heading, pageContext?.pageTitle].filter(Boolean).join(" ")
    );
    const titleTokenSet = new Set(titleTokens);
    const pageMetaNorm = normalizeText(
      [pageContext?.pageTitle, pageContext?.heading, pageContext?.companyHint, pageContext?.hostname]
        .filter(Boolean)
        .join(" ")
    );

    const rankedApplications = list
      .map((app) => {
        const job = app.jobPosting || {};
        const company = String(job.company || app.company || "").trim();
        const title = String(job.title || app.title || "").trim();
        const jobUrl = job.url || app.url || "";
        const jobCanonical = job.canonicalUrl || app.canonicalUrl || "";
        const externalId = String(job.externalId || "").trim();
        const coverLetter = String(app.coverLetter || "");
        const hasCoverLetter = coverLetter.trim().length > 0;

        let matchScore = 0;
        let matchReason = "Tracked application";

        const appUrlNorm = normalizeComparableUrl(jobUrl);
        const appCanonicalNorm = normalizeComparableUrl(jobCanonical);

        const exactUrlHit =
          (contextUrl && (contextUrl === appUrlNorm || contextUrl === appCanonicalNorm)) ||
          (contextCanonical && (contextCanonical === appUrlNorm || contextCanonical === appCanonicalNorm));

        const externalIdHit =
          externalId.length >= 4 &&
          rawFullUrl &&
          rawFullUrl.includes(externalId.toLowerCase()) &&
          (!company || pageMetaNorm.includes(normalizeText(company)));

        if (exactUrlHit || externalIdHit) {
          matchScore = 100;
          matchReason = "Matched active job URL";
        } else {
          const appCompanyNorm = normalizeText(company);
          const companyMatches =
            appCompanyNorm.length >= 2 &&
            ((companyNorm && (companyNorm === appCompanyNorm || companyNorm.includes(appCompanyNorm) || appCompanyNorm.includes(companyNorm))) ||
              (pageMetaNorm && pageMetaNorm.includes(appCompanyNorm)));

          const appTitleTokens = tokenizeMeaningful(title);
          const sharedTitleTokens = appTitleTokens.filter((token) => titleTokenSet.has(token));
          const titleOverlapRatio =
            appTitleTokens.length > 0 ? sharedTitleTokens.length / appTitleTokens.length : 0;

          if (companyMatches && titleOverlapRatio >= 0.5 && sharedTitleTokens.length >= 1) {
            matchScore = 85;
            matchReason = "Matched company and role title";
          } else if (companyMatches) {
            matchScore = 45;
            matchReason = "Matched company";
          } else if (titleOverlapRatio >= 0.75 && sharedTitleTokens.length >= 2) {
            matchScore = 30;
            matchReason = "Matched role title";
          }
        }

        return {
          id: app.id,
          jobPostingId: app.jobPostingId,
          company,
          title,
          status: app.status || "Preparing",
          coverLetter,
          hasCoverLetter,
          updatedAtUtc: app.updatedAtUtc || app.createdAtUtc || "",
          matchScore,
          matchReason
        };
      })
      .sort((a, b) => {
        if (b.matchScore !== a.matchScore) return b.matchScore - a.matchScore;
        if (b.hasCoverLetter !== a.hasCoverLetter) return Number(b.hasCoverLetter) - Number(a.hasCoverLetter);
        return String(b.updatedAtUtc).localeCompare(String(a.updatedAtUtc));
      });

    const suggested =
      rankedApplications.find((item) => item.matchScore >= 40 && item.hasCoverLetter) ||
      rankedApplications.find((item) => item.matchScore >= 80) ||
      null;

    return {
      suggestedApplicationId: suggested ? suggested.id : null,
      suggestedApplication: suggested,
      rankedApplications
    };
  }

  function isElementHiddenOrDisabled(el, doc) {
    if (!el) return true;
    const type = String(el.type || "").toLowerCase();
    if (type === "hidden") return true;
    if (el.hidden === true || el.hasAttribute?.("hidden")) return true;
    if (String(el.getAttribute?.("aria-hidden") || "").toLowerCase() === "true") return true;

    let current = el;
    let depth = 0;
    while (current && depth < 12) {
      if (current.hidden === true || current.hasAttribute?.("hidden")) return true;
      if (String(current.getAttribute?.("aria-hidden") || "").toLowerCase() === "true") return true;
      const inlineDisplay = String(current.style?.display || "").toLowerCase();
      const inlineVisibility = String(current.style?.visibility || "").toLowerCase();
      if (inlineDisplay === "none" || inlineVisibility === "hidden") return true;

      const getComputed = doc?.defaultView?.getComputedStyle;
      if (typeof getComputed === "function") {
        try {
          const computed = getComputed(current);
          if (computed && (computed.display === "none" || computed.visibility === "hidden")) {
            return true;
          }
        } catch {
          // Ignore elements not attached to a real CSS view
        }
      }
      current = current.parentElement;
      depth++;
    }

    if (typeof el.getClientRects === "function") {
      const rects = el.getClientRects();
      const hasBox = Boolean(el.offsetWidth || el.offsetHeight || (rects && rects.length > 0));
      if (!hasBox) return true;
    }

    return false;
  }

  function extractTextExcludingControls(node) {
    if (!node) return "";
    if (Array.isArray(node.childNodes) && node.childNodes.length > 0) {
      const parts = [];
      for (const child of node.childNodes) {
        if (child.nodeType === 3) {
          parts.push(child.nodeValue || child.textContent || "");
        } else if (child.nodeType === 1) {
          const tag = String(child.tagName || "").toUpperCase();
          if (["SELECT", "OPTION", "INPUT", "TEXTAREA", "BUTTON", "SCRIPT", "STYLE"].includes(tag)) {
            continue;
          }
          parts.push(extractTextExcludingControls(child));
        }
      }
      return parts.join(" ").replace(/\s+/g, " ").trim();
    }

    const children = Array.from(node.children || []);
    const hasEmbeddedControl = children.some((child) =>
      ["SELECT", "INPUT", "TEXTAREA", "BUTTON"].includes(String(child.tagName || "").toUpperCase())
    );
    if (hasEmbeddedControl && node.ownText !== undefined) {
      return String(node.ownText || "").replace(/\s+/g, " ").trim();
    }
    return String(node.innerText || node.textContent || "").replace(/\s+/g, " ").trim();
  }

  function findElementByIdSafe(doc, id) {
    if (!doc || !id) return null;
    if (typeof doc.getElementById === "function") {
      const direct = doc.getElementById(id);
      if (direct) return direct;
    }
    const all = Array.from(doc.querySelectorAll?.("[id]") || []);
    return all.find((el) => el.id === id || el.getAttribute?.("id") === id) || null;
  }

  function findLabelForElement(el, doc) {
    const labelTexts = [];

    if (el.labels && el.labels.length > 0) {
      for (const lbl of Array.from(el.labels)) {
        const txt = extractTextExcludingControls(lbl);
        if (txt) labelTexts.push(txt);
      }
    }

    const elId = el.id || el.getAttribute?.("id") || "";
    if (elId && doc?.querySelectorAll) {
      for (const lbl of Array.from(doc.querySelectorAll("label"))) {
        if (lbl.getAttribute?.("for") === elId) {
          const txt = extractTextExcludingControls(lbl);
          if (txt && !labelTexts.includes(txt)) {
            labelTexts.push(txt);
          }
        }
      }
    }

    let parent = el.parentElement;
    let depth = 0;
    while (parent && depth < 4) {
      if (String(parent.tagName || "").toUpperCase() === "LABEL") {
        const txt = extractTextExcludingControls(parent);
        if (txt && !labelTexts.includes(txt)) {
          labelTexts.push(txt);
        }
        break;
      }
      parent = parent.parentElement;
      depth++;
    }

    const labelledBy = String(el.getAttribute?.("aria-labelledby") || "").trim();
    if (labelledBy) {
      const parts = labelledBy
        .split(/\s+/)
        .map((idRef) => findElementByIdSafe(doc, idRef))
        .filter(Boolean)
        .map((refEl) => extractTextExcludingControls(refEl))
        .filter(Boolean);
      if (parts.length > 0) {
        labelTexts.push(parts.join(" "));
      }
    }

    const ariaLabel = String(el.getAttribute?.("aria-label") || "").trim();
    if (ariaLabel) {
      labelTexts.push(ariaLabel);
    }

    if (labelTexts.length === 0) {
      const wrapper = el.closest?.(
        ".application-question, .field, .form-field, [data-field], [data-automation-id*='formField']"
      );
      if (wrapper && typeof wrapper.querySelectorAll === "function") {
        const controlsInWrapper = Array.from(wrapper.querySelectorAll("input, textarea, select")).filter(
          (ctrl) => String(ctrl.type || "").toLowerCase() !== "hidden"
        );
        if (controlsInWrapper.length <= 1) {
          const candidateLabel = wrapper.querySelector?.("label, .application-label, .field-label");
          if (candidateLabel) {
            const txt = extractTextExcludingControls(candidateLabel);
            if (txt) labelTexts.push(txt);
          }
        }
      }
    }

    return labelTexts.join(" ").replace(/\s+/g, " ").trim();
  }

  function extractFieldDescriptor(el, doc) {
    const labelText = findLabelForElement(el, doc);
    const placeholder = String(el.getAttribute?.("placeholder") || el.placeholder || "").trim();
    const autocomplete = String(el.getAttribute?.("autocomplete") || "").trim();
    const nameAttr = String(el.getAttribute?.("name") || el.name || "").trim();
    const idAttr = String(el.getAttribute?.("id") || el.id || "").trim();
    const automationId = String(
      el.getAttribute?.("data-automation-id") ||
        el.getAttribute?.("data-testid") ||
        el.getAttribute?.("data-qa") ||
        ""
    ).trim();

    const humanLabel =
      labelText.replace(/\*+$/, "").trim() ||
      placeholder ||
      normalizeText(nameAttr || idAttr || automationId || autocomplete) ||
      `${String(el.tagName || "FIELD").toLowerCase()} (${String(el.type || "text").toLowerCase()})`;

    const primarySignal = normalizeText([labelText, placeholder, autocomplete].filter(Boolean).join(" "));
    const technicalSignal = normalizeText([nameAttr, idAttr, automationId].filter(Boolean).join(" "));
    const combinedSignal = normalizeText([primarySignal, technicalSignal].filter(Boolean).join(" "));

    return {
      humanLabel,
      labelNorm: normalizeText(labelText),
      placeholderNorm: normalizeText(placeholder),
      autocompleteNorm: normalizeText(autocomplete),
      technicalSignal,
      combinedSignal
    };
  }

  function containsPhrase(signal, phrase) {
    if (!signal || !phrase) return false;
    const normPhrase = normalizeText(phrase);
    if (!normPhrase) return false;
    return ` ${signal} `.includes(` ${normPhrase} `);
  }

  function containsAnyPhrase(signal, phrases) {
    return phrases.some((p) => containsPhrase(signal, p));
  }

  function isSalutationSelect(el) {
    if (String(el.tagName || "").toUpperCase() !== "SELECT") return false;
    const texts = Array.from(el.options || []).map((o) => normalizeText(o.text || o.textContent || ""));
    return texts.some((t) => ["mr", "mrs", "ms", "mx", "dr"].includes(t));
  }

  function isCaptchaField(el, descriptor) {
    const sig = descriptor.combinedSignal;
    const rawName = String(el.name || el.getAttribute?.("name") || "").toLowerCase();
    const rawId = String(el.id || el.getAttribute?.("id") || "").toLowerCase();
    return (
      rawName.includes("g-recaptcha-response") ||
      rawName.includes("h-captcha-response") ||
      rawName.includes("cf-turnstile-response") ||
      rawId.includes("recaptcha") ||
      rawId.includes("hcaptcha") ||
      rawId.includes("turnstile") ||
      containsAnyPhrase(sig, ["captcha", "recaptcha", "hcaptcha", "turnstile", "verify you are human"])
    );
  }

  function matchFieldKey(descriptor, el) {
    const sig = descriptor.combinedSignal;
    const auto = descriptor.autocompleteNorm;
    const tag = String(el.tagName || "").toUpperCase();
    const type = String(el.type || "").toLowerCase();

    if (!sig && type !== "email" && type !== "tel") return null;

    if (
      containsAnyPhrase(sig, [
        "emergency",
        "reference",
        "referee",
        "supervisor",
        "manager name",
        "recruiter"
      ])
    ) {
      return null;
    }

    if (
      type === "email" ||
      auto === "email" ||
      containsAnyPhrase(sig, ["email", "e mail", "email address", "candidate email", "contact email"])
    ) {
      return "email";
    }

    if (
      !containsAnyPhrase(sig, ["extension", "ext", "fax", "country code", "dial code"]) &&
      (type === "tel" ||
        auto === "tel" ||
        auto === "tel national" ||
        containsAnyPhrase(sig, ["phone", "phone number", "mobile", "mobile number", "telephone", "cell phone", "contact number"]))
    ) {
      return "phone";
    }

    if (
      auto === "given name" ||
      containsAnyPhrase(sig, ["first name", "firstname", "given name", "forename", "legal first name", "preferred first name"])
    ) {
      return "firstName";
    }

    if (
      auto === "family name" ||
      containsAnyPhrase(sig, ["last name", "lastname", "family name", "surname", "legal last name"])
    ) {
      return "lastName";
    }

    const excludedNameTerms = [
      "company",
      "employer",
      "organization",
      "organisation",
      "school",
      "university",
      "college",
      "middle name",
      "user name",
      "username",
      "file name",
      "project name",
      "preferred name",
      "nick name",
      "nickname"
    ];
    if (
      !containsAnyPhrase(sig, excludedNameTerms) &&
      (auto === "name" ||
        containsAnyPhrase(sig, ["full name", "fullname", "your name", "candidate name", "applicant name", "legal name"]) ||
        descriptor.labelNorm === "name" ||
        descriptor.technicalSignal === "name" ||
        descriptor.technicalSignal === "systemfield name")
    ) {
      return "fullName";
    }

    if (containsAnyPhrase(sig, ["linkedin", "linked in"])) {
      return "linkedInUrl";
    }

    if (containsAnyPhrase(sig, ["github", "git hub"])) {
      return "gitHubUrl";
    }

    if (
      !containsAnyPhrase(sig, ["linkedin", "github", "company website", "employer website", "twitter"]) &&
      containsAnyPhrase(sig, ["portfolio", "personal website", "personal site", "website", "homepage", "blog"])
    ) {
      return "portfolioUrl";
    }

    if (
      !containsAnyPhrase(sig, ["current salary", "current compensation", "previous salary", "salary history"]) &&
      containsAnyPhrase(sig, [
        "expected salary",
        "salary expectation",
        "salary expectations",
        "desired salary",
        "desired compensation",
        "target salary",
        "expected compensation",
        "compensation expectation",
        "salary requirement",
        "salary requirements",
        "pay expectation"
      ])
    ) {
      return "expectedSalary";
    }

    if (
      !containsAnyPhrase(sig, ["privacy", "legal notice", "terms", "policy", "consent", "disclosure"]) &&
      containsAnyPhrase(sig, [
        "notice period",
        "noticeperiod",
        "available to start",
        "earliest start",
        "start date availability",
        "when can you start",
        "how much notice",
        "availability"
      ])
    ) {
      return "noticePeriod";
    }

    if (
      containsAnyPhrase(sig, [
        "years of experience",
        "years experience",
        "yearsofexperience",
        "total experience",
        "experience years",
        "how many years",
        "years work experience",
        "years of relevant experience"
      ])
    ) {
      return "yearsExperience";
    }

    if (
      containsAnyPhrase(sig, [
        "work authorization",
        "work authorisation",
        "authorized to work",
        "authorised to work",
        "legally authorized",
        "legally authorised",
        "eligibility to work",
        "eligible to work",
        "work permit",
        "visa status",
        "sponsorship",
        "work eligibility"
      ])
    ) {
      return "workAuthorization";
    }

    if (
      !isSalutationSelect(el) &&
      !containsAnyPhrase(sig, ["salutation", "prefix", "honorific", "project title", "degree", "document title"]) &&
      (auto === "organization title" ||
        (tag === "INPUT" && descriptor.labelNorm === "title") ||
        containsAnyPhrase(sig, [
          "headline",
          "current title",
          "job title",
          "current role",
          "professional title",
          "professional headline",
          "current position",
          "current job title"
        ]))
    ) {
      return "headline";
    }

    if (
      !containsAnyPhrase(sig, ["relocate", "relocation", "willing to travel", "commute"]) &&
      (auto === "address level2" ||
        auto === "country name" ||
        containsAnyPhrase(sig, [
          "location",
          "current location",
          "city",
          "city state",
          "where are you located",
          "residence",
          "country"
        ]))
    ) {
      return "location";
    }

    if (
      containsAnyPhrase(sig, [
        "cover letter",
        "coverletter",
        "letter of interest",
        "application letter",
        "motivation letter"
      ])
    ) {
      return "coverLetter";
    }

    if (
      (tag === "TEXTAREA" || containsPhrase(sig, "summary")) &&
      !containsAnyPhrase(sig, ["cover letter", "why do you want", "why are you interested"]) &&
      containsAnyPhrase(sig, [
        "summary",
        "professional summary",
        "profile summary",
        "candidate summary",
        "bio",
        "about you",
        "about yourself",
        "brief introduction"
      ])
    ) {
      return "summary";
    }

    return null;
  }

  function splitFullName(fullName) {
    const parts = String(fullName || "")
      .trim()
      .split(/\s+/)
      .filter(Boolean);
    if (parts.length === 0) return { firstName: "", lastName: "" };
    if (parts.length === 1) return { firstName: parts[0], lastName: "" };
    return {
      firstName: parts[0],
      lastName: parts.slice(1).join(" ")
    };
  }

  function resolveProfileValue(fieldKey, profile, options) {
    const safeProfile = profile || {};
    const names = splitFullName(safeProfile.fullName);

    switch (fieldKey) {
      case "email":
        return String(safeProfile.email || "").trim();
      case "phone":
        return String(safeProfile.phone || "").trim();
      case "fullName":
        return String(safeProfile.fullName || "").trim();
      case "firstName":
        return String(safeProfile.firstName || names.firstName || "").trim();
      case "lastName":
        return String(safeProfile.lastName || names.lastName || "").trim();
      case "headline":
        return String(safeProfile.headline || "").trim();
      case "location": {
        if (safeProfile.location) return String(safeProfile.location).trim();
        if (Array.isArray(safeProfile.locations) && safeProfile.locations.length > 0) {
          return String(safeProfile.locations[0] || "").trim();
        }
        return "";
      }
      case "yearsExperience": {
        const raw = safeProfile.yearsExperience;
        if (raw === undefined || raw === null || raw === "") return "";
        const num = Number(raw);
        if (!Number.isFinite(num) || num < 0) return "";
        return String(num);
      }
      case "linkedInUrl":
        return String(safeProfile.linkedInUrl || safeProfile.linkedinUrl || "").trim();
      case "gitHubUrl":
        return String(safeProfile.gitHubUrl || safeProfile.githubUrl || "").trim();
      case "portfolioUrl":
        return String(safeProfile.portfolioUrl || safeProfile.websiteUrl || "").trim();
      case "workAuthorization":
        return String(safeProfile.workAuthorization || "").trim();
      case "noticePeriod":
        return String(safeProfile.noticePeriod || "").trim();
      case "expectedSalary":
        return String(safeProfile.expectedSalary || "").trim();
      case "coverLetter":
        return String(options?.coverLetterText || "").trim();
      case "summary":
        return String(safeProfile.summary || "").trim();
      default:
        return "";
    }
  }

  function isPlaceholderOption(option) {
    if (!option) return true;
    const val = String(option.value ?? "").trim();
    const text = normalizeText(option.text || option.textContent || "");
    if (!val) return true;
    return /^(select|choose|please select|pick one|none|--|—)/.test(text);
  }

  function getSelectCurrentState(el) {
    const options = Array.from(el.options || []);
    const idx = typeof el.selectedIndex === "number" ? el.selectedIndex : -1;
    const selectedOption = idx >= 0 ? options[idx] : options.find((o) => o.selected);
    if (!selectedOption || isPlaceholderOption(selectedOption)) {
      return { hasSelection: false, currentDisplay: "" };
    }
    return {
      hasSelection: true,
      currentDisplay: String(selectedOption.text || selectedOption.textContent || selectedOption.value || "").trim()
    };
  }

  function expandLocationAliases(candidateNorm) {
    const candidates = new Set([candidateNorm]);
    for (const group of COUNTRY_ALIASES) {
      if (group.includes(candidateNorm)) {
        for (const alias of group) {
          candidates.add(alias);
        }
      }
    }
    return candidates;
  }

  function matchSelectOption(el, proposedValue, fieldKey, descriptor) {
    const usable = Array.from(el.options || []).filter((opt) => !opt.disabled && !isPlaceholderOption(opt));
    if (usable.length === 0) return null;

    const targetNorm = normalizeText(proposedValue);
    if (!targetNorm) return null;

    const exact = usable.filter((opt) => {
      const optText = normalizeText(opt.text || opt.textContent || "");
      const optVal = normalizeText(opt.value || "");
      return optText === targetNorm || optVal === targetNorm;
    });
    if (exact.length === 1) {
      return {
        option: exact[0],
        value: exact[0].value,
        display: String(exact[0].text || exact[0].textContent || exact[0].value).trim()
      };
    }

    if (fieldKey === "location") {
      const rawParts = String(proposedValue)
        .split(/[,/|()]+/)
        .map((p) => p.trim())
        .filter((p) => p.length >= 2);
      const isCountryField = containsPhrase(descriptor?.combinedSignal || "", "country");
      const parts = rawParts.map((p) => {
        if (isCountryField && rawParts.length >= 2 && US_STATE_CODES.has(p.toUpperCase())) {
          return "united states";
        }
        return normalizeText(p);
      });
      const searchTerms = isCountryField && parts.length > 1 ? [parts[parts.length - 1], ...parts] : parts;

      for (const term of searchTerms) {
        const expanded = expandLocationAliases(term);
        const matches = usable.filter((opt) => {
          const optText = normalizeText(opt.text || opt.textContent || "");
          const optVal = normalizeText(opt.value || "");
          return expanded.has(optText) || expanded.has(optVal);
        });
        if (matches.length === 1) {
          return {
            option: matches[0],
            value: matches[0].value,
            display: String(matches[0].text || matches[0].textContent || matches[0].value).trim()
          };
        }
      }
      return null;
    }

    if (fieldKey === "yearsExperience") {
      const years = Number(proposedValue);
      if (!Number.isFinite(years)) return null;
      const rangeMatches = usable.filter((opt) => {
        const text = String(opt.text || opt.textContent || "");
        const range = text.match(/(\d+(?:\.\d+)?)\s*[-–to]+\s*(\d+(?:\.\d+)?)/i);
        if (range) {
          const min = Number(range[1]);
          const max = Number(range[2]);
          return years >= min && years <= max;
        }
        const plus = text.match(/(\d+(?:\.\d+)?)\s*\+/);
        if (plus) {
          return years >= Number(plus[1]);
        }
        const exactNum = normalizeText(text).match(/^(\d+(?:\.\d+)?)(?: years?)?$/);
        if (exactNum) {
          return Number(exactNum[1]) === years;
        }
        return false;
      });
      if (rangeMatches.length === 1) {
        return {
          option: rangeMatches[0],
          value: rangeMatches[0].value,
          display: String(rangeMatches[0].text || rangeMatches[0].textContent || rangeMatches[0].value).trim()
        };
      }
      return null;
    }

    if (fieldKey === "workAuthorization") {
      const sig = descriptor?.combinedSignal || "";
      const asksSponsorship = containsPhrase(sig, "sponsorship") || containsPhrase(sig, "sponsor");
      if (asksSponsorship) {
        const strongSponsorshipMatch = usable.filter((opt) => {
          const optText = normalizeText(opt.text || opt.textContent || "");
          return optText.length >= 4 && (optText === targetNorm || (targetNorm.includes(optText) && !["yes", "no"].includes(optText)));
        });
        if (strongSponsorshipMatch.length === 1) {
          return {
            option: strongSponsorshipMatch[0],
            value: strongSponsorshipMatch[0].value,
            display: String(strongSponsorshipMatch[0].text || strongSponsorshipMatch[0].textContent || strongSponsorshipMatch[0].value).trim()
          };
        }
        return null;
      }

      const strongMatches = usable.filter((opt) => {
        const optText = normalizeText(opt.text || opt.textContent || "");
        const optVal = normalizeText(opt.value || "");
        if (optText.length < 4 && optVal.length < 4) return false;
        return (
          optText === targetNorm ||
          optVal === targetNorm ||
          (targetNorm.length >= 5 && (optText.includes(targetNorm) || targetNorm.includes(optText)))
        );
      });
      if (strongMatches.length === 1) {
        return {
          option: strongMatches[0],
          value: strongMatches[0].value,
          display: String(strongMatches[0].text || strongMatches[0].textContent || strongMatches[0].value).trim()
        };
      }

      const yesOption = usable.find((opt) => normalizeText(opt.text || opt.textContent || "") === "yes");
      const noOption = usable.find((opt) => normalizeText(opt.text || opt.textContent || "") === "no");
      if (yesOption && noOption && usable.length <= 3) {
        const isNegative = /\b(no|not authorized|not authorised|require sponsorship)\b/.test(targetNorm);
        const isPositive =
          !isNegative &&
          /\b(yes|authorized|authorised|citizen|permanent resident|green card|eligible)\b/.test(targetNorm);
        if (isPositive) {
          return {
            option: yesOption,
            value: yesOption.value,
            display: String(yesOption.text || yesOption.textContent || yesOption.value).trim()
          };
        }
      }
      return null;
    }

    if (targetNorm.length >= 4) {
      const strong = usable.filter((opt) => {
        const optText = normalizeText(opt.text || opt.textContent || "");
        return optText.length >= 4 && (optText.includes(targetNorm) || targetNorm.includes(optText));
      });
      if (strong.length === 1) {
        return {
          option: strong[0],
          value: strong[0].value,
          display: String(strong[0].text || strong[0].textContent || strong[0].value).trim()
        };
      }
    }

    return null;
  }

  function detectPageBlockers(doc) {
    const captchaReasons = [];
    const loginReasons = [];
    const items = [];

    if (!doc || typeof doc.querySelectorAll !== "function") {
      return { hasCaptcha: false, captchaReasons, hasLoginGate: false, loginReasons, items };
    }

    const captchaSelectors = [
      'iframe[src*="recaptcha"]',
      'iframe[src*="hcaptcha"]',
      'iframe[src*="challenges.cloudflare.com"]',
      'iframe[src*="turnstile"]',
      'iframe[title*="reCAPTCHA" i]',
      'iframe[title*="hCaptcha" i]',
      ".g-recaptcha",
      ".h-captcha",
      ".cf-turnstile",
      "[data-sitekey]",
      'input[name="g-recaptcha-response"]',
      'textarea[name="g-recaptcha-response"]',
      'input[name="h-captcha-response"]',
      'input[name="cf-turnstile-response"]'
    ];

    for (const selector of captchaSelectors) {
      try {
        const match = doc.querySelector(selector);
        if (match) {
          const reason = `CAPTCHA / anti-bot element detected (${selector}). Complete verification manually — ApplyMate never interacts with or bypasses CAPTCHAs.`;
          if (!captchaReasons.includes(reason)) {
            captchaReasons.push(reason);
          }
        }
      } catch {
        // Ignore unsupported pseudo-selectors in minimal DOM shims
      }
    }

    const visibleBannerElements = Array.from(
      doc.querySelectorAll("h1, h2, h3, form, [role='dialog'], .captcha, #captcha, [id*='captcha']")
    );
    for (const el of visibleBannerElements) {
      if (isElementHiddenOrDisabled(el, doc)) continue;
      const text = normalizeText(el.textContent || "");
      if (
        text.length > 0 &&
        text.length < 300 &&
        /\b(verify you are human|complete the captcha|i am not a robot|security verification|cloudflare turnstile)\b/.test(
          text
        )
      ) {
        const reason = "Human verification / CAPTCHA prompt detected on this page. Complete it manually.";
        if (!captchaReasons.includes(reason)) {
          captchaReasons.push(reason);
        }
      }
    }

    const visiblePasswords = Array.from(doc.querySelectorAll('input[type="password"]')).filter(
      (el) => !isElementHiddenOrDisabled(el, doc)
    );
    if (visiblePasswords.length > 0) {
      loginReasons.push(
        "Authentication / password field detected. Sign in manually before autofilling — ApplyMate never fills passwords or bypasses authentication."
      );
    }

    const loginForm = doc.querySelector(
      'form[action*="login" i], form[action*="signin" i], [data-automation-id="signInSubmitButton"]'
    );
    if (loginForm && !isElementHiddenOrDisabled(loginForm, doc)) {
      const reason =
        "Sign-in gate detected on this page. Authenticate manually before continuing with your application.";
      if (!loginReasons.includes(reason)) {
        loginReasons.push(reason);
      }
    }

    for (const reason of captchaReasons) {
      items.push({ type: "captcha", severity: "warning", message: reason });
    }
    for (const reason of loginReasons) {
      items.push({ type: "login", severity: "warning", message: reason });
    }

    return {
      hasCaptcha: captchaReasons.length > 0,
      captchaReasons,
      hasLoginGate: loginReasons.length > 0,
      loginReasons,
      items
    };
  }

  function buildAutofillPlan(doc, profile, rawOptions) {
    const options = {
      allowOverwrite: Boolean(rawOptions?.allowOverwrite),
      includeCoverLetter: Boolean(rawOptions?.includeCoverLetter),
      includeSummary: Boolean(rawOptions?.includeSummary),
      coverLetterText: String(rawOptions?.coverLetterText || "")
    };

    const pageContext = extractSafePageContext(doc, rawOptions?.pageUrl);
    const blockers = detectPageBlockers(doc);
    const controls = Array.from(doc?.querySelectorAll?.("input, textarea, select") || []);

    const fields = [];
    const manualActions = [];
    let visibleCount = 0;

    for (const el of controls) {
      const tagName = String(el.tagName || "").toUpperCase();
      const type = String(el.type || (tagName === "INPUT" ? "text" : tagName)).toLowerCase();

      if (["submit", "button", "reset", "image", "hidden"].includes(type)) {
        continue;
      }
      if (isElementHiddenOrDisabled(el, doc)) {
        continue;
      }

      const index = visibleCount++;
      const descriptor = extractFieldDescriptor(el, doc);

      if (type === "file") {
        const reason = "Resume file upload requires manual selection for security";
        const item = {
          index,
          tagName,
          type,
          label: descriptor.humanLabel,
          fieldKey: null,
          fieldTitle: "File Upload",
          status: "manual",
          reason,
          currentValue: "",
          proposedValue: "",
          proposedDisplay: "",
          willOverwrite: false
        };
        fields.push(item);
        manualActions.push({ label: descriptor.humanLabel, status: "manual", reason });
        continue;
      }

      if (type === "password" || isCaptchaField(el, descriptor)) {
        const reason =
          type === "password"
            ? "Password field blocked — enter credentials manually"
            : "CAPTCHA / anti-bot field blocked — complete manually";
        const item = {
          index,
          tagName,
          type,
          label: descriptor.humanLabel,
          fieldKey: null,
          fieldTitle: "Security Field",
          status: "blocked",
          reason,
          currentValue: "",
          proposedValue: "",
          proposedDisplay: "",
          willOverwrite: false
        };
        fields.push(item);
        manualActions.push({ label: descriptor.humanLabel, status: "blocked", reason });
        continue;
      }

      if (el.disabled || el.readOnly || el.hasAttribute?.("readonly")) {
        fields.push({
          index,
          tagName,
          type,
          label: descriptor.humanLabel,
          fieldKey: null,
          fieldTitle: "Protected Field",
          status: "skipped_readonly",
          reason: el.disabled ? "Field is disabled" : "Field is read-only",
          currentValue: String(el.value || ""),
          proposedValue: "",
          proposedDisplay: "",
          willOverwrite: false
        });
        continue;
      }

      if (type === "checkbox" || type === "radio") {
        const reason = "Checkbox / radio option requires your manual review";
        fields.push({
          index,
          tagName,
          type,
          label: descriptor.humanLabel,
          fieldKey: null,
          fieldTitle: "Choice Control",
          status: "manual",
          reason,
          currentValue: el.checked ? "checked" : "",
          proposedValue: "",
          proposedDisplay: "",
          willOverwrite: false
        });
        manualActions.push({ label: descriptor.humanLabel, status: "manual", reason });
        continue;
      }

      const fieldKey = matchFieldKey(descriptor, el);
      if (!fieldKey) {
        const reason = "Could not match field to your ApplyMate profile — fill manually if required";
        fields.push({
          index,
          tagName,
          type,
          label: descriptor.humanLabel,
          fieldKey: null,
          fieldTitle: "Unidentified",
          status: "unidentified",
          reason,
          currentValue: tagName === "SELECT" ? getSelectCurrentState(el).currentDisplay : String(el.value || ""),
          proposedValue: "",
          proposedDisplay: "",
          willOverwrite: false
        });
        manualActions.push({ label: descriptor.humanLabel, status: "unidentified", reason });
        continue;
      }

      const fieldTitle = FIELD_TITLES[fieldKey] || fieldKey;
      const proposedValue = resolveProfileValue(fieldKey, profile, options);

      if (fieldKey === "coverLetter" && !options.includeCoverLetter) {
        const reason = options.coverLetterText
          ? "Prepared cover letter selected — confirm in popup to fill"
          : "No cover letter selected — choose one in popup or enter manually";
        fields.push({
          index,
          tagName,
          type,
          label: descriptor.humanLabel,
          fieldKey,
          fieldTitle,
          status: "needs_confirmation",
          reason,
          currentValue: String(el.value || ""),
          proposedValue: "",
          proposedDisplay: "",
          willOverwrite: false
        });
        manualActions.push({ label: descriptor.humanLabel, status: "needs_confirmation", reason });
        continue;
      }

      if (fieldKey === "summary" && !options.includeSummary) {
        const reason = proposedValue
          ? "Profile summary available — confirm in popup to fill"
          : "Missing in your ApplyMate profile (Profile Summary)";
        const status = proposedValue ? "needs_confirmation" : "missing_profile_data";
        fields.push({
          index,
          tagName,
          type,
          label: descriptor.humanLabel,
          fieldKey,
          fieldTitle,
          status,
          reason,
          currentValue: String(el.value || ""),
          proposedValue: "",
          proposedDisplay: "",
          willOverwrite: false
        });
        manualActions.push({ label: descriptor.humanLabel, status, reason });
        continue;
      }

      if (!proposedValue) {
        const reason = `Missing in your ApplyMate profile (${fieldTitle})`;
        fields.push({
          index,
          tagName,
          type,
          label: descriptor.humanLabel,
          fieldKey,
          fieldTitle,
          status: "missing_profile_data",
          reason,
          currentValue: tagName === "SELECT" ? getSelectCurrentState(el).currentDisplay : String(el.value || ""),
          proposedValue: "",
          proposedDisplay: "",
          willOverwrite: false
        });
        manualActions.push({ label: descriptor.humanLabel, status: "missing_profile_data", reason });
        continue;
      }

      if (tagName === "SELECT") {
        const selectState = getSelectCurrentState(el);
        if (selectState.hasSelection && !options.allowOverwrite) {
          fields.push({
            index,
            tagName,
            type,
            label: descriptor.humanLabel,
            fieldKey,
            fieldTitle,
            status: "skipped_existing",
            reason: "Already selected — skipped to protect your choice",
            currentValue: selectState.currentDisplay,
            proposedValue: "",
            proposedDisplay: "",
            willOverwrite: false
          });
          continue;
        }

        const matchedOption = matchSelectOption(el, proposedValue, fieldKey, descriptor);
        if (!matchedOption) {
          const reason = `Needs manual selection (no strong option match for "${proposedValue}")`;
          fields.push({
            index,
            tagName,
            type,
            label: descriptor.humanLabel,
            fieldKey,
            fieldTitle,
            status: "needs_manual_selection",
            reason,
            currentValue: selectState.currentDisplay,
            proposedValue: "",
            proposedDisplay: "",
            willOverwrite: false
          });
          manualActions.push({ label: descriptor.humanLabel, status: "needs_manual_selection", reason });
          continue;
        }

        if (selectState.hasSelection && String(el.value || "") === String(matchedOption.value || "")) {
          fields.push({
            index,
            tagName,
            type,
            label: descriptor.humanLabel,
            fieldKey,
            fieldTitle,
            status: "skipped_identical",
            reason: "Already matches your profile",
            currentValue: selectState.currentDisplay,
            proposedValue: matchedOption.value,
            proposedDisplay: matchedOption.display,
            willOverwrite: false
          });
          continue;
        }

        const willOverwrite = selectState.hasSelection && options.allowOverwrite;
        fields.push({
          index,
          tagName,
          type,
          label: descriptor.humanLabel,
          fieldKey,
          fieldTitle,
          status: "ready",
          reason: willOverwrite ? "Will overwrite existing selection (opted in)" : "Ready to select",
          currentValue: selectState.currentDisplay,
          proposedValue: String(matchedOption.value),
          proposedDisplay: matchedOption.display,
          willOverwrite
        });
        continue;
      }

      const currentValue = String(el.value || "").trim();
      if (type === "number" && Number.isNaN(Number(proposedValue))) {
        const reason = "Numeric field requires a numeric value — enter manually";
        fields.push({
          index,
          tagName,
          type,
          label: descriptor.humanLabel,
          fieldKey,
          fieldTitle,
          status: "manual",
          reason,
          currentValue,
          proposedValue: "",
          proposedDisplay: "",
          willOverwrite: false
        });
        manualActions.push({ label: descriptor.humanLabel, status: "manual", reason });
        continue;
      }

      if (type === "date" && !/^\d{4}-\d{2}-\d{2}$/.test(proposedValue)) {
        const reason = "Date field requires YYYY-MM-DD format — enter manually";
        fields.push({
          index,
          tagName,
          type,
          label: descriptor.humanLabel,
          fieldKey,
          fieldTitle,
          status: "manual",
          reason,
          currentValue,
          proposedValue: "",
          proposedDisplay: "",
          willOverwrite: false
        });
        manualActions.push({ label: descriptor.humanLabel, status: "manual", reason });
        continue;
      }

      if (currentValue.length > 0 && !options.allowOverwrite) {
        fields.push({
          index,
          tagName,
          type,
          label: descriptor.humanLabel,
          fieldKey,
          fieldTitle,
          status: "skipped_existing",
          reason: "Already has a value — skipped to protect your input",
          currentValue,
          proposedValue: "",
          proposedDisplay: "",
          willOverwrite: false
        });
        continue;
      }

      if (currentValue === proposedValue) {
        fields.push({
          index,
          tagName,
          type,
          label: descriptor.humanLabel,
          fieldKey,
          fieldTitle,
          status: "skipped_identical",
          reason: "Already matches your profile",
          currentValue,
          proposedValue,
          proposedDisplay: proposedValue,
          willOverwrite: false
        });
        continue;
      }

      const willOverwrite = currentValue.length > 0 && options.allowOverwrite;
      fields.push({
        index,
        tagName,
        type,
        label: descriptor.humanLabel,
        fieldKey,
        fieldTitle,
        status: "ready",
        reason: willOverwrite ? "Will overwrite existing value (opted in)" : "Ready to fill",
        currentValue,
        proposedValue,
        proposedDisplay: proposedValue,
        willOverwrite
      });
    }

    const summary = summarizeFieldStatuses(fields, visibleCount);
    return {
      atsType: pageContext.atsType,
      pageContext,
      blockers,
      summary,
      fields,
      manualActions,
      safety: {
        submitted: false,
        buttonsClicked: 0,
        filesTouched: 0,
        overwroteExisting: 0
      }
    };
  }

  function summarizeFieldStatuses(fields, totalVisibleControls) {
    const count = (status) => fields.filter((f) => f.status === status).length;
    return {
      totalVisibleControls,
      readyCount: count("ready"),
      filledCount: count("filled"),
      skippedExistingCount: count("skipped_existing"),
      skippedIdenticalCount: count("skipped_identical"),
      needsConfirmationCount: count("needs_confirmation"),
      needsManualSelectionCount: count("needs_manual_selection"),
      missingProfileDataCount: count("missing_profile_data"),
      unidentifiedCount: count("unidentified"),
      manualActionCount: count("manual"),
      blockedCount: count("blocked")
    };
  }

  function dispatchControlEvents(el, doc, eventNames) {
    const EventCtor = doc?.defaultView?.Event || globalThis.Event;
    for (const name of eventNames) {
      if (typeof EventCtor === "function") {
        el.dispatchEvent?.(new EventCtor(name, { bubbles: true }));
      } else {
        el.dispatchEvent?.({ type: name, bubbles: true });
      }
    }
  }

  function setNativeControlValue(el, value, doc) {
    const tag = String(el.tagName || "").toUpperCase();
    let proto = null;
    if (tag === "TEXTAREA") {
      proto =
        doc?.defaultView?.HTMLTextAreaElement?.prototype ||
        globalThis.HTMLTextAreaElement?.prototype ||
        Object.getPrototypeOf(el);
    } else if (tag === "SELECT") {
      proto =
        doc?.defaultView?.HTMLSelectElement?.prototype ||
        globalThis.HTMLSelectElement?.prototype ||
        Object.getPrototypeOf(el);
    } else {
      proto =
        doc?.defaultView?.HTMLInputElement?.prototype ||
        globalThis.HTMLInputElement?.prototype ||
        Object.getPrototypeOf(el);
    }

    const descriptor = proto ? Object.getOwnPropertyDescriptor(proto, "value") : null;
    if (descriptor && typeof descriptor.set === "function") {
      descriptor.set.call(el, value);
    } else {
      el.value = value;
    }

    if (tag === "SELECT" && el.options) {
      const options = Array.from(el.options);
      const matchedIdx = options.findIndex((opt) => String(opt.value) === String(value));
      options.forEach((opt, idx) => {
        opt.selected = idx === matchedIdx;
      });
      if (matchedIdx >= 0) {
        el.selectedIndex = matchedIdx;
      }
    }

    dispatchControlEvents(el, doc, tag === "SELECT" ? ["input", "change"] : ["input", "change", "blur"]);
  }

  function applyAutofillPlan(doc, profile, rawOptions) {
    const plan = buildAutofillPlan(doc, profile, rawOptions);
    const controls = Array.from(doc?.querySelectorAll?.("input, textarea, select") || []).filter((el) => {
      const type = String(el.type || (String(el.tagName || "").toUpperCase() === "INPUT" ? "text" : "")).toLowerCase();
      if (["submit", "button", "reset", "image", "hidden"].includes(type)) return false;
      return !isElementHiddenOrDisabled(el, doc);
    });

    let overwroteExisting = 0;

    for (const field of plan.fields) {
      if (field.status !== "ready") continue;
      const el = controls[field.index];
      if (!el) continue;

      const type = String(el.type || "").toLowerCase();
      if (type === "file" || type === "password" || el.disabled || el.readOnly) continue;

      if (field.willOverwrite) {
        overwroteExisting++;
      }

      setNativeControlValue(el, field.proposedValue, doc);
      field.status = "filled";
      field.reason = field.willOverwrite ? "Filled (overwrote previous value)" : "Filled from profile";
      field.currentValue = field.proposedDisplay || field.proposedValue;
    }

    plan.summary = summarizeFieldStatuses(plan.fields, plan.summary.totalVisibleControls);
    plan.safety = {
      submitted: false,
      buttonsClicked: 0,
      filesTouched: 0,
      overwroteExisting
    };
    return plan;
  }

  return {
    DEFAULT_API_BASE_URL,
    FIELD_TITLES,
    validateApiBaseUrl,
    buildApiHeaders,
    normalizeText,
    sanitizePageUrl,
    detectAtsType,
    extractSafePageContext,
    matchApplicationsToContext,
    detectPageBlockers,
    extractFieldDescriptor,
    matchFieldKey,
    matchSelectOption,
    buildAutofillPlan,
    applyAutofillPlan
  };
});
