namespace VoiceDash.Core;

/// <summary>A file VoiceDash downloads. The address can't change under it, and the hash says exactly which bytes are right.</summary>
/// <param name="Name">What to call it when talking to the user.</param>
public sealed record DownloadItem(string Name, string Url, long Size, string Sha256);

/// <summary>
/// Everything VoiceDash downloads, in one place. Each hash comes from the publisher where they give one and was
/// confirmed by hashing a real download (27 December 2026). Piper's zip has no published hash, so its is from the
/// download alone. The Python packages for the Mike voice are pinned in piper-requirements.txt.
/// </summary>
public static class Downloads
{
    private const string Voices = "https://huggingface.co/rhasspy/piper-voices/resolve/";
    private const string VoicesV1 = Voices + "375a0fe641dea077c2a47b4e9a056d6da521eed3/"; // tag v1.0.0
    private const string VoicesDec2026 = Voices + "6992629d6fdfcf57cbf19cae34e747a532a390f6/";
    private const string Whisper = "https://huggingface.co/sandrohanea/whisper.net/resolve/3172f1d6a8051229081aeb628e7021e0ee6217a3/"; // tag v5

    public static readonly DownloadItem WhisperBase = new("quick speech model", Whisper + "classic/ggml-base.en.bin",
        147964211, "a03779c86df3323075f5e796cb2ce5029f00ec8869eee3fdfb897afe36c6d002");

    /// <summary>Whisper.net's own conversion: it isn't the same file as whisper.cpp's medium.en-q5_0.</summary>
    public static readonly DownloadItem WhisperMedium = new("accurate speech model", Whisper + "q5_0/ggml-medium.en.bin",
        539225533, "281d4ed3dbc0be071eaf3ee3d9c1b1fac6eb8517387244f3b6fe6ddf733dd32c");

    public static readonly DownloadItem SpeechDetection = new("speech detection model",
        "https://raw.githubusercontent.com/snakers4/silero-vad/6478567951ae5c9979ad7b234185b5515f4be7a1/src/silero_vad/data/silero_vad.onnx", // tag v5.1.2
        2327524, "2623a2953f6ff3d2c1e61740c6cdb7168133479b267dfef114a4a3cc5bdd788f");

    public static readonly DownloadItem Piper = new("Piper voice program",
        "https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_windows_amd64.zip",
        22477236, "f3c58906402b24f3a96d92145f58acba6d86c9b5db896d207f78dc80811efcea");

    /// <summary><see cref="VerifiedFiles.TreeHash"/> of the "piper" folder in that zip.</summary>
    public const string PiperFolderHash = "66c750f56e20b67c904e30a5c5ca97ecd18fc92eb758a97f4b9c45aa613ade48";

    /// <summary>A voice's model and its settings file.</summary>
    public sealed record Voice(DownloadItem Model, DownloadItem Config);

    private static Voice Pair(string root, string path, long size, string hash, long configSize, string configHash)
    {
        var id = path[(path.LastIndexOf('/') + 1)..];
        return new Voice(new DownloadItem($"voice {id}", root + path + ".onnx", size, hash),
            new DownloadItem($"voice {id} (settings)", root + path + ".onnx.json", configSize, configHash));
    }

    /// <summary>By id, such as "en_US-lessac-medium".</summary>
    public static readonly IReadOnlyDictionary<string, Voice> PiperVoices = new[]
    {
        Pair(VoicesDec2026, "en/en_US/mike/medium/en_US-mike-medium", 63221984, "6876866e3dfadc7f044bc5e4fbac16c47b5a1e79eaec04e3bb0c2c6e9da8a857",
            6282, "8c6e040667a91624501e4b30c460ef389ad3c995164788c89dd9522151ecbc4c"),
        Pair(VoicesV1, "en/en_US/lessac/medium/en_US-lessac-medium", 63201294, "5efe09e69902187827af646e1a6e9d269dee769f9877d17b16b1b46eeaaf019f",
            4885, "efe19c417bed055f2d69908248c6ba650fa135bc868b0e6abb3da181dab690a0"),
        Pair(VoicesV1, "en/en_US/amy/medium/en_US-amy-medium", 63201294, "b3a6e47b57b8c7fbe6a0ce2518161a50f59a9cdd8a50835c02cb02bdd6206c18",
            4882, "95a23eb4d42909d38df73bb9ac7f45f597dbfcde2d1bf9526fdeaf5466977d77"),
        Pair(VoicesV1, "en/en_US/ryan/high/en_US-ryan-high", 120786792, "b3990d7606e183ec8dbfba70a4607074f162de1a0c412e0180d1ff60bb154eca",
            4166, "c6d3b98f08315cb4bebf0d49d50fc4ff491b503c64b940cd3d5ca28543b48011"),
        Pair(VoicesV1, "en/en_GB/alba/medium/en_GB-alba-medium", 63201294, "401369c4a81d09fdd86c32c5c864440811dbdcc66466cde2d64f7133a66ad03b",
            4888, "aa965a2f02ecced632c2694e1fc72bbff6d65f265fab567ca945918c73dd89f4"),
        Pair(VoicesV1, "en/en_GB/northern_english_male/medium/en_GB-northern_english_male-medium", 63201294, "57a219ae8e638873db7d18893304be5069c42868f392bb95c3ff17f0690d0689",
            4847, "69557ed3d974463453e9b0c09dd99a7ed0e52b8b87b64b357dbeeb2540a97d47"),
    }.ToDictionary(v => v.Model.Name["voice ".Length..]);

    public static IEnumerable<DownloadItem> All =>
        new[] { WhisperBase, WhisperMedium, SpeechDetection, Piper }.Concat(PiperVoices.Values.SelectMany(v => new[] { v.Model, v.Config }));
}
