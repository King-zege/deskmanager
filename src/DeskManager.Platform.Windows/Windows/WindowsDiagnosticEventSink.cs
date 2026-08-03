using System.Text.RegularExpressions;
using DeskManager.Core.Windows;

namespace DeskManager.Platform.Windows.Windows;

public sealed partial class WindowsDiagnosticEventSink : IDiagnosticEventSink
{
    private readonly string _logPath;

    public WindowsDiagnosticEventSink()
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskManager", "diagnostics");
        Directory.CreateDirectory(directory);
        _logPath = Path.Combine(directory, "startup.log");
    }

    public void RecordStartupStage(string stage)
    {
        if (!SafeStage().IsMatch(stage)) throw new ArgumentException("Diagnostic stage is not a safe category.", nameof(stage));
        if (File.Exists(_logPath) && new FileInfo(_logPath).Length > 64 * 1024) File.Delete(_logPath);
        File.AppendAllText(_logPath, $"{DateTimeOffset.UtcNow:O} {stage}{Environment.NewLine}");
    }

    public void RecordStartupFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var detail = PathPattern().Replace(exception.Message.ReplaceLineEndings(" "), "<path>");
        if (detail.Length > 512) detail = detail[..512];
        File.AppendAllText(_logPath, $"{DateTimeOffset.UtcNow:O} error {exception.GetType().Name} 0x{exception.HResult:x8} {detail}{Environment.NewLine}");
    }

    [GeneratedRegex("^[a-z0-9.-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeStage();

    [GeneratedRegex(@"[A-Za-z]:\\[^\r\n]+", RegexOptions.CultureInvariant)]
    private static partial Regex PathPattern();
}
