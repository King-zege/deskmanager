namespace DeskManager.Core.Domain;

public sealed class DomainRuleException : Exception
{
    public DomainRuleException(string code, string message, IReadOnlyList<Guid>? relatedIds = null)
        : base(message)
    {
        Code = code;
        RelatedIds = relatedIds ?? [];
    }

    public string Code { get; }

    public IReadOnlyList<Guid> RelatedIds { get; }
}

public static class DomainErrorCodes
{
    public const string ValidationFailed = nameof(ValidationFailed);
    public const string InvalidStateTransition = nameof(InvalidStateTransition);
    public const string IncompleteNodesConfirmationRequired = nameof(IncompleteNodesConfirmationRequired);
    public const string ManualReorderRequiresCustomMode = nameof(ManualReorderRequiresCustomMode);
}
