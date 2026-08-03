using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DeskManager.Infrastructure.Persistence;

public sealed class DeskManagerDbContext(DbContextOptions<DeskManagerDbContext> options) : DbContext(options)
{
    internal DbSet<TaskEntity> Tasks => Set<TaskEntity>();

    internal DbSet<TimelineNodeEntity> TimelineNodes => Set<TimelineNodeEntity>();

    internal DbSet<TaskChangeEventEntity> TaskChangeEvents => Set<TaskChangeEventEntity>();

    internal DbSet<ResourceEntity> Resources => Set<ResourceEntity>();

    internal DbSet<ReminderEntity> Reminders => Set<ReminderEntity>();

    internal DbSet<AppSettingsEntity> AppSettings => Set<AppSettingsEntity>();

    internal DbSet<PlanningSessionEntity> PlanningSessions => Set<PlanningSessionEntity>();

    internal DbSet<PlanningDraftNodeEntity> PlanningDraftNodes => Set<PlanningDraftNodeEntity>();

    internal DbSet<PlanningResourceApprovalEntity> PlanningResourceApprovals => Set<PlanningResourceApprovalEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var requiredUtcConverter = new ValueConverter<DateTimeOffset, long>(
            value => value.UtcTicks,
            value => new DateTimeOffset(value, TimeSpan.Zero));
        var optionalUtcConverter = new ValueConverter<DateTimeOffset?, long?>(
            value => value.HasValue ? value.Value.UtcTicks : null,
            value => value.HasValue ? new DateTimeOffset(value.Value, TimeSpan.Zero) : null);

        var task = modelBuilder.Entity<TaskEntity>();
        task.ToTable("Tasks");
        task.HasKey(entity => entity.Id);
        task.Property(entity => entity.Title).HasMaxLength(200).IsRequired();
        task.Property(entity => entity.DeadlineTimeZoneId).HasMaxLength(128);
        task.Property(entity => entity.DeadlineUtc).HasConversion(optionalUtcConverter);
        task.Property(entity => entity.ArchivedAtUtc).HasConversion(optionalUtcConverter);
        task.Property(entity => entity.CreatedAtUtc).HasConversion(requiredUtcConverter);
        task.Property(entity => entity.UpdatedAtUtc).HasConversion(requiredUtcConverter);
        task.Property(entity => entity.Urgency).HasConversion<int>();
        task.Property(entity => entity.Lifecycle).HasConversion<int>();
        task.Property(entity => entity.ArchiveOutcome).HasConversion<int?>();
        task.Property(entity => entity.ManualRank).HasConversion<double?>();
        task.Property(entity => entity.Version).IsConcurrencyToken();
        task.HasIndex(entity => new { entity.Lifecycle, entity.Urgency, entity.DeadlineUtc, entity.CreatedAtUtc, entity.Id })
            .HasDatabaseName("IX_Tasks_AutomaticSort");
        task.HasIndex(entity => new { entity.Lifecycle, entity.ManualRank, entity.Id })
            .HasDatabaseName("IX_Tasks_CustomSort");

        var node = modelBuilder.Entity<TimelineNodeEntity>();
        node.ToTable("TimelineNodes");
        node.HasKey(entity => entity.Id);
        node.Property(entity => entity.Title).HasMaxLength(200).IsRequired();
        node.Property(entity => entity.PlannedStartTimeZoneId).HasMaxLength(128);
        node.Property(entity => entity.DueAtTimeZoneId).HasMaxLength(128);
        node.Property(entity => entity.PlannedStartUtc).HasConversion(optionalUtcConverter);
        node.Property(entity => entity.DueAtUtc).HasConversion(optionalUtcConverter);
        node.Property(entity => entity.CreatedAtUtc).HasConversion(requiredUtcConverter);
        node.Property(entity => entity.UpdatedAtUtc).HasConversion(requiredUtcConverter);
        node.Property(entity => entity.Status).HasConversion<int>();
        node.HasIndex(entity => new { entity.TaskId, entity.Position }).IsUnique();
        node.HasOne(entity => entity.Task)
            .WithMany(entity => entity.TimelineNodes)
            .HasForeignKey(entity => entity.TaskId)
            .OnDelete(DeleteBehavior.Restrict);

        var changeEvent = modelBuilder.Entity<TaskChangeEventEntity>();
        changeEvent.ToTable("TaskChangeEvents");
        changeEvent.HasKey(entity => entity.Id);
        changeEvent.Property(entity => entity.EventType).HasMaxLength(100).IsRequired();
        changeEvent.Property(entity => entity.OccurredAtUtc).HasConversion(requiredUtcConverter);
        changeEvent.Property(entity => entity.Source).HasConversion<int>();
        changeEvent.Property(entity => entity.SafeChangesJson).IsRequired();
        changeEvent.HasIndex(entity => new { entity.TaskId, entity.OccurredAtUtc, entity.Id });
        changeEvent.HasOne(entity => entity.Task)
            .WithMany(entity => entity.ChangeEvents)
            .HasForeignKey(entity => entity.TaskId)
            .OnDelete(DeleteBehavior.Restrict);

        var resource = modelBuilder.Entity<ResourceEntity>();
        resource.ToTable("Resources");
        resource.HasKey(entity => entity.Id);
        resource.Property(entity => entity.Kind).HasConversion<int>();
        resource.Property(entity => entity.DisplayName).HasMaxLength(200).IsRequired();
        resource.Property(entity => entity.Url).HasMaxLength(2048);
        resource.Property(entity => entity.ManagedRelativePath).HasMaxLength(512);
        resource.Property(entity => entity.MimeType).HasMaxLength(255);
        resource.Property(entity => entity.Sha256).HasMaxLength(64);
        resource.Property(entity => entity.Availability).HasConversion<int>();
        resource.Property(entity => entity.LastKnownModifiedAtUtc).HasConversion(optionalUtcConverter);
        resource.Property(entity => entity.CreatedAtUtc).HasConversion(requiredUtcConverter);
        resource.Property(entity => entity.UpdatedAtUtc).HasConversion(requiredUtcConverter);
        resource.HasIndex(entity => new { entity.TaskId, entity.Id });
        resource.HasIndex(entity => entity.ManagedRelativePath);
        resource.HasOne(entity => entity.Task).WithMany().HasForeignKey(entity => entity.TaskId).OnDelete(DeleteBehavior.Restrict);

        var reminder = modelBuilder.Entity<ReminderEntity>();
        reminder.ToTable("Reminders");
        reminder.HasKey(entity => entity.Id);
        reminder.Property(entity => entity.ScheduledAtUtc).HasConversion(requiredUtcConverter);
        reminder.Property(entity => entity.LastReconciledAtUtc).HasConversion(optionalUtcConverter);
        reminder.Property(entity => entity.Tag).HasMaxLength(64).IsRequired();
        reminder.Property(entity => entity.Group).HasMaxLength(64).IsRequired();
        reminder.Property(entity => entity.DeliveryState).HasConversion<int>();
        reminder.Property(entity => entity.FailureCategory).HasMaxLength(100);
        reminder.HasIndex(entity => new { entity.TaskId, entity.OffsetTicks }).IsUnique();
        reminder.HasIndex(entity => new { entity.DeliveryState, entity.ScheduledAtUtc });
        reminder.HasOne(entity => entity.Task).WithMany().HasForeignKey(entity => entity.TaskId).OnDelete(DeleteBehavior.Restrict);

        var settings = modelBuilder.Entity<AppSettingsEntity>();
        settings.ToTable("AppSettings");
        settings.HasKey(entity => entity.Id);
        settings.Property(entity => entity.SortMode).HasConversion<int>();
        settings.Property(entity => entity.DefaultReminderOffsetsJson).IsRequired();
        settings.Property(entity => entity.ProviderBaseUrl).HasMaxLength(2048);
        settings.Property(entity => entity.ModelId).HasMaxLength(200);
        settings.Property(entity => entity.CredentialResourceIdentifier).HasMaxLength(255);

        var planningSession = modelBuilder.Entity<PlanningSessionEntity>();
        planningSession.ToTable("PlanningSessions");
        planningSession.HasKey(entity => entity.Id);
        planningSession.Property(entity => entity.ProviderHost).HasMaxLength(255).IsRequired();
        planningSession.Property(entity => entity.ModelId).HasMaxLength(200).IsRequired();
        planningSession.Property(entity => entity.UserInput).IsRequired();
        planningSession.Property(entity => entity.Status).HasConversion<int>();
        planningSession.Property(entity => entity.StartedAtUtc).HasConversion(requiredUtcConverter);
        planningSession.Property(entity => entity.FinishedAtUtc).HasConversion(optionalUtcConverter);
        planningSession.Property(entity => entity.ConfirmedAtUtc).HasConversion(optionalUtcConverter);
        planningSession.Property(entity => entity.ErrorCategory).HasMaxLength(100);
        planningSession.Property(entity => entity.ProposalTitle).HasMaxLength(200);
        planningSession.Property(entity => entity.ProposalUrgency).HasConversion<int?>();
        planningSession.Property(entity => entity.ProposalDeadlineUtc).HasConversion(optionalUtcConverter);
        planningSession.Property(entity => entity.ProposalWarningsJson).IsRequired();
        planningSession.Property(entity => entity.FinalTitle).HasMaxLength(200);
        planningSession.Property(entity => entity.FinalDeadlineUtc).HasConversion(optionalUtcConverter);
        planningSession.Property(entity => entity.FinalDeadlineTimeZoneId).HasMaxLength(128);
        planningSession.Property(entity => entity.FinalUrgency).HasConversion<int?>();
        planningSession.HasIndex(entity => new { entity.Status, entity.StartedAtUtc, entity.Id });

        var draftNode = modelBuilder.Entity<PlanningDraftNodeEntity>();
        draftNode.ToTable("PlanningDraftNodes");
        draftNode.HasKey(entity => entity.Id);
        draftNode.Property(entity => entity.TempId).HasMaxLength(100).IsRequired();
        draftNode.Property(entity => entity.ModelTitle).HasMaxLength(200);
        draftNode.Property(entity => entity.ModelPlannedStartUtc).HasConversion(optionalUtcConverter);
        draftNode.Property(entity => entity.ModelDueAtUtc).HasConversion(optionalUtcConverter);
        draftNode.Property(entity => entity.FinalTitle).HasMaxLength(200).IsRequired();
        draftNode.Property(entity => entity.FinalPlannedStartUtc).HasConversion(optionalUtcConverter);
        draftNode.Property(entity => entity.FinalDueAtUtc).HasConversion(optionalUtcConverter);
        draftNode.Property(entity => entity.FinalPlannedStartTimeZoneId).HasMaxLength(128);
        draftNode.Property(entity => entity.FinalDueAtTimeZoneId).HasMaxLength(128);
        draftNode.Property(entity => entity.Decision).HasConversion<int>();
        draftNode.HasIndex(entity => new { entity.SessionId, entity.TempId }).IsUnique();
        draftNode.HasIndex(entity => new { entity.SessionId, entity.Position, entity.Id });
        draftNode.HasOne<PlanningSessionEntity>().WithMany().HasForeignKey(entity => entity.SessionId).OnDelete(DeleteBehavior.Cascade);

        var planningResource = modelBuilder.Entity<PlanningResourceApprovalEntity>();
        planningResource.ToTable("PlanningResourceApprovals");
        planningResource.HasKey(entity => new { entity.SessionId, entity.ResourceId });
        planningResource.HasOne<PlanningSessionEntity>().WithMany().HasForeignKey(entity => entity.SessionId).OnDelete(DeleteBehavior.Cascade);
        planningResource.HasOne<ResourceEntity>().WithMany().HasForeignKey(entity => entity.ResourceId).OnDelete(DeleteBehavior.Restrict);
    }
}
