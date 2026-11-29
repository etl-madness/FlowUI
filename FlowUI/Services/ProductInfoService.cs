using System.Reflection;
using System.Text.Json;

namespace FlowUI.Services;

public sealed record ProductMetadata(
    string Version,
    string Title,
    string Description);

public sealed class ProductInfoService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public ProductMetadata Metadata
    {
        get;
    }

    public string Version => Metadata.Version;
    public string Title => Metadata.Title;
    public string Description => Metadata.Description;

    public ProductInfoService()
        : this(typeof(ProductInfoService).Assembly)
    {
    }

    internal ProductInfoService(Assembly assembly)
    {
        Metadata = LoadProductMetadata(assembly);
    }

    private static ProductMetadata LoadProductMetadata(Assembly assembly)
    {
        string resourceName =
            assembly.GetManifestResourceNames()
                .Single(x => x.EndsWith(
                    "product_version.json",
                    StringComparison.OrdinalIgnoreCase));

        using Stream stream =
            assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException(
                "product_version.json not found.");

        var metadata =
            JsonSerializer.Deserialize<ProductMetadata>(stream, JsonOptions)
            ?? throw new InvalidOperationException(
                "Failed to deserialize product_version.json.");

        var version = metadata.Version?.Trim() ?? string.Empty;
        var title = metadata.Title?.Trim() ?? string.Empty;
        var description = metadata.Description?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(version))
            throw new InvalidOperationException("Version is required.");

        if (string.IsNullOrWhiteSpace(title))
            throw new InvalidOperationException("Title is required.");

        if (string.IsNullOrWhiteSpace(description))
            throw new InvalidOperationException("Description is required.");

        return metadata with
        {
            Version = version,
            Title = title,
            Description = description
        };
    }
}