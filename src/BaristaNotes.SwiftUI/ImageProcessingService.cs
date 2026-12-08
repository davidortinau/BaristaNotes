using BaristaNotes.Core.Services;
using CoreGraphics;
using Foundation;
using Microsoft.Extensions.Logging;
using UIKit;

namespace BaristaNotes.SwiftUI;

internal sealed class ImageProcessingService(string dataDirectory, ILogger<ImageProcessingService> logger) : IImageProcessingService
{
    private readonly ImageFileStore _files = new(dataDirectory, logger);

    public Task<ImageValidationResult> ValidateImageAsync(Stream imageStream) => _files.ValidateAsync(imageStream);
    public Task<string> SaveImageAsync(Stream imageStream, string filename) => _files.SaveAsync(imageStream, filename);
    public Task<bool> DeleteImageAsync(string filename) => _files.DeleteAsync(filename);
    public string GetImagePath(string filename) => _files.Resolve(filename);
    public bool ImageExists(string filename) => _files.Exists(filename);

    public async Task<MemoryStream?> DownsampleAsync(Stream imageStream, int maxDimension, int quality)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDimension, 1);
        if (quality is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(quality));
        using var source = new MemoryStream();
        if (imageStream.CanSeek)
            imageStream.Position = 0;
        await imageStream.CopyToAsync(source);
        using var image = UIImage.LoadFromData(NSData.FromArray(source.ToArray()));
        if (image is null)
        {
            logger.LogWarning("UIImage could not decode the image");
            return null;
        }
        var scale = Math.Min(1, maxDimension / Math.Max(image.Size.Width, image.Size.Height));
        var size = new CGSize(Math.Round(image.Size.Width * scale), Math.Round(image.Size.Height * scale));
        using var renderer = new UIGraphicsImageRenderer(size, new UIGraphicsImageRendererFormat { Scale = 1 });
        using var resized = renderer.CreateImage(_ => image.Draw(new CGRect(CGPoint.Empty, size)));
        using var jpeg = resized.AsJPEG(quality / 100f);
        return jpeg is null ? null : new MemoryStream(jpeg.ToArray());
    }
}
