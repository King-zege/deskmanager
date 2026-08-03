namespace DeskManager.Core.Domain;

public sealed record TaskChangeEvent(
    Guid Id,
    Guid TaskId,
    string EventType,
    DateTimeOffset OccurredAtUtc,
    ChangeSource Source,
    IReadOnlyDictionary<string, string?> SafeChanges,
    Guid CorrelationId);
