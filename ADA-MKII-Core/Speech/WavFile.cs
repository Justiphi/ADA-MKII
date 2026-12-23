using System.Buffers.Binary;
using System.Runtime.InteropServices;
using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_Core.Speech;

/// <summary>Wraps samples in the WAV container that recognition engines read.</summary>
public static class WavFile
{
    private const int HeaderBytes = 44;

    /// <summary>A 16 kHz mono 16-bit WAV, positioned at its start.</summary>
    public static MemoryStream From(ReadOnlySpan<short> samples)
    {
        var dataBytes = samples.Length * sizeof(short);
        var file = new byte[HeaderBytes + dataBytes];
        var header = file.AsSpan();

        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], HeaderBytes - 8 + dataBytes);
        "WAVEfmt "u8.CopyTo(header[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(header[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(header[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(header[24..], IMicrophone.SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(header[28..], IMicrophone.SampleRate * sizeof(short));
        BinaryPrimitives.WriteInt16LittleEndian(header[32..], sizeof(short));
        BinaryPrimitives.WriteInt16LittleEndian(header[34..], 16);
        "data"u8.CopyTo(header[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[40..], dataBytes);

        // Every platform this runs on is little-endian, which is what WAV wants.
        MemoryMarshal.AsBytes(samples).CopyTo(header[HeaderBytes..]);

        return new MemoryStream(file, writable: false);
    }
}
