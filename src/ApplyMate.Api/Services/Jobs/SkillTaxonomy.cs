using System.Text.RegularExpressions;

namespace ApplyMate.Api;

public static partial class SkillTaxonomy
{
    private sealed record SkillRule(string Canonical, Regex[] Patterns);

    private static readonly IReadOnlyList<SkillRule> Rules = BuildRules();
    private static readonly IReadOnlyDictionary<string, string> AliasLookup = BuildAliasLookup();

    private static IReadOnlyList<SkillRule> BuildRules()
    {
        var specs = new (string Canonical, bool CaseSensitive, string[] RawPatterns)[]
        {
            // Languages
            ("C#", false, [@"C#"]),
            (".NET", false, [@"\.NET(?:\s+(?:Core|Framework|[5-9]|10))?", @"dotnet"]),
            ("F#", false, [@"F#"]),
            ("Java", false, [@"Java"]),
            ("Kotlin", false, [@"Kotlin"]),
            ("Scala", false, [@"Scala"]),
            ("Groovy", false, [@"Groovy"]),
            ("Python", false, [@"Python"]),
            ("TypeScript", false, [@"TypeScript"]),
            ("JavaScript", false, [@"JavaScript", @"ECMAScript"]),
            ("Node.js", false, [@"Node\.js", @"NodeJS", @"Node\s+js"]),
            ("Rust", false, [@"Rust"]),
            ("C++", false, [@"C\+\+(?:11|14|17|20|23)?"]),
            ("Ruby", false, [@"Ruby(?!\s+on\s+Rails)"]),
            ("PHP", false, [@"PHP"]),
            ("Swift", false, [@"Swift(?!UI)"]),
            ("Objective-C", false, [@"Objective-C"]),
            ("Dart", false, [@"Dart"]),
            ("Elixir", false, [@"Elixir"]),
            ("Erlang", false, [@"Erlang"]),
            ("Haskell", false, [@"Haskell"]),
            ("SQL", false, [@"SQL"]),
            ("Bash", false, [@"Bash", @"Shell\s+Scripting"]),
            ("PowerShell", false, [@"PowerShell"]),

            // Backend & Web Frameworks
            ("ASP.NET Core", false, [@"ASP\.NET(?:\s+Core)?"]),
            ("Entity Framework Core", false, [@"Entity\s+Framework(?:\s+Core)?", @"EF\s+Core"]),
            ("Dapper", false, [@"Dapper"]),
            ("SignalR", false, [@"SignalR"]),
            ("Blazor", false, [@"Blazor"]),
            ("Spring Boot", false, [@"Spring\s+Boot", @"Spring\s+Framework", @"Spring\s+MVC"]),
            ("Hibernate", false, [@"Hibernate"]),
            ("Micronaut", false, [@"Micronaut"]),
            ("Quarkus", false, [@"Quarkus"]),
            ("Django", false, [@"Django"]),
            ("FastAPI", false, [@"FastAPI"]),
            ("Flask", false, [@"Flask"]),
            ("SQLAlchemy", false, [@"SQLAlchemy"]),
            ("Celery", false, [@"Celery"]),
            ("Pydantic", false, [@"Pydantic"]),
            ("Express.js", false, [@"Express\.js", @"ExpressJS"]),
            ("NestJS", false, [@"NestJS", @"Nest\.js"]),
            ("Fastify", false, [@"Fastify"]),
            ("Ruby on Rails", false, [@"Ruby\s+on\s+Rails"]),
            ("Laravel", false, [@"Laravel"]),
            ("Symfony", false, [@"Symfony"]),
            ("Phoenix", false, [@"Phoenix\s+Framework"]),
            ("Gin", true, [@"Gin"]),

            // Frontend & Mobile
            ("React", false, [@"React(?:\.?js)?(?!\s+Native)", @"ReactJS"]),
            ("React Native", false, [@"React\s+Native"]),
            ("Next.js", false, [@"Next\.js", @"NextJS"]),
            ("Redux", false, [@"Redux"]),
            ("Angular", false, [@"Angular(?:\.?js)?"]),
            ("Vue.js", false, [@"Vue\.js", @"VueJS", @"Vue"]),
            ("Nuxt.js", false, [@"Nuxt\.js", @"NuxtJS", @"Nuxt"]),
            ("Svelte", false, [@"SvelteKit", @"Svelte"]),
            ("Astro", true, [@"Astro"]),
            ("HTML5", false, [@"HTML5", @"HTML"]),
            ("CSS3", false, [@"CSS3", @"CSS"]),
            ("Tailwind CSS", false, [@"Tailwind\s*CSS", @"Tailwind"]),
            ("Sass", false, [@"Sass", @"SCSS"]),
            ("WebAssembly", false, [@"WebAssembly", @"Wasm"]),
            ("Vite", false, [@"Vite"]),
            ("Webpack", false, [@"Webpack"]),
            ("Flutter", false, [@"Flutter"]),
            ("SwiftUI", false, [@"SwiftUI"]),
            ("Jetpack Compose", false, [@"Jetpack\s+Compose"]),
            ("Android", false, [@"Android"]),
            ("iOS", true, [@"iOS"]),

            // APIs, Architecture & Messaging
            ("REST", true, [@"REST(?:ful)?(?:\s+APIs?)?"]),
            ("GraphQL", false, [@"GraphQL"]),
            ("gRPC", false, [@"gRPC"]),
            ("WebSockets", false, [@"WebSockets?"]),
            ("OpenAPI", false, [@"OpenAPI", @"Swagger"]),
            ("OAuth2", false, [@"OAuth\s*2(?:\.0)?", @"OAuth"]),
            ("OIDC", false, [@"OIDC", @"OpenID\s+Connect"]),
            ("JWT", true, [@"JWT"]),
            ("SAML", true, [@"SAML"]),
            ("Microservices", false, [@"Microservices?"]),
            ("Event-Driven Architecture", false, [@"Event[- ]Driven(?:\s+Architecture)?"]),
            ("Domain-Driven Design", false, [@"Domain[- ]Driven\s+Design", @"DDD"]),
            ("CQRS", true, [@"CQRS"]),
            ("Kafka", false, [@"(?:Apache\s+)?Kafka"]),
            ("RabbitMQ", false, [@"RabbitMQ"]),
            ("NATS", true, [@"NATS"]),
            ("Apache Pulsar", false, [@"(?:Apache\s+)?Pulsar"]),
            ("Amazon SQS", false, [@"(?:Amazon|AWS)\s+SQS", @"SQS"]),
            ("Amazon SNS", false, [@"(?:Amazon|AWS)\s+SNS", @"SNS"]),
            ("Azure Service Bus", false, [@"Azure\s+Service\s+Bus"]),

            // Databases & Storage
            ("PostgreSQL", false, [@"PostgreSQL", @"Postgres"]),
            ("MySQL", false, [@"MySQL"]),
            ("MariaDB", false, [@"MariaDB"]),
            ("SQL Server", false, [@"(?:MS\s*)?SQL\s+Server", @"MSSQL", @"T-SQL"]),
            ("Oracle DB", false, [@"Oracle\s+(?:DB|Database)", @"PL/SQL"]),
            ("SQLite", false, [@"SQLite"]),
            ("MongoDB", false, [@"MongoDB"]),
            ("Redis", false, [@"Redis"]),
            ("Elasticsearch", false, [@"Elasticsearch", @"OpenSearch"]),
            ("Cassandra", false, [@"Cassandra"]),
            ("DynamoDB", false, [@"DynamoDB"]),
            ("Cosmos DB", false, [@"Cosmos\s*DB"]),
            ("CockroachDB", false, [@"CockroachDB"]),
            ("ClickHouse", false, [@"ClickHouse"]),
            ("Snowflake", false, [@"Snowflake"]),
            ("BigQuery", false, [@"BigQuery"]),
            ("Redshift", false, [@"Redshift"]),
            ("Databricks", false, [@"Databricks"]),
            ("DuckDB", false, [@"DuckDB"]),
            ("Pinecone", false, [@"Pinecone"]),
            ("pgvector", false, [@"pgvector"]),
            ("Qdrant", false, [@"Qdrant"]),

            // Cloud & Infrastructure
            ("AWS", false, [@"AWS", @"Amazon\s+Web\s+Services"]),
            ("Azure", false, [@"(?:Microsoft\s+)?Azure"]),
            ("GCP", false, [@"GCP", @"Google\s+Cloud(?:\s+Platform)?"]),
            ("Cloudflare", false, [@"Cloudflare"]),
            ("Docker", false, [@"Docker"]),
            ("Kubernetes", false, [@"Kubernetes", @"K8s"]),
            ("Helm", false, [@"Helm"]),
            ("Terraform", false, [@"Terraform"]),
            ("OpenTofu", false, [@"OpenTofu"]),
            ("Pulumi", false, [@"Pulumi"]),
            ("Ansible", false, [@"Ansible"]),
            ("AWS CDK", false, [@"AWS\s+CDK"]),
            ("Bicep", false, [@"Bicep"]),
            ("Linux", false, [@"Linux"]),
            ("Nginx", false, [@"Nginx"]),
            ("Istio", false, [@"Istio"]),
            ("HashiCorp Vault", false, [@"HashiCorp\s+Vault"]),

            // CI/CD, DevOps & Observability
            ("Git", false, [@"Git"]),
            ("GitHub Actions", false, [@"GitHub\s+Actions"]),
            ("GitLab CI", false, [@"GitLab\s+CI(?:/CD)?"]),
            ("Jenkins", false, [@"Jenkins"]),
            ("CircleCI", false, [@"CircleCI"]),
            ("Azure DevOps", false, [@"Azure\s+DevOps"]),
            ("ArgoCD", false, [@"Argo\s*CD"]),
            ("CI/CD", false, [@"CI/CD"]),
            ("Prometheus", false, [@"Prometheus"]),
            ("Grafana", false, [@"Grafana"]),
            ("Datadog", false, [@"Datadog"]),
            ("OpenTelemetry", false, [@"OpenTelemetry", @"OTel"]),
            ("Sentry", false, [@"Sentry"]),
            ("Splunk", false, [@"Splunk"]),
            ("New Relic", false, [@"New\s+Relic"]),
            ("Jaeger", false, [@"Jaeger"]),

            // Data Engineering, ML & AI
            ("Apache Spark", false, [@"(?:Apache\s+)?PySpark", @"Apache\s+Spark"]),
            ("Apache Airflow", false, [@"(?:Apache\s+)?Airflow"]),
            ("dbt", false, [@"dbt"]),
            ("Apache Flink", false, [@"(?:Apache\s+)?Flink"]),
            ("Pandas", false, [@"Pandas"]),
            ("NumPy", false, [@"NumPy"]),
            ("Scikit-learn", false, [@"Scikit-learn", @"sklearn"]),
            ("PyTorch", false, [@"PyTorch"]),
            ("TensorFlow", false, [@"TensorFlow"]),
            ("Hugging Face", false, [@"Hugging\s*Face"]),
            ("LangChain", false, [@"LangChain"]),
            ("LlamaIndex", false, [@"LlamaIndex"]),
            ("OpenAI API", false, [@"OpenAI(?:\s+API)?"]),
            ("Gemini API", false, [@"(?:Google\s+)?Gemini(?:\s+API)?"]),
            ("RAG", true, [@"RAG", @"Retrieval[- ]Augmented\s+Generation"]),
            ("LLM", false, [@"LLMs?", @"Large\s+Language\s+Models?"]),
            ("Vector Databases", false, [@"Vector\s+Databases?", @"Vector\s+DB"]),
            ("MLflow", false, [@"MLflow"]),
            ("Kubeflow", false, [@"Kubeflow"]),
            ("ONNX", false, [@"ONNX"]),
            ("CUDA", false, [@"CUDA"]),

            // Testing & Quality
            ("xUnit", false, [@"xUnit"]),
            ("NUnit", false, [@"NUnit"]),
            ("MSTest", false, [@"MSTest"]),
            ("JUnit", false, [@"JUnit"]),
            ("Pytest", false, [@"Pytest"]),
            ("Jest", false, [@"Jest"]),
            ("Vitest", false, [@"Vitest"]),
            ("Playwright", false, [@"Playwright"]),
            ("Cypress", false, [@"Cypress"]),
            ("Selenium", false, [@"Selenium"]),
            ("k6", false, [@"k6"]),
            ("Postman", false, [@"Postman"]),
            ("TDD", true, [@"TDD", @"Test[- ]Driven\s+Development"]),
            ("BDD", true, [@"BDD", @"Behavior[- ]Driven\s+Development"])
        };

        var rules = new List<SkillRule>(specs.Length + 4);
        foreach (var (canonical, caseSensitive, rawPatterns) in specs)
        {
            var options = RegexOptions.Compiled | RegexOptions.CultureInvariant |
                          (caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
            var compiled = rawPatterns
                .Select(p => new Regex($@"(?<![a-zA-Z0-9+#.])(?:{p})(?![a-zA-Z0-9+#])", options))
                .ToArray();
            rules.Add(new SkillRule(canonical, compiled));
        }

        // Special boundary handling for ambiguous 1-2 character language names
        rules.Add(new SkillRule("Go",
        [
            new Regex(@"(?<![a-zA-Z0-9+#.])Golang(?![a-zA-Z0-9+#])", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            new Regex(@"(?<![a-zA-Z0-9+#.])Go(?![a-zA-Z0-9+#])(?!\s+(?:to|ahead|beyond|through|into|for|on|up|down|live|far|fast)\b|-to-|-live)", RegexOptions.Compiled | RegexOptions.CultureInvariant),
            new Regex(@"(?<=(?:skills?|stack|languages?|experience(?:\s+with|\s+in)?|proficient\s+in|[,/(])\s*)go(?=\s*[,/)])", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
        ]));

        rules.Add(new SkillRule("C",
        [
            new Regex(@"(?<![a-zA-Z0-9+#./])C(?=(?:\s*/\s*C\+\+|\s*,\s*C\+\+|\s+programming|\s+language))", RegexOptions.Compiled | RegexOptions.CultureInvariant)
        ]));

        rules.Add(new SkillRule("R",
        [
            new Regex(@"(?<![a-zA-Z0-9+#./])R(?=(?:\s*/\s*Python|\s*,\s*Python|\s+programming|\s+language|\s+Studio))", RegexOptions.Compiled | RegexOptions.CultureInvariant),
            new Regex(@"(?<=(?:Python|SQL)\s*[,/]\s*)R(?![a-zA-Z0-9+#])", RegexOptions.Compiled | RegexOptions.CultureInvariant),
            new Regex(@"(?<![a-zA-Z0-9+#.])RStudio(?![a-zA-Z0-9+#])", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
        ]));

        return rules;
    }

    private static IReadOnlyDictionary<string, string> BuildAliasLookup()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["golang"] = "Go",
            ["postgres"] = "PostgreSQL",
            ["k8s"] = "Kubernetes",
            ["dotnet"] = ".NET",
            [".net core"] = ".NET",
            [".net framework"] = ".NET",
            [".net 6"] = ".NET",
            [".net 7"] = ".NET",
            [".net 8"] = ".NET",
            [".net 9"] = ".NET",
            [".net 10"] = ".NET",
            ["asp.net"] = "ASP.NET Core",
            ["ef core"] = "Entity Framework Core",
            ["entity framework"] = "Entity Framework Core",
            ["reactjs"] = "React",
            ["react.js"] = "React",
            ["nextjs"] = "Next.js",
            ["vuejs"] = "Vue.js",
            ["vue"] = "Vue.js",
            ["nuxt"] = "Nuxt.js",
            ["nuxtjs"] = "Nuxt.js",
            ["sveltekit"] = "Svelte",
            ["nodejs"] = "Node.js",
            ["node"] = "Node.js",
            ["expressjs"] = "Express.js",
            ["nest.js"] = "NestJS",
            ["tailwind"] = "Tailwind CSS",
            ["tailwindcss"] = "Tailwind CSS",
            ["scss"] = "Sass",
            ["html"] = "HTML5",
            ["css"] = "CSS3",
            ["restful"] = "REST",
            ["rest api"] = "REST",
            ["rest apis"] = "REST",
            ["swagger"] = "OpenAPI",
            ["oauth"] = "OAuth2",
            ["oauth 2.0"] = "OAuth2",
            ["openid connect"] = "OIDC",
            ["apache kafka"] = "Kafka",
            ["mssql"] = "SQL Server",
            ["t-sql"] = "SQL Server",
            ["opensearch"] = "Elasticsearch",
            ["microsoft azure"] = "Azure",
            ["google cloud"] = "GCP",
            ["google cloud platform"] = "GCP",
            ["amazon web services"] = "AWS",
            ["argo cd"] = "ArgoCD",
            ["pyspark"] = "Apache Spark",
            ["airflow"] = "Apache Airflow",
            ["sklearn"] = "Scikit-learn",
            ["large language models"] = "LLM",
            ["llms"] = "LLM",
            ["otel"] = "OpenTelemetry",
            ["wasm"] = "WebAssembly"
        };

        foreach (var rule in Rules)
            map.TryAdd(rule.Canonical, rule.Canonical);

        return map;
    }

    public static string NormalizeSkill(string? skill)
    {
        if (string.IsNullOrWhiteSpace(skill)) return "";
        var trimmed = skill.Trim();
        return AliasLookup.TryGetValue(trimmed, out var canonical) ? canonical : trimmed;
    }

    public static List<string> ExtractSkills(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var found = new List<string>();
        foreach (var rule in Rules)
        {
            if (rule.Patterns.Any(p => p.IsMatch(text)))
                found.Add(rule.Canonical);
        }
        return found;
    }

    public static (List<string> RequiredSkills, List<string> PreferredSkills) ExtractRequiredAndPreferredSkills(
        string? title,
        string? description)
    {
        var required = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var preferred = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(title))
        {
            foreach (var s in ExtractSkills(title))
                required.Add(s);
        }

        if (!string.IsNullOrWhiteSpace(description))
        {
            var currentSection = SectionKind.General;
            var lines = description.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (line.Length == 0) continue;

                var detectedHeader = DetectSectionHeader(line);
                if (detectedHeader is not null)
                {
                    currentSection = detectedHeader.Value;
                    // Still extract skills if header line itself mentions skills (e.g. "Required Skills: C#, .NET")
                    var colonIdx = line.IndexOf(':');
                    if (colonIdx >= 0 && colonIdx < line.Length - 1)
                    {
                        var afterColon = line[(colonIdx + 1)..];
                        AddToBucket(afterColon, currentSection == SectionKind.Preferred, required, preferred);
                    }
                    continue;
                }

                var isInlinePreferred = InlinePreferredRegex().IsMatch(line);
                AddToBucket(line, currentSection == SectionKind.Preferred || isInlinePreferred, required, preferred);
            }
        }

        foreach (var req in required)
            preferred.Remove(req);

        return (required.ToList(), preferred.ToList());
    }

    private static void AddToBucket(string text, bool isPreferred, HashSet<string> required, HashSet<string> preferred)
    {
        foreach (var skill in ExtractSkills(text))
        {
            if (isPreferred)
                preferred.Add(skill);
            else
                required.Add(skill);
        }
    }

    private enum SectionKind { General, Required, Preferred }

    private static SectionKind? DetectSectionHeader(string line)
    {
        var isBullet = line.StartsWith("- ", StringComparison.Ordinal) ||
                       line.StartsWith("* ", StringComparison.Ordinal) ||
                       line.StartsWith("•", StringComparison.Ordinal);
        if (isBullet) return null;

        var headerCandidate = line;
        var colonIdx = line.IndexOf(':');
        if (colonIdx > 0 && colonIdx <= 60)
            headerCandidate = line[..colonIdx];

        if (headerCandidate.Length > 85) return null;

        if (PreferredSectionHeaderRegex().IsMatch(headerCandidate))
            return SectionKind.Preferred;

        if (RequiredSectionHeaderRegex().IsMatch(headerCandidate))
            return SectionKind.Required;

        return null;
    }

    public static string ExtractWorkMode(
        string? title,
        string? location,
        string? description,
        bool? providerIsRemote = null,
        string? providerWorkplaceType = null)
    {
        if (!string.IsNullOrWhiteSpace(providerWorkplaceType))
        {
            var wt = providerWorkplaceType.Trim().ToLowerInvariant();
            if (wt.Contains("hybrid")) return "Hybrid";
            if (wt.Contains("remote")) return "Remote";
            if (wt.Contains("onsite") || wt.Contains("on-site") || wt.Contains("in_office") || wt.Contains("office"))
                return "Onsite";
        }

        var combinedMeta = $"{title} {location}";
        if (ExplicitFullyRemoteRegex().IsMatch(combinedMeta))
            return "Remote";

        if (HybridMetaRegex().IsMatch(combinedMeta) ||
            (!string.IsNullOrWhiteSpace(description) && HybridWorkDescriptionRegex().IsMatch(description)))
            return "Hybrid";

        if (providerIsRemote == true)
            return "Remote";

        if (!string.IsNullOrWhiteSpace(combinedMeta) && RemoteMetaRegex().IsMatch(combinedMeta) && !NegatedRemoteRegex().IsMatch(combinedMeta))
            return "Remote";

        if (!string.IsNullOrWhiteSpace(description) &&
            RemoteDescriptionRegex().IsMatch(description) &&
            !NegatedRemoteRegex().IsMatch(description))
            return "Remote";

        if ((!string.IsNullOrWhiteSpace(combinedMeta) && OnsiteMetaRegex().IsMatch(combinedMeta)) ||
            (!string.IsNullOrWhiteSpace(description) && OnsiteDescriptionRegex().IsMatch(description)))
            return "Onsite";

        return "Unknown";
    }

    public static string ExtractEmploymentType(string? rawType, string? title, string? description)
    {
        if (!string.IsNullOrWhiteSpace(rawType))
        {
            var normalized = ClassifyEmploymentToken(rawType);
            if (normalized is not null) return normalized;
        }

        if (!string.IsNullOrWhiteSpace(title))
        {
            var fromTitle = ClassifyEmploymentToken(title);
            if (fromTitle is not null) return fromTitle;
        }

        if (!string.IsNullOrWhiteSpace(description))
        {
            var excerpt = description.Length > 2000 ? description[..2000] : description;
            if (InternTokenRegex().IsMatch(excerpt)) return "Internship";
            if (ContractTokenRegex().IsMatch(excerpt)) return "Contract";
            if (PartTimeTokenRegex().IsMatch(excerpt)) return "Part-time";
            if (FullTimeTokenRegex().IsMatch(excerpt)) return "Full-time";
        }

        return "Full-time";
    }

    private static string? ClassifyEmploymentToken(string input)
    {
        if (InternTokenRegex().IsMatch(input)) return "Internship";
        if (PartTimeTokenRegex().IsMatch(input)) return "Part-time";
        if (ContractTokenRegex().IsMatch(input)) return "Contract";
        if (FullTimeTokenRegex().IsMatch(input)) return "Full-time";
        return null;
    }

    public static double? ExtractMinYearsExperience(string? title, string? description)
    {
        var combined = $"{title}\n{description}";
        if (string.IsNullOrWhiteSpace(combined)) return null;

        var candidates = new List<(double Years, bool IsGeneral)>();

        foreach (Match m in YearsRangeRegex().Matches(combined))
        {
            if (double.TryParse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var yrs) &&
                yrs is >= 0 and <= 20)
            {
                candidates.Add((yrs, m.Value.Contains("experience", StringComparison.OrdinalIgnoreCase)));
            }
        }

        foreach (Match m in ExplicitMinYearsRegex().Matches(combined))
        {
            if (double.TryParse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var yrs) &&
                yrs is >= 0 and <= 20)
            {
                candidates.Add((yrs, true));
            }
        }

        foreach (Match m in GeneralYearsExperienceRegex().Matches(combined))
        {
            if (double.TryParse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var yrs) &&
                yrs is >= 0 and <= 20)
            {
                candidates.Add((yrs, true));
            }
        }

        if (candidates.Count == 0) return null;

        var general = candidates.Where(c => c.IsGeneral).Select(c => c.Years).ToList();
        return general.Count > 0 ? general.Max() : candidates.Select(c => c.Years).Max();
    }

    public static string ExtractExperienceLevel(string? title, string? description, double? minYears = null)
    {
        if (!string.IsNullOrWhiteSpace(title))
        {
            if (StaffLeadTitleRegex().IsMatch(title)) return "Staff/Lead";
            if (SeniorTitleRegex().IsMatch(title)) return "Senior";
            if (EntryTitleRegex().IsMatch(title)) return "Entry";
            if (MidTitleRegex().IsMatch(title)) return "Mid";
        }

        if (minYears is not null)
        {
            if (minYears >= 8) return "Staff/Lead";
            if (minYears >= 5) return "Senior";
            if (minYears >= 2) return "Mid";
            return "Entry";
        }

        if (!string.IsNullOrWhiteSpace(description))
        {
            var excerpt = description.Length > 2500 ? description[..2500] : description;
            if (StaffLeadDescriptionRegex().IsMatch(excerpt)) return "Staff/Lead";
            if (SeniorDescriptionRegex().IsMatch(excerpt)) return "Senior";
            if (MidDescriptionRegex().IsMatch(excerpt)) return "Mid";
            if (EntryDescriptionRegex().IsMatch(excerpt)) return "Entry";
        }

        return "Unspecified";
    }

    public static string? ExtractCompensationText(string? rawCompensation, string? description)
    {
        if (!string.IsNullOrWhiteSpace(rawCompensation))
            return ValidationHelpers.SanitizeOptionalBounded(rawCompensation, 200);

        if (string.IsNullOrWhiteSpace(description)) return null;

        var match = SalaryPatternRegex().Match(description);
        if (match.Success)
            return ValidationHelpers.SanitizeOptionalBounded(match.Value, 200);

        var kMatch = SalaryShortKRegex().Match(description);
        if (kMatch.Success)
            return ValidationHelpers.SanitizeOptionalBounded(kMatch.Value, 200);

        var lpaMatch = SalaryLpaRegex().Match(description);
        if (lpaMatch.Success)
            return ValidationHelpers.SanitizeOptionalBounded(lpaMatch.Value, 200);

        return null;
    }

    [GeneratedRegex(@"(?i)\b(?:nice[- ]to[- ]have|preferred(?:\s+(?:qualifications|skills|experience|background))?|bonus(?:\s+points)?|good\s+to\s+have|desired(?:\s+(?:qualifications|skills))?|desirable|additional\s+skills|pluses|optional|advantageous)\b")]
    private static partial Regex PreferredSectionHeaderRegex();

    [GeneratedRegex(@"(?i)\b(?:requirements|required(?:\s+(?:qualifications|skills|experience))?|must[- ]have|minimum\s+qualifications|basic\s+qualifications|what\s+you\s+bring|what\s+we(?:'re|\s+are)\s+looking\s+for|who\s+you\s+are|qualifications|core\s+skills|skills\s*(?:&|and)\s*experience|responsibilities|about\s+the\s+role)\b")]
    private static partial Regex RequiredSectionHeaderRegex();

    [GeneratedRegex(@"(?i)(?:\b(?:nice[- ]to[- ]have|bonus|is\s+a\s+plus|are\s+a\s+plus|would\s+be\s+a\s+plus|good\s+to\s+have|optional)\b|\bpreferred\s*:)")]
    private static partial Regex InlinePreferredRegex();

    [GeneratedRegex(@"(?i)\b(?:100%\s*remote|fully\s+remote|remote[- ]first|anywhere\s+in\s+the\s+world)\b")]
    private static partial Regex ExplicitFullyRemoteRegex();

    [GeneratedRegex(@"(?i)\bhybrid\b")]
    private static partial Regex HybridMetaRegex();

    [GeneratedRegex(@"(?i)\b(?:hybrid\s+(?:work|model|schedule|role|position|environment|remote|arrangement)|days?\s+(?:per\s+week\s+)?in[- ]office)\b")]
    private static partial Regex HybridWorkDescriptionRegex();

    [GeneratedRegex(@"(?i)\b(?:remote|work\s+from\s+home|wfh|distributed\s+team|anywhere)\b")]
    private static partial Regex RemoteMetaRegex();

    [GeneratedRegex(@"(?i)\b(?:remote\s+(?:position|role|opportunity|work|friendly)|work\s+from\s+home|wfh|100%\s*remote|fully\s+remote|remote[- ]first)\b")]
    private static partial Regex RemoteDescriptionRegex();

    [GeneratedRegex(@"(?i)\b(?:not\s+remote|non[- ]remote|no\s+remote)\b")]
    private static partial Regex NegatedRemoteRegex();

    [GeneratedRegex(@"(?i)\b(?:on[- ]site|onsite|in[- ]office|in[- ]person)\b")]
    private static partial Regex OnsiteMetaRegex();

    [GeneratedRegex(@"(?i)\b(?:on[- ]site\s+(?:role|position|in|at|requirement|only)|in[- ]office\s+(?:role|position|5\s+days|full\s+time)|relocation\s+required)\b")]
    private static partial Regex OnsiteDescriptionRegex();

    [GeneratedRegex(@"(?i)\b(?:intern|internship|co[- ]op|apprentice(?:ship)?)\b")]
    private static partial Regex InternTokenRegex();

    [GeneratedRegex(@"(?i)\bpart[- _]?time\b")]
    private static partial Regex PartTimeTokenRegex();

    [GeneratedRegex(@"(?i)\b(?:contract(?:or)?|freelance|consulting|temporary|1099|c2c)\b")]
    private static partial Regex ContractTokenRegex();

    [GeneratedRegex(@"(?i)\b(?:full[- _]?time|permanent|regular)\b")]
    private static partial Regex FullTimeTokenRegex();

    [GeneratedRegex(@"(?i)\b(\d+(?:\.\d+)?)\s*\+?\s*(?:to|-|–)\s*\d+(?:\.\d+)?\s+years?(?:\s+(?:of\s+)?(?:[\w/#.]+\s+){0,4}experience)?")]
    private static partial Regex YearsRangeRegex();

    [GeneratedRegex(@"(?i)(?:at\s+least|minimum(?:\s+of)?|min\.?|requires?)\s+(\d+(?:\.\d+)?)\s*\+?\s*years?")]
    private static partial Regex ExplicitMinYearsRegex();

    [GeneratedRegex(@"(?i)(?<![-\d.–]|\bto\s+)\b(\d+(?:\.\d+)?)\s*\+?\s*years?(?:\s+of)?\s+(?:[\w/#.]+\s+){0,4}experience")]
    private static partial Regex GeneralYearsExperienceRegex();

    [GeneratedRegex(@"(?i)\b(?:staff|principal|lead|architect|distinguished|head\s+of|director|vp|engineering\s+manager)\b")]
    private static partial Regex StaffLeadTitleRegex();

    [GeneratedRegex(@"(?i)\b(?:senior|sr\.?|iii|level\s*3|l5|l6)\b")]
    private static partial Regex SeniorTitleRegex();

    [GeneratedRegex(@"(?i)\b(?:junior|jr\.?|entry[- ]level|new\s+grad|graduate|intern|internship|associate|trainee|apprentice)\b")]
    private static partial Regex EntryTitleRegex();

    [GeneratedRegex(@"(?i)\b(?:mid[- ]level|intermediate|ii|level\s*2)\b")]
    private static partial Regex MidTitleRegex();

    [GeneratedRegex(@"(?i)\b(?:staff[- ]level|principal[- ]level|tech\s+lead|team\s+lead)\b")]
    private static partial Regex StaffLeadDescriptionRegex();

    [GeneratedRegex(@"(?i)\b(?:senior[- ]level|senior\s+engineer|senior\s+developer)\b")]
    private static partial Regex SeniorDescriptionRegex();

    [GeneratedRegex(@"(?i)\bmid[- ]level\b")]
    private static partial Regex MidDescriptionRegex();

    [GeneratedRegex(@"(?i)\b(?:entry[- ]level|junior\s+(?:engineer|developer)|early\s+career)\b")]
    private static partial Regex EntryDescriptionRegex();

    [GeneratedRegex(@"(?i)(?:\$|USD|EUR|GBP|CAD|AUD|INR|€|£|₹)\s?\d{2,3}(?:,\d{3})+(?:\.\d{2})?(?:\s*(?:-|–|to)\s*(?:\$|USD|EUR|GBP|CAD|AUD|INR|€|£|₹)?\s?\d{2,3}(?:,\d{3})+(?:\.\d{2})?)?(?:\s*(?:per\s+year|/\s*yr|/\s*year|annually|p\.?a\.?|/\s*hr|per\s+hour))?")]
    private static partial Regex SalaryPatternRegex();

    [GeneratedRegex(@"(?i)(?:\$|USD|EUR|GBP|CAD|AUD|€|£)\s?\d{2,3}k\s*(?:-|–|to)\s*(?:\$|USD|EUR|GBP|CAD|AUD|€|£)?\s?\d{2,3}k(?:\s*(?:/\s*yr|/\s*year|annually))?")]
    private static partial Regex SalaryShortKRegex();

    [GeneratedRegex(@"(?i)\d+(?:\.\d+)?\s*(?:-|–|to)\s*\d+(?:\.\d+)?\s*LPA\b")]
    private static partial Regex SalaryLpaRegex();
}
