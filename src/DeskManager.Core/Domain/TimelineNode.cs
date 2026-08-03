namespace DeskManager.Core.Domain;

public sealed class TimelineNode
{
    public TimelineNode(
        Guid id,
        Guid taskId,
        string? title,
        string? description,
        DateTimeOffset? plannedStart,
        string? plannedStartTimeZoneId,
        DateTimeOffset? dueAt,
        string? dueAtTimeZoneId,
        NodeStatus status,
        int position,
        DateTimeOffset now)
    {
        if (id == Guid.Empty || taskId == Guid.Empty)
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Timeline node IDs must not be empty.");
        }

        Id = id;
        TaskId = taskId;
        Title = DomainText.NormalizeRequired(title, 200, nameof(Title));
        Description = DomainText.NormalizeOptional(description);
        ValidateTimeZone(plannedStart, plannedStartTimeZoneId, nameof(PlannedStartTimeZoneId));
        ValidateTimeZone(dueAt, dueAtTimeZoneId, nameof(DueAtTimeZoneId));

        PlannedStartUtc = plannedStart?.ToUniversalTime();
        PlannedStartTimeZoneId = DomainText.NormalizeOptional(plannedStartTimeZoneId);
        DueAtUtc = dueAt?.ToUniversalTime();
        DueAtTimeZoneId = DomainText.NormalizeOptional(dueAtTimeZoneId);

        if (PlannedStartUtc is not null && DueAtUtc < PlannedStartUtc)
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Timeline node due time cannot precede its start time.");
        }

        if (!Enum.IsDefined(status) || position < 0)
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Timeline node status and position must be valid.");
        }

        Status = status;
        Position = position;
        CreatedAtUtc = now.ToUniversalTime();
        UpdatedAtUtc = CreatedAtUtc;
    }

    public Guid Id { get; }

    public Guid TaskId { get; }

    public string Title { get; private set; }

    public string? Description { get; private set; }

    public DateTimeOffset? PlannedStartUtc { get; private set; }

    public string? PlannedStartTimeZoneId { get; private set; }

    public DateTimeOffset? DueAtUtc { get; private set; }

    public string? DueAtTimeZoneId { get; private set; }

    public NodeStatus Status { get; private set; }

    public int Position { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static TimelineNode Restore(
        Guid id,
        Guid taskId,
        string title,
        string? description,
        DateTimeOffset? plannedStartUtc,
        string? plannedStartTimeZoneId,
        DateTimeOffset? dueAtUtc,
        string? dueAtTimeZoneId,
        NodeStatus status,
        int position,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc)
    {
        var node = new TimelineNode(
            id, taskId, title, description, plannedStartUtc, plannedStartTimeZoneId,
            dueAtUtc, dueAtTimeZoneId, status, position, createdAtUtc);
        node.UpdatedAtUtc = updatedAtUtc.ToUniversalTime();
        return node;
    }

    internal void Update(
        string? title,
        string? description,
        DateTimeOffset? plannedStart,
        string? plannedStartTimeZoneId,
        DateTimeOffset? dueAt,
        string? dueAtTimeZoneId,
        int position,
        DateTimeOffset now)
    {
        ValidateTimeZone(plannedStart, plannedStartTimeZoneId, nameof(PlannedStartTimeZoneId));
        ValidateTimeZone(dueAt, dueAtTimeZoneId, nameof(DueAtTimeZoneId));
        var startUtc = plannedStart?.ToUniversalTime();
        var dueUtc = dueAt?.ToUniversalTime();
        if (startUtc is not null && dueUtc < startUtc)
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Timeline node due time cannot precede its start time.");
        }

        if (position < 0)
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Timeline node position cannot be negative.");
        }

        Title = DomainText.NormalizeRequired(title, 200, nameof(Title));
        Description = DomainText.NormalizeOptional(description);
        PlannedStartUtc = startUtc;
        PlannedStartTimeZoneId = DomainText.NormalizeOptional(plannedStartTimeZoneId);
        DueAtUtc = dueUtc;
        DueAtTimeZoneId = DomainText.NormalizeOptional(dueAtTimeZoneId);
        Position = position;
        UpdatedAtUtc = now.ToUniversalTime();
    }

    internal NodeStatus ChangeStatus(NodeStatus status, DateTimeOffset now)
    {
        if (!Enum.IsDefined(status))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Timeline node status must be valid.");
        }

        var previous = Status;
        Status = status;
        UpdatedAtUtc = now.ToUniversalTime();
        return previous;
    }

    internal void SetPosition(int position, DateTimeOffset now)
    {
        if (position < 0)
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Timeline node position cannot be negative.");
        }

        Position = position;
        UpdatedAtUtc = now.ToUniversalTime();
    }

    private static void ValidateTimeZone(DateTimeOffset? value, string? timeZoneId, string fieldName)
    {
        if (value is not null && string.IsNullOrWhiteSpace(timeZoneId))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, $"{fieldName} is required when its time is set.");
        }

        if (value is null && !string.IsNullOrWhiteSpace(timeZoneId))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, $"{fieldName} must be empty when its time is not set.");
        }
    }
}
