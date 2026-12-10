using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Indice.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Indice.Services;

/// <summary>SMS service implementation using the Apifon SMS service gateway.</summary>
public class SmsServiceApifon : ISmsService
{
    /// <summary>Constructs the <see cref="SmsServiceApifon"/> using the <seealso cref="SmsServiceSettings"/>.</summary>
    /// <param name="settings">The settings required to configure the service.</param>
    /// <param name="httpClient">Injected <see cref="System.Net.Http.HttpClient"/> managed by the DI.</param>
    /// <param name="logger">Represents a type used to perform logging.</param>
    public SmsServiceApifon(
        HttpClient httpClient, 
        IOptionsSnapshot<SmsServiceApifonSettings> settings, 
        ILogger<SmsServiceApifon> logger
    ) {
        HttpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        Settings = settings?.Value ?? throw new ArgumentNullException(nameof(settings));
        Logger = logger ?? throw new ArgumentNullException(nameof(logger));
        if (string.IsNullOrWhiteSpace(Settings.Token)) {
            throw new ArgumentException($"SMS settings {nameof(SmsServiceApifonSettings.Token)} is empty.");
        }
        if (string.IsNullOrWhiteSpace(Settings.ApiKey)) {
            throw new ArgumentException($"SMS settings {nameof(SmsServiceApifonSettings.ApiKey)} is empty.");
        }
    }

    /// <summary>The Apifon base URL address.</summary>
    internal static readonly string APIFON_BASE_URL = "https://ars.apifon.com";
    /// <summary>The Apifon IM service gateway endpoint.</summary>
    internal static readonly string SERVICE_ENDPOINT = "/services/api/v1/sms/send";
    /// <summary>Cached JSON serializer options: CamelCase, ignore null values.</summary>
    private static readonly JsonSerializerOptions JsonSerializerOptions = new() {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
    /// <summary>The settings required to configure the service.</summary>
    protected SmsServiceApifonSettings Settings { get; }
    /// <summary>The <see cref="System.Net.Http.HttpClient"/>.</summary>
    protected HttpClient HttpClient { get; }
    /// <summary>Represents a type used to perform logging.</summary>
    protected ILogger<SmsServiceApifon> Logger { get; }

    /// <inheritdoc/>
    public async Task<SendReceipt> SendAsync(string destination, string subject, string? body, SmsSender? sender = null) {
        HttpResponseMessage httpResponse;
        ApifonResponse response;
        var recipients = (destination ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (recipients.Length == 0) {
            throw new ArgumentException("Recipients list cannot be empty.", nameof(destination));
        }
        recipients = recipients.Select(recipient => {
            if (!PhoneNumber.TryParse(recipient, out var phone)) {
                throw new ArgumentException("Invalid recipients. Recipients should be valid phone numbers", nameof(recipient));
            }
            return phone.ToString("D");
        }).ToArray();
        if (recipients.Any(phoneNumber => phoneNumber.Any(numberChar => !char.IsNumber(numberChar)))) {
            throw new ArgumentException("Invalid recipients. Recipients cannot contain letters.", nameof(destination));
        }
        // https://docs.apifon.com/apireference.html#sms-request
        var payload = ApifonRequest.CreateSms(sender?.Id ?? Settings.Sender ?? Settings.SenderName!, recipients, body!, Settings.EnableUrlShortener);
        if (!string.IsNullOrWhiteSpace(Settings.CallbackUrl)) {
            payload.WithCallbackUrl(Settings.CallbackUrl, Settings.WebhookSecret);
        }
        
        var signature = payload.Sign(Settings.ApiKey!, HttpMethod.Post.ToString(), SERVICE_ENDPOINT);
        using var request = new HttpRequestMessage {
            Content = new StringContent(payload.ToJson(), Encoding.UTF8, "application/json"),
            Method = HttpMethod.Post,
            RequestUri = new Uri($"{APIFON_BASE_URL}{SERVICE_ENDPOINT}")
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Add("X-ApifonWS-Date", payload.RequestDate.ToString("r"));
        request.Headers.Authorization = new AuthenticationHeaderValue("ApifonWS", $"{Settings.Token}:{signature}");
        try {
            Logger.LogDebug("The full request sent to Apifon: {RequestMessage}", JsonSerializer.Serialize(request, GetJsonSerializerOptions()));
            Logger.LogDebug("The following payload was sent to Apifon: {RequestPayload}", payload.ToJson());
            httpResponse = await HttpClient.SendAsync(request);
        } catch (Exception ex) {
            Logger.LogError(ex, "SMS Delivery took too long");
            throw new SmsServiceException("SMS Delivery took too long", ex);
        }
        var responseString = await httpResponse.Content.ReadAsStringAsync();
        if (!httpResponse.IsSuccessStatusCode) {
            Logger.LogWarning("SMS Delivery failed. {StatusCode} : {ResponseString}", httpResponse.StatusCode, responseString);
            throw new SmsServiceException($"SMS Delivery failed. {httpResponse.StatusCode} : {responseString}");
        }
        response = JsonSerializer.Deserialize<ApifonResponse>(responseString, GetJsonSerializerOptions())!;
        if (response.HasError) {
            Logger.LogWarning("SMS Delivery failed. {ResponseStatus}. ResponseId: {ResponseId}", response.Status?.Description, response.Id);
            throw new SmsServiceException($"SMS Delivery failed. {response.Status?.Description} responseId {response.Id}");
        } else {
            Logger.LogInformation("SMS message successfully sent: {Result}", response.Results!.FirstOrDefault().Key);
        }
        var messageId = response.Id;
        var messageIds = response.Results?.Values.SelectMany(x => x?.Select(y => y.Id)!)?.ToList();
        if (messageIds?.Count > 0) {
            messageId = string.Join(',', messageIds);
        }
        return new SendReceipt(messageId, DateTimeOffset.UtcNow);
    }

    /// <summary>Checks the implementation if supports the given <paramref name="deliveryChannel"/>.</summary>
    /// <param name="deliveryChannel">A string representing the delivery channel. i.e 'SMS'</param>
    /// <returns></returns>
    public bool Supports(string deliveryChannel) => "SMS".Equals(deliveryChannel, StringComparison.OrdinalIgnoreCase);

    /// <summary>Get default JSON serializer options: CamelCase, ignore null values.</summary>
    protected static JsonSerializerOptions GetJsonSerializerOptions() => JsonSerializerOptions;
}

/// <summary>Options for configuring <see cref="SmsServiceApifon"/>.</summary>
public class SmsServiceApifonOptions
{
    /// <summary>Optional options for <see cref="HttpMessageHandler"/></summary>
    public Func<IServiceProvider, HttpMessageHandler>? ConfigurePrimaryHttpMessageHandler { get; set; }
}

/// <summary>Extra settings class for configuring Apifon SMS service client. </summary>
public class SmsServiceApifonSettings : SmsServiceSettings
{
    /// <summary>Apifon Api token key.</summary>
    public string Token { get; set; } = null!;
    /// <summary>If enabled all urls in the message will be replaced with shortened urls</summary>
    public bool EnableUrlShortener { get; set; } = false;
    /// <summary>The optional secret to be used for producing the signature of the request.</summary>
    public string WebhookSecret { get; set; } = string.Empty;
}

/// <inheritdoc/>
public sealed class ApifonWebhookHttpHandler : IWebhookHttpHandler
{
    private readonly SmsServiceApifonSettings _settings;
    private static readonly HashSet<int> SucceededStatusCodes = [3, 4, 7, 11];
    private static readonly IReadOnlyDictionary<string, WebhookEventCategory> EventCategories = new Dictionary<string, WebhookEventCategory>(StringComparer.OrdinalIgnoreCase) {
        ["Status:accepted"] = WebhookEventCategory.Sent,
        ["Status:accepted_smsc"] = WebhookEventCategory.Sent,
        ["Status:delivered"] = WebhookEventCategory.Delivered,
        ["Status:open"] = WebhookEventCategory.Clicked,
        ["Status:3"] = WebhookEventCategory.Sent,
        ["Status:4"] = WebhookEventCategory.Sent,
        ["Status:7"] = WebhookEventCategory.Delivered,
        ["Status:11"] = WebhookEventCategory.Clicked
    };


    /// <inheritdoc/>
    public ApifonWebhookHttpHandler(IOptionsSnapshot<SmsServiceApifonSettings> settings) {
        _settings = settings.Value;
    }

    /// <inheritdoc/>
    public async Task<WebhookHttpResult> ParseAsync(IDictionary<string, StringValues> requestHeaders, IEnumerable<KeyValuePair<string, StringValues>> requestParameters, Stream requestBody, CancellationToken cancellationToken) {
        if (IsSignatureInvalid(requestParameters)) {
            return WebhookHttpResult.BadRequest();
        }

        using var reader = new StreamReader(requestBody);
        var bodyString = await reader.ReadToEndAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(bodyString)) {
            return WebhookHttpResult.BadRequest();
        }

        ApifonWebhookResponse? payload;
        try {
            payload = JsonSerializer.Deserialize<ApifonWebhookResponse>(bodyString);
        } catch (JsonException) {
            return WebhookHttpResult.BadRequest("Invalid Apifon webhook JSON.");
        }
        if (payload?.Data is not { Count: > 0 } || payload.Data.Any(item => item is null)) {
            return WebhookHttpResult.BadRequest("Apifon webhook data must contain at least one non-null item.");
        }
        var incomingEvents = payload!.Data.Select(item => new WebhookEvent {
            Provider = "Apifon",
            EventType = GetEventType(item),
            Category = GetCategory(GetEventType(item)),
            MessageId = item.MessageId,
            EventId = payload.RequestId,
            Recipient = item.To,
            Timestamp = DateTimeOffset.FromUnixTimeMilliseconds(item.Timestamp),
            Succeeded = EventSucceeded(item),
            Channel = WebhookChannel.Sms
        }).ToList();

        return WebhookHttpResult.Ok(incomingEvents, statusCode: 204);
    }

    private bool IsSignatureInvalid(IEnumerable<KeyValuePair<string, StringValues>> requestParameters) {
        if (string.IsNullOrWhiteSpace(_settings.WebhookSecret)) {
            return false;
        }

        var parameters = requestParameters.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
        var hmacToken = parameters.GetValueOrDefault("hmac");
        var reference = parameters.GetValueOrDefault("ref");
        var timestamp = parameters.GetValueOrDefault("ts");

        if (string.IsNullOrWhiteSpace(hmacToken) ||
            string.IsNullOrWhiteSpace(reference) ||
            string.IsNullOrWhiteSpace(timestamp)) {
            return true;
        }

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_settings.WebhookSecret));
        var expectedHmac = hmac.ComputeHash(Encoding.UTF8.GetBytes($"{reference}:{timestamp}"));

        try {
            return !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(hmacToken!), expectedHmac);
        } catch {
            return true;
        }
    }
    private static string GetEventType(ApifonWebhookItem item) {
        return !string.IsNullOrWhiteSpace(item.Status?.Text)
            ? $"Status:{item.Status.Text}"
            : $"Status:{item.Status?.Code}";
    }

    private static WebhookEventCategory? GetCategory(string eventType) =>
        EventCategories.TryGetValue(eventType, out var category) ? category : null;

    private static bool EventSucceeded(ApifonWebhookItem item) {
        return item.Status is not null && SucceededStatusCodes.Contains(item.Status.Code);
    }
}

internal class ApifonResponse
{
    [JsonPropertyName("request_id")]
    public string Id { get; set; } = null!;
    [JsonPropertyName("results")]
    public Dictionary<string, ResultDetails[]> Results { get; set; } = [];
    [JsonPropertyName("result_info")]
    public ResultInfo? Status { get; set; }

    public bool HasError => Status is null || !(Status.StatusCode >= 200 && Status.StatusCode < 300);

    internal class ResultDetails
    {
        [JsonPropertyName("message_id")]
        public string Id { get; set; } = null!;
        [JsonPropertyName("custom_id")]
        public string? CustomId { get; set; }
        [JsonPropertyName("length")]
        public int Length { get; set; }
        [JsonPropertyName("short_url")]
        public string? ShortUrl { get; set; }
        [JsonPropertyName("short_code")]
        public string? ShortCode { get; set; }
    }

    internal class ResultInfo
    {
        [JsonPropertyName("status_code")]
        public int StatusCode { get; set; }
        [JsonPropertyName("description")]
        public string? Description { get; set; }
    }
}

internal class ApifonRequest
{
    public static ApifonRequest CreateSms(string from, string[] to, string message, bool enableUrlShortener) {
        var request = new ApifonRequest();
        Dictionary<string, ApifonListParameter>? parameters = null;
        if (enableUrlShortener) {
            parameters = ExtractParametersAndReplaceUrlsFromMessage(ref message);
        }
        
        foreach (var subNumber in to) {
            request.Subscribers.Add(new Subscriber { 
                To = subNumber,
                Params = parameters
            });
        }
        request.Message.From = from;
        request.Message.Text = message;
        return request;
    }

    internal static Dictionary<string, ApifonListParameter> ExtractParametersAndReplaceUrlsFromMessage(ref string message) {
        int instance = 0;
        var extractedLinks = new List<string>();
        var regex = new Regex(@"https?://[^\s""<>]*[^\s""<>.,!?)]", RegexOptions.Compiled);
        message = regex.Replace(message, match => {
            extractedLinks.Add(match.Value);
            return $"{{apifon_lp_{instance++}}}";
        });
        var parameters = new Dictionary<string, ApifonListParameter>();
        instance = 0;
        foreach (var link in extractedLinks) {
            var name = $"apifon_lp_{instance}";
            parameters.Add(name, new ApifonListParameter() {
                Url = WebUtility.HtmlDecode(link),
                Data = new Data() { Name = name },
                Redirect = true
            });
            instance++;
        }

        return parameters;
    }

    [JsonPropertyName("message")]
    public ApifonMessage Message { get; set; } = new();
    [JsonPropertyName("reference_id")]
    public string? ReferenceId { get; set; }
    [JsonPropertyName("subscribers")]
    public List<Subscriber> Subscribers { get; set; } = [];
    /// <summary>SMS validity period. Min 30 - Max 4320 (default).</summary>
    [JsonPropertyName("tte")]
    public int? ValidityPeriod { get; set; }
    /// <summary>If set, the callback (delivery / status report) will be delivered to this URL, otherwise no callback will take place.</summary>
    [JsonPropertyName("callback_url")]
    public string? CallbackUrl { get; set; }
    /// <summary>The date that the message will be sent on UTC/GMT TIMEZONE. If omitted it will be sent immediately.</summary>
    [JsonPropertyName("date")]
    public DateTime? DateToSend { get; set; }
    [JsonIgnore]
    public DateTime RequestDate { get; set; } = DateTime.UtcNow;

    internal class ApifonMessage
    {
        /// <summary>
        /// Contains the body of the SMS message to be delivered to the destination device. One can optionally specify keys within the message body that will be replaced later with values given by 
        /// the parameters field in the SUBSCRIBERS* object. See 'parameters' in the SUBSCRIBERS* section for more information on supplying the value for these keys. Each placeholder must be specified as 
        /// { KEY}, where KEY is a key name in the parameters list. For this feature to be used, GSM7 or UCS2 encoding must be used. In the event your text is longer than 160 characters in 7bit, 140 in 
        /// 8bit or 70 in 16bit, Apifon will split the message into parts.
        /// </summary>
        [JsonPropertyName("text")]
        public string? Text { get; set; }
        /// <summary>
        /// Contains the information on how the text is encoded.
        /// The maximum number of characters you can fit into a single message depends on the encoding you are using:
        /// 
        /// [0]: GSM7 bit Default Alphabet(160).
        /// Basic Latin subset of ASCII, as well as some characters of the ISO Latin 1 – 160
        /// 
        /// [1]: GSM 8-bit data encoding(140.
        /// 8-bit data encoding mode treats the information as raw data.According to the standard, the alphabet for this encoding is user-specific.
        /// 
        /// [2]: UCS-2 (UTF-16 [16 bit]) Encoding(70).
        /// This encoding allows use of a greater range of characters and languages.UCS-2 can represent the most commonly used Latin and eastern
        /// characters at the cost of a greater space expense.
        /// </summary>
        [JsonPropertyName("dc")]
        public string? Encoding { get; set; }
        /// <summary>Numeric (maximum number of digits: 16) or alphanumeric characters (maximum number of characters: 11).</summary>
        [JsonPropertyName("sender_id")]
        public string? From { get; set; }
    }

    internal class Subscriber
    {
        /// <summary>Mobile number to deliver the message to. Number is in international format and is only digits between 7-15 digits long. First digit cannot be a 0.</summary>
        [JsonPropertyName("number")]
        public string? To { get; set; }
        /// <summary>If your message content contains placeholders for personalized messages per destination, this field is required to populate the value for each recipient.</summary>
        public Dictionary<string, ApifonListParameter>? Params { get; set; }
    }

    internal class ApifonListParameter
    {
        [JsonPropertyName("url")]
        public required string Url { get; set; }

        [JsonPropertyName("data")]
        public required Data Data { get; set; }

        [JsonPropertyName("redirect")]
        public bool Redirect { get; set; }
    }
    internal class Data
    {
        [JsonPropertyName("name")]
        public required string Name { get; set; }
    }
}

internal sealed class ApifonWebhookResponse
{
    [JsonPropertyName("url")]
    public string Url { get; set; } = null!;

    [JsonPropertyName("request_id")]
    public string RequestId { get; set; } = null!;

    [JsonPropertyName("reference_id")]
    public string ReferenceId { get; set; } = null!;

    [JsonPropertyName("data")]
    public List<ApifonWebhookItem> Data { get; set; } = [];

    [JsonPropertyName("account_id")]
    public int AccountId { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = null!;
}

internal sealed class ApifonWebhookItem
{
    [JsonPropertyName("from")]
    public string From { get; set; } = null!;

    [JsonPropertyName("to")]
    public string To { get; set; } = null!;

    [JsonPropertyName("message_id")]
    public string MessageId { get; set; } = null!;

    [JsonPropertyName("custom_id")]
    public string CustomId { get; set; } = null!;

    [JsonPropertyName("status")]
    public ApifonWebhookStatus Status { get; set; } = null!;

    [JsonPropertyName("error_code")]
    public string? ErrorCode { get; set; }

    [JsonPropertyName("timestamp")]
    public long Timestamp { get; set; }

    [JsonPropertyName("price")]
    public string? Price { get; set; }

    [JsonPropertyName("vat")]
    public string? Vat { get; set; }

    [JsonPropertyName("mccmnc")]
    public string? Mccmnc { get; set; }
}

internal sealed class ApifonWebhookStatus
{
    [JsonPropertyName("code")]
    public int Code { get; set; }

    [JsonPropertyName("text")]
    public string? Text { get; set; }
}

internal static class ApifonSmsServiceExtensions {
    /// <summary>Serialize our concrete class into a JSON String.</summary>
    public static string ToJson<TRequest>(this TRequest request, JsonSerializerOptions? options = null) 
        where TRequest : ApifonRequest 
            => JsonSerializer.Serialize(request, options ?? new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    });

    /// <summary>Signs an Apifon request.</summary>
    public static string Sign<TRequest>(this TRequest request, string secretKey, string method, string uri) where TRequest : ApifonRequest {
        var toSign = method + "\n"
            + uri + "\n"
            + request.ToJson() + "\n"
            + request.RequestDate.ToString("r");
        var encoding = new UTF8Encoding();
        using var hmacSha256 = new HMACSHA256(encoding.GetBytes(secretKey));
        return Convert.ToBase64String(hmacSha256.ComputeHash(encoding.GetBytes(toSign)));
    }

    /// <summary>Generates a callback URL with a reference identifier for an Apifon request.</summary>
    public static TRequest WithCallbackUrl<TRequest>(this TRequest request, string baseUrl, string secretKey) where TRequest : ApifonRequest {
        var callbackUri = new UriBuilder(baseUrl);
        if (string.IsNullOrWhiteSpace(secretKey)) {
            request.CallbackUrl = callbackUri.Uri.AbsoluteUri;
            return request;
        }
        var timestamp = DateTimeOffset.UtcNow;
        var referenceId = Guid.NewGuid().ToString("N");
        var payload = $"{referenceId}:{timestamp:O}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secretKey));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
        var hex = Convert.ToHexString(hash);
        request.ReferenceId = referenceId;
        var existingQuery = callbackUri.Query.TrimStart('?');
        var callbackQuery = $"hmac={hex}&ref={referenceId}&ts={Uri.EscapeDataString(timestamp.ToString("O"))}";
        callbackUri.Query = string.IsNullOrWhiteSpace(existingQuery)
            ? callbackQuery
            : $"{existingQuery}&{callbackQuery}";
        request.CallbackUrl = callbackUri.Uri.AbsoluteUri;
        return request;
    }
}