using System.Text;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <summary>A command line as Windows' programs take it apart again.</summary>
internal static class ToolCommand
{
    public static string Line(string program, IEnumerable<string> arguments) => string.Join(' ', arguments.Prepend(program).Select(Quoted));

    private static string Quoted(string argument)
    {
        if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '\n', '\v', '"']) < 0) return argument;

        var line = new StringBuilder("\"");
        var slashes = 0;
        foreach (var sign in argument)
        {
            if (sign == '\\')
            {
                slashes++;
                continue;
            }

            // Before a quotation mark each of them counts as half a one, and nowhere else.
            line.Append('\\', sign == '"' ? slashes * 2 + 1 : slashes).Append(sign);
            slashes = 0;
        }

        return line.Append('\\', slashes * 2).Append('"').ToString();
    }
}
