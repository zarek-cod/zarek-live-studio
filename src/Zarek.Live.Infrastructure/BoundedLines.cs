using System.Runtime.CompilerServices;
using System.Text;

namespace Zarek.Live.Infrastructure;

internal static class BoundedLines
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static async IAsyncEnumerable<string?> Read(Stream input, int limit,
        [EnumeratorCancellation] CancellationToken token)
    {
        var chunk = new byte[8192];
        var line = new byte[limit];
        var length = 0;
        var oversize = false;
        while (await input.ReadAsync(chunk, token) is var bytes && bytes != 0)
        {
            for (var offset = 0; offset < bytes;)
            {
                int newline = Array.IndexOf(chunk, (byte)'\n', offset, bytes - offset);
                int end = newline < 0 ? bytes : newline;
                int size = end - offset;
                if (!oversize && size <= limit - length)
                {
                    Array.Copy(chunk, offset, line, length, size);
                    length += size;
                }
                else
                    oversize = true;

                if (newline < 0)
                    break;
                yield return oversize ? null : Decode(line, length);
                length = 0;
                oversize = false;
                offset = end + 1;
            }
        }
        if (length != 0 || oversize)
            yield return null;
    }

    private static string? Decode(byte[] buffer, int length)
    {
        try { return StrictUtf8.GetString(buffer, 0, length); }
        catch (DecoderFallbackException) { return null; }
    }
}
