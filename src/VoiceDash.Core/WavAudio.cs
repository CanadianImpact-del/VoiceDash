using System.Buffers.Binary;

namespace VoiceDash.Core;

/// <summary>Converts a PCM WAV recording to what Whisper needs: 16 kHz, mono, 16-bit.</summary>
public static class WavAudio
{
    public const int WhisperRate = 16000;

    /// <summary>
    /// Converts the recording, padding with silence to at least minSeconds. Whisper silently skips clips of
    /// one second or less, which would drop short answers like "yes", so the default leaves a margin.
    /// </summary>
    /// <exception cref="FormatException">Not a PCM WAV file.</exception>
    public static byte[] ToWhisperFormat(byte[] wav, double minSeconds = 1.5)
    {
        var (mono, rate, asIs) = Decode(wav);
        int frames = mono.Length;

        // Resample (linear) to 16 kHz.
        int outFrames = rate == WhisperRate ? frames : (int)((long)frames * WhisperRate / rate);
        int minFrames = (int)(minSeconds * WhisperRate);
        int total = Math.Max(outFrames, minFrames);
        var output = new byte[44 + total * 2];
        WriteHeader(output, total);
        if (asIs is { } same)
        {
            wav.AsSpan(same, frames * 2).CopyTo(output.AsSpan(44)); // already the right format: copy exactly
            return output;
        }
        for (int i = 0; i < outFrames; i++)
        {
            float sample;
            if (rate == WhisperRate) sample = mono[i];
            else
            {
                double pos = (double)i * rate / WhisperRate;
                int i0 = (int)pos;
                int i1 = Math.Min(i0 + 1, frames - 1);
                double t = pos - i0;
                sample = (float)(mono[i0] * (1 - t) + mono[i1] * t);
            }
            short s = (short)Math.Clamp(Math.Round(sample * 32767f), short.MinValue, short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(output.AsSpan(44 + i * 2), s);
        }
        return output; // the padding is already zeros (silence)
    }

    /// <summary>The samples of a PCM WAV, from -1 to 1, its channels mixed into one.</summary>
    /// <exception cref="FormatException">Not a PCM WAV file.</exception>
    public static (float[] Samples, int Rate) Read(byte[] wav) => Decode(wav) is var (mono, rate, _) ? (mono, rate) : default;

    /// <summary>AsIs: where the samples begin, when they're what Whisper wants already.</summary>
    private static (float[] Mono, int Rate, int? AsIs) Decode(byte[] wav)
    {
        var (channels, rate, bits, offset, length) = Parse(wav);
        ReadOnlySpan<byte> data = wav.AsSpan(offset, length);

        int bytesPerSample = bits / 8;
        int frames = data.Length / (bytesPerSample * channels);
        var mono = new float[frames];
        for (int f = 0; f < frames; f++)
        {
            float sum = 0;
            for (int c = 0; c < channels; c++)
            {
                var at = data.Slice((f * channels + c) * bytesPerSample, bytesPerSample);
                sum += bits switch
                {
                    8 => (at[0] - 128) / 128f,
                    16 => BinaryPrimitives.ReadInt16LittleEndian(at) / 32768f,
                    24 => ((at[2] << 24 | at[1] << 16 | at[0] << 8) >> 8) / 8388608f,
                    _ => BinaryPrimitives.ReadInt32LittleEndian(at) / 2147483648f,
                };
            }
            mono[f] = sum / channels;
        }
        return (mono, rate, channels == 1 && rate == WhisperRate && bits == 16 ? offset : null);
    }

    /// <summary>
    /// How loud the speech in a 16-bit mono WAV of ours is, in decibels below the loudest possible. The loud parts count, so
    /// pauses don't make it look quiet.
    /// </summary>
    public static double SpeechLevel(ReadOnlySpan<byte> samples)
    {
        const int frame = WhisperRate / 50 * 2;
        var levels = new List<double>();
        for (int at = 0; at + frame <= samples.Length; at += frame)
        {
            double sum = 0;
            for (int i = at; i < at + frame; i += 2) { double s = BinaryPrimitives.ReadInt16LittleEndian(samples[i..]) / 32768.0; sum += s * s; }
            levels.Add(sum / (frame / 2));
        }
        if (levels.Count == 0) return double.NegativeInfinity;
        levels.Sort();
        return 10 * Math.Log10(Math.Max(1e-12, levels[(int)(levels.Count * 0.85)]));
    }

    /// <summary>Scales a 16-bit PCM WAV's loudness in place (volume 0 to 100). Other formats are left alone.</summary>
    public static void ScaleVolume(byte[] wav, int volume)
    {
        volume = Math.Clamp(volume, 0, 100);
        if (volume == 100) return;
        var (_, _, bits, offset, length) = Parse(wav);
        if (bits != 16) return;
        double factor = volume / 100.0;
        var span = wav.AsSpan(offset, length - length % 2);
        for (int i = 0; i < span.Length; i += 2)
        {
            short s = BinaryPrimitives.ReadInt16LittleEndian(span[i..]);
            BinaryPrimitives.WriteInt16LittleEndian(span[i..], (short)Math.Round(s * factor));
        }
    }

    private static (int Channels, int Rate, int Bits, int Offset, int Length) Parse(byte[] wav)
    {
        var span = wav.AsSpan();
        if (span.Length < 12 || !span[..4].SequenceEqual("RIFF"u8) || !span.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new FormatException("Not a WAV file.");

        int channels = 0, rate = 0, bits = 0;
        int pos = 12;
        while (pos + 8 <= span.Length)
        {
            var id = span.Slice(pos, 4);
            int size = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(pos + 4, 4));
            int body = pos + 8;
            if (size < 0 || body + size > span.Length) size = span.Length - body; // tolerate a wrong length field

            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16) throw new FormatException("Bad WAV format chunk.");
                int format = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(body, 2));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(body + 2, 2));
                rate = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(body + 4, 4));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(body + 14, 2));
                bool pcm = format == 1 || (format == 0xFFFE && size >= 40 && BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(body + 24, 2)) == 1);
                if (!pcm) throw new FormatException("Only PCM WAV audio is supported.");
                if (channels < 1 || rate < 1000 || bits is not (8 or 16 or 24 or 32)) throw new FormatException("Unsupported WAV layout.");
            }
            else if (id.SequenceEqual("data"u8))
            {
                if (channels == 0) throw new FormatException("WAV data before its format.");
                return (channels, rate, bits, body, size);
            }
            pos = body + size + (size & 1); // chunks are word aligned
        }
        throw new FormatException("WAV file has no audio data.");
    }

    private static void WriteHeader(byte[] b, int frames)
    {
        var s = b.AsSpan();
        "RIFF"u8.CopyTo(s);
        BinaryPrimitives.WriteInt32LittleEndian(s[4..], 36 + frames * 2);
        "WAVE"u8.CopyTo(s[8..]);
        "fmt "u8.CopyTo(s[12..]);
        BinaryPrimitives.WriteInt32LittleEndian(s[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(s[20..], 1);            // PCM
        BinaryPrimitives.WriteInt16LittleEndian(s[22..], 1);            // mono
        BinaryPrimitives.WriteInt32LittleEndian(s[24..], WhisperRate);
        BinaryPrimitives.WriteInt32LittleEndian(s[28..], WhisperRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(s[32..], 2);            // block align
        BinaryPrimitives.WriteInt16LittleEndian(s[34..], 16);           // bits
        "data"u8.CopyTo(s[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(s[40..], frames * 2);
    }
}
