using System.Buffers.Binary;
using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class TranscriptTests
{
    private static readonly string[] Names = ["dwayne", "claude"];

    [Fact]
    public void Strips_the_greeting_and_name() => Each(
    [
        ("Dwayne, open Notepad.", "open Notepad."),
        (" Duane, what time is it?", "what time is it?"), // misheard name
        ("Okay, cloud. How far is the moon?", "How far is the moon?")
    ], (heard, rest) => Assert.Equal(rest, Transcript.StripLeadingName(heard, Names)));

    [Fact]
    public void Text_without_the_name_is_kept_whole() => Each(
    [
        "Open Notepad.",
        "Hey what's up" // no name: the greeting is kept
    ], heard => Assert.Equal(heard, Transcript.StripLeadingName(heard, Names)));

    [Fact]
    public void Only_the_name_leaves_nothing() => Each(["Dwayne.", "   "], heard => Assert.Null(Transcript.StripLeadingName(heard, Names)));

    [Fact]
    public void Phantom_phrases_from_silence_are_recognized() => Each<string?>(["Thank you.", "[BLANK_AUDIO]", null], text =>
        Assert.True(Transcript.IsPhantom(text)));

    [Fact]
    public void Real_speech_is_not_a_phantom() => Each(["open notepad", "thank you for the help, what time is it"], text => Assert.False(Transcript.IsPhantom(text)));
}

public class WavAudioTests
{
    private static byte[] MakeWav(int rate, int channels, int bits, int frames, Func<int, int, double> sample)
    {
        int bps = bits / 8;
        var b = new byte[44 + frames * channels * bps];
        "RIFF"u8.CopyTo(b);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), b.Length - 8);
        "WAVEfmt "u8.CopyTo(b.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(22), (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(24), rate);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(28), rate * channels * bps);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(32), (short)(channels * bps));
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(34), (short)bits);
        "data"u8.CopyTo(b.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(40), frames * channels * bps);
        for (int f = 0; f < frames; f++)
            for (int c = 0; c < channels; c++)
            {
                var at = b.AsSpan(44 + (f * channels + c) * bps);
                var v = sample(f, c);
                if (bits == 8) at[0] = (byte)(128 + v * 127);
                else BinaryPrimitives.WriteInt16LittleEndian(at, (short)(v * 32767));
            }
        return b;
    }

    private static (int Rate, int Channels, int Bits, int Frames) Header(byte[] w) =>
        (BinaryPrimitives.ReadInt32LittleEndian(w.AsSpan(24)), BinaryPrimitives.ReadInt16LittleEndian(w.AsSpan(22)),
         BinaryPrimitives.ReadInt16LittleEndian(w.AsSpan(34)), BinaryPrimitives.ReadInt32LittleEndian(w.AsSpan(40)) / 2);

    [Fact]
    public void Sixteen_k_mono_passes_through_unchanged()
    {
        var wav = MakeWav(16000, 1, 16, 32000, (f, _) => Math.Sin(f / 10.0) * 0.5); // 2 s, longer than the padding
        var output = WavAudio.ToWhisperFormat(wav);
        Assert.Equal(wav, output);
    }

    [Fact]
    public void Stereo_44k_becomes_16k_mono_with_the_same_length_in_time()
    {
        var wav = MakeWav(44100, 2, 16, 44100 * 2, (_, c) => c == 0 ? 0.5 : -0.5); // 2 s, channels cancel out
        var output = WavAudio.ToWhisperFormat(wav);
        var (rate, channels, bits, frames) = Header(output);
        Assert.Equal((16000, 1, 16), (rate, channels, bits));
        Assert.Equal(32000, frames);
        Assert.All(Enumerable.Range(0, frames), i => Assert.InRange(BinaryPrimitives.ReadInt16LittleEndian(output.AsSpan(44 + i * 2)), -2, 2));
    }

    [Fact]
    public void Garbage_is_rejected() => Each<byte[]>([new byte[0], new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 }], notWav =>
        Assert.Throws<FormatException>(() => WavAudio.ToWhisperFormat(notWav)));
}

/// <summary>How Whisper writes short answers to "Close Edge? Say yes or no".</summary>
public class TranscribedAnswerTests
{
    private readonly CommandParser _parser = new("dwayne");

    [Fact]
    public void Yes() => Each([" Yeah.", "Dwayne, yes."], heard => Assert.Equal(CommandKind.Confirm, _parser.Parse(heard).Kind));

    [Fact]
    public void No() => Each(["Nope.", "No, cancel."], heard => Assert.Equal(CommandKind.Deny, _parser.Parse(heard).Kind));

    [Fact]
    public void Other_words_are_neither() => Each(["Thank you.", "I don't know"], heard =>
        Assert.DoesNotContain(_parser.Parse(heard).Kind, new[] { CommandKind.Confirm, CommandKind.Deny }));
}
