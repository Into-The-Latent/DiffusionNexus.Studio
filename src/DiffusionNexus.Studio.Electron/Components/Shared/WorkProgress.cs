using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Electron.Components.Shared;

/// <summary>
/// Brings the progress of work on the thread pool to a dialog, as "12 of 160". However fast the work reports, at most
/// one update is on its way to the window, and it carries the newest number.
/// </summary>
/// <param name="dispatch">The component's InvokeAsync.</param>
/// <param name="show">Takes the text; runs on the component's dispatcher.</param>
/// <param name="textOf">The words; null: "12 of 160".</param>
public sealed class WorkProgress(Func<Action, Task> dispatch, Action<string> show, Func<FileProgress, string>? textOf = null) : IProgress<FileProgress>
{
    private FileProgress _newest = new(0, 0);
    private int _onItsWay;

    public void Report(FileProgress value)
    {
        Volatile.Write(ref _newest, value);
        if (Interlocked.Exchange(ref _onItsWay, 1) == 1) return;

        _ = dispatch(() =>
        {
            Volatile.Write(ref _onItsWay, 0);
            var now = Volatile.Read(ref _newest);
            show(textOf?.Invoke(now) ?? $"{now.Done} of {now.Total}");
        });
    }
}
