using System.Reflection;

namespace Lispish;

/// <summary>
/// Turns the picture objects of imaging libraries into PNG bytes so that they can be displayed. The libraries are not
/// dependencies of Lispish: a picture is known by the name of its type, and encoded by calling the library through reflection.
/// Known: SixLabors.ImageSharp (<c>Image</c>, any pixel type) and SkiaSharp (<c>SKImage</c> and <c>SKBitmap</c>).
/// </summary>
public static class ImageEncoding
{
    private const string ImageSharp = "SixLabors.ImageSharp.Image";
    private static readonly string[] SkiaTypes = ["SkiaSharp.SKImage", "SkiaSharp.SKBitmap"];

    /// <summary>Whether the value is a picture of a library that is known.</summary>
    public static bool IsImage(object? value) => Kind(value) is not null;

    /// <summary>The PNG file of a picture, or null if it is not one that is known or cannot be encoded.</summary>
    public static byte[]? ToPng(object? value)
    {
        try
        {
            return Kind(value) switch
            {
                "imagesharp" => ImageSharpPng(value!),
                "skia" => SkiaPng(value!),
                _ => null,
            };
        }
        catch (Exception e) when (e is TargetInvocationException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    private static string? Kind(object? value)
    {
        for (var type = value?.GetType(); type is not null; type = type.BaseType)
        {
            if (type.FullName == ImageSharp) return "imagesharp";
            if (SkiaTypes.Contains(type.FullName)) return "skia";
        }

        return null;
    }

    // ImageExtensions.SaveAsPng(this Image, Stream), found in the assembly of the image.
    private static byte[]? ImageSharpPng(object image)
    {
        var baseType = image.GetType();
        while (baseType.BaseType is { } parent && baseType.FullName != ImageSharp) baseType = parent;
        var save = baseType.Assembly.GetType("SixLabors.ImageSharp.ImageExtensions")?.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(m => m.Name == "SaveAsPng" && m.GetParameters() is [{ } first, { } second] && first.ParameterType == baseType
                && second.ParameterType == typeof(Stream));
        if (save is null) return null;
        using var stream = new MemoryStream();
        save.Invoke(null, [image, stream]);
        return stream.ToArray();
    }

    // SKImage.Encode(SKEncodedImageFormat, int) gives SKData with ToArray(); an SKBitmap is made into an SKImage first.
    private static byte[]? SkiaPng(object value)
    {
        var assembly = value.GetType().Assembly;
        var image = value;
        if (value.GetType().FullName == "SkiaSharp.SKBitmap")
        {
            var from = assembly.GetType("SkiaSharp.SKImage")?.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "FromBitmap" && m.GetParameters().Length == 1);
            image = from?.Invoke(null, [value]) ?? throw new InvalidOperationException("cannot make an image of the bitmap");
        }

        try
        {
            var encode = image.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "Encode" && m.GetParameters() is [{ ParameterType.IsEnum: true }, { ParameterType: var q }] && q == typeof(int));
            if (encode is null) return null;
            var format = Enum.Parse(encode.GetParameters()[0].ParameterType, "Png");
            var data = encode.Invoke(image, [format, 100]);
            try { return data?.GetType().GetMethod("ToArray", Type.EmptyTypes)?.Invoke(data, null) as byte[]; }
            finally { (data as IDisposable)?.Dispose(); }
        }
        finally
        {
            if (!ReferenceEquals(image, value)) (image as IDisposable)?.Dispose(); // the one made from the bitmap; the caller's own is theirs
        }
    }
}
