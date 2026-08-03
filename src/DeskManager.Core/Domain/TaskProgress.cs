namespace DeskManager.Core.Domain;

public sealed record TaskProgress(int CompletedNodes, int TotalNodes)
{
    public bool IsUnsplit => TotalNodes == 0;

    public decimal? Fraction => IsUnsplit ? null : (decimal)CompletedNodes / TotalNodes;
}
