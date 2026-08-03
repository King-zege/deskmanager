namespace DeskManager.Core.Domain;

public sealed class DeskTask
{
    private readonly List<TimelineNode> _timelineNodes = [];

    public DeskTask(
        Guid id,
        string? title,
        string? description,
        string? notesMarkdown,
        DateTimeOffset? deadline,
        string? deadlineTimeZoneId,
        Urgency urgency,
        DateTimeOffset now)
    {
        if (id == Guid.Empty || !Enum.IsDefined(urgency))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Task ID and urgency must be valid.");
        }

        ValidateDeadline(deadline, deadlineTimeZoneId);
        Id = id;
        Title = DomainText.NormalizeRequired(title, 200, nameof(Title));
        Description = DomainText.NormalizeOptional(description);
        NotesMarkdown = DomainText.NormalizeOptional(notesMarkdown);
        DeadlineUtc = deadline?.ToUniversalTime();
        DeadlineTimeZoneId = DomainText.NormalizeOptional(deadlineTimeZoneId);
        Urgency = urgency;
        Lifecycle = TaskLifecycle.Active;
        CreatedAtUtc = now.ToUniversalTime();
        UpdatedAtUtc = CreatedAtUtc;
        Version = 1;
    }

    public Guid Id { get; }

    public string Title { get; private set; }

    public string? Description { get; private set; }

    public string? NotesMarkdown { get; private set; }

    public DateTimeOffset? DeadlineUtc { get; private set; }

    public string? DeadlineTimeZoneId { get; private set; }

    public Urgency Urgency { get; private set; }

    public TaskLifecycle Lifecycle { get; private set; }

    public ArchiveOutcome? ArchiveOutcome { get; private set; }

    public DateTimeOffset? ArchivedAtUtc { get; private set; }

    public decimal? ManualRank { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public long Version { get; private set; }

    public IReadOnlyList<TimelineNode> TimelineNodes => _timelineNodes.OrderBy(node => node.Position).ThenBy(node => node.Id).ToArray();

    public TaskProgress Progress => new(_timelineNodes.Count(node => node.Status == NodeStatus.Completed), _timelineNodes.Count);

    public TimelineNode? NextIncompleteNode => _timelineNodes
        .Where(node => node.Status != NodeStatus.Completed)
        .OrderBy(node => node.Position)
        .ThenBy(node => node.Id)
        .FirstOrDefault();

    public static DeskTask Restore(
        Guid id,
        string title,
        string? description,
        string? notesMarkdown,
        DateTimeOffset? deadlineUtc,
        string? deadlineTimeZoneId,
        Urgency urgency,
        TaskLifecycle lifecycle,
        ArchiveOutcome? archiveOutcome,
        DateTimeOffset? archivedAtUtc,
        decimal? manualRank,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        long version,
        IEnumerable<TimelineNode> timelineNodes)
    {
        if (version < 1
            || (lifecycle == TaskLifecycle.Active && (archiveOutcome is not null || archivedAtUtc is not null))
            || (lifecycle == TaskLifecycle.Archived && (archiveOutcome is null || archivedAtUtc is null)))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Persisted task lifecycle fields are inconsistent.");
        }

        var task = new DeskTask(id, title, description, notesMarkdown, deadlineUtc, deadlineTimeZoneId, urgency, createdAtUtc)
        {
            Lifecycle = lifecycle,
            ArchiveOutcome = archiveOutcome,
            ArchivedAtUtc = archivedAtUtc?.ToUniversalTime(),
            ManualRank = manualRank,
            UpdatedAtUtc = updatedAtUtc.ToUniversalTime(),
            Version = version,
        };
        foreach (var node in timelineNodes)
        {
            if (node.TaskId != id || task._timelineNodes.Any(existing => existing.Id == node.Id || existing.Position == node.Position))
            {
                throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Persisted timeline nodes are inconsistent.");
            }

            task._timelineNodes.Add(node);
        }

        return task;
    }

    public TaskChangeEvent UpdateDetails(
        string? title,
        string? description,
        string? notesMarkdown,
        DateTimeOffset? deadline,
        string? deadlineTimeZoneId,
        Urgency urgency,
        DateTimeOffset now,
        Guid correlationId)
    {
        EnsureActive();
        ValidateDeadline(deadline, deadlineTimeZoneId);
        if (!Enum.IsDefined(urgency))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Urgency must be valid.");
        }

        Title = DomainText.NormalizeRequired(title, 200, nameof(Title));
        Description = DomainText.NormalizeOptional(description);
        NotesMarkdown = DomainText.NormalizeOptional(notesMarkdown);
        DeadlineUtc = deadline?.ToUniversalTime();
        DeadlineTimeZoneId = DomainText.NormalizeOptional(deadlineTimeZoneId);
        Urgency = urgency;
        Touch(now);
        return new TaskChangeEvent(
            Guid.NewGuid(), Id, "TaskDetailsUpdated", now.ToUniversalTime(), ChangeSource.User,
            new Dictionary<string, string?> { ["Fields"] = "Title,Description,NotesMarkdown,Deadline,Urgency" }, correlationId);
    }

    public IReadOnlyList<string> UpdateTimelineNode(
        Guid nodeId,
        string? title,
        string? description,
        DateTimeOffset? plannedStart,
        string? plannedStartTimeZoneId,
        DateTimeOffset? dueAt,
        string? dueAtTimeZoneId,
        int position,
        DateTimeOffset now)
    {
        EnsureActive();
        var node = _timelineNodes.SingleOrDefault(candidate => candidate.Id == nodeId)
            ?? throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Timeline node was not found.");
        if (_timelineNodes.Any(candidate => candidate.Id != nodeId && candidate.Position == position))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Timeline node position must be unique.");
        }

        node.Update(title, description, plannedStart, plannedStartTimeZoneId, dueAt, dueAtTimeZoneId, position, now);
        Touch(now);
        return DeadlineUtc is not null && node.DueAtUtc > DeadlineUtc
            ? ["Timeline node due time exceeds the task deadline."]
            : [];
    }

    public TaskChangeEvent RemoveTimelineNode(Guid nodeId, DateTimeOffset now, Guid correlationId)
    {
        EnsureActive();
        var node = _timelineNodes.SingleOrDefault(candidate => candidate.Id == nodeId)
            ?? throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Timeline node was not found.");
        _timelineNodes.Remove(node);
        Touch(now);
        return new TaskChangeEvent(
            Guid.NewGuid(), Id, "TimelineNodeRemoved", now.ToUniversalTime(), ChangeSource.User,
            new Dictionary<string, string?> { ["NodeId"] = nodeId.ToString("D") }, correlationId);
    }

    public IReadOnlyList<string> AddTimelineNode(TimelineNode node, DateTimeOffset now)
    {
        EnsureActive();
        if (node.TaskId != Id || _timelineNodes.Any(existing => existing.Id == node.Id || existing.Position == node.Position))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Timeline node must belong to the task and have unique ID and position.");
        }

        _timelineNodes.Add(node);
        Touch(now);
        return DeadlineUtc is not null && node.DueAtUtc > DeadlineUtc
            ? ["Timeline node due time exceeds the task deadline."]
            : [];
    }

    public TaskChangeEvent ChangeNodeStatus(Guid nodeId, NodeStatus status, DateTimeOffset now, Guid correlationId)
    {
        EnsureActive();
        var node = _timelineNodes.SingleOrDefault(candidate => candidate.Id == nodeId)
            ?? throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Timeline node was not found.");
        var previous = node.ChangeStatus(status, now);
        Touch(now);

        return new TaskChangeEvent(
            Guid.NewGuid(),
            Id,
            "TimelineNodeStatusChanged",
            now.ToUniversalTime(),
            ChangeSource.User,
            new Dictionary<string, string?>
            {
                ["NodeId"] = node.Id.ToString("D"),
                ["PreviousStatus"] = previous.ToString(),
                ["CurrentStatus"] = status.ToString(),
            },
            correlationId);
    }

    public TaskChangeEvent Complete(bool confirmIncompleteNodes, DateTimeOffset now, Guid correlationId)
    {
        EnsureActive();
        var incompleteNodeIds = _timelineNodes
            .Where(node => node.Status != NodeStatus.Completed)
            .OrderBy(node => node.Position)
            .ThenBy(node => node.Id)
            .Select(node => node.Id)
            .ToArray();
        if (incompleteNodeIds.Length > 0 && !confirmIncompleteNodes)
        {
            throw new DomainRuleException(
                DomainErrorCodes.IncompleteNodesConfirmationRequired,
                "Completing this task requires confirmation because some nodes are incomplete.",
                incompleteNodeIds);
        }

        return Archive(global::DeskManager.Core.Domain.ArchiveOutcome.Completed, "TaskCompleted", now, correlationId);
    }

    public TaskChangeEvent Cancel(DateTimeOffset now, Guid correlationId)
    {
        EnsureActive();
        return Archive(global::DeskManager.Core.Domain.ArchiveOutcome.Cancelled, "TaskCancelled", now, correlationId);
    }

    public TaskChangeEvent Reactivate(DateTimeOffset now, Guid correlationId)
    {
        if (Lifecycle != TaskLifecycle.Archived)
        {
            throw new DomainRuleException(DomainErrorCodes.InvalidStateTransition, "Only archived tasks can be reactivated.");
        }

        var previousOutcome = ArchiveOutcome;
        Lifecycle = TaskLifecycle.Active;
        ArchiveOutcome = null;
        ArchivedAtUtc = null;
        Touch(now);
        return CreateLifecycleEvent("TaskReactivated", previousOutcome?.ToString(), null, now, correlationId);
    }

    internal void SetManualRank(decimal rank)
    {
        ManualRank = rank;
    }

    private TaskChangeEvent Archive(ArchiveOutcome outcome, string eventType, DateTimeOffset now, Guid correlationId)
    {
        Lifecycle = TaskLifecycle.Archived;
        ArchiveOutcome = outcome;
        ArchivedAtUtc = now.ToUniversalTime();
        Touch(now);
        return CreateLifecycleEvent(eventType, TaskLifecycle.Active.ToString(), TaskLifecycle.Archived.ToString(), now, correlationId);
    }

    private TaskChangeEvent CreateLifecycleEvent(
        string eventType,
        string? previous,
        string? current,
        DateTimeOffset now,
        Guid correlationId) => new(
            Guid.NewGuid(),
            Id,
            eventType,
            now.ToUniversalTime(),
            ChangeSource.User,
            new Dictionary<string, string?>
            {
                ["Previous"] = previous,
                ["Current"] = current,
            },
            correlationId);

    private void EnsureActive()
    {
        if (Lifecycle != TaskLifecycle.Active)
        {
            throw new DomainRuleException(DomainErrorCodes.InvalidStateTransition, "This operation requires an active task.");
        }
    }

    private void Touch(DateTimeOffset now)
    {
        UpdatedAtUtc = now.ToUniversalTime();
        checked
        {
            Version++;
        }
    }

    private static void ValidateDeadline(DateTimeOffset? deadline, string? deadlineTimeZoneId)
    {
        if (deadline is not null && string.IsNullOrWhiteSpace(deadlineTimeZoneId))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Deadline time zone ID is required when a deadline is set.");
        }

        if (deadline is null && !string.IsNullOrWhiteSpace(deadlineTimeZoneId))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Deadline time zone ID must be empty when no deadline is set.");
        }
    }
}
