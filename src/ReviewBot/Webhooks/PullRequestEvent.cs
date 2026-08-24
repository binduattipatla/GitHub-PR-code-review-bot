using System.Text.Json.Serialization;

namespace ReviewBot.Webhooks;

// Only the fields the bot needs from the `pull_request` webhook payload.

public sealed record PullRequestEvent(
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("number")] int Number,
    [property: JsonPropertyName("pull_request")] PullRequestPayload PullRequest,
    [property: JsonPropertyName("repository")] RepositoryPayload Repository,
    [property: JsonPropertyName("installation")] InstallationPayload? Installation);

public sealed record PullRequestPayload(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("body")] string? Body,
    [property: JsonPropertyName("draft")] bool Draft,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("head")] GitRefPayload Head,
    [property: JsonPropertyName("base")] GitRefPayload Base);

public sealed record GitRefPayload(
    [property: JsonPropertyName("sha")] string Sha,
    [property: JsonPropertyName("ref")] string Ref);

public sealed record RepositoryPayload(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("full_name")] string FullName,
    [property: JsonPropertyName("owner")] OwnerPayload Owner);

public sealed record OwnerPayload([property: JsonPropertyName("login")] string Login);

public sealed record InstallationPayload([property: JsonPropertyName("id")] long Id);
