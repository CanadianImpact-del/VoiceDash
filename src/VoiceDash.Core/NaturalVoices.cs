namespace VoiceDash.Core;

public enum LocalSpeech { Pocket, Kokoro }

/// <summary>A voice of one of the engines that run in VoiceDash's own speech process.</summary>
/// <param name="Id">For Kokoro its number, for Pocket TTS the name of the recording it sounds like.</param>
public sealed record LocalVoice(string Name, LocalSpeech Engine, string Id)
{
    /// <summary>
    /// A short list. Each voice's license allows any use, and each recording was given for making voices; see
    /// THIRD_PARTY_NOTICES.md. Noisy recordings make Pocket TTS swallow words, so only clean ones are here. The names say how a voice sounds, not who it was.
    /// </summary>
    public static readonly LocalVoice[] All =
    [
        new("Pocket Fern (very natural, lively Scottish woman)", LocalSpeech.Pocket, "announcer"),
        new("Pocket Isla (very natural, calm and warm Scottish woman)", LocalSpeech.Pocket, "a-moment-by"),
        new("Pocket Ivy (very natural, relaxed Scottish woman)", LocalSpeech.Pocket, "casual"),
        new("Pocket Nora (very natural, American woman)", LocalSpeech.Pocket, "p339_023_enhanced"),
        new("Pocket Theo (very natural, American man)", LocalSpeech.Pocket, "p360_023_enhanced"),
        new("Pocket Will (very natural, British man)", LocalSpeech.Pocket, "p259_023_enhanced"),
        new("Kokoro Heart (very natural, warm American woman)", LocalSpeech.Kokoro, "3"),
        new("Kokoro Bella (very natural, American woman)", LocalSpeech.Kokoro, "2"),
        new("Kokoro Michael (very natural, relaxed American man)", LocalSpeech.Kokoro, "16"),
        new("Kokoro Puck (very natural, American man)", LocalSpeech.Kokoro, "18"),
        new("Kokoro Emma (very natural, British woman)", LocalSpeech.Kokoro, "21"),
        new("Kokoro George (very natural, British man)", LocalSpeech.Kokoro, "26"),
    ];

    public static LocalVoice? Find(string? name) => All.FirstOrDefault(v => v.Name == name);

    /// <summary>Kokoro's British voices need British sounds.</summary>
    public bool British => Engine == LocalSpeech.Kokoro && int.Parse(Id) >= 20;

    /// <summary>What the voice needs, as the path in its engine's folder and where it comes from.</summary>
    public IEnumerable<(string Path, DownloadItem Item)> Files => Engine == LocalSpeech.Pocket
        ? Downloads.PocketFiles.Append(($"voices/{Id}.wav", Downloads.PocketVoices[Id]))
        : Downloads.KokoroFiles;

    public static string EngineName(LocalSpeech engine) => engine == LocalSpeech.Pocket ? "Pocket TTS" : "Kokoro";
}
