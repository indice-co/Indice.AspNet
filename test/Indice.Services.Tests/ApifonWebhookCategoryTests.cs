using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Moq;

namespace Indice.Services.Tests;

public sealed class ApifonWebhookCategoryTests
{
    [Theory]
    [InlineData(3, "accepted", WebhookEventCategory.Sent)]
    [InlineData(4, "accepted_smsc", WebhookEventCategory.Sent)]
    [InlineData(7, "delivered", WebhookEventCategory.Delivered)]
    [InlineData(11, "open", WebhookEventCategory.Clicked)]
    [InlineData(11, "OPEN", WebhookEventCategory.Clicked)]
    [InlineData(99, "unknown", null)]
    public async Task StatusText_MapsToProviderIndependentCategory(int statusCode, string statusText, WebhookEventCategory? expectedCategory) {
        var result = await ParseAsync(statusCode, statusText);

        Assert.True(result.Success);
        var webhookEvent = Assert.Single(result.Events);
        Assert.Equal($"Status:{statusText}", webhookEvent.EventType);
        Assert.Equal(expectedCategory, webhookEvent.Category);
    }

    [Theory]
    [InlineData(3, "Status:3", WebhookEventCategory.Sent)]
    [InlineData(4, "Status:4", WebhookEventCategory.Sent)]
    [InlineData(7, "Status:7", WebhookEventCategory.Delivered)]
    [InlineData(11, "Status:11", WebhookEventCategory.Clicked)]
    [InlineData(99, "Status:99", null)]
    public async Task NumericStatus_IsUsedWhenTextIsMissing(int statusCode, string expectedEventType, WebhookEventCategory? expectedCategory) {
        var result = await ParseAsync(statusCode, null);

        Assert.True(result.Success);
        var webhookEvent = Assert.Single(result.Events);
        Assert.Equal(expectedEventType, webhookEvent.EventType);
        Assert.Equal(expectedCategory, webhookEvent.Category);
    }

    private static async Task<WebhookHttpResult> ParseAsync(int statusCode, string? statusText) {
        var textJson = statusText is null ? "null" : System.Text.Json.JsonSerializer.Serialize(statusText);
        var payload = $$"""
            {
              "request_id": "request-1",
              "reference_id": "reference-1",
              "type": "sms",
              "data": [
                {
                  "message_id": "message-1",
                  "to": "306900000000",
                  "timestamp": 1795423100000,
                  "status": { "code": {{statusCode}}, "text": {{textJson}} }
                }
              ]
            }
            """;
        var options = new Mock<IOptionsSnapshot<SmsServiceApifonSettings>>();
        options.Setup(x => x.Value).Returns(new SmsServiceApifonSettings());
        var handler = new ApifonWebhookHttpHandler(options.Object);
        using var body = new MemoryStream(Encoding.UTF8.GetBytes(payload));

        return await handler.ParseAsync(
            new Dictionary<string, StringValues>(),
            [],
            body,
            TestContext.Current.CancellationToken);
    }
}
