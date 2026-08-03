using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DeskManager.Core.Domain;
using DeskManager.Core.Planning;
using DeskManager.Core.Resources;
using DeskManager.Core.Security;

namespace DeskManager.Infrastructure.Planning;

public sealed class OpenAiCompatiblePlanningAgent(
    HttpClient httpClient,
    ICredentialStore credentialStore,
    IResourceContentReader localResourceReader,
    IResourceContentReader publicWebResourceReader) : IPlanningAgent
{
    private const int TotalResourceCharacterBudget = 200_000;
    private const int MaximumResponseBytes = 1024 * 1024;

    public async Task<PlanningAgentResult> ProposeAsync(PlanningRequest request, CancellationToken cancellationToken)
    {
        PlanningRules.ValidateRequest(request);
        var secret = await credentialStore.ReadAsync(request.Provider.CredentialResourceIdentifier, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(secret))
        {
            return new PlanningAgentResult(null, 0, "MissingCredential", []);
        }

        var resourceWarnings = new List<string>();
        var resources = await ReadApprovedResourcesAsync(request, resourceWarnings, cancellationToken).ConfigureAwait(false);
        string? invalidOutput = null;
        string? validationError = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                var response = await SendAsync(request, secret, resources, invalidOutput, validationError, cancellationToken).ConfigureAwait(false);
                try
                {
                    var proposal = PlanProposalJsonParser.Parse(response);
                    return new PlanningAgentResult(proposal, attempt, null, resourceWarnings);
                }
                catch (InvalidDataException exception)
                {
                    invalidOutput = response;
                    validationError = exception.Message;
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new PlanningAgentResult(null, attempt, "Timeout", resourceWarnings);
            }
            catch (HttpRequestException exception)
            {
                return new PlanningAgentResult(null, attempt, CategorizeHttp(exception.StatusCode), resourceWarnings);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return new PlanningAgentResult(null, attempt, "InvalidProviderResponse", resourceWarnings);
            }
        }

        return new PlanningAgentResult(null, 1, "InvalidModelOutput", resourceWarnings);
    }

    private async Task<IReadOnlyList<ResourceReadResult>> ReadApprovedResourcesAsync(
        PlanningRequest request,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        var results = new List<ResourceReadResult>();
        var remaining = TotalResourceCharacterBudget;
        foreach (var approved in request.ApprovedResources)
        {
            if (remaining <= 0)
            {
                warnings.Add("The total approved resource budget was exhausted; later resources were omitted.");
                break;
            }

            var bounded = approved with { MaximumCharacters = Math.Min(approved.MaximumCharacters, remaining) };
            try
            {
                var reader = approved.Resource.Kind == ResourceKind.Url ? publicWebResourceReader : localResourceReader;
                var result = await reader.ReadApprovedAsync(bounded, cancellationToken).ConfigureAwait(false);
                results.Add(result);
                remaining -= result.Content?.Length ?? 0;
                if (result.IsTruncated || result.Warning is not null)
                {
                    warnings.Add($"Resource {approved.Resource.Id:D}: {result.Warning ?? "truncated"}");
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                warnings.Add($"Resource {approved.Resource.Id:D} could not be read ({exception.GetType().Name}).");
            }
        }

        return results;
    }

    private async Task<string> SendAsync(
        PlanningRequest planning,
        string secret,
        IReadOnlyList<ResourceReadResult> resources,
        string? invalidOutput,
        string? validationError,
        CancellationToken cancellationToken)
    {
        var endpointBase = planning.Provider.BaseUrl.AbsoluteUri.EndsWith('/')
            ? planning.Provider.BaseUrl
            : new Uri(planning.Provider.BaseUrl.AbsoluteUri + "/");
        var endpoint = new Uri(endpointBase, "chat/completions");
        var userPayload = new
        {
            description = planning.UserDescription,
            existing = new { planning.ExistingTitle, planning.ExistingDescription, planning.ExistingDeadline, planning.ExistingUrgency },
            approvedResources = resources.Select(resource => new { resource.ResourceId, resource.Content, resource.IsTruncated, resource.Warning, resource.Metadata }),
            repair = invalidOutput is null ? null : new { invalidOutput, validationError },
        };
        var body = new
        {
            model = planning.Provider.ModelId,
            messages = new object[]
            {
                new { role = "system", content = SystemPrompt },
                new { role = "user", content = JsonSerializer.Serialize(userPayload) },
            },
            response_format = new { type = "json_object" },
            temperature = 0.2,
        };
        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(planning.Provider.Timeout);
        using var response = await httpClient.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException("Planning provider request failed.", null, response.StatusCode);
        }

        if (response.Content.Headers.ContentLength > MaximumResponseBytes)
        {
            throw new HttpRequestException("Planning provider response exceeded the size limit.");
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
        if (bytes.Length > MaximumResponseBytes)
        {
            throw new HttpRequestException("Planning provider response exceeded the size limit.");
        }

        using var document = JsonDocument.Parse(bytes);
        return document.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()
            ?? throw new HttpRequestException("Planning provider returned no structured content.");
    }

    private static string CategorizeHttp(HttpStatusCode? statusCode) => statusCode switch
    {
        HttpStatusCode.TooManyRequests => "RateLimited",
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "AuthenticationFailed",
        _ => "NetworkFailure",
    };

    private const string SystemPrompt = """
        You are a task planning component. Return exactly one JSON object with properties title, summary,
        suggestedUrgency, suggestedDeadline, nodes, and warnings. Each node must contain exactly tempId,
        title, description, plannedStart, and dueAt. Urgency is Critical, High, Normal, or Low. Dates must
        be ISO-8601 offset date-times or null. Do not request paths, URLs, credentials, tools, or task writes.
        You only propose a draft; the user reviews and confirms it outside this model call.
        """;
}
