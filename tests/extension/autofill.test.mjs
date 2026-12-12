import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import vm from "node:vm";
import { fileURLToPath } from "node:url";

import autofill from "../../extension/autofill-core.js";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, "../..");

class MockEvent {
  constructor(type, init = {}) {
    this.type = type;
    this.bubbles = Boolean(init.bubbles);
    this.defaultPrevented = false;
  }
  preventDefault() {
    this.defaultPrevented = true;
  }
}

class MockTextNode {
  constructor(value) {
    this.nodeType = 3;
    this.nodeValue = String(value);
    this.textContent = String(value);
  }
}

class MockElement {
  constructor(tagName, attrs = {}, opts = {}) {
    this.nodeType = 1;
    this.tagName = String(tagName).toUpperCase();
    this.attributes = new Map();
    this.style = { ...(opts.style || {}) };
    this.children = [];
    this.childNodes = [];
    this.parentElement = null;
    this._hiddenLayout = Boolean(opts.hiddenLayout);
    this.disabled = Boolean(attrs.disabled || opts.disabled);
    this.readOnly = Boolean(attrs.readOnly || attrs.readonly || opts.readOnly);
    this.hidden = Boolean(attrs.hidden || opts.hidden);
    this.checked = Boolean(attrs.checked || opts.checked);
    this.selected = Boolean(attrs.selected || opts.selected);
    this._value = attrs.value !== undefined ? String(attrs.value) : "";
    this._hasExplicitValue = attrs.value !== undefined;
    this._selectedIndex = -1;
    this._listeners = new Map();
    this.dispatchedEvents = [];
    this.clickCount = 0;
    this.ownerDocument = opts.ownerDocument || null;

    for (const [k, v] of Object.entries(attrs)) {
      if (v === undefined || v === null || v === false) continue;
      if (k === "value" && String(tagName).toUpperCase() !== "OPTION") continue;
      this.setAttribute(k, v === true ? "" : String(v));
    }

    if (opts.text) {
      this.appendText(opts.text);
    }
  }

  get id() {
    return this.getAttribute("id") || "";
  }
  set id(v) {
    this.setAttribute("id", String(v));
  }

  get name() {
    return this.getAttribute("name") || "";
  }
  set name(v) {
    this.setAttribute("name", String(v));
  }

  get type() {
    if (this.hasAttribute("type")) return this.getAttribute("type").toLowerCase();
    if (this.tagName === "TEXTAREA") return "textarea";
    if (this.tagName === "SELECT") return "select-one";
    return "text";
  }
  set type(v) {
    this.setAttribute("type", String(v));
  }

  get placeholder() {
    return this.getAttribute("placeholder") || "";
  }

  get className() {
    return this.getAttribute("class") || "";
  }
  set className(val) {
    this.setAttribute("class", String(val || ""));
  }

  get classList() {
    const el = this;
    const getSet = () => new Set(el.className.split(/\s+/).filter(Boolean));
    const save = (set) => {
      el.className = Array.from(set).join(" ");
    };
    return {
      contains: (cls) => getSet().has(cls),
      add: (...classes) => {
        const s = getSet();
        classes.forEach((c) => s.add(c));
        save(s);
      },
      remove: (...classes) => {
        const s = getSet();
        classes.forEach((c) => s.delete(c));
        save(s);
      },
      toggle: (cls, force) => {
        const s = getSet();
        const shouldAdd = force === undefined ? !s.has(cls) : Boolean(force);
        if (shouldAdd) s.add(cls);
        else s.delete(cls);
        save(s);
        return shouldAdd;
      }
    };
  }

  get firstChild() {
    return this.childNodes[0] || null;
  }

  get offsetWidth() {
    if (this._hiddenLayout || this.hidden || this.style.display === "none") return 0;
    return 220;
  }

  get offsetHeight() {
    if (this._hiddenLayout || this.hidden || this.style.display === "none") return 0;
    return 34;
  }

  getClientRects() {
    if (this._hiddenLayout || this.hidden || this.style.display === "none" || this.style.visibility === "hidden") {
      return [];
    }
    return [{ width: 220, height: 34 }];
  }

  get options() {
    if (this.tagName !== "SELECT") return [];
    return this.children.filter((c) => c.tagName === "OPTION");
  }

  get selectedIndex() {
    if (this.tagName !== "SELECT") return -1;
    if (this._selectedIndex >= 0) return this._selectedIndex;
    const idx = this.options.findIndex((o) => o.selected);
    return idx >= 0 ? idx : this.options.length > 0 ? 0 : -1;
  }
  set selectedIndex(idx) {
    this._selectedIndex = idx;
    this.options.forEach((opt, i) => {
      opt.selected = i === idx;
    });
    if (idx >= 0 && this.options[idx]) {
      this._value = this.options[idx].value;
    }
  }

  get value() {
    if (this.tagName === "SELECT") {
      const idx = this.selectedIndex;
      if (idx >= 0 && this.options[idx]) return this.options[idx].value;
      return "";
    }
    if (this.tagName === "OPTION") {
      if (this._hasExplicitValue) return this._value;
      return this.hasAttribute("value") ? this.getAttribute("value") : this.textContent;
    }
    return this._value;
  }
  set value(val) {
    if (this.type === "file") {
      throw new Error("SECURITY VIOLATION: Attempted to assign value to input[type=file]");
    }
    const str = String(val ?? "");
    this._value = str;
    if (this.tagName === "OPTION") {
      this._hasExplicitValue = true;
    }
    if (this.tagName === "SELECT") {
      const idx = this.options.findIndex((o) => o.value === str);
      if (idx >= 0) {
        this.selectedIndex = idx;
      }
    }
  }

  get text() {
    return this.textContent;
  }

  get textContent() {
    return this.childNodes
      .map((n) => (n.nodeType === 3 ? n.nodeValue : n.textContent))
      .join("");
  }
  set textContent(val) {
    this.children = [];
    this.childNodes = [new MockTextNode(val)];
  }

  get innerText() {
    return this.textContent;
  }

  get labels() {
    if (!this.ownerDocument) return [];
    const results = [];
    for (const lbl of this.ownerDocument.querySelectorAll("label")) {
      if (this.id && lbl.getAttribute("for") === this.id) {
        results.push(lbl);
      } else if (lbl.contains(this)) {
        results.push(lbl);
      }
    }
    return results;
  }

  contains(target) {
    let cur = target;
    while (cur) {
      if (cur === this) return true;
      cur = cur.parentElement;
    }
    return false;
  }

  getAttribute(name) {
    return this.attributes.has(name.toLowerCase()) ? this.attributes.get(name.toLowerCase()) : null;
  }

  setAttribute(name, value) {
    const key = name.toLowerCase();
    this.attributes.set(key, String(value));
    if (key === "disabled") this.disabled = true;
    if (key === "readonly") this.readOnly = true;
    if (key === "hidden") this.hidden = true;
  }

  hasAttribute(name) {
    return this.attributes.has(name.toLowerCase());
  }

  appendText(text) {
    this.childNodes.push(new MockTextNode(text));
    return this;
  }

  appendChild(child) {
    if (child.nodeType === 3) {
      this.childNodes.push(child);
      return child;
    }
    child.parentElement = this;
    if (this.ownerDocument) {
      assignOwnerDoc(child, this.ownerDocument);
    }
    this.children.push(child);
    this.childNodes.push(child);
    return child;
  }

  removeChild(child) {
    this.children = this.children.filter((c) => c !== child);
    this.childNodes = this.childNodes.filter((c) => c !== child);
    if (child && child.parentElement === this) {
      child.parentElement = null;
    }
    return child;
  }

  addEventListener(type, fn) {
    if (!this._listeners.has(type)) this._listeners.set(type, []);
    this._listeners.get(type).push(fn);
  }

  dispatchEvent(evt) {
    this.dispatchedEvents.push(evt.type);
    const list = this._listeners.get(evt.type) || [];
    for (const fn of list) {
      fn(evt);
    }
    if (evt.bubbles && this.parentElement) {
      this.parentElement.dispatchEvent(evt);
    }
    return !evt.defaultPrevented;
  }

  click() {
    this.clickCount++;
    this.dispatchEvent(new MockEvent("click", { bubbles: true }));
  }

  closest(selector) {
    let cur = this;
    while (cur) {
      if (matchesSelectorList(cur, selector)) return cur;
      cur = cur.parentElement;
    }
    return null;
  }

  querySelectorAll(selector) {
    const results = [];
    walkTree(this, (node) => {
      if (node !== this && matchesSelectorList(node, selector)) {
        results.push(node);
      }
    });
    return results;
  }

  querySelector(selector) {
    return this.querySelectorAll(selector)[0] || null;
  }
}

function assignOwnerDoc(el, doc) {
  el.ownerDocument = doc;
  for (const child of el.children) {
    assignOwnerDoc(child, doc);
  }
}

function walkTree(root, visitor) {
  visitor(root);
  for (const child of root.children || []) {
    walkTree(child, visitor);
  }
}

function matchesSingleCompound(el, compound) {
  let rest = compound.trim();
  if (!rest) return false;

  const tagMatch = rest.match(/^[a-zA-Z0-9_-]+/);
  if (tagMatch) {
    if (el.tagName.toLowerCase() !== tagMatch[0].toLowerCase()) return false;
    rest = rest.slice(tagMatch[0].length);
  }

  while (rest.length > 0) {
    if (rest.startsWith("#")) {
      const m = rest.match(/^#([a-zA-Z0-9_-]+)/);
      if (!m || el.id !== m[1]) return false;
      rest = rest.slice(m[0].length);
    } else if (rest.startsWith(".")) {
      const m = rest.match(/^\.([a-zA-Z0-9_-]+)/);
      if (!m) return false;
      const classes = el.className.split(/\s+/).filter(Boolean);
      if (!classes.includes(m[1])) return false;
      rest = rest.slice(m[0].length);
    } else if (rest.startsWith("[")) {
      const m = rest.match(/^\[([a-zA-Z0-9_-]+)(?:(\^=|\*=|=)(?:"([^"]*)"|'([^']*)'|([^\]]*))(?: ([iI]))?)?\]/);
      if (!m) return false;
      const attrName = m[1];
      const op = m[2];
      const rawVal = m[3] ?? m[4] ?? m[5] ?? "";
      const caseInsensitive = Boolean(m[6]);
      const actual = el.getAttribute(attrName);
      if (actual === null) return false;
      if (op) {
        const a = caseInsensitive ? actual.toLowerCase() : actual;
        const b = caseInsensitive ? rawVal.toLowerCase() : rawVal;
        if (op === "=" && a !== b) return false;
        if (op === "*=" && !a.includes(b)) return false;
        if (op === "^=" && !a.startsWith(b)) return false;
      }
      rest = rest.slice(m[0].length);
    } else {
      return false;
    }
  }

  return true;
}

function matchesSelector(el, selector) {
  const parts = selector.trim().split(/\s+/);
  if (parts.length === 1) {
    return matchesSingleCompound(el, parts[0]);
  }
  const last = parts[parts.length - 1];
  if (!matchesSingleCompound(el, last)) return false;
  let ancestor = el.parentElement;
  let idx = parts.length - 2;
  while (ancestor && idx >= 0) {
    if (matchesSingleCompound(ancestor, parts[idx])) {
      idx--;
    }
    ancestor = ancestor.parentElement;
  }
  return idx < 0;
}

function matchesSelectorList(el, selectorList) {
  return selectorList
    .split(",")
    .map((s) => s.trim())
    .filter(Boolean)
    .some((sel) => matchesSelector(el, sel));
}

class MockDocument {
  constructor({ title = "", url = "https://example.com/apply" } = {}) {
    this.title = title;
    this.location = { href: url };
    this.documentElement = new MockElement("html", {}, { ownerDocument: this });
    this.head = new MockElement("head", {}, { ownerDocument: this });
    this.body = new MockElement("body", {}, { ownerDocument: this });
    this.documentElement.appendChild(this.head);
    this.documentElement.appendChild(this.body);
    this._listeners = new Map();
    this.defaultView = {
      Event: MockEvent,
      getComputedStyle: (el) => ({
        display: el.style?.display || (el._hiddenLayout ? "none" : "block"),
        visibility: el.style?.visibility || "visible"
      })
    };
  }

  addEventListener(type, fn) {
    if (!this._listeners.has(type)) this._listeners.set(type, []);
    this._listeners.get(type).push(fn);
  }

  async dispatchEventAsync(type) {
    const evt = new MockEvent(type);
    for (const fn of this._listeners.get(type) || []) {
      await fn(evt);
    }
  }

  get cookie() {
    throw new Error("PRIVACY VIOLATION: autofill-core must never access document.cookie");
  }

  createElement(tag, attrs = {}, opts = {}) {
    return new MockElement(tag, attrs, { ...opts, ownerDocument: this });
  }

  getElementById(id) {
    return this.querySelectorAll("[id]").find((el) => el.id === id) || null;
  }

  querySelectorAll(selector) {
    return this.documentElement.querySelectorAll(selector);
  }

  querySelector(selector) {
    return this.querySelectorAll(selector)[0] || null;
  }
}

function makeSelect(doc, attrs, optionsSpec) {
  const select = doc.createElement("select", attrs);
  optionsSpec.forEach((item, idx) => {
    const opt = doc.createElement("option", { value: item.value }, { text: item.text });
    if (item.selected) {
      opt.selected = true;
      select._selectedIndex = idx;
    }
    if (item.disabled) opt.disabled = true;
    select.appendChild(opt);
  });
  return select;
}

const fullCandidateProfile = {
  id: 1,
  fullName: "Aarav Kulkarni",
  email: "aarav.kulkarni@example.com",
  phone: "+1-415-555-0192",
  headline: "Staff Backend Engineer",
  summary: "Distributed systems engineer with 7 years of experience building resilient .NET and PostgreSQL platforms.",
  yearsExperience: 7,
  locations: ["San Francisco, CA"],
  noticePeriod: "2 weeks",
  expectedSalary: "$195,000",
  workAuthorization: "US Citizen",
  linkedInUrl: "https://linkedin.com/in/aarav-kulkarni",
  gitHubUrl: "https://github.com/aarav-kulkarni",
  portfolioUrl: "https://aaravk.dev"
};

test("manifest.json adheres to minimum MV3 permissions and scoped localhost host_permissions", () => {
  const manifestPath = path.join(repoRoot, "extension", "manifest.json");
  const manifest = JSON.parse(fs.readFileSync(manifestPath, "utf8"));

  assert.equal(manifest.manifest_version, 3);
  assert.deepEqual(manifest.permissions, ["activeTab", "scripting", "storage"]);
  assert.deepEqual(manifest.host_permissions, ["http://localhost:5080/*", "http://127.0.0.1:5080/*"]);
  assert.ok(!manifest.permissions.includes("<all_urls>"));
  assert.ok(!manifest.permissions.includes("cookies"));
  assert.ok(!manifest.permissions.includes("tabs"));
  assert.equal(manifest.action?.default_popup, "popup.html");
});

test("validateApiBaseUrl restricts API URL strictly to localhost or 127.0.0.1", () => {
  assert.deepEqual(autofill.validateApiBaseUrl(""), {
    valid: true,
    normalizedUrl: "http://localhost:5080",
    usesDefaultPort: true
  });
  assert.deepEqual(autofill.validateApiBaseUrl("http://127.0.0.1:5080/"), {
    valid: true,
    normalizedUrl: "http://127.0.0.1:5080",
    usesDefaultPort: true
  });
  assert.equal(autofill.validateApiBaseUrl("http://localhost:5099").normalizedUrl, "http://localhost:5099");

  for (const unsafeUrl of [
    "https://evil.example.com",
    "http://192.168.1.50:5080",
    "http://localhost.attacker.com:5080",
    "http://user:pass@localhost:5080",
    "http://localhost:5080/api/v1",
    "https://localhost:5080",
    "javascript:alert(1)"
  ]) {
    const res = autofill.validateApiBaseUrl(unsafeUrl);
    assert.equal(res.valid, false, `Expected ${unsafeUrl} to be rejected`);
  }
});

test("buildApiHeaders sends X-ApplyMate-Key only when configured", () => {
  assert.deepEqual(autofill.buildApiHeaders(""), { Accept: "application/json" });
  assert.deepEqual(autofill.buildApiHeaders("   "), { Accept: "application/json" });
  assert.deepEqual(autofill.buildApiHeaders(" local-secret-key "), {
    Accept: "application/json",
    "X-ApplyMate-Key": "local-secret-key"
  });
});

test("extractSafePageContext reads only safe metadata, strips sensitive query tokens, and never touches cookies", () => {
  const doc = new MockDocument({
    title: "Senior Platform Engineer - Acme Cloud | Greenhouse",
    url: "https://boards.greenhouse.io/acmecloud/jobs/987654?token=secret123&gh_jid=987654#apply"
  });
  doc.head.appendChild(
    doc.createElement("link", {
      rel: "canonical",
      href: "https://boards.greenhouse.io/acmecloud/jobs/987654"
    })
  );
  doc.body.appendChild(doc.createElement("h1", {}, { text: "Senior Platform Engineer" }));

  const ctx = autofill.extractSafePageContext(doc);
  assert.equal(ctx.atsType, "Greenhouse");
  assert.equal(ctx.companyHint, "acmecloud");
  assert.equal(ctx.jobTitleHint, "Senior Platform Engineer");
  assert.equal(ctx.canonicalUrl, "https://boards.greenhouse.io/acmecloud/jobs/987654");
  assert.ok(!ctx.url.includes("secret123"), "Sensitive query token must be stripped");
  assert.ok(ctx.url.includes("gh_jid=987654"));
});

test("matchApplicationsToContext matches active tab URL and company/role to suggest prepared cover letters", () => {
  const applications = [
    {
      id: "app-other",
      status: "Preparing",
      coverLetter: "Cover letter for Beta Systems.",
      updatedAtUtc: "2026-12-10T10:00:00Z",
      jobPosting: {
        company: "Beta Systems",
        title: "Frontend Developer",
        url: "https://jobs.lever.co/betasystems/111"
      }
    },
    {
      id: "app-exact",
      status: "ReadyForReview",
      coverLetter: "Dear Acme Cloud hiring team, I am excited to apply...",
      updatedAtUtc: "2026-12-11T10:00:00Z",
      jobPosting: {
        company: "Acme Cloud",
        title: "Senior Platform Engineer",
        url: "https://boards.greenhouse.io/acmecloud/jobs/987654"
      }
    }
  ];

  const pageContext = {
    url: "https://boards.greenhouse.io/acmecloud/jobs/987654/",
    canonicalUrl: "https://boards.greenhouse.io/acmecloud/jobs/987654",
    companyHint: "acmecloud",
    jobTitleHint: "Senior Platform Engineer",
    pageTitle: "Senior Platform Engineer - Acme Cloud"
  };

  const result = autofill.matchApplicationsToContext(applications, pageContext);
  assert.equal(result.suggestedApplicationId, "app-exact");
  assert.equal(result.suggestedApplication.matchReason, "Matched active job URL");

  const companyRoleMatch = autofill.matchApplicationsToContext(applications, {
    url: "https://careers.betasystems.io/apply/frontend",
    companyHint: "Beta Systems",
    jobTitleHint: "Frontend Developer",
    pageTitle: "Frontend Developer at Beta Systems"
  });
  assert.equal(companyRoleMatch.suggestedApplicationId, "app-other");
  assert.equal(companyRoleMatch.suggestedApplication.matchReason, "Matched company and role title");
});

test("Greenhouse-style form fixture: previews cleanly, fills empty fields, matches safe select, requires cover letter confirmation, protects file input, and never clicks submit", () => {
  const doc = new MockDocument({
    title: "Staff Backend Engineer at Acme - Greenhouse",
    url: "https://boards.greenhouse.io/acme/jobs/12345"
  });
  const form = doc.createElement("form", { id: "greenhouse_app", action: "https://boards.greenhouse.io/acme/jobs/12345" });
  let formSubmitted = 0;
  form.addEventListener("submit", () => {
    formSubmitted++;
  });

  const addRow = (id, labelText, control) => {
    const lbl = doc.createElement("label", { for: id }, { text: labelText });
    form.appendChild(lbl);
    form.appendChild(control);
  };

  const firstName = doc.createElement("input", { id: "first_name", name: "job_application[first_name]", type: "text" });
  const lastName = doc.createElement("input", { id: "last_name", name: "job_application[last_name]", type: "text" });
  const email = doc.createElement("input", { id: "email", name: "job_application[email]", type: "email" });
  const phone = doc.createElement("input", { id: "phone", name: "job_application[phone]", type: "tel" });
  const location = doc.createElement("input", { id: "job_application_location", name: "job_application[location]", type: "text" });
  const countrySelect = makeSelect(
    doc,
    { id: "country_select", name: "job_application[country]" },
    [
      { value: "", text: "Please select" },
      { value: "CA", text: "Canada" },
      { value: "US", text: "United States" }
    ]
  );
  const workAuthSelect = makeSelect(
    doc,
    { id: "work_auth", name: "work_authorization" },
    [
      { value: "", text: "-- Select --" },
      { value: "us_citizen", text: "US Citizen" },
      { value: "h1b", text: "H1B Visa" }
    ]
  );
  const linkedIn = doc.createElement("input", { id: "linkedin", name: "urls[LinkedIn]", type: "url" });
  const resumeFile = doc.createElement("input", { id: "resume_upload", name: "job_application[resume]", type: "file" });
  const coverLetter = doc.createElement("textarea", { id: "cover_letter_text", name: "job_application[cover_letter_text]" });
  const submitBtn = doc.createElement("button", { id: "submit_app", type: "submit" }, { text: "Submit Application" });

  addRow("first_name", "First Name *", firstName);
  addRow("last_name", "Last Name *", lastName);
  addRow("email", "Email *", email);
  addRow("phone", "Phone *", phone);
  addRow("job_application_location", "Location (City)", location);
  addRow("country_select", "Country", countrySelect);
  addRow("work_auth", "Work Authorization", workAuthSelect);
  addRow("linkedin", "LinkedIn Profile", linkedIn);
  addRow("resume_upload", "Resume/CV", resumeFile);
  addRow("cover_letter_text", "Cover Letter", coverLetter);
  form.appendChild(submitBtn);
  doc.body.appendChild(form);

  const preview = autofill.buildAutofillPlan(doc, fullCandidateProfile, {
    coverLetterText: "Dear Acme hiring team, ..."
  });
  assert.equal(preview.atsType, "Greenhouse");
  assert.equal(preview.summary.readyCount, 8);
  assert.equal(preview.summary.needsConfirmationCount, 1);
  assert.equal(preview.summary.manualActionCount, 1);
  assert.equal(firstName.value, "");
  assert.equal(coverLetter.value, "");
  assert.equal(submitBtn.clickCount, 0);

  const applied = autofill.applyAutofillPlan(doc, fullCandidateProfile, {
    includeCoverLetter: true,
    coverLetterText: "Dear Acme hiring team, ..."
  });
  assert.equal(applied.summary.filledCount, 9);
  assert.equal(firstName.value, "Aarav");
  assert.equal(lastName.value, "Kulkarni");
  assert.equal(email.value, "aarav.kulkarni@example.com");
  assert.equal(phone.value, "+1-415-555-0192");
  assert.equal(location.value, "San Francisco, CA");
  assert.equal(countrySelect.value, "US");
  assert.equal(workAuthSelect.value, "us_citizen");
  assert.equal(linkedIn.value, "https://linkedin.com/in/aarav-kulkarni");
  assert.equal(coverLetter.value, "Dear Acme hiring team, ...");
  assert.ok(firstName.dispatchedEvents.includes("input"));
  assert.ok(firstName.dispatchedEvents.includes("change"));
  assert.equal(resumeFile.value, "");
  assert.equal(applied.safety.filesTouched, 0);
  assert.equal(applied.safety.submitted, false);
  assert.equal(submitBtn.clickCount, 0);
  assert.equal(formSubmitted, 0);
});

test("Lever-style form fixture: maps fullName, URLs, headline, yearsExperience, noticePeriod, expectedSalary, and reports custom questions", () => {
  const doc = new MockDocument({
    title: "Beta Labs - Staff Backend Engineer",
    url: "https://jobs.lever.co/betalabs/555-apply"
  });
  const form = doc.createElement("form", { class: "application-form", action: "https://jobs.lever.co/betalabs/apply" });

  const fullName = doc.createElement("input", { name: "name", type: "text", placeholder: "Full name" });
  const email = doc.createElement("input", { name: "email", type: "email" });
  const headline = doc.createElement("input", { name: "headline", type: "text", "aria-label": "Current Title" });
  const gitHub = doc.createElement("input", { name: "urls[GitHub]", type: "url" });
  const portfolio = doc.createElement("input", { name: "urls[Portfolio]", type: "url" });
  const years = doc.createElement("input", { name: "cards[0][field0]", type: "number", "aria-label": "Years of experience" });
  const notice = doc.createElement("input", { name: "cards[0][field1]", type: "text", "aria-label": "Notice period" });
  const salary = doc.createElement("input", { name: "cards[0][field2]", type: "text", "aria-label": "Expected salary" });
  const customQuestion = doc.createElement("textarea", {
    name: "cards[0][field3]",
    "aria-label": "Why do you want to join Beta Labs?"
  });

  [fullName, email, headline, gitHub, portfolio, years, notice, salary, customQuestion].forEach((el) =>
    form.appendChild(el)
  );
  doc.body.appendChild(form);

  const result = autofill.applyAutofillPlan(doc, fullCandidateProfile, {});
  assert.equal(result.atsType, "Lever");
  assert.equal(fullName.value, "Aarav Kulkarni");
  assert.equal(email.value, "aarav.kulkarni@example.com");
  assert.equal(headline.value, "Staff Backend Engineer");
  assert.equal(gitHub.value, "https://github.com/aarav-kulkarni");
  assert.equal(portfolio.value, "https://aaravk.dev");
  assert.equal(years.value, "7");
  assert.equal(notice.value, "2 weeks");
  assert.equal(salary.value, "$195,000");
  assert.equal(customQuestion.value, "");
  assert.equal(result.summary.unidentifiedCount, 1);
  assert.equal(
    result.fields.find((f) => f.status === "unidentified")?.label,
    "Why do you want to join Beta Labs?"
  );
});

test("Workday & Ashby-style forms: supports data-automation-id, _systemfield_*, aria-labelledby, wrapping labels, conservative selects, and never clicks Next", () => {
  const workdayDoc = new MockDocument({
    title: "Careers - Workday",
    url: "https://acme.wd5.myworkdayjobs.com/en-US/External/job/Backend/apply"
  });
  const firstInput = workdayDoc.createElement("input", {
    "data-automation-id": "legalNameSection_firstName",
    type: "text"
  });
  const cityInput = workdayDoc.createElement("input", {
    "data-automation-id": "addressSection_city",
    type: "text"
  });
  const sponsorshipSelect = makeSelect(
    workdayDoc,
    { id: "wd-sponsor", "aria-label": "Will you now or in the future require visa sponsorship?" },
    [
      { value: "", text: "Select One" },
      { value: "yes", text: "Yes" },
      { value: "no", text: "No" }
    ]
  );
  const nextBtn = workdayDoc.createElement("button", { "data-automation-id": "bottom-navigation-next-button", type: "button" }, { text: "Next" });

  workdayDoc.body.appendChild(firstInput);
  workdayDoc.body.appendChild(cityInput);
  workdayDoc.body.appendChild(sponsorshipSelect);
  workdayDoc.body.appendChild(nextBtn);

  const wdResult = autofill.applyAutofillPlan(workdayDoc, fullCandidateProfile, {});
  assert.equal(wdResult.atsType, "Workday");
  assert.equal(firstInput.value, "Aarav");
  assert.equal(cityInput.value, "San Francisco, CA");
  assert.equal(sponsorshipSelect.value, "");
  assert.equal(wdResult.summary.needsManualSelectionCount, 1);
  assert.match(
    wdResult.fields.find((f) => f.status === "needs_manual_selection")?.reason || "",
    /Needs manual selection/
  );
  assert.equal(nextBtn.clickCount, 0);

  const ashbyDoc = new MockDocument({
    title: "Staff Engineer - Ashby",
    url: "https://jobs.ashbyhq.com/nova/apply"
  });
  const ashbyNameLabel = ashbyDoc.createElement("span", { id: "lbl-name" }, { text: "Full Name" });
  const ashbyName = ashbyDoc.createElement("input", {
    name: "_systemfield_name",
    "aria-labelledby": "lbl-name",
    type: "text"
  });
  const wrappingLabel = ashbyDoc.createElement("label", {}, { text: "Years of experience" });
  const expSelect = makeSelect(
    ashbyDoc,
    { name: "experience_band" },
    [
      { value: "", text: "Select..." },
      { value: "0-2", text: "0-2 years" },
      { value: "3-5", text: "3-5 years" },
      { value: "6-9", text: "6-9 years" }
    ]
  );
  wrappingLabel.appendChild(expSelect);
  ashbyDoc.body.appendChild(ashbyNameLabel);
  ashbyDoc.body.appendChild(ashbyName);
  ashbyDoc.body.appendChild(wrappingLabel);

  const ashbyResult = autofill.applyAutofillPlan(ashbyDoc, fullCandidateProfile, {});
  assert.equal(ashbyResult.atsType, "Ashby");
  assert.equal(ashbyName.value, "Aarav Kulkarni");
  assert.equal(expSelect.value, "6-9");
});

test("Pre-filled values protection: never overwrites existing values by default, only when allowOverwrite is explicitly true", () => {
  const doc = new MockDocument({ title: "Application", url: "https://example.com/jobs/1" });
  const email = doc.createElement("input", { name: "email", type: "email", value: "custom.user@example.org" });
  const phone = doc.createElement("input", { name: "phone", type: "tel", value: "" });
  const workAuth = makeSelect(
    doc,
    { name: "work_authorization" },
    [
      { value: "", text: "Select..." },
      { value: "us_citizen", text: "US Citizen" },
      { value: "other", text: "Other Visa", selected: true }
    ]
  );
  doc.body.appendChild(email);
  doc.body.appendChild(phone);
  doc.body.appendChild(workAuth);

  const defaultRun = autofill.applyAutofillPlan(doc, fullCandidateProfile, {});
  assert.equal(email.value, "custom.user@example.org");
  assert.equal(workAuth.value, "other");
  assert.equal(phone.value, "+1-415-555-0192");
  assert.equal(defaultRun.summary.skippedExistingCount, 2);
  assert.equal(defaultRun.safety.overwroteExisting, 0);

  const overwriteRun = autofill.applyAutofillPlan(doc, fullCandidateProfile, { allowOverwrite: true });
  assert.equal(email.value, "aarav.kulkarni@example.com");
  assert.equal(workAuth.value, "us_citizen");
  assert.equal(overwriteRun.safety.overwroteExisting, 2);
});

test("File input protection: input[type=file] is never modified and reports security reason", () => {
  const doc = new MockDocument({ title: "Apply", url: "https://example.com/apply" });
  const lbl = doc.createElement("label", { for: "resume" }, { text: "Resume PDF" });
  const fileInput = doc.createElement("input", { id: "resume", name: "resume", type: "file" });
  doc.body.appendChild(lbl);
  doc.body.appendChild(fileInput);

  const res = autofill.applyAutofillPlan(doc, fullCandidateProfile, { allowOverwrite: true });
  assert.equal(fileInput.value, "");
  assert.equal(res.safety.filesTouched, 0);
  assert.equal(res.summary.manualActionCount, 1);
  assert.match(res.manualActions[0].reason, /Resume file upload requires manual selection for security/);
});

test("No-submit-button-click verification: submit/apply/next buttons never receive click events", () => {
  const doc = new MockDocument({ title: "Apply", url: "https://example.com/apply" });
  const form = doc.createElement("form", { action: "/submit" });
  const email = doc.createElement("input", { name: "email", type: "email" });
  const btnSubmit = doc.createElement("button", { type: "submit" }, { text: "Submit" });
  const inputSubmit = doc.createElement("input", { type: "submit", value: "Apply Now" });
  const btnNext = doc.createElement("button", { type: "button" }, { text: "Next" });

  let clicks = 0;
  let submits = 0;
  [btnSubmit, inputSubmit, btnNext].forEach((b) => b.addEventListener("click", () => clicks++));
  form.addEventListener("submit", () => submits++);

  form.appendChild(email);
  form.appendChild(btnSubmit);
  form.appendChild(inputSubmit);
  form.appendChild(btnNext);
  doc.body.appendChild(form);

  autofill.buildAutofillPlan(doc, fullCandidateProfile, {});
  const res = autofill.applyAutofillPlan(doc, fullCandidateProfile, {});

  assert.equal(clicks, 0);
  assert.equal(submits, 0);
  assert.equal(btnSubmit.clickCount, 0);
  assert.equal(inputSubmit.clickCount, 0);
  assert.equal(btnNext.clickCount, 0);
  assert.equal(res.safety.buttonsClicked, 0);
  assert.equal(res.safety.submitted, false);
});

test("CAPTCHA and login gate detection: detects security checks, blocks sensitive fields, and provides manual guidance", () => {
  const doc = new MockDocument({ title: "Sign in to Apply", url: "https://example.com/login" });
  const recaptchaIframe = doc.createElement("iframe", {
    src: "https://www.google.com/recaptcha/api2/anchor?k=123",
    title: "reCAPTCHA"
  });
  const captchaTokenInput = doc.createElement("textarea", {
    id: "g-recaptcha-response",
    name: "g-recaptcha-response"
  });
  const passwordInput = doc.createElement("input", {
    id: "password",
    name: "password",
    type: "password",
    "aria-label": "Password"
  });
  const emailInput = doc.createElement("input", {
    id: "login-email",
    name: "email",
    type: "email"
  });

  doc.body.appendChild(recaptchaIframe);
  doc.body.appendChild(captchaTokenInput);
  doc.body.appendChild(emailInput);
  doc.body.appendChild(passwordInput);

  const plan = autofill.applyAutofillPlan(doc, fullCandidateProfile, {});
  assert.equal(plan.blockers.hasCaptcha, true);
  assert.equal(plan.blockers.hasLoginGate, true);
  assert.equal(captchaTokenInput.value, "");
  assert.equal(passwordInput.value, "");
  assert.equal(plan.summary.blockedCount, 2);
  assert.ok(plan.blockers.captchaReasons.some((r) => /CAPTCHA/i.test(r)));
  assert.ok(plan.blockers.loginReasons.some((r) => /Authentication|password/i.test(r)));
});

test("Missing-field, unmatched select, summary confirmation, and hidden-field behavior are clearly explained", () => {
  const doc = new MockDocument({ title: "Apply", url: "https://example.com/apply" });
  const partialProfile = {
    fullName: "Neha Rao",
    email: "neha@example.com",
    summary: "Senior QA architect."
  };

  const email = doc.createElement("input", { name: "email", type: "email" });
  const gitHub = doc.createElement("input", { name: "github", type: "url", "aria-label": "GitHub Profile" });
  const salary = doc.createElement("input", { name: "expected_salary", type: "text", "aria-label": "Expected Salary" });
  const hiddenTrap = doc.createElement(
    "input",
    { name: "first_name", type: "text" },
    { style: { display: "none" }, hiddenLayout: true }
  );
  const summaryArea = doc.createElement("textarea", { name: "summary", "aria-label": "Professional Summary" });
  const roleSelect = makeSelect(
    doc,
    { name: "work_authorization", "aria-label": "Work Authorization" },
    [
      { value: "", text: "Choose..." },
      { value: "eu", text: "EU Blue Card" },
      { value: "uk", text: "UK Skilled Worker" }
    ]
  );

  [email, gitHub, salary, hiddenTrap, summaryArea, roleSelect].forEach((el) => doc.body.appendChild(el));

  const preview = autofill.buildAutofillPlan(
    doc,
    { ...partialProfile, workAuthorization: "Canadian PR" },
    { includeSummary: false }
  );

  assert.equal(hiddenTrap.value, "");
  assert.equal(preview.summary.readyCount, 1);
  assert.equal(preview.summary.missingProfileDataCount, 2);
  assert.equal(preview.summary.needsConfirmationCount, 1);
  assert.equal(preview.summary.needsManualSelectionCount, 1);

  const missingLabels = preview.fields
    .filter((f) => f.status === "missing_profile_data")
    .map((f) => f.reason);
  assert.ok(missingLabels.some((r) => r.includes("GitHub URL")));
  assert.ok(missingLabels.some((r) => r.includes("Expected Salary")));

  const confirmedRun = autofill.applyAutofillPlan(
    doc,
    { ...partialProfile, workAuthorization: "Canadian PR" },
    { includeSummary: true }
  );
  assert.equal(summaryArea.value, "Senior QA architect.");
  assert.equal(roleSelect.value, "");
  assert.equal(confirmedRun.summary.filledCount, 2);
});

test("popup.html and popup.js contain no inline scripts/handlers and no unsafe innerHTML sinks", () => {
  const popupHtml = fs.readFileSync(path.join(repoRoot, "extension", "popup.html"), "utf8");
  const popupJs = fs.readFileSync(path.join(repoRoot, "extension", "popup.js"), "utf8");

  assert.ok(!/onclick=|onchange=|onload=/i.test(popupHtml));
  assert.ok(!/<script(?![^>]*\bsrc=)/i.test(popupHtml), "Inline scripts violate MV3 CSP");
  assert.ok(!/\.innerHTML\s*=/.test(popupJs), "popup.js must use safe textContent/createElement instead of innerHTML");
  assert.ok(!/eval\(|new Function\(/.test(popupJs));
});

test("Checkboxes, radios, readOnly inputs, Turnstile/hCaptcha, and idempotent double-injection behave safely", () => {
  const doc = new MockDocument({ title: "Apply", url: "https://example.com/apply" });
  const consentCheckbox = doc.createElement("input", {
    type: "checkbox",
    "aria-label": "I accept the privacy notice"
  });
  const radioOption = doc.createElement("input", {
    type: "radio",
    name: "eeo",
    "aria-label": "Prefer not to answer"
  });
  const readonlyEmail = doc.createElement("input", {
    type: "email",
    name: "email",
    readonly: true,
    value: "locked@example.com"
  });
  const turnstileBox = doc.createElement("div", { class: "cf-turnstile", "data-sitekey": "0x123" });
  doc.body.appendChild(consentCheckbox);
  doc.body.appendChild(radioOption);
  doc.body.appendChild(readonlyEmail);
  doc.body.appendChild(turnstileBox);

  const coreSource = fs.readFileSync(path.join(repoRoot, "extension", "autofill-core.js"), "utf8");
  const sandbox = { globalThis: null };
  sandbox.globalThis = sandbox;
  vm.createContext(sandbox);
  vm.runInContext(coreSource, sandbox);
  vm.runInContext(coreSource, sandbox);

  const result = sandbox.ApplyMateAutofill.applyAutofillPlan(doc, fullCandidateProfile, {
    allowOverwrite: true
  });
  assert.equal(consentCheckbox.checked, false);
  assert.equal(radioOption.checked, false);
  assert.equal(readonlyEmail.value, "locked@example.com");
  assert.equal(result.blockers.hasCaptcha, true);
  assert.equal(result.summary.manualActionCount, 2);
});

test("popup.js end-to-end integration: loads profile/applications with X-ApplyMate-Key, suggests cover letter, validates settings, and executes autofill", async () => {
  const coreSource = fs.readFileSync(path.join(repoRoot, "extension", "autofill-core.js"), "utf8");
  const popupSource = fs.readFileSync(path.join(repoRoot, "extension", "popup.js"), "utf8");

  const popupDoc = new MockDocument({ title: "ApplyMate AI Autofill", url: "chrome-extension://test/popup.html" });
  const ids = [
    ["refresh-btn", "button"],
    ["settings-toggle", "button"],
    ["settings-panel", "section", { class: "hidden" }],
    ["api-url-input", "input", { type: "url" }],
    ["api-key-input", "input", { type: "password" }],
    ["toggle-key-visibility", "button"],
    ["pref-preview", "input", { type: "checkbox", checked: true }],
    ["settings-feedback", "div", { class: "hidden" }],
    ["save-settings-btn", "button"],
    ["reset-settings-btn", "button"],
    ["connection-pill", "span"],
    ["api-origin-label", "span"],
    ["candidate-summary", "p"],
    ["api-error-banner", "div", { class: "hidden" }],
    ["ats-badge", "span"],
    ["page-title-text", "div"],
    ["page-meta-text", "div"],
    ["blocker-alert", "div", { class: "hidden" }],
    ["suggested-app-banner", "div", { class: "hidden" }],
    ["suggested-app-title", "strong"],
    ["suggested-app-reason", "span"],
    ["use-suggested-btn", "button"],
    ["cover-letter-select", "select"],
    ["cover-letter-preview", "div", { class: "hidden" }],
    ["confirm-cover-letter", "input", { type: "checkbox" }],
    ["confirm-summary", "input", { type: "checkbox" }],
    ["allow-overwrite", "input", { type: "checkbox" }],
    ["overwrite-warning", "div", { class: "hidden" }],
    ["preview-btn", "button"],
    ["fill-btn", "button"],
    ["action-status", "div"],
    ["report-card", "section", { class: "hidden" }],
    ["stat-primary-label", "span"],
    ["stat-primary-count", "strong"],
    ["stat-skipped-count", "strong"],
    ["stat-manual-count", "strong"],
    ["group-primary-title", "summary"],
    ["group-manual-title", "summary"],
    ["group-skipped-title", "summary"],
    ["list-primary", "ul"],
    ["list-manual", "ul"],
    ["list-skipped", "ul"]
  ];

  const byId = new Map();
  for (const [id, tag, extra = {}] of ids) {
    const el = popupDoc.createElement(tag, { id, ...extra });
    popupDoc.body.appendChild(el);
    byId.set(id, el);
  }

  const targetTabDoc = new MockDocument({
    title: "Staff Backend Engineer - Acme | Greenhouse",
    url: "https://boards.greenhouse.io/acme/jobs/123"
  });
  const targetEmail = targetTabDoc.createElement("input", { id: "email", name: "email", type: "email" });
  const targetCover = targetTabDoc.createElement("textarea", {
    id: "cover_letter",
    name: "cover_letter",
    "aria-label": "Cover Letter"
  });
  const targetFile = targetTabDoc.createElement("input", { id: "resume", type: "file", "aria-label": "Resume" });
  targetTabDoc.body.appendChild(targetEmail);
  targetTabDoc.body.appendChild(targetCover);
  targetTabDoc.body.appendChild(targetFile);

  const storageState = {
    applymateExtensionSettings: {
      apiBaseUrl: "http://localhost:5080",
      apiKey: "workspace-key-123",
      previewBeforeFill: true
    }
  };
  const fetchLog = [];

  const targetSandbox = { globalThis: null, document: targetTabDoc, URL };
  targetSandbox.globalThis = targetSandbox;
  vm.createContext(targetSandbox);

  const popupSandbox = {
    globalThis: null,
    document: popupDoc,
    URL,
    fetch: async (url, init = {}) => {
      fetchLog.push({ url, headers: init.headers || {} });
      if (url.endsWith("/api/v1/candidate/profile")) {
        return {
          ok: true,
          status: 200,
          json: async () => fullCandidateProfile
        };
      }
      if (url.endsWith("/api/v1/applications")) {
        return {
          ok: true,
          status: 200,
          json: async () => [
            {
              id: "app-123",
              status: "ReadyForReview",
              coverLetter: "Tailored cover letter for Acme.",
              jobPosting: {
                company: "Acme",
                title: "Staff Backend Engineer",
                url: "https://boards.greenhouse.io/acme/jobs/123"
              }
            }
          ]
        };
      }
      return { ok: false, status: 404, json: async () => ({}) };
    },
    chrome: {
      storage: {
        local: {
          get: async (key) => ({ [key]: storageState[key] }),
          set: async (obj) => Object.assign(storageState, obj)
        }
      },
      tabs: {
        query: async () => [{ id: 42, url: targetTabDoc.location.href, title: targetTabDoc.title }]
      },
      scripting: {
        executeScript: async ({ files, func, args }) => {
          if (files) {
            for (const file of files) {
              const code = fs.readFileSync(path.join(repoRoot, "extension", file), "utf8");
              vm.runInContext(code, targetSandbox);
            }
            return [];
          }
          if (func) {
            const fnInTarget = vm.runInContext(`(${func.toString()})`, targetSandbox);
            const res = fnInTarget(...(args || []));
            return [{ result: res }];
          }
          return [];
        }
      }
    }
  };
  popupSandbox.globalThis = popupSandbox;
  vm.createContext(popupSandbox);
  vm.runInContext(coreSource, popupSandbox);
  vm.runInContext(popupSource, popupSandbox);

  await popupDoc.dispatchEventAsync("DOMContentLoaded");

  assert.equal(fetchLog.length, 2);
  assert.equal(fetchLog[0].headers["X-ApplyMate-Key"], "workspace-key-123");
  assert.equal(byId.get("connection-pill").textContent, "Connected");
  assert.equal(byId.get("ats-badge").textContent, "Greenhouse");
  assert.equal(byId.get("suggested-app-banner").classList.contains("hidden"), false);
  assert.equal(byId.get("stat-primary-count").textContent, "1");
  assert.equal(targetEmail.value, "");

  byId.get("use-suggested-btn").click();
  await new Promise((r) => setTimeout(r, 15));
  assert.equal(byId.get("confirm-cover-letter").checked, true);
  assert.equal(byId.get("stat-primary-count").textContent, "2");

  byId.get("fill-btn").click();
  await new Promise((r) => setTimeout(r, 15));
  assert.equal(targetEmail.value, "aarav.kulkarni@example.com");
  assert.equal(targetCover.value, "Tailored cover letter for Acme.");
  assert.equal(targetFile.value, "");
  assert.equal(byId.get("stat-primary-label").textContent, "Filled");
  assert.equal(byId.get("stat-primary-count").textContent, "2");

  byId.get("api-url-input").value = "https://remote-attacker.example.com";
  byId.get("save-settings-btn").click();
  await new Promise((r) => setTimeout(r, 10));
  assert.match(byId.get("settings-feedback").textContent, /http:\/\/ on localhost|restricted to localhost/i);
  assert.equal(storageState.applymateExtensionSettings.apiBaseUrl, "http://localhost:5080");

  byId.get("api-url-input").value = "http://127.0.0.1:5080/";
  byId.get("save-settings-btn").click();
  await new Promise((r) => setTimeout(r, 20));
  assert.equal(storageState.applymateExtensionSettings.apiBaseUrl, "http://127.0.0.1:5080");
});
