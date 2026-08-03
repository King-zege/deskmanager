namespace DeskManager.Core.Domain;

public enum Urgency { Critical = 0, High = 1, Normal = 2, Low = 3 }

public enum NodeStatus { Pending = 0, InProgress = 1, Completed = 2 }

public enum TaskLifecycle { Active = 0, Archived = 1 }

public enum ArchiveOutcome { Completed = 0, Cancelled = 1 }

public enum SortMode { Automatic = 0, Custom = 1 }

public enum ResourceKind { Url = 0, LinkedFile = 1, ManagedFile = 2 }

public enum DraftDecision { Accepted = 0, Modified = 1, Removed = 2 }

public enum ChangeSource { User = 0, AIProposal = 1, System = 2 }

public enum ResourceAvailability { Available = 0, Missing = 1, Unverified = 2 }

public enum ReminderDeliveryState { Pending = 0, Scheduled = 1, Delivered = 2, Missed = 3, SchedulingFailed = 4, Cancelled = 5 }

public enum PlanningStatus { Generating = 0, DraftReady = 1, InvalidModelOutput = 2, Confirmed = 3, Cancelled = 4 }
