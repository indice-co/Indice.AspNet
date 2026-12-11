namespace Indice.Services.Tests;

public sealed class WebhookEventCategoryTests
{
    [Fact]
    public void NumericValues_AreExplicitAndStable() {
        Assert.Equal(typeof(byte), Enum.GetUnderlyingType(typeof(WebhookEventKind)));
        Assert.Equal((byte)1, (byte)WebhookEventKind.Sent);
        Assert.Equal((byte)2, (byte)WebhookEventKind.Delivered);
        Assert.Equal((byte)3, (byte)WebhookEventKind.Opened);
        Assert.Equal((byte)4, (byte)WebhookEventKind.Clicked);
    }
}
