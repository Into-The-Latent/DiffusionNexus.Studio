namespace DiffusionNexus.Studio.Engine.Installing;

/// <summary>
/// One installation at a time in the whole app, the engine's included (#190): they share pip's cache and the setup programs of Windows. Whoever wants one waits here, in the order they came.
/// </summary>
internal sealed class InstallTurn
{
    private readonly Lock _gate = new();

    // The first one has the turn.
    private readonly List<Place> _line = [];

    /// <param name="who">What the others are told they wait for.</param>
    /// <param name="waitsFor">Called with the name of the one that has the turn, and again when it is another one. Not at all when nobody has it.</param>
    /// <returns>The turn: whoever has it gives it back by disposing of it.</returns>
    public async Task<IDisposable> TakeAsync(string who, Action<string>? waitsFor, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var place = new Place(this, who, waitsFor);
        string? holder;
        lock (_gate)
        {
            holder = _line.FirstOrDefault()?.Who;
            _line.Add(place);
        }

        if (holder is null) return place;

        try
        {
            waitsFor?.Invoke(holder);
            await place.Turn.Task.WaitAsync(ct).ConfigureAwait(false);
            return place;
        }
        catch
        {
            place.Dispose();
            throw;
        }
    }

    private void Leave(Place place)
    {
        Place next;
        List<Place> others;
        lock (_gate)
        {
            var at = _line.IndexOf(place);
            if (at < 0) return;

            _line.RemoveAt(at);
            if (at > 0 || _line.Count == 0) return;

            (next, others) = (_line[0], _line[1..]);
        }

        try
        {
            // Before it begins: the one after it may be at work itself before it hears that it waits.
            foreach (var other in others) other.WaitsFor?.Invoke(next.Who);
        }
        finally
        {
            next.Turn.TrySetResult();
        }
    }

    private sealed class Place(InstallTurn turns, string who, Action<string>? waitsFor) : IDisposable
    {
        public string Who { get; } = who;

        public Action<string>? WaitsFor { get; } = waitsFor;

        public TaskCompletionSource Turn { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Dispose() => turns.Leave(this);
    }
}
