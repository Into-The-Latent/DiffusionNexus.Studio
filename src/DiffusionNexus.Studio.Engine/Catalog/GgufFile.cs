using System.Buffers.Binary;
using System.Text;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Engine.Catalog;

/// <summary>What a model file says of itself in its header (GGUF).</summary>
/// <param name="Architecture">Null: it does not say, so it is damaged or not finished.</param>
/// <param name="IsProjector">It is the part of a model that sees.</param>
internal sealed record GgufFile(string? Architecture, bool IsProjector, long Bytes)
{
    // What it is stands first; the words of the model, which are megabytes, come after it.
    private const int MostToRead = 1 << 20;

    /// <summary>Throws <see cref="InvalidDataException"/> for any other file, and the I/O error when it cannot be read.</summary>
    public static GgufFile Read(string path)
    {
        using var stream = AtomicFile.OpenRead(path);
        var bytes = stream.Length;
        var start = new byte[Math.Min(bytes, MostToRead)];
        var header = new Header(start.AsSpan(0, stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false)));
        if (!header.Take(4, out var magic) || !magic.SequenceEqual("GGUF"u8) || header.Number() is not (2 or 3)) throw new InvalidDataException("It is no GGUF file.");

        // How many tensors there are says nothing here.
        _ = header.LongNumber();
        var values = header.LongNumber() ?? 0;
        string? architecture = null, type = null;
        for (ulong i = 0; i < values && !(architecture is not null && type is not null); i++)
        {
            if (header.Text() is not { } key || header.Number() is not { } kind) break;

            if (kind == Header.TextKind && key is "general.architecture" or "general.type")
            {
                if (header.Text() is not { } text) break;
                if (key == "general.type") type = text;
                else architecture = text;
            }
            else if (!header.Skip(kind))
            {
                break;
            }
        }

        return new GgufFile(string.IsNullOrWhiteSpace(architecture) ? null : architecture, architecture == "clip" || type == "mmproj", bytes);
    }

    /// <summary>Reads on from where it is. Whatever a length says, nothing is read behind the end, and no memory is taken for it.</summary>
    private ref struct Header(ReadOnlySpan<byte> rest)
    {
        public const uint TextKind = 8;

        private const uint ArrayKind = 9;

        private ReadOnlySpan<byte> _rest = rest;

        public bool Take(ulong count, out ReadOnlySpan<byte> taken)
        {
            taken = default;
            if (count > (ulong)_rest.Length) return false;

            taken = _rest[..(int)count];
            _rest = _rest[(int)count..];
            return true;
        }

        public uint? Number() => Take(4, out var it) ? BinaryPrimitives.ReadUInt32LittleEndian(it) : null;

        public ulong? LongNumber() => Take(8, out var it) ? BinaryPrimitives.ReadUInt64LittleEndian(it) : null;

        public string? Text() => LongNumber() is { } length && Take(length, out var it) ? Encoding.UTF8.GetString(it) : null;

        public bool Skip(uint kind)
        {
            if (kind == TextKind) return LongNumber() is { } length && Take(length, out _);
            if (kind != ArrayKind) return SizeOf(kind) is { } size && Take(size, out _);

            if (Number() is not { } of || LongNumber() is not { } count) return false;
            if (SizeOf(of) is { } each) return count <= (ulong)_rest.Length / each && Take(count * each, out _);
            if (of != TextKind) return false;

            // Each takes 8 bytes at least, so a wrong count ends with the bytes.
            for (ulong i = 0; i < count; i++)
            {
                if (!Skip(TextKind)) return false;
            }

            return true;
        }

        private static ulong? SizeOf(uint kind) => kind switch
        {
            0 or 1 or 7 => 1,
            2 or 3 => 2,
            4 or 5 or 6 => 4,
            10 or 11 or 12 => 8,
            _ => null
        };
    }
}
