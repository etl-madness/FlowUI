using System.Reflection;
using System.Text;
using FlowUI.Services;

namespace FlowUI.Tests;

public class ProductInfoServiceTests
{
    private sealed class FakeManifestAssembly : Assembly
    {
        private readonly string[] _resourceNames;
        private readonly Func<string, Stream?> _streamFactory;

        public FakeManifestAssembly(string[] resourceNames, Func<string, Stream?> streamFactory)
        {
            _resourceNames = resourceNames;
            _streamFactory = streamFactory;
        }

        public override string[] GetManifestResourceNames() => _resourceNames;

        public override Stream? GetManifestResourceStream(string name) => _streamFactory(name);
    }

    private static FakeManifestAssembly CreateJsonAssembly(string json, string resourceName = "FlowUI.product_version.json") =>
        new([resourceName], _ => new MemoryStream(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void DefaultConstructor_LoadsEmbeddedProductMetadata()
    {
        var service = new ProductInfoService();

        Assert.NotNull(service.Metadata);
        Assert.False(string.IsNullOrWhiteSpace(service.Version));
        Assert.False(string.IsNullOrWhiteSpace(service.Title));
        Assert.False(string.IsNullOrWhiteSpace(service.Description));
        Assert.Equal(service.Metadata.Version, service.Version);
        Assert.Equal(service.Metadata.Title, service.Title);
        Assert.Equal(service.Metadata.Description, service.Description);
    }

    [Fact]
    public void Constructor_TrimsFieldsAndSupportsCaseInsensitivePropertyNames()
    {
        var assembly = CreateJsonAssembly(
            """{"VERSION":"  2.5.0  ","tItLe":"  FlowUI Studio  ","DESCRIPTION":"  Visual ETL Studio  "}""",
            "Custom.Namespace.PRODUCT_VERSION.JSON");

        var service = new ProductInfoService(assembly);

        Assert.Equal("2.5.0", service.Version);
        Assert.Equal("FlowUI Studio", service.Title);
        Assert.Equal("Visual ETL Studio", service.Description);
    }

    [Fact]
    public void Constructor_ThrowsWhenResourceNameNotFound()
    {
        var assembly = new FakeManifestAssembly(["FlowUI.other.json"], _ => null);

        Assert.Throws<InvalidOperationException>(() => new ProductInfoService(assembly));
    }

    [Fact]
    public void Constructor_ThrowsWhenResourceStreamIsNull()
    {
        var assembly = new FakeManifestAssembly(["FlowUI.product_version.json"], _ => null);

        var ex = Assert.Throws<InvalidOperationException>(() => new ProductInfoService(assembly));
        Assert.Equal("product_version.json not found.", ex.Message);
    }

    [Fact]
    public void Constructor_ThrowsWhenJsonDeserializesToNull()
    {
        var assembly = CreateJsonAssembly("null");

        var ex = Assert.Throws<InvalidOperationException>(() => new ProductInfoService(assembly));
        Assert.Equal("Failed to deserialize product_version.json.", ex.Message);
    }

    [Theory]
    [InlineData("""{"title":"T","description":"D"}""", "Version is required.")]
    [InlineData("""{"version":"   ","title":"T","description":"D"}""", "Version is required.")]
    [InlineData("""{"version":"1.0.0","description":"D"}""", "Title is required.")]
    [InlineData("""{"version":"1.0.0","title":"  ","description":"D"}""", "Title is required.")]
    [InlineData("""{"version":"1.0.0","title":"T"}""", "Description is required.")]
    [InlineData("""{"version":"1.0.0","title":"T","description":"   "}""", "Description is required.")]
    public void Constructor_ThrowsWhenRequiredFieldIsMissingOrWhitespace(string json, string expectedMessage)
    {
        var assembly = CreateJsonAssembly(json);

        var ex = Assert.Throws<InvalidOperationException>(() => new ProductInfoService(assembly));
        Assert.Equal(expectedMessage, ex.Message);
    }
}
