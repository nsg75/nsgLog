using MatPlatform;
using NsgLog.Web.Platform;

namespace NsgLog.Tests;

public sealed class PlatformTests
{
    private static string Sprite()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "NsgLog.slnx"))) dir = Path.GetDirectoryName(dir);
        return Path.Combine(dir!, "src", "NsgLog.Web", "wwwroot", "matui", "matui-icons.svg");
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void The_definition_at_api_is_valid(string language)
    {
        var definition = MatPlatformBuilder.Build(NsgPlatform.Describe, language);
        Assert.Empty(MatPlatformValidator.Validate(definition, MatPlatformValidator.ReadSprite(Sprite())));
        Assert.Equal("nsglog", definition.App.Id);
    }
}
