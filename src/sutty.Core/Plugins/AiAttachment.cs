using System.Text;

namespace sutty.Core.Plugins;

public sealed class AiAttachment
{
    public const int MaxFiles = 6;
    public const int MaxTextBytes = 64 * 1024;
    public const int MaxTotalBytes = 5 * 1024 * 1024;
    public string Name { get; }
    public string MimeType { get; }
    public ReadOnlyMemory<byte> Bytes { get; }
    public string? Text { get; }
    public bool IsImage => MimeType.StartsWith("image/", StringComparison.Ordinal);

    public AiAttachment(string name, byte[] bytes)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255 ||
            name.Any(c => c is '/' or '\\' or ':' || char.IsControl(c)))
            throw new ArgumentException("Use a file name only.");
        if (bytes.Length is 0 or > AiAssistantClient.MaxImageBytes) throw new InvalidDataException();
        Name = name;
        Bytes = bytes;
        ReadOnlySpan<byte> data = bytes;
        if (data.StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10])) MimeType = "image/png";
        else if (data.StartsWith((ReadOnlySpan<byte>)[255, 216, 255])) MimeType = "image/jpeg";
        else if (data.StartsWith("RIFF"u8) && data.Length >= 12 && data[8..].StartsWith("WEBP"u8)) MimeType = "image/webp";
        else if (data.StartsWith("%PDF-"u8)) MimeType = "application/pdf";
        else
        {
            if (data.Length > MaxTextBytes || data.Contains((byte)0)) throw new InvalidDataException();
            Text = new UTF8Encoding(false, true).GetString(data).TrimStart('\uFEFF');
            if (string.IsNullOrWhiteSpace(Text)) throw new InvalidDataException();
            MimeType = "text/plain";
        }
    }

    public static void Validate(IReadOnlyList<AiAttachment> files, AiProvider provider)
    {
        if (files.Count > MaxFiles || files.Sum(f => f.Bytes.Length) > MaxTotalBytes ||
            files.Where(f => f.Text != null).Sum(f => f.Bytes.Length) > MaxTextBytes)
            throw new InvalidDataException();
        if (!AiAssistantClient.IsCloud(provider) && files.Any(f => f.MimeType == "application/pdf"))
            throw new ArgumentException("PDF requires a compatible cloud model.");
    }

    internal object AsPart(AiProvider provider, bool nativeStudio) => provider switch
    {
        AiProvider.LmStudio when nativeStudio => new { type = "image", data_url = DataUrl() },
        AiProvider.Claude => new { type = IsImage ? "image" : "document",
            source = new { type = "base64", media_type = MimeType, data = Bytes } },
        AiProvider.Gemini => new { inlineData = new { mimeType = MimeType, data = Bytes } },
        AiProvider.OpenAi when !IsImage => new { type = "file", file = new { filename = Name, file_data = DataUrl() } },
        _ => new { type = "image_url", image_url = new { url = DataUrl() } }
    };

    private string DataUrl() => $"data:{MimeType};base64,{Convert.ToBase64String(Bytes.Span)}";
}
