using System.Globalization;
using System.Text.Json;
using DeskManager.Core.Domain;
using DeskManager.Core.Planning;

namespace DeskManager.Infrastructure.Planning;

internal static class PlanProposalJsonParser
{
    private static readonly HashSet<string> RootProperties = ["title", "summary", "suggestedUrgency", "suggestedDeadline", "nodes", "warnings"];
    private static readonly HashSet<string> NodeProperties = ["tempId", "title", "description", "plannedStart", "dueAt"];

    public static PlanProposal Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(StripFence(json), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Disallow, AllowTrailingCommas = false });
            var root = document.RootElement;
            RequireObjectWithExactProperties(root, RootProperties);
            var title = RequiredString(root, "title", 200);
            var summary = RequiredString(root, "summary", 20_000);
            var urgencyText = RequiredString(root, "suggestedUrgency", 20);
            if (!Enum.TryParse<Urgency>(urgencyText, ignoreCase: false, out var urgency) || !Enum.IsDefined(urgency))
            {
                throw Invalid("suggestedUrgency is unknown.");
            }

            var deadline = OptionalOffsetDateTime(root, "suggestedDeadline");
            var nodesElement = root.GetProperty("nodes");
            if (nodesElement.ValueKind != JsonValueKind.Array)
            {
                throw Invalid("nodes must be an array.");
            }

            var nodes = new List<PlanProposalNode>();
            foreach (var element in nodesElement.EnumerateArray())
            {
                RequireObjectWithExactProperties(element, NodeProperties);
                var tempId = RequiredString(element, "tempId", 100);
                var nodeTitle = RequiredString(element, "title", 200);
                var description = RequiredString(element, "description", 20_000);
                var plannedStart = OptionalOffsetDateTime(element, "plannedStart");
                var dueAt = OptionalOffsetDateTime(element, "dueAt");
                if (plannedStart is not null && dueAt < plannedStart)
                {
                    throw Invalid("Node dueAt cannot be earlier than plannedStart.");
                }

                nodes.Add(new PlanProposalNode(tempId, nodeTitle, description, plannedStart, dueAt));
            }

            if (nodes.Select(node => node.TempId).Distinct(StringComparer.Ordinal).Count() != nodes.Count)
            {
                throw Invalid("Node tempId values must be unique.");
            }

            var warningsElement = root.GetProperty("warnings");
            if (warningsElement.ValueKind != JsonValueKind.Array)
            {
                throw Invalid("warnings must be an array.");
            }

            var warnings = warningsElement.EnumerateArray().Select(element =>
                element.ValueKind == JsonValueKind.String && element.GetString() is { } value && value.Length <= 4_000
                    ? value
                    : throw Invalid("Every warning must be a bounded string.")).ToArray();
            return new PlanProposal(title, summary, urgency, deadline, nodes, warnings);
        }
        catch (JsonException exception)
        {
            throw Invalid("Proposal JSON is malformed.", exception);
        }
    }

    private static void RequireObjectWithExactProperties(JsonElement element, IReadOnlySet<string> expected)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw Invalid("Proposal value must be an object.");
        }

        var actual = element.EnumerateObject().Select(property => property.Name).ToArray();
        if (actual.Length != expected.Count || actual.Distinct(StringComparer.Ordinal).Count() != actual.Length || actual.Any(name => !expected.Contains(name)))
        {
            throw Invalid("Proposal contains missing, duplicate, or unknown properties.");
        }
    }

    private static string RequiredString(JsonElement element, string property, int maximumLength)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"{property} must be a string.");
        }

        var text = value.GetString()!;
        if (string.IsNullOrWhiteSpace(text) || new StringInfo(text).LengthInTextElements > maximumLength)
        {
            throw Invalid($"{property} has an invalid text length.");
        }

        return text.Trim();
    }

    private static DateTimeOffset? OptionalOffsetDateTime(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            throw Invalid($"{property} is required.");
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw Invalid($"{property} must be an ISO-8601 offset date-time or null.");
        }

        var text = value.GetString()!;
        var hasOffset = text.EndsWith('Z') || (text.Length >= 6 && (text[^6] is '+' or '-') && text[^3] == ':');
        if (!hasOffset || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var result))
        {
            throw Invalid($"{property} must include a valid UTC or numeric offset.");
        }

        return result;
    }

    private static string StripFence(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.StartsWith("```json", StringComparison.OrdinalIgnoreCase) && trimmed.EndsWith("```", StringComparison.Ordinal))
        {
            return trimmed[7..^3].Trim();
        }

        return trimmed;
    }

    private static InvalidDataException Invalid(string message, Exception? inner = null) => new(message, inner);
}
