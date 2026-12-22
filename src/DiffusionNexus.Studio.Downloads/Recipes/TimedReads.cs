namespace DiffusionNexus.Studio.Downloads.Recipes;

/// <summary>
/// Reads with a time limit (review round 2 of #78): whatever a file is made of, and also when its drive does not answer, whoever asked
/// gets an answer in time. Nothing can stop the readers in the middle, so a read that takes longer is given up: nobody waits for it any
/// more, its thread ends by itself, and what it read comes late (review round 3).
/// <para>
/// Only so many reads that were given up may be alive: that alone limits what they cost. <b>Their threads keep the usual priority.</b>
/// The garbage collector stops every thread of the app and waits for each to get there; one of a low priority gets no time while the
/// other cores are busy, and the whole window stood still for up to 21 s.
/// </para>
/// </summary>
/// <param name="most">How many reads that were given up may be alive before no new one is started. Reads that run at the same time and are given up together may be a few more.</param>
internal sealed class TimedReads(int most)
{
    private readonly Lock _gate = new();
    private int _givenUp;

    /// <summary>How many reads that were given up are still running.</summary>
    internal int GivenUp { get { lock (_gate) return _givenUp; } }

    /// <summary>For the tests: the time is over, and the read is not given up yet.</summary>
    internal Action? BeforeGivingUp { get; set; }

    /// <summary>Waits for the work on the caller's thread, at most as long as the limit.</summary>
    /// <param name="late">
    /// Gets the answer of a read that was given up, once, when it ends; on that read's thread, and maybe before the caller has done
    /// anything with <see cref="GenerationReadState.TookTooLong"/>. Never called for a read that ended in time.
    /// </param>
    public GenerationRead Run(Func<GenerationRead> work, TimeSpan limit, Action<GenerationRead> late)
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
                if (!isGivenUp) return;

                _givenUp--;
            }

            try
            {
                late(answer);
            }
            catch (Exception)
            {
                // As above. Whoever wanted it is gone.
            }
        })
        { IsBackground = true, Name = "Generation data" };

        thread.Start();
        if (thread.Join(limit)) return answer!;

        BeforeGivingUp?.Invoke();
        lock (_gate)
        {
            // It ended between the two: an answer in time after all.
            if (isDone) return answer!;

            isGivenUp = true;
            _givenUp++;
        }

        return Fault(GenerationReadState.TookTooLong, "Reading the generation data took too long.");
    }

    private static GenerationRead Fault(GenerationReadState state, string error) =>
        new(ImageRecipeData.Empty(RecipeFileFormat.Unknown, error), null, state, error);
}
