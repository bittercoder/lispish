namespace Lispish.Terminal;

/// <summary>Turns data of a media type, such as an SVG or a Mermaid diagram, into a PNG that a terminal can draw.</summary>
public interface IImageRasterizer
{
    /// <summary>Whether this can draw data of the media type (and has what it needs to, such as a tool on the path).</summary>
    bool CanRasterize(string mediaType);

    /// <summary>The PNG of the data, or null if it could not be drawn.</summary>
    byte[]? Rasterize(string mediaType, string data);
}
