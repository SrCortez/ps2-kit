using PS2Kit.Core;

namespace PS2Kit.Core.Tests;

public class ProductInfoTests
{
    [Fact]
    public void Name_IsPs2Kit()
    {
        Assert.Equal("PS2 Kit", ProductInfo.Name);
    }
}
