using Windows.Security.Credentials.UI;

namespace VoiceDash.App.Services;

/// <summary>Windows Hello (face, fingerprint or PIN) as an extra step after clicking Approve, when Settings asks for it.</summary>
public static class HelloPrompt
{
    /// <summary>Null when the user was verified, otherwise why not, in words for them.</summary>
    public static async Task<string?> VerifyAsync(IntPtr window, string message)
    {
        try
        {
            if (await UserConsentVerifier.CheckAvailabilityAsync() != UserConsentVerifierAvailability.Available)
                return "Windows Hello isn't set up on this PC, so I didn't do it. Set it up in Windows, or turn it off in VoiceDash's Settings.";
            return await UserConsentVerifierInterop.RequestVerificationForWindowAsync(window, message) == UserConsentVerificationResult.Verified
                ? null
                : "Windows Hello didn't confirm it was you, so I didn't do it.";
        }
        catch (Exception ex) // whatever goes wrong, it wasn't verified
        {
            AppPaths.LogError("Windows Hello", ex);
            return "Windows Hello had a problem, so I didn't do it.";
        }
    }
}
