using DeskManager.Core.Persistence;
using Microsoft.UI.Xaml.Data;

namespace DeskManager.App.Converters;

public sealed class DeadlineDisplayConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not DateTimeOffset deadline) return "未设置截止时间";
        var remaining = deadline - DateTimeOffset.UtcNow;
        if (remaining < TimeSpan.Zero)
        {
            var overdue = remaining.Duration();
            return $"已逾期 {(overdue.TotalDays >= 1 ? $"{Math.Floor(overdue.TotalDays)} 天" : $"{Math.Max(1, Math.Floor(overdue.TotalHours))} 小时")}";
        }

        return $"截止 {deadline.ToLocalTime():g}";
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}

public sealed class TaskProgressTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is TaskSummary task && task.TotalNodes > 0 ? $"{task.CompletedNodes}/{task.TotalNodes} 个节点" : "尚未拆分";
    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}

public sealed class TaskAccessibleNameConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not TaskSummary task) return string.Empty;
        var deadline = new DeadlineDisplayConverter().Convert(task.DeadlineUtc!, typeof(string), parameter, language);
        var progress = new TaskProgressTextConverter().Convert(task, typeof(string), parameter, language);
        return $"{task.Title}，紧急度 {task.Urgency}，{deadline}，{progress}，下一个节点 {task.NextIncompleteNodeTitle ?? "无"}";
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}

public sealed class TaskProgressPercentConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is TaskSummary task && task.TotalNodes > 0 ? task.CompletedNodes * 100d / task.TotalNodes : 0d;
    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}
