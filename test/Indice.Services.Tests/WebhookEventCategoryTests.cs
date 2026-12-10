namespace Indice.Services.Tests;

public sealed class WebhookEventCategoryTests
{
    [Fact]
    public void NumericValues_AreExplicitAndStable() {
        Assert.Equal(typeof(byte), Enum.GetUnderlyingType(typeof(WebhookEventCategory)));
        Assert.Equal((byte)1, (byte)WebhookEventCategory.Sent);
        Assert.Equal((byte)2, (byte)WebhookEventCategory.Delivered);
        Assert.Equal((byte)3, (byte)WebhookEventCategory.Opened);
        Assert.Equal((byte)4, (byte)WebhookEventCategory.Clicked);
    }
}
