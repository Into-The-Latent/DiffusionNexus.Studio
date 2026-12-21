using System.Reflection;
using Microsoft.AspNetCore.Components.RenderTree;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

// BL0006 warns that the render tree types may change between releases. Reading them is this helper's whole point, and only
// tests use it: should they change, a test fails here and the helper is mended, nothing ships with it.
#pragma warning disable BL0006

/// <summary>
/// The <c>@key</c> of a component's elements, as its last render gave them (#63 review round 2). bunit's markup has no keys,
/// and its elements are found anew on every query, so neither can tell a new element from one rewritten in place; the
/// render tree can: an element with another key is a new element in the browser. Read through the renderer's own
/// <c>GetCurrentRenderTreeFrames</c>, which is not public.
/// </summary>
internal static class RenderedKeys
{
    private static readonly MethodInfo Frames = typeof(Renderer).GetMethod(
        "GetCurrentRenderTreeFrames", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
        ?? throw new MissingMethodException(nameof(Renderer), "GetCurrentRenderTreeFrames");

    /// <summary>
    /// The keys of the component's own <paramref name="element"/> elements, in order; with <paramref name="classPart"/> only
    /// those whose <c>class</c> attribute holds that word. A child component's elements are not the component's own.
    /// </summary>
    public static IReadOnlyList<object?> Of(Renderer renderer, int componentId, string element, string? classPart = null)
    {
        var range = (ArrayRange<RenderTreeFrame>)Frames.Invoke(renderer, [componentId])!;
        var frames = range.Array;
        var keys = new List<object?>();
        for (var i = 0; i < range.Count; i++)
        {
            if (frames[i].FrameType != RenderTreeFrameType.Element || frames[i].ElementName != element)
                continue;

            if (classPart is not null)
            {
                var classes = "";
                for (var j = i + 1; j < range.Count && frames[j].FrameType == RenderTreeFrameType.Attribute; j++)
                {
                    if (frames[j].AttributeName == "class")
                        classes = frames[j].AttributeValue as string ?? "";
                }

                if (!classes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(classPart))
                    continue;
            }

            keys.Add(frames[i].ElementKey);
        }

        return keys;
    }
}
