using System.Buffers.Binary;

namespace ADA_MKII_UI.Glasses;

/// <summary>Sound as Rokid's kit delivers it.</summary>
public static class RokidAudio
{
    /// <summary>
    /// Reads 16-bit little-endian samples. The kit's own notes disagree on whether
    /// the two numbers are where the sound lies in the buffer or its sample rate and
    /// channel count, so they are believed only when they describe a part of it.
    /// </summary>
    public static short[] ToSamples(byte[] data, int offset, int length)
    {
        ArgumentNullException.ThrowIfNull(data);

        var part = offset >= 0 && length > 0 && (long)offset + length <= data.Length
            ? data.AsSpan(offset, length)
            : data.AsSpan();

        var samples = new short[part.Length / sizeof(short)];

        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = BinaryPrimitives.ReadInt16LittleEndian(part[(i * sizeof(short))..]);
        }

        return samples;
    }
}
