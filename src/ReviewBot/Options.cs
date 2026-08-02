namespace ReviewBot;

public sealed class GitHubOptions
{
    public const string Section = "GitHub";

    /// <summary>Secret configured on the GitHub webhook; used to verify X-Hub-Signature-256.</summary>
    public string WebhookSecret { get; set; } = "";

    /// <summary>Personal access token (fine-grained: Pull requests read/write, Contents read). Used when no App is configured.</summary>
    public string? Token { get; set; }

    /// <summary>GitHub App id. When set together with a private key, the bot authenticates as the App.</summary>
    public long? AppId { get; set; }

    /// <summary>PEM contents of the GitHub App private key.</summary>
    public string? PrivateKey { get; set; }

    /// <summary>Path to the GitHub App private key PEM file (alternative to PrivateKey).</summary>
    public string? PrivateKeyPath { get; set; }

    public string ApiBaseUrl { get; set; } = "https://api.github.com";

    public bool UsesApp => AppId is not null && (!string.IsNullOrWhiteSpace(PrivateKey) || !string.IsNullOrWhiteSpace(PrivateKeyPath));
}

public sealed class ReviewOptions
{
    public const string Section = "Review";

    public string Model { get; set; } = "claude-opus-5-5";

    /// <summary>low | medium | high | xhigh | max</summary>
    public string Effort { get; set; } = "high";

    public int MaxOutputTokens { get; set; } = 16000;

    /// <summary>Upper bound on the size of the diff text sent to Claude. Files beyond the budget are listed as skipped.</summary>
    public int MaxDiffCharacters { get; set; } = 400_000;

    /// <summary>Single files with larger patches than this are skipped.</summary>
    public int MaxFilePatchCharacters { get; set; } = 60_000;

    public int MaxComments { get; set; } = 25;

    public bool SkipDraftPullRequests { get; set; } = true;

    /// <summary>Glob patterns (matched against the file path) that are never reviewed.</summary>
    public List<string> IgnorePatterns { get; set; } =
    [
        "**/package-lock.json", "**/yarn.lock", "**/pnpm-lock.yaml", "**/packages.lock.json",
        "**/*.min.js", "**/*.min.css", "**/*.map", "**/*.snap",
        "**/*.png", "**/*.jpg", "**/*.jpeg", "**/*.gif", "**/*.ico", "**/*.pdf",
    ];

    /// <summary>Extra repository-specific guidance appended to the system prompt.</summary>
    public string? ExtraInstructions { get; set; }
}
