using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VoiceDash.App.Services;

/// <summary>
/// Turns a picture from the web into one for the screen. What came may be anything, whatever the website called it: only what begins like a JPEG or PNG goes to
/// Windows' readers, and only when it isn't too large, since a small file can unfold into gigabytes.
/// </summary>
internal static class PictureReader
{
    private const long MostPixels = 50_000_000;
    private const int Least = 40; // smaller ones are for counting visitors, not for looking at

    /// <param name="widest">A wider one is made smaller while it's read, which takes far less memory.</param>
    /// <returns>Null when it can't be shown. Otherwise it's good for any thread.</returns>
    public static ImageSource? Read(byte[] file, int widest)
    {
        if (file is not ([0xFF, 0xD8, 0xFF, ..] or [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, ..])) return null;
        try
        {
            using var stream = new MemoryStream(file, writable: false);
            var size = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            if (size.PixelWidth < Least || size.PixelHeight < Least || (long)size.PixelWidth * size.PixelHeight > MostPixels) return null;
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.DecodePixelWidth = Math.Min(size.PixelWidth, widest);
            stream.Position = 0;
            picture.StreamSource = stream;
            picture.EndInit();
            picture.Freeze();
            return picture;
        }
        catch (Exception) { return null; } // it's broken, in one of many ways
    }
}
