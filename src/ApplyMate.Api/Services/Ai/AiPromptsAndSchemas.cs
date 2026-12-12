namespace ApplyMate.Api;

public static class AiPromptsAndSchemas
{
    public const string GroundingSafetyRule =
        "CRITICAL GROUNDING RULE: Use ONLY facts explicitly present in the supplied candidate profile, resume, or job posting. " +
        "NEVER fabricate experience, employers, dates, years of experience, salaries, degrees, certifications, projects, metrics, or work authorization. " +
        "When information is missing or uncertain, return empty fields/arrays and explicitly list what is missing or uncertain.";

    public static object ResumeExtractionSchema => new
    {
        type = "object",
        properties = new Dictionary<string, object>
        {
            ["fullName"] = new { type = "string" },
            ["email"] = new { type = "string" },
            ["phone"] = new { type = "string" },
            ["headline"] = new { type = "string" },
            ["summary"] = new { type = "string" },
            ["yearsExperience"] = new { type = "number" },
            ["skills"] = new { type = "array", items = new { type = "string" } },
            ["locations"] = new { type = "array", items = new { type = "string" } },
            ["preferredJobTitles"] = new { type = "array", items = new { type = "string" } },
            ["employmentHistory"] = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    properties = new Dictionary<string, object>
                    {
                        ["company"] = new { type = "string" },
                        ["title"] = new { type = "string" },
                        ["location"] = new { type = "string" },
                        ["startDate"] = new { type = "string" },
                        ["endDate"] = new { type = "string" },
                        ["responsibilities"] = new { type = "array", items = new { type = "string" } },
                        ["achievements"] = new { type = "array", items = new { type = "string" } }
                    }
                }
            },
            ["education"] = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    properties = new Dictionary<string, object>
                    {
                        ["institution"] = new { type = "string" },
                        ["degree"] = new { type = "string" },
                        ["fieldOfStudy"] = new { type = "string" },
                        ["startYear"] = new { type = "string" },
                        ["endYear"] = new { type = "string" }
                    }
                }
            },
            ["projects"] = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    properties = new Dictionary<string, object>
                    {
                        ["name"] = new { type = "string" },
                        ["description"] = new { type = "string" },
                        ["technologies"] = new { type = "array", items = new { type = "string" } }
                    }
                }
            },
            ["achievements"] = new { type = "array", items = new { type = "string" } },
            ["certifications"] = new { type = "array", items = new { type = "string" } },
            ["missingOrUncertainFields"] = new { type = "array", items = new { type = "string" } }
        },
        required = new[]
        {
            "fullName", "email", "phone", "headline", "summary", "yearsExperience",
            "skills", "locations", "employmentHistory", "education", "projects",
            "achievements", "certifications", "missingOrUncertainFields"
        }
    };

    public static object VacancyAnalysisSchema => new
    {
        type = "object",
        properties = new Dictionary<string, object>
        {
            ["roleSummary"] = new { type = "string" },
            ["seniorityLevel"] = new { type = "string" },
            ["minYearsExperience"] = new { type = "number" },
            ["requiredSkills"] = new { type = "array", items = new { type = "string" } },
            ["preferredSkills"] = new { type = "array", items = new { type = "string" } },
            ["keyResponsibilities"] = new { type = "array", items = new { type = "string" } },
            ["uncertaintiesOrAmbiguities"] = new { type = "array", items = new { type = "string" } }
        },
        required = new[] { "roleSummary", "seniorityLevel", "requiredSkills", "preferredSkills", "keyResponsibilities", "uncertaintiesOrAmbiguities" }
    };

    public static object ResumeImprovementSchema => new
    {
        type = "object",
        properties = new Dictionary<string, object>
        {
            ["summaryRecommendation"] = new { type = "string" },
            ["keywordsToHighlight"] = new { type = "array", items = new { type = "string" } },
            ["bulletImprovements"] = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    properties = new Dictionary<string, object>
                    {
                        ["section"] = new { type = "string" },
                        ["currentObservation"] = new { type = "string" },
                        ["suggestedImprovement"] = new { type = "string" },
                        ["requiresCandidateConfirmation"] = new { type = "boolean" }
                    }
                }
            },
            ["missingEvidenceWarnings"] = new { type = "array", items = new { type = "string" } }
        },
        required = new[] { "summaryRecommendation", "keywordsToHighlight", "bulletImprovements", "missingEvidenceWarnings" }
    };

    public static object CandidateJobMatchSchema => new
    {
        type = "object",
        properties = new Dictionary<string, object>
        {
            ["alignmentSummary"] = new { type = "string" },
            ["strongestMatches"] = new { type = "array", items = new { type = "string" } },
            ["skillGaps"] = new { type = "array", items = new { type = "string" } },
            ["experienceAssessment"] = new { type = "string" },
            ["requirementsNeedingVerification"] = new { type = "array", items = new { type = "string" } },
            ["potentialConcerns"] = new { type = "array", items = new { type = "string" } },
            ["recommendedNextStep"] = new { type = "string" }
        },
        required = new[]
        {
            "alignmentSummary", "strongestMatches", "skillGaps", "experienceAssessment",
            "requirementsNeedingVerification", "potentialConcerns", "recommendedNextStep"
        }
    };

    public static object TailoredResumeSchema => new
    {
        type = "object",
        properties = new Dictionary<string, object>
        {
            ["headline"] = new { type = "string" },
            ["tailoredSummary"] = new { type = "string" },
            ["prioritizedSkills"] = new { type = "array", items = new { type = "string" } },
            ["highlightedExperience"] = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    properties = new Dictionary<string, object>
                    {
                        ["company"] = new { type = "string" },
                        ["title"] = new { type = "string" },
                        ["period"] = new { type = "string" },
                        ["bullets"] = new { type = "array", items = new { type = "string" } }
                    }
                }
            },
            ["highlightedProjects"] = new { type = "array", items = new { type = "string" } },
            ["improvementSuggestions"] = new { type = "array", items = new { type = "string" } },
            ["missingRequirementsWarnings"] = new { type = "array", items = new { type = "string" } }
        },
        required = new[]
        {
            "headline", "tailoredSummary", "prioritizedSkills", "highlightedExperience",
            "highlightedProjects", "improvementSuggestions", "missingRequirementsWarnings"
        }
    };

    public static object ApplicationQuestionSchema => new
    {
        type = "object",
        properties = new Dictionary<string, object>
        {
            ["questionIntent"] = new { type = "string" },
            ["verifiedFactsUsed"] = new { type = "array", items = new { type = "string" } },
            ["draftAnswer"] = new { type = "string" },
            ["assumptionsOrMissingInfo"] = new { type = "array", items = new { type = "string" } },
            ["requiresManualInput"] = new { type = "boolean" }
        },
        required = new[] { "questionIntent", "verifiedFactsUsed", "draftAnswer", "assumptionsOrMissingInfo", "requiresManualInput" }
    };

    public static object OutreachDraftSchema => new
    {
        type = "object",
        properties = new Dictionary<string, object>
        {
            ["subject"] = new { type = "string" },
            ["body"] = new { type = "string" },
            ["verifiedFactsReferenced"] = new { type = "array", items = new { type = "string" } },
            ["reviewChecklist"] = new { type = "array", items = new { type = "string" } }
        },
        required = new[] { "subject", "body", "verifiedFactsReferenced", "reviewChecklist" }
    };

    public static object ProfileSummarySchema => new
    {
        type = "object",
        properties = new Dictionary<string, object>
        {
            ["headlineSuggestion"] = new { type = "string" },
            ["conciseSummary"] = new { type = "string" },
            ["executivePitch"] = new { type = "string" },
            ["groundedFactsUsed"] = new { type = "array", items = new { type = "string" } },
            ["missingProfileDetails"] = new { type = "array", items = new { type = "string" } }
        },
        required = new[] { "headlineSuggestion", "conciseSummary", "executivePitch", "groundedFactsUsed", "missingProfileDetails" }
    };

    public static object InterviewQuestionsSchema => new
    {
        type = "object",
        properties = new Dictionary<string, object>
        {
            ["questions"] = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    properties = new Dictionary<string, object>
                    {
                        ["category"] = new { type = "string" },
                        ["question"] = new { type = "string" },
                        ["rationale"] = new { type = "string" },
                        ["starSituationHint"] = new { type = "string" },
                        ["starTaskHint"] = new { type = "string" },
                        ["starActionHint"] = new { type = "string" },
                        ["starResultHint"] = new { type = "string" },
                        ["groundedCandidateFacts"] = new { type = "array", items = new { type = "string" } },
                        ["gapsToVerify"] = new { type = "array", items = new { type = "string" } }
                    }
                }
            }
        },
        required = new[] { "questions" }
    };

    public static object InterviewEvaluationSchema => new
    {
        type = "object",
        properties = new Dictionary<string, object>
        {
            ["scoreOutOfTen"] = new { type = "integer" },
            ["strengths"] = new { type = "array", items = new { type = "string" } },
            ["gapsOrRisks"] = new { type = "array", items = new { type = "string" } },
            ["improvedStarOutline"] = new { type = "string" },
            ["likelyFollowUpQuestion"] = new { type = "string" }
        },
        required = new[] { "scoreOutOfTen", "strengths", "gapsOrRisks", "improvedStarOutline", "likelyFollowUpQuestion" }
    };
}
