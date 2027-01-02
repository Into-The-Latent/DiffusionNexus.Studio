namespace DiffusionNexus.Studio.Engine.Machine;

/// <summary>
/// A setup program writes the folder of what it installed into Windows' search path, and a program that runs already never hears of it: without this, a Node.js
/// that was installed a minute ago is missing until Studio is started again.
/// </summary>
internal static class FreshPath
{
    public static void Take()
    {
        var merged = Merge(
            Environment.GetEnvironmentVariable("PATH"), Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine),
            Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User));
        Environment.SetEnvironmentVariable("PATH", merged);
    }

    /// <summary>What this program has, and behind it what is new in Windows' settings.</summary>
    internal static string Merge(string? mine, string? machine, string? user)
    {
        var all = Folders(mine).ToList();
        var known = all.Select(Plain).ToHashSet(StringComparer.OrdinalIgnoreCase);
        all.AddRange(Folders(machine).Concat(Folders(user)).Where(f => known.Add(Plain(f))));
        return string.Join(';', all);

        static IEnumerable<string> Folders(string? path) => (path ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        static string Plain(string folder) => folder.Trim('"').TrimEnd('\\', '/');
    }
}
