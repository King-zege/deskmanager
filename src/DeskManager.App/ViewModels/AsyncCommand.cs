using System.Windows.Input;

namespace DeskManager.App.ViewModels;

public sealed class AsyncCommand(Func<CancellationToken, Task> execute, Func<bool>? canExecute = null) : ICommand
{
    private CancellationTokenSource? _operation;

    public event EventHandler? CanExecuteChanged;

    public bool IsRunning => _operation is not null;

    public bool CanExecute(object? parameter) => !IsRunning && (canExecute?.Invoke() ?? true);

    public async void Execute(object? parameter)
    {
        if (!CanExecute(parameter))
        {
            return;
        }

        _operation = new CancellationTokenSource();
        RaiseCanExecuteChanged();
        try
        {
            await execute(_operation.Token).ConfigureAwait(true);
        }
        finally
        {
            _operation.Dispose();
            _operation = null;
            RaiseCanExecuteChanged();
        }
    }

    public void Cancel() => _operation?.Cancel();

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
