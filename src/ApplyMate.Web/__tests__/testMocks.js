import { vi } from "vitest";

export const SAMPLE_PROFILE = {
  id: 1,
  fullName: "Ada Lovelace",
  email: "ada@example.com",
  phone: "+1 555-0199",
  headline: "Staff Distributed Systems Engineer",
  summary: "Architecting resilient backend platforms in C#, Go, and PostgreSQL.",
  yearsExperience: 7,
  skills: ["C#", ".NET", "PostgreSQL", "Docker", "Kubernetes"],
  locations: ["Remote", "London"],
  employmentHistoryJson: JSON.stringify([
    {
      company: "Analytical Engine Co",
      title: "Senior Backend Engineer",
      location: "London",
      startDate: "2021-03",
      endDate: "Present",
      responsibilities: ["Designed distributed job scheduler"],
      achievements: ["Cut p99 latency by 40%"]
    }
  ]),
  educationJson: JSON.stringify([
    {
      institution: "University of London",
      degree: "B.S.",
      fieldOfStudy: "Mathematics",
      startYear: "2013",
      endYear: "2017"
    }
  ]),
  remotePreferred: true,
  noticePeriod: "30 days",
  expectedSalary: "$180,000",
  updatedAtUtc: "2026-12-10T10:00:00Z",
  preferredWorkModes: ["Remote", "Hybrid"],
  preferredJobTitles: ["Staff Backend Engineer", "Principal Engineer"],
  employmentTypes: ["Full-time"],
  currentCompensation: "$160,000",
  workAuthorization: "UK Citizen",
  linkedInUrl: "https://linkedin.com/in/adalovelace",
  gitHubUrl: "https://github.com/adalovelace",
  portfolioUrl: "https://adalovelace.dev",
  skillDetailsJson: JSON.stringify([
    { name: "C#", proficiency: "Expert", years: 7 }
  ]),
  projectsJson: JSON.stringify([
    {
      name: "QueueMesh",
      description: "High-throughput task orchestrator",
      technologies: ["C#", "PostgreSQL"]
    }
  ]),
  achievementsJson: JSON.stringify(["Speaker at .NET Conf"]),
  certificationsJson: JSON.stringify(["CKA"]),
  completeness: {
    score: 95,
    completedSections: [
      "ContactInfo",
      "HeadlineAndSummary",
      "Experience",
      "Skills",
      "EmploymentHistory",
      "Education",
      "PreferencesAndWorkAuth",
      "ProjectsAndCertifications"
    ],
    missingSections: [],
    nextRecommendedSteps: []
  },
  pendingSuggestionsCount: 1
};

export const SAMPLE_SUGGESTIONS = [
  {
    id: "11111111-1111-1111-1111-111111111111",
    resumeDocumentId: "22222222-2222-2222-2222-222222222222",
    fieldName: "headline",
    suggestedValueJson: JSON.stringify("Principal .NET & Cloud Platform Engineer"),
    rationale: "Extracted from uploaded resume header.",
    confidenceNote: "Grounded in resume text.",
    status: "Pending",
    createdAtUtc: "2026-12-11T12:00:00Z",
    reviewedAtUtc: null
  }
];

export const SAMPLE_RESUMES = [
  {
    id: "22222222-2222-2222-2222-222222222222",
    fileName: "ada-backend-resume.pdf",
    contentType: "application/pdf",
    sizeBytes: 48200,
    uploadedAtUtc: "2026-12-10T12:00:00Z",
    versionLabel: "Backend v1",
    targetRole: "Staff Backend Engineer",
    isPrimary: true,
    parseStatus: "Completed",
    parseSource: "Fallback",
    parseWarning: null,
    fileSha256: "abc123"
  }
];

export const SAMPLE_JOBS = [
  {
    id: "33333333-3333-3333-3333-333333333333",
    externalId: "gh-101",
    source: "greenhouse",
    company: "CloudScale Inc",
    title: "Senior .NET Platform Engineer",
    location: "Remote - US/UK",
    url: "https://boards.greenhouse.io/cloudscale/jobs/101",
    description: "Build resilient microservices with C#, .NET, PostgreSQL, and Kubernetes.",
    isRemote: true,
    skills: ["C#", ".NET", "PostgreSQL", "Kubernetes", "Kafka"],
    preferredSkills: ["Docker", "Terraform"],
    workMode: "Remote",
    employmentType: "Full-time",
    experienceLevel: "Senior",
    minYearsExperience: 5,
    compensationText: "$175,000 - $200,000",
    isSaved: false,
    isDismissed: false,
    isStale: false,
    discoveredAtUtc: "2026-12-11T08:00:00Z"
  },
  {
    id: "44444444-4444-4444-4444-444444444444",
    externalId: "lv-202",
    source: "lever",
    company: "DataPulse",
    title: "Distributed Systems Engineer",
    location: "London",
    url: "https://jobs.lever.co/datapulse/202",
    description: "Own event pipelines in Go and PostgreSQL.",
    isRemote: false,
    skills: ["Go", "PostgreSQL"],
    preferredSkills: ["Docker"],
    workMode: "Hybrid",
    employmentType: "Full-time",
    experienceLevel: "Mid",
    minYearsExperience: 3,
    isSaved: true,
    isDismissed: false,
    isStale: false,
    discoveredAtUtc: "2026-12-11T09:00:00Z"
  }
];

export const SAMPLE_MATCHES = [
  {
    job: SAMPLE_JOBS[0],
    score: 86,
    matchedSkills: ["C#", ".NET", "PostgreSQL", "Kubernetes"],
    missingSkills: ["Kafka"],
    preferredMatchedSkills: ["Docker"],
    explanation:
      "Alignment score 86/100 (Matched 4 of 5 required skills; experience: Aligned; work mode: Aligned). Note: this alignment score reflects profile-to-vacancy criteria coverage, not a hiring probability.",
    experienceCompatibility: "Aligned",
    seniorityCompatibility: "Aligned",
    locationCompatibility: "Compatible",
    remoteCompatibility: "Aligned",
    employmentTypeCompatibility: "Aligned",
    noticePeriodCompatibility: "Provided (30 days)",
    compensationCompatibility: "Disclosed ($175,000 - $200,000)",
    verificationNeeded: ["Confirm Kafka hands-on depth."],
    concerns: [],
    recommendationReasons: ["Meets experience requirement (7 yrs vs 5+ yrs listed)."],
    breakdown: {
      requiredSkillsScore: 36,
      preferredSkillsScore: 8,
      experienceScore: 15,
      titleRelevanceScore: 10,
      locationScore: 5,
      remoteScore: 5,
      employmentTypeScore: 5
    }
  }
];

export const SAMPLE_APPLICATIONS = [
  {
    id: "55555555-5555-5555-5555-555555555555",
    jobPostingId: SAMPLE_JOBS[0].id,
    jobPosting: SAMPLE_JOBS[0],
    resumeDocumentId: SAMPLE_RESUMES[0].id,
    tailoredResumeId: null,
    status: "Preparing",
    notes: "Verify Kubernetes cluster scale examples.",
    coverLetter: "Dear CloudScale team, I am excited to apply.",
    roleCategory: "Platform",
    recruiterName: "Samira Khan",
    recruiterEmail: "samira@cloudscale.example",
    recruiterNotes: "",
    compensationDetails: "$185k",
    followUpAtUtc: "2026-12-18T15:00:00Z",
    interviewAtUtc: null,
    appliedAtUtc: null,
    applicationAnswersJson: "[]",
    createdAtUtc: "2026-12-11T10:00:00Z",
    updatedAtUtc: "2026-12-11T10:30:00Z"
  }
];

export const SAMPLE_ANALYTICS = {
  fromUtc: null,
  toUtc: null,
  sourceFilter: null,
  jobsDiscovered: 2,
  jobsSaved: 1,
  jobsDismissed: 0,
  applicationsTotal: 1,
  applicationsPrepared: 1,
  applicationsReadyForReview: 0,
  applicationsSubmitted: 0,
  assessments: 0,
  screenings: 0,
  interviewsReceived: 0,
  offersReceived: 0,
  rejections: 0,
  withdrawn: 0,
  followUpsDueCount: 1,
  overdueFollowUpsCount: 0,
  upcomingInterviewsCount: 0,
  conversionRates: {
    savedToPreparedPct: 100,
    preparedToSubmittedPct: 0,
    submittedToInterviewPct: 0,
    interviewToOfferPct: 0
  },
  metricDefinitions: {
    applicationsPrepared:
      "Pre-submission pipeline records in Discovered, Interested, Saved, Preparing, or ReadyForReview stages.",
    applicationsSubmitted:
      "Applications explicitly submitted (Applied, Assessment, RecruiterScreening, Interview, Offer, Rejected, or any record with AppliedAtUtc set).",
    savedToPreparedPct: "Percentage of saved jobs that entered preparation or submission.",
    preparedToSubmittedPct: "Percentage of non-withdrawn pipeline applications that reached explicit submission.",
    submittedToInterviewPct: "Post-submission interview rate excluding incomplete pre-submission drafts.",
    interviewToOfferPct: "Offer conversion rate among applications that reached interview stage."
  },
  stagesBreakdown: {
    Discovered: 0,
    Interested: 0,
    Saved: 0,
    Preparing: 1,
    ReadyForReview: 0,
    Applied: 0,
    Assessment: 0,
    RecruiterScreening: 0,
    Interview: 0,
    Offer: 0,
    Rejected: 0,
    Withdrawn: 0
  },
  activityOverTime: [
    {
      date: "2026-12-11",
      jobsDiscovered: 2,
      applicationsStarted: 1,
      applicationsSubmitted: 0
    }
  ],
  bySource: [
    {
      source: "greenhouse",
      jobsDiscovered: 1,
      jobsSaved: 0,
      applicationsTotal: 1,
      applicationsSubmitted: 0,
      interviewsReceived: 0,
      offersReceived: 0
    }
  ],
  byRoleCategory: [
    {
      roleCategory: "Platform",
      total: 1,
      prepared: 1,
      submitted: 0,
      interviewsReceived: 0,
      offersReceived: 0
    }
  ],
  dueTasks: [
    {
      kind: "ApplicationFollowUp",
      taskId: null,
      jobApplicationId: SAMPLE_APPLICATIONS[0].id,
      company: "CloudScale Inc",
      JobTitle: "Senior .NET Platform Engineer",
      jobTitle: "Senior .NET Platform Engineer",
      stage: "Preparing",
      title: "Review application before submission",
      dueAtUtc: "2026-12-18T15:00:00Z",
      isOverdue: false,
      notes: ""
    }
  ],
  upcomingInterviews: []
};

export const SAMPLE_SETTINGS = {
  id: 1,
  matchingWeights: {
    requiredSkillWeight: 45,
    preferredSkillWeight: 15,
    experienceWeight: 15,
    titleWeight: 10,
    locationWeight: 5,
    remoteWeight: 5,
    employmentTypeWeight: 5,
    minimumScoreFilter: 0
  },
  allowedStageTransitions: {
    Preparing: ["Saved", "ReadyForReview", "Applied", "Rejected", "Withdrawn"]
  },
  retentionDays: 180,
  autoMarkStaleAfterDays: 30,
  preferInteractionsApi: true,
  updatedAtUtc: "2026-12-10T10:00:00Z"
};

export function createJsonResponse(data, status = 200, extraHeaders = {}) {
  const headersMap = new Map(
    Object.entries({
      "content-type": "application/json",
      ...extraHeaders
    }).map(([k, v]) => [k.toLowerCase(), String(v)])
  );

  return {
    ok: status >= 200 && status < 300,
    status,
    headers: {
      get: (name) => headersMap.get(String(name).toLowerCase()) ?? null
    },
    text: async () => (status === 204 ? "" : JSON.stringify(data)),
    json: async () => data,
    blob: async () => new Blob([JSON.stringify(data)], { type: "application/json" })
  };
}

export function createBinaryResponse(filename, contentType = "application/octet-stream") {
  const headersMap = new Map([
    ["content-type", contentType],
    ["content-disposition", `attachment; filename="${filename}"`]
  ]);
  return {
    ok: true,
    status: 200,
    headers: {
      get: (name) => headersMap.get(String(name).toLowerCase()) ?? null
    },
    blob: async () => new Blob(["mock-binary"], { type: contentType }),
    text: async () => "mock-binary"
  };
}

export function setupDefaultFetchMock(overrides = {}) {
  const fn = vi.fn(async (rawUrl, options = {}) => {
    const url = String(rawUrl).replace(/^https?:\/\/[^/]+/, "");
    const method = (options.method || "GET").toUpperCase();

    if (typeof overrides === "function") {
      const custom = await overrides(url, method, options);
      if (custom !== undefined) return custom;
    }

    const key = `${method} ${url.split("?")[0]}`;
    if (overrides[key]) {
      return typeof overrides[key] === "function"
        ? overrides[key](url, options)
        : overrides[key];
    }

    if (url.startsWith("/health")) {
      return createJsonResponse({
        status: "healthy",
        database: "connected",
        geminiConfigured: true
      });
    }
    if (url === "/api/v1/auth/status") {
      return createJsonResponse({
        authenticationRequired: false,
        registrationEnabled: true
      });
    }
    if (url === "/api/v1/auth/me") {
      return createJsonResponse({ authenticated: false });
    }
    if (url.startsWith("/api/v1/system/security")) {
      return createJsonResponse({
        localOnlyMode: true,
        environment: "Development",
        authenticationRequired: false,
        workspaceAuthEnabled: false,
        authHeaderName: "X-ApplyMate-Key",
        gemini: { configured: true, model: "gemini-4-hydrogen" },
        jobDiscovery: {
          automaticEnabled: true,
          intervalMinutes: 360,
          adzunaConfigured: false,
          joobleConfigured: false
        }
      });
    }
    if (url === "/api/v1/candidate/profile" && method === "GET") {
      return createJsonResponse(SAMPLE_PROFILE);
    }
    if (url === "/api/v1/candidate/profile" && method === "PUT") {
      const body = JSON.parse(options.body || "{}");
      return createJsonResponse({ ...SAMPLE_PROFILE, ...body });
    }
    if (url === "/api/v1/candidate/suggestions" && method === "GET") {
      return createJsonResponse(SAMPLE_SUGGESTIONS);
    }
    if (url.startsWith("/api/v1/candidate/suggestions/") && url.endsWith("/review")) {
      return createJsonResponse({ ...SAMPLE_SUGGESTIONS[0], status: "Approved" });
    }
    if (url === "/api/v1/candidate/profile/generate-summary") {
      return createJsonResponse({
        suggestionId: SAMPLE_SUGGESTIONS[0].id,
        headlineSuggestion: "Principal .NET & Cloud Platform Engineer",
        conciseSummary: "7 years delivering resilient cloud services.",
        executivePitch: "Built distributed systems at scale.",
        groundedFactsUsed: ["C#", "PostgreSQL"],
        missingProfileDetails: []
      });
    }
    if (url === "/api/v1/resumes" && method === "GET") {
      return createJsonResponse(SAMPLE_RESUMES);
    }
    if (url.startsWith("/api/v1/resumes/tailored") && url.includes("/export")) {
      return createBinaryResponse("tailored-resume.pdf", "application/pdf");
    }
    if (url.startsWith("/api/v1/resumes/tailored") && method === "GET") {
      return createJsonResponse([]);
    }
    if (url.startsWith("/api/v1/resumes/") && method === "GET") {
      return createJsonResponse({
        ...SAMPLE_RESUMES[0],
        extractedText: "Ada Lovelace — Senior .NET Engineer\nC#, PostgreSQL, Docker",
        parsedProfile: {},
        suggestions: []
      });
    }
    if (url === "/api/v1/jobs/providers" && method === "GET") {
      return createJsonResponse({
        automaticDiscoveryEnabled: true,
        intervalMinutes: 360,
        providers: [
          { key: "greenhouse", label: "Greenhouse", requiresSlug: true, configured: true },
          { key: "lever", label: "Lever", requiresSlug: true, configured: true },
          { key: "ashby", label: "Ashby", requiresSlug: true, configured: true },
          { key: "smartrecruiters", label: "SmartRecruiters", requiresSlug: true, configured: true },
          { key: "remotive", label: "Remotive (Global Remote)", requiresSlug: false, configured: true },
          { key: "adzuna", label: "Adzuna (India-wide)", requiresSlug: false, configured: false },
          { key: "jooble", label: "Jooble (India-wide)", requiresSlug: false, configured: false }
        ]
      });
    }
    if (url === "/api/v1/jobs/sources" && method === "GET") {
      return createJsonResponse([]);
    }
    if (url.startsWith("/api/v1/jobs/discovery-runs")) {
      return createJsonResponse([]);
    }
    if (url.startsWith("/api/v1/jobs/matches")) {
      return createJsonResponse(SAMPLE_MATCHES);
    }
    if (url.startsWith("/api/v1/jobs") && method === "GET") {
      return createJsonResponse(SAMPLE_JOBS, 200, {
        "x-total-count": String(SAMPLE_JOBS.length)
      });
    }
    if (url === "/api/v1/applications/stages") {
      return createJsonResponse({
        stages: [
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
        ],
        transitions: {
          Preparing: ["Saved", "ReadyForReview", "Applied", "Rejected", "Withdrawn"]
        }
      });
    }
    if (url.startsWith("/api/v1/applications/export")) {
      return createBinaryResponse("applymate-applications.json", "application/json");
    }
    if (url.startsWith("/api/v1/applications/") && method === "GET") {
      return createJsonResponse({
        application: SAMPLE_APPLICATIONS[0],
        events: [
          {
            id: "ev-1",
            eventType: "Created",
            summary: "Application created in stage 'Preparing'.",
            createdAtUtc: "2026-12-11T10:00:00Z"
          }
        ],
        tasks: [],
        interviewPrepItems: [],
        allowedNextStages: ["Saved", "ReadyForReview", "Applied", "Rejected", "Withdrawn"]
      });
    }
    if (url.startsWith("/api/v1/applications") && method === "GET") {
      return createJsonResponse(SAMPLE_APPLICATIONS);
    }
    if (url === "/api/v1/ai/status") {
      return createJsonResponse({
        configuration: {
          configured: true,
          provider: "Google Gemini",
          apiInterface: "Interactions API",
          endpoint: "https://generativelanguage.googleapis.com/v1/interactions",
          model: "gemini-4-hydrogen",
          modelCompatibility: "Supported current model"
        },
        usageSummary: {
          totalCalls: 4,
          successfulCalls: 4,
          failedCalls: 0,
          totalTokens: 1850,
          lastCallAtUtc: "2026-12-11T12:00:00Z"
        },
        recentLogs: []
      });
    }
    if (url.startsWith("/api/v1/interview-prep") && method === "GET") {
      return createJsonResponse([]);
    }
    if (url.startsWith("/api/v1/analytics/export")) {
      return createBinaryResponse("applymate-analytics.json", "application/json");
    }
    if (url.startsWith("/api/v1/analytics/overview")) {
      return createJsonResponse(SAMPLE_ANALYTICS);
    }
    if (url === "/api/v1/settings" && method === "GET") {
      return createJsonResponse(SAMPLE_SETTINGS);
    }
    if (url === "/api/v1/data/export") {
      return createBinaryResponse("applymate-backup.json", "application/json");
    }

    return createJsonResponse({});
  });

  globalThis.fetch = fn;
  return fn;
}
