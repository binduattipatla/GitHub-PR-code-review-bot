namespace ReviewBot.Reviews;

/// <summary>A unit of work: review one pull request at one head commit.</summary>
public sealed record ReviewJob(
    string Owner,
    string Repo,
    int Number,
    string HeadSha,
    string Title,
    string? Body,
    long? InstallationId,
    string DeliveryId)
{
    public string Key => $"{Owner}/{Repo}#{Number}@{HeadSha}";
}
