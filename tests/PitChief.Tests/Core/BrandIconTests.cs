namespace PitChief.Tests.Core;

/// <summary>The generated icon files in assets/brand (made by tools/brand/render-icons.ps1).</summary>
public sealed class BrandIconTests
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47];

    private static string BrandFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var brand = Path.Combine(dir.FullName, "assets", "brand");
            if (Directory.Exists(brand)) return brand;
        }

        throw new DirectoryNotFoundException("assets/brand not found above the test folder.");
    }

    [Fact]
    public void Icon_file_has_every_size_as_png()
    {
        var ico = File.ReadAllBytes(Path.Combine(BrandFolder(), "pitchief.ico"));

        Assert.Equal(0, BitConverter.ToUInt16(ico, 0));
        Assert.Equal(1, BitConverter.ToUInt16(ico, 2));
        var count = BitConverter.ToUInt16(ico, 4);
        var sizes = new List<int>();
        for (var i = 0; i < count; i++)
        {
            var entry = 6 + (i * 16);
            int width = ico[entry] == 0 ? 256 : ico[entry];
            int height = ico[entry + 1] == 0 ? 256 : ico[entry + 1];
            Assert.Equal(width, height);
            sizes.Add(width);
            var offset = BitConverter.ToInt32(ico, entry + 12);
            Assert.Equal(PngSignature, ico[offset..(offset + 4)]);
        }

        Assert.Equal([16, 20, 24, 32, 40, 48, 64, 128, 256], sizes.Order());
    }

    [Theory]
    [InlineData(256)]
    [InlineData(512)]
    [InlineData(1024)]
    public void Pngs_exist_in_the_big_sizes(int size)
    {
        var png = File.ReadAllBytes(Path.Combine(BrandFolder(), "png", $"pitchief-{size}.png"));

        Assert.Equal(PngSignature, png[..4]);
        // IHDR: width and height, big-endian, at bytes 16 and 20.
        Assert.Equal(size, (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19]);
        Assert.Equal(size, (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23]);
    }
}
