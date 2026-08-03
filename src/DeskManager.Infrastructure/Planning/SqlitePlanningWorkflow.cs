using System.Text.Json;
using DeskManager.Core.Application;
using DeskManager.Core.Domain;
using DeskManager.Core.Persistence;
using DeskManager.Core.Planning;
using DeskManager.Core.Reminders;
using DeskManager.Infrastructure.Persistence;
using DeskManager.Infrastructure.Reminders;
using Microsoft.EntityFrameworkCore;

namespace DeskManager.Infrastructure.Planning;

public sealed class SqlitePlanningWorkflow(
    DeskManagerDbContextFactory contextFactory,
    IPlanningAgent planningAgent,
    IClock clock,
    IReminderScheduler? reminderScheduler = null) : IPlanningWorkflow
{
    public async Task<PlanningDraft> GenerateAsync(PlanningRequest request, CancellationToken cancellationToken)
    {
        PlanningRules.ValidateRequest(request);
        var started = clock.UtcNow.ToUniversalTime();
        await using (var context = contextFactory.CreateDbContext())
        {
            if (await context.PlanningSessions.AnyAsync(item => item.Id == request.SessionId, cancellationToken).ConfigureAwait(false))
            {
                throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Planning session ID has already been used.");
            }

            context.PlanningSessions.Add(new PlanningSessionEntity
            {
                Id = request.SessionId,
                ProviderHost = request.Provider.BaseUrl.Host,
                ModelId = request.Provider.ModelId,
                UserInput = request.UserDescription,
                Status = PlanningStatus.Generating,
                StartedAtUtc = started,
                ProposalWarningsJson = "[]",
            });
            context.PlanningResourceApprovals.AddRange(request.ApprovedResources.Select(resource => new PlanningResourceApprovalEntity
            {
                SessionId = request.SessionId,
                ResourceId = resource.Resource.Id,
            }));
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var result = await planningAgent.ProposeAsync(request, cancellationToken).ConfigureAwait(false);
        await using (var context = contextFactory.CreateDbContext())
        await using (var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            var session = await context.PlanningSessions.SingleAsync(item => item.Id == request.SessionId, cancellationToken).ConfigureAwait(false);
            session.Status = result.IsSuccess ? PlanningStatus.DraftReady : PlanningStatus.InvalidModelOutput;
            session.FinishedAtUtc = clock.UtcNow.ToUniversalTime();
            session.RepairAttempts = result.RepairAttempts;
            session.ErrorCategory = result.ErrorCategory;
            session.ProposalWarningsJson = JsonSerializer.Serialize(result.Proposal?.Warnings ?? result.ResourceWarnings);
            if (result.Proposal is not null)
            {
                session.ProposalTitle = result.Proposal.Title;
                session.ProposalSummary = result.Proposal.Summary;
                session.ProposalUrgency = result.Proposal.SuggestedUrgency;
                session.ProposalDeadlineUtc = result.Proposal.SuggestedDeadline?.ToUniversalTime();
                context.PlanningDraftNodes.AddRange(result.Proposal.Nodes.Select((node, position) => new PlanningDraftNodeEntity
                {
                    Id = Guid.NewGuid(),
                    SessionId = request.SessionId,
                    TempId = node.TempId,
                    ModelTitle = node.Title,
                    ModelDescription = node.Description,
                    ModelPlannedStartUtc = node.PlannedStart?.ToUniversalTime(),
                    ModelDueAtUtc = node.DueAt?.ToUniversalTime(),
                    FinalTitle = node.Title,
                    FinalDescription = node.Description,
                    FinalPlannedStartUtc = node.PlannedStart?.ToUniversalTime(),
                    FinalPlannedStartTimeZoneId = node.PlannedStart is null ? null : "UTC",
                    FinalDueAtUtc = node.DueAt?.ToUniversalTime(),
                    FinalDueAtTimeZoneId = node.DueAt is null ? null : "UTC",
                    Position = position,
                    Decision = DraftDecision.Accepted,
                }));
            }

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return new PlanningDraft(request.SessionId, result.IsSuccess ? PlanningStatus.DraftReady : PlanningStatus.InvalidModelOutput,
            result.Proposal, result.RepairAttempts, result.ErrorCategory, result.ResourceWarnings);
    }

    public async Task SaveReviewAsync(Guid sessionId, ReviewedTaskPlan review, CancellationToken cancellationToken)
    {
        PlanningRules.ValidateReview(review);
        await using var context = contextFactory.CreateDbContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var session = await RequireReviewableSessionAsync(context, sessionId, cancellationToken).ConfigureAwait(false);
        await ApplyReviewAsync(context, session, review, cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskDetails> ConfirmAsync(Guid sessionId, ReviewedTaskPlan review, IReadOnlyList<TimeSpan> reminderOffsets, CancellationToken cancellationToken)
    {
        PlanningRules.ValidateReview(review);
        var now = clock.UtcNow.ToUniversalTime();
        var task = new DeskTask(Guid.NewGuid(), review.Title, review.Description, review.NotesMarkdown,
            review.Deadline, review.DeadlineTimeZoneId, review.Urgency, now);
        foreach (var node in review.Nodes.Where(node => node.Decision != DraftDecision.Removed).OrderBy(node => node.Position))
        {
            task.AddTimelineNode(new TimelineNode(Guid.NewGuid(), task.Id, node.Title, node.Description,
                node.PlannedStart, node.PlannedStartTimeZoneId, node.DueAt, node.DueAtTimeZoneId,
                NodeStatus.Pending, node.Position, now), now);
        }

        TaskReminder[] reminders = reminderOffsets.Count == 0 ? [] : ReminderRules.Create(task.Id, task.DeadlineUtc, reminderOffsets).ToArray();
        await using (var context = contextFactory.CreateDbContext())
        await using (var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            var session = await RequireReviewableSessionAsync(context, sessionId, cancellationToken).ConfigureAwait(false);
            await ApplyReviewAsync(context, session, review, cancellationToken).ConfigureAwait(false);
            context.Tasks.Add(MapTask(task));
            context.TimelineNodes.AddRange(task.TimelineNodes.Select(MapNode));
            context.Reminders.AddRange(reminders.Select(SqliteReminderService.Map));
            var approvedIds = await context.PlanningResourceApprovals.AsNoTracking().Where(item => item.SessionId == sessionId)
                .Select(item => item.ResourceId).ToArrayAsync(cancellationToken).ConfigureAwait(false);
            var approvedResources = await context.Resources.AsNoTracking().Where(item => approvedIds.Contains(item.Id)).ToArrayAsync(cancellationToken).ConfigureAwait(false);
            context.Resources.AddRange(approvedResources.Select(resource => CloneResource(resource, task.Id, now)));
            context.TaskChangeEvents.Add(new TaskChangeEventEntity
            {
                Id = Guid.NewGuid(),
                TaskId = task.Id,
                EventType = "TaskCreatedFromConfirmedPlanningDraft",
                OccurredAtUtc = now,
                Source = ChangeSource.AIProposal,
                SafeChangesJson = JsonSerializer.Serialize(new { SessionId = sessionId, NodeCount = task.TimelineNodes.Count, ReminderCount = reminders.Length, ResourceCount = approvedResources.Length }),
                CorrelationId = Guid.NewGuid(),
            });
            session.Status = PlanningStatus.Confirmed;
            session.ConfirmedAtUtc = now;
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (reminderScheduler is not null)
        {
            await reminderScheduler.ReconcileTaskAsync(task.Id, cancellationToken).ConfigureAwait(false);
        }

        return ToDetails(task);
    }

    private static async Task<PlanningSessionEntity> RequireReviewableSessionAsync(DeskManagerDbContext context, Guid sessionId, CancellationToken cancellationToken)
    {
        var session = await context.PlanningSessions.SingleOrDefaultAsync(item => item.Id == sessionId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Planning session {sessionId:D} was not found.");
        if (session.Status is not (PlanningStatus.DraftReady or PlanningStatus.InvalidModelOutput))
        {
            throw new DomainRuleException(DomainErrorCodes.InvalidStateTransition, "Planning session cannot be reviewed or confirmed in its current state.");
        }

        return session;
    }

    private static async Task ApplyReviewAsync(DeskManagerDbContext context, PlanningSessionEntity session, ReviewedTaskPlan review, CancellationToken cancellationToken)
    {
        session.FinalTitle = review.Title;
        session.FinalDescription = review.Description;
        session.FinalNotesMarkdown = review.NotesMarkdown;
        session.FinalDeadlineUtc = review.Deadline?.ToUniversalTime();
        session.FinalDeadlineTimeZoneId = review.DeadlineTimeZoneId;
        session.FinalUrgency = review.Urgency;
        var existing = await context.PlanningDraftNodes.Where(node => node.SessionId == session.Id).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var byTempId = existing.ToDictionary(node => node.TempId, StringComparer.Ordinal);
        foreach (var node in review.Nodes)
        {
            if (!byTempId.TryGetValue(node.TempId, out var entity))
            {
                entity = new PlanningDraftNodeEntity { Id = Guid.NewGuid(), SessionId = session.Id, TempId = node.TempId, FinalTitle = node.Title };
                context.PlanningDraftNodes.Add(entity);
            }

            entity.FinalTitle = node.Title;
            entity.FinalDescription = node.Description;
            entity.FinalPlannedStartUtc = node.PlannedStart?.ToUniversalTime();
            entity.FinalPlannedStartTimeZoneId = node.PlannedStartTimeZoneId;
            entity.FinalDueAtUtc = node.DueAt?.ToUniversalTime();
            entity.FinalDueAtTimeZoneId = node.DueAtTimeZoneId;
            entity.Position = node.Position;
            entity.Decision = entity.ModelTitle is null ? DraftDecision.Modified : node.Decision;
        }

        foreach (var removed in existing.Where(item => review.Nodes.All(node => node.TempId != item.TempId)))
        {
            removed.Decision = DraftDecision.Removed;
        }
    }

    private static TaskEntity MapTask(DeskTask task) => new()
    {
        Id = task.Id,
        Title = task.Title,
        Description = task.Description,
        NotesMarkdown = task.NotesMarkdown,
        DeadlineUtc = task.DeadlineUtc,
        DeadlineTimeZoneId = task.DeadlineTimeZoneId,
        Urgency = task.Urgency,
        Lifecycle = task.Lifecycle,
        ArchiveOutcome = task.ArchiveOutcome,
        ArchivedAtUtc = task.ArchivedAtUtc,
        ManualRank = task.ManualRank,
        CreatedAtUtc = task.CreatedAtUtc,
        UpdatedAtUtc = task.UpdatedAtUtc,
        Version = task.Version,
    };

    private static TimelineNodeEntity MapNode(TimelineNode node) => new()
    {
        Id = node.Id,
        TaskId = node.TaskId,
        Title = node.Title,
        Description = node.Description,
        PlannedStartUtc = node.PlannedStartUtc,
        PlannedStartTimeZoneId = node.PlannedStartTimeZoneId,
        DueAtUtc = node.DueAtUtc,
        DueAtTimeZoneId = node.DueAtTimeZoneId,
        Status = node.Status,
        Position = node.Position,
        CreatedAtUtc = node.CreatedAtUtc,
        UpdatedAtUtc = node.UpdatedAtUtc,
    };

    private static ResourceEntity CloneResource(ResourceEntity resource, Guid taskId, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        TaskId = taskId,
        Kind = resource.Kind,
        DisplayName = resource.DisplayName,
        Url = resource.Url,
        OriginalPath = resource.OriginalPath,
        ManagedRelativePath = resource.ManagedRelativePath,
        MimeType = resource.MimeType,
        SizeBytes = resource.SizeBytes,
        Sha256 = resource.Sha256,
        LastKnownModifiedAtUtc = resource.LastKnownModifiedAtUtc,
        Availability = resource.Availability,
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
    };

    private static TaskDetails ToDetails(DeskTask task) => new(task.Id, task.Title, task.Description, task.NotesMarkdown,
        task.DeadlineUtc, task.DeadlineTimeZoneId, task.Urgency, task.Lifecycle, task.ArchiveOutcome, task.ArchivedAtUtc,
        task.ManualRank, task.CreatedAtUtc, task.UpdatedAtUtc, task.Version,
        task.TimelineNodes.Select(node => new TimelineNodeDetails(node.Id, node.TaskId, node.Title, node.Description,
            node.PlannedStartUtc, node.PlannedStartTimeZoneId, node.DueAtUtc, node.DueAtTimeZoneId, node.Status,
            node.Position, node.CreatedAtUtc, node.UpdatedAtUtc)).ToArray());
}
