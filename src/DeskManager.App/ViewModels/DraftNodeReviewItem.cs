using DeskManager.Core.Planning;

namespace DeskManager.App.ViewModels;

public sealed class DraftNodeReviewItem : ObservableObject
{
    private string _title;
    private string? _description;
    private bool _isKept = true;

    public DraftNodeReviewItem(PlanProposalNode node)
    {
        TempId = node.TempId;
        _title = node.Title;
        _description = node.Description;
        PlannedStart = node.PlannedStart;
        DueAt = node.DueAt;
    }

    public string TempId { get; }
    public DateTimeOffset? PlannedStart { get; }
    public DateTimeOffset? DueAt { get; }
    public string Title { get => _title; set => SetProperty(ref _title, value); }
    public string? Description { get => _description; set => SetProperty(ref _description, value); }
    public bool IsKept { get => _isKept; set => SetProperty(ref _isKept, value); }
}
