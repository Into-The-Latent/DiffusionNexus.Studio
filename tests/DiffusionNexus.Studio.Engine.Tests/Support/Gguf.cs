using System.Text;

namespace DiffusionNexus.Studio.Engine.Tests.Support;

/// <summary>Model files with a header and nothing behind it.</summary>
internal static class Gguf
{
    /// <summary>A model of an architecture.</summary>
    public static byte[] Model(string architecture = "qwen3vl") => File(3, ("general.architecture", architecture), ("general.name", "A name"));

    /// <summary>The part that sees.</summary>
    public static byte[] Projector() => File(3, ("general.architecture", "clip"), ("general.type", "mmproj"));

    /// <param name="values">A text, a number, or an array of either.</param>
    public static byte[] File(uint version, params (string Key, object Value)[] values)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("GGUF"u8);
        writer.Write(version);
        writer.Write(7UL);
        writer.Write((ulong)values.Length);
        foreach (var (key, value) in values)
        {
            Text(key);
            Value(value, withType: true);
        }

        return stream.ToArray();

        void Text(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            writer.Write((ulong)bytes.Length);
            writer.Write(bytes);
        }

        void Value(object value, bool withType)
        {
            switch (value)
            {
                case string text:
                    if (withType) writer.Write(8u);
                    Text(text);
                    break;
                case Array array:
                    writer.Write(9u);
                    writer.Write(array.GetValue(0) is string ? 8u : 4u);
                    writer.Write((ulong)array.Length);
                    foreach (var item in array) Value(item, withType: false);
                    break;
                case bool flag:
                    writer.Write(7u);
                    writer.Write(flag);
                    break;
                case double number:
                    writer.Write(12u);
                    writer.Write(number);
                    break;
                default:
                    if (withType) writer.Write(4u);
                    writer.Write(Convert.ToUInt32(value, System.Globalization.CultureInfo.InvariantCulture));
                    break;
            }
        }
    }
}
