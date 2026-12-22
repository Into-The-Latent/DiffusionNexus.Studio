namespace DiffusionNexus.Studio.Downloads.Recipes;

/// <summary>
/// Reads with a time limit (review round 2 of #78): whatever a file is made of, and also when its drive does not answer, whoever asked
/// gets his answer in time. Nothing can stop the readers in the middle, so a read that takes longer is given up: its thread ends by
/// itself, and until then only so many of them may be alive.
/// </summary>
/// <param name="most">How many reads that were given up may be alive before no new one is started. Reads that run at the same time and are given up together may be a few more.</param>
internal sealed class TimedReads(int most)
{
    private readonly Lock _gate = new();
    private int _givenUp;

    /// <summary>How many reads that were given up are still running.</summary>
    internal int GivenUp { get { lock (_gate) return _givenUp; } }

    /// <summary>Waits for the work on the caller's thread, at most as long as the limit.</summary>
    public GenerationRead Run(Func<GenerationRead> work, TimeSpan limit)
    {
        lock (_gate)
        {
            if (_givenUp >= most) return Fault(GenerationReadState.NotReadable, "Other files are still being read.");
        }

        GenerationRead? answer = null;
        var (isDone, isGivenUp) = (false, false);
        var thread = new Thread(() =>
        {
            try
            {
                answer = work();
            }
            catch (Exception ex)
            {
                // Nobody else would catch it on this thread, and the process would end.
                answer = Fault(GenerationReadState.NotReadable, ex.Message);
            }

            lock (_gate)
            {
                isDone = true;
                if (isGivenUp) _givenUp--;
            }
        })
        { IsBackground = true, Name = "Generation data" };

        // Of the usual priority as long as somebody waits: while every core is busy, a thread of the lowest one gets no time for seconds,
        // and an ordinary picture would be said to be unreadable.
        thread.Start();
        if (thread.Join(limit)) return answer!;

        lock (_gate)
        {
            if (isDone) return answer!;

            isGivenUp = true;
            _givenUp++;

            // It has not ended: that takes this lock.
            thread.Priority = ThreadPriority.Lowest;
        }

        return Fault(GenerationReadState.TookTooLong, "Reading the generation data took too long.");
    }

    private static GenerationRead Fault(GenerationReadState state, string error) =>
        new(ImageRecipeData.Empty(RecipeFileFormat.Unknown, error), null, state, error);
}
