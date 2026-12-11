using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Moq;

namespace Indice.Services.Tests;

public sealed class KapaTELWebhookCategoryTests
{
    [Theory]
    [InlineData("8", "DeliveredToSMSC", WebhookEventKind.Sent)]
    [InlineData("1", "DeliveredToPhone", WebhookEventKind.Delivered)]
    [InlineData("2", "NonDeliveredToPhone", WebhookEventKind.Unknown)]
    [InlineData("16", "NonDeliveredToSMSC", WebhookEventKind.Unknown)]
    [InlineData("99", "Status:99", WebhookEventKind.Unknown)]
    public async Task NotificationStatus_MapsToConfirmedCategory(string status, string expectedEventType, WebhookEventKind expectedCategory) {
        var settings = new Mock<IOptionsSnapshot<SmsServiceKapaTELSettings>>();
        settings.Setup(x => x.Value).Returns(new SmsServiceKapaTELSettings());
        var handler = new KapaTELWebhookHttpHandler(settings.Object);
        var parameters = new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase) {
            ["id"] = "message-1",
            ["msisdn"] = "306900000000",
            ["notification_status"] = status
        };

        var result = await handler.ParseAsync(new Dictionary<string, StringValues>(), parameters, Stream.Null, TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        var webhookEvent = Assert.Single(result.Events);
        Assert.Equal(expectedEventType, webhookEvent.EventType);
        Assert.Equal(expectedCategory, webhookEvent.Category);
    }
}
