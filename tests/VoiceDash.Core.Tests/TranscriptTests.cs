using System.Buffers.Binary;
using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class TranscriptTests
{
    private static readonly string[] Names = ["dwayne", "claude"];

    [Theory]
    [InlineData("Dwayne, open Notepad.", "open Notepad.")]
    [InlineData(" Duane, what time is it?", "what time is it?")]     // misheard name
    [InlineData("Wayne what's the weather in Toronto", "what's the weather in Toronto")]
    [InlineData("Hey Claude, tell me a joke.", "tell me a joke.")]
    [InlineData("Okay, cloud. How far is the moon?", "How far is the moon?")]
    [InlineData("Hey, Dwayne. Search for pancakes.", "Search for pancakes.")]
    public void Strips_the_greeting_and_name(string heard, string rest) =>
        Assert.Equal(rest, Transcript.StripLeadingName(heard, Names));

    [Theory]
    [InlineData("Open Notepad.")]
    [InlineData("Hey what's up")] // no name: the greeting is kept
    [InlineData("Draw a cat")]   // "draw" is not close enough to "dwayne"
    public void Text_without_the_name_is_kept_whole(string heard) =>
        Assert.Equal(heard, Transcript.StripLeadingName(heard, Names));

    [Theory]
    [InlineData("Dwayne.")]
    [InlineData("Hey Claude")]
    [InlineData("   ")]
    public void Only_the_name_leaves_nothing(string heard) =>
        Assert.Null(Transcript.StripLeadingName(heard, Names));

    [Fact]
    public void Two_word_wake_words_are_stripped() =>
        Assert.Equal("open spotify", Transcript.StripLeadingName("hey jarvis open spotify", ["hey jarvis"]));

    [Theory]
    [InlineData("Thank you.")]
    [InlineData(" you")]
    [InlineData("[BLANK_AUDIO]")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("...")]
    public void Phantom_phrases_from_silence_are_recognized(string? text) => Assert.True(Transcript.IsPhantom(text));

    [Theory]
    [InlineData("open notepad")]
    [InlineData("thank you for the help, what time is it")]
    public void Real_speech_is_not_a_phantom(string text) => Assert.False(Transcript.IsPhantom(text));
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
    public void Eight_bit_audio_is_scaled_to_sixteen_bit()
    {
        var wav = MakeWav(16000, 1, 8, 16000, (_, _) => 1.0);
        var output = WavAudio.ToWhisperFormat(wav);
        Assert.InRange(BinaryPrimitives.ReadInt16LittleEndian(output.AsSpan(44)), 32000, 32767);
    }

    [Fact]
    public void Short_clips_are_padded_with_silence_past_whispers_one_second_minimum()
    {
        var wav = MakeWav(16000, 1, 16, 4000, (_, _) => 0.25); // a quarter second, like a quick "yes"
        var output = WavAudio.ToWhisperFormat(wav);
        Assert.Equal(24000, Header(output).Frames);
        Assert.NotEqual(0, BinaryPrimitives.ReadInt16LittleEndian(output.AsSpan(44 + 3999 * 2)));
        Assert.Equal(0, BinaryPrimitives.ReadInt16LittleEndian(output.AsSpan(44 + 4000 * 2)));
    }

    [Fact]
    public void Extra_chunks_before_the_audio_are_skipped()
    {
        var plain = MakeWav(16000, 1, 16, 16000, (f, _) => (f % 100) / 200.0);
        // Insert a "LIST" chunk (odd length, so a padding byte follows) between fmt and data.
        var list = new byte[] { (byte)'L', (byte)'I', (byte)'S', (byte)'T', 3, 0, 0, 0, 1, 2, 3, 0 };
        var withList = plain[..36].Concat(list).Concat(plain[36..]).ToArray();
        Assert.Equal(plain[44..], WavAudio.ToWhisperFormat(withList, minSeconds: 0)[44..]);
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 })]
    public void Garbage_is_rejected(byte[] notWav) => Assert.Throws<FormatException>(() => WavAudio.ToWhisperFormat(notWav));

    [Fact]
    public void Volume_scales_samples_and_leaves_the_header()
    {
        var wav = MakeWav(22050, 1, 16, 100, (_, _) => 0.5);
        var header = wav[..44];
        WavAudio.ScaleVolume(wav, 50);
        Assert.Equal(header, wav[..44]);
        Assert.InRange(BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44)), 8190, 8193); // half of 16383
    }

    [Fact]
    public void Full_volume_changes_nothing_and_zero_is_silence()
    {
        var wav = MakeWav(22050, 1, 16, 100, (_, _) => 0.5);
        var copy = wav.ToArray();
        WavAudio.ScaleVolume(wav, 100);
        Assert.Equal(copy, wav);
        WavAudio.ScaleVolume(wav, 0);
        Assert.All(Enumerable.Range(0, 100), i => Assert.Equal(0, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44 + i * 2))));
    }

    [Fact]
    public void Compressed_audio_is_rejected()
    {
        var wav = MakeWav(16000, 1, 16, 100, (_, _) => 0);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), 85); // MP3
        Assert.Throws<FormatException>(() => WavAudio.ToWhisperFormat(wav));
    }
}

/// <summary>How Whisper writes short answers to "Close Edge? Say yes or no".</summary>
public class TranscribedAnswerTests
{
    private readonly CommandParser _parser = new("dwayne");

    [Theory]
    [InlineData("Yes.")]
    [InlineData(" Yeah.")]
    [InlineData("Yes, please.")]
    [InlineData("Yep!")]
    [InlineData("Dwayne, yes.")]
    public void Yes(string heard) => Assert.Equal(CommandKind.Confirm, _parser.Parse(heard).Kind);

    [Theory]
    [InlineData("No.")]
    [InlineData("Nope.")]
    [InlineData("No, cancel.")]
    [InlineData("Never mind.")]
    public void No(string heard) => Assert.Equal(CommandKind.Deny, _parser.Parse(heard).Kind);

    [Theory]
    [InlineData("Thank you.")]
    [InlineData("I don't know")]
    public void Other_words_are_neither(string heard) =>
        Assert.DoesNotContain(_parser.Parse(heard).Kind, new[] { CommandKind.Confirm, CommandKind.Deny });
}
