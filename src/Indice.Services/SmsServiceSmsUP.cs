using System.Net.Http.Headers;
using System.Net.Mime;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Indice.Globalization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Indice.Services;

/// <summary>SMS service implementation using the SMSUP SMS service gateway.</summary>
public class SmsServiceSmsUp : ISmsService
{
    /// <summary>The SMSUP base URL address.</summary>
    internal static readonly string SMSUP_BASE_URL = "https://api.gateway360.com/api/3.0/sms/send";
    /// <summary>The <see cref="System.Net.Http.HttpClient"/>.</summary>
    protected HttpClient HttpClient { get; }
    /// <summary>The hosting environment.</summary>
    public IHostEnvironment Environment { get; }

    /// <summary>Represents a type used to perform logging.</summary>
    protected ILogger<SmsServiceSmsUp> Logger { get; }
    /// <summary>The settings required to configure the service.</summary>
    protected SmsServiceSmsUpSettings Settings { get; }

    /// <inheritdoc/>
    public SmsServiceSmsUp(
        HttpClient httpClient,
        IHostEnvironment hostEnvironment,
        IOptionsSnapshot<SmsServiceSmsUpSettings> settings,
        ILogger<SmsServiceSmsUp> logger) {
        Settings = settings?.Value ?? throw new ArgumentNullException(nameof(settings));
        HttpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        Environment = hostEnvironment ?? throw new ArgumentNullException(nameof(hostEnvironment));
        Logger = logger ?? throw new ArgumentNullException(nameof(logger));

        ArgumentException.ThrowIfNullOrWhiteSpace(Settings.ApiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(Settings.Sender);

        HttpClient.DefaultRequestHeaders.Accept.Clear();
        HttpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    /// <inheritdoc/>
    public async Task<SendReceipt> SendAsync(string destination, string subject, string? body, SmsSender? sender = null) {
        if (string.IsNullOrWhiteSpace(destination))
            throw new ArgumentNullException(nameof(destination), "Recipient is empty.");

        if (!PhoneNumber.TryParse(destination, out var phone))
            throw new ArgumentException("Invalid recipient phone number.", nameof(destination));

        var recipients = destination.Trim().Split([","], StringSplitOptions.RemoveEmptyEntries).Select(part => part.Trim()).ToArray();
        if (recipients.Length == 0) {
            throw new ArgumentNullException(destination, "Recipients list is empty");
        }
        recipients = recipients.Select(recipient => {
            if (!PhoneNumber.TryParse(recipient, out var phone)) {
                throw new ArgumentException("Invalid recipients. Recipients should be valid phone numbers", destination);
            }
            return phone.ToString("D");
        })
        .ToArray();

        var messages = recipients.Select(recipient =>
                                            new SmsUpMessage {
                                                From = sender?.Id ?? Settings.Sender!, // fallback sender
                                                To = recipient,
                                                Text = body ?? subject ?? string.Empty,
                                                Custom = $"app:{Environment.ApplicationName}-env:{Environment.EnvironmentName}",
                                            }).ToList();
        var request = new SmsUpRequest {
            ApiKey = Settings.ApiKey!,
            ReportUrl = BuildSignedReportUrl(Settings.ReportUrl, Settings.WebhookSecret),
            Concat = Settings.Concat,
            Fake = Settings.Fake,
            Messages = messages
        };

        var requestJson = JsonSerializer.Serialize(request, GetJsonSerializerOptions());
        using var content = new StringContent(requestJson, Encoding.UTF8, MediaTypeNames.Application.Json);

        HttpResponseMessage httpResponse;
        try {
            Logger.LogInformation("Sending SMS via smsUp to {To}", phone.ToString("D"));
            httpResponse = await HttpClient.PostAsync(SMSUP_BASE_URL, content);
        } catch (HttpRequestException ex) {
            Logger.LogError(ex, "Network error occurred while sending SMS");
            throw new SmsServiceException("Network error occurred while sending SMS", ex);
        } catch (TaskCanceledException ex) {
            Logger.LogError(ex, "Request timed out while sending SMS");
            throw new SmsServiceException("Request timed out while sending SMS", ex);
        }

        var responseContent = await httpResponse.Content.ReadAsStringAsync();
        if (!httpResponse.IsSuccessStatusCode) {
            Logger.LogWarning("SMS send failed: {StatusCode} - {Response}", httpResponse.StatusCode, responseContent);
            throw new SmsServiceException($"SmsUp SMS failed: {httpResponse.StatusCode} - {responseContent}");
        }

        var response = JsonSerializer.Deserialize<SmsApiResponse>(responseContent, GetJsonSerializerOptions())!;
        var result = response.Result;
        if (result == null) {
            Logger.LogWarning("SmsUp response result is null.");
            throw new SmsServiceException("SmsUp response result is null.");
        }
        var error = result.FirstOrDefault();


        if (error == null || error.Status != "ok") {
            var errorId = error?.GetEffectiveErrorId(response);
            var errorMsg = error?.GetEffectiveErrorMsg(response);
            Logger.LogWarning("SmsUp error: {ErrorId} - {ErrorMsg}", errorId, errorMsg);
            var userFriendlyMessage = error?.GetUserFriendlyError() ?? "Unknown error occurred.";

            throw new SmsServiceException($"SmsUp error [{errorId}]: {userFriendlyMessage}");
        } else {
            var messageIds = string.Join(",", result.Select(r => r.SmsId));
            return new SendReceipt(messageIds, DateTimeOffset.UtcNow);
        }
    }

    private static string? BuildSignedReportUrl(string? reportUrl, string? secretKey) {
        if (string.IsNullOrWhiteSpace(reportUrl) || string.IsNullOrWhiteSpace(secretKey)) {
            return reportUrl;
        }

        var reference = Guid.NewGuid().ToString("N");
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secretKey));
        var signature = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{reference}:{timestamp}"))).ToLowerInvariant();

        var separator = reportUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        return $"{reportUrl}{separator}ref={Uri.EscapeDataString(reference)}&ts={Uri.EscapeDataString(timestamp)}&signature={Uri.EscapeDataString(signature)}";
    }



    /// <summary>Checks the implementation if supports the given <paramref name="deliveryChannel"/>.</summary>
    /// <param name="deliveryChannel">A string representing the delivery channel. i.e 'SMS'</param>
    /// <returns></returns>
    public bool Supports(string deliveryChannel) => "SMS".Equals(deliveryChannel, StringComparison.OrdinalIgnoreCase);

    /// <summary>Get default JSON serializer options.</summary>
    protected static JsonSerializerOptions GetJsonSerializerOptions() => new JsonSerializerOptions {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
}

/// <summary>Extra settings class for configuring SMSUP SMS service client. </summary>
public class SmsServiceSmsUpSettings
{
    /// <summary>Key in the configuration.</summary>
    public static readonly string Name = "Sms";

    /// <summary>The API key.</summary>
    public string? ApiKey { get; set; }

    /// <summary>The Report URL for delivery reports.</summary>
    public string? ReportUrl { get; set; }

    /// <summary>Optional webhook signature secret used to sign report url callbacks and validate incoming webhooks.</summary>
    public string? WebhookSecret { get; set; }

    /// <summary>Whether to enable message concatenation (1 = true, 0 = false).</summary>
    public int Concat { get; set; } = 1;

    /// <summary>Sender.</summary>
    public string? Sender { get; set; }

    /// <summary>With value 0 the message is sent. For testing purposes Fake must be 1.</summary>
    public int Fake { get; set; } = 0;

    /// <summary>Gets the Authorization header or credentials format (if applicable).</summary>
    public string GetAuthorizationHeader() {
        if (string.IsNullOrWhiteSpace(ApiKey)) {
            throw new ArgumentException("API key must be provided.");
        }

        // In SmsUp, API key is typically passed in the body, but you can format it like a bearer if needed
        return $"ApiKey {ApiKey}";
    }
}

/// <inheritdoc/>
public sealed class SmsUpWebhookHttpHandler : IWebhookHttpHandler
{
    private readonly SmsServiceSmsUpSettings _settings;
    private static readonly HashSet<string> SucceededStatuses = new(StringComparer.OrdinalIgnoreCase) {
        "Status:DELIVRD",
        "Status:ACCEPTD"
    };
    private static readonly IReadOnlyDictionary<string, WebhookEventCategory> EventCategories = new Dictionary<string, WebhookEventCategory>(StringComparer.OrdinalIgnoreCase) {
        ["Status:ACCEPTD"] = WebhookEventCategory.Sent,
        ["Status:DELIVRD"] = WebhookEventCategory.Delivered
    };


    /// <inheritdoc/>
    public SmsUpWebhookHttpHandler(IOptionsSnapshot<SmsServiceSmsUpSettings> settings) {
        _settings = settings?.Value ?? throw new ArgumentNullException(nameof(settings));
    }

    /// <inheritdoc/>
    public async Task<WebhookHttpResult> ParseAsync(
        IDictionary<string, StringValues> requestHeaders,
        IEnumerable<KeyValuePair<string, StringValues>> requestParameters,
        Stream requestBody,
        CancellationToken cancellationToken) {
        if (IsSignatureInvalid(requestParameters)) {
            return WebhookHttpResult.ForbiddenRequest("Invalid SmsUp webhook signature.");
        }

        var parameters = await BuildParametersAsync(requestHeaders, requestParameters, requestBody, cancellationToken);

        var messageId = FirstNonEmpty(parameters, "sms_id");
        var recipient = FirstNonEmpty(parameters, "to", "recipient", "msisdn", "destination");
        if (string.IsNullOrWhiteSpace(messageId) || string.IsNullOrWhiteSpace(recipient)) {
            return WebhookHttpResult.BadRequest("SmsUp webhook requires a message identifier and a recipient.");
        }

        var sender = FirstNonEmpty(parameters, "from", "sender", "originator");
        var status = FirstNonEmpty(parameters, "status");
        var errorId = FirstNonEmpty(parameters, "error_id", "error");
        var timestamp = ParseTimestamp(parameters);

        var eventType = !string.IsNullOrWhiteSpace(status)
            ? $"Status:{status}"
            : !string.IsNullOrWhiteSpace(errorId)
                ? $"Error:{errorId}"
                : "SmsWebhook";

        var payload = new JsonObject();
        foreach (var parameter in parameters) {
            payload[parameter.Key] = parameter.Value;
        }

        var eventId = !string.IsNullOrWhiteSpace(status)
            ? $"{messageId}:{status}:{timestamp:O}"
            : $"{messageId}:{timestamp:O}";

        var incomingEvents = new List<WebhookEvent> {
            new() {
                Provider = "SmsUp",
                EventType = eventType,
                Category = GetCategory(eventType),
                EventId = eventId,
                MessageId = messageId,
                Recipient = recipient,
                Subject = sender,
                Timestamp = timestamp,
                Payload = payload,
                Succeeded = EventSucceeded(eventType),
                Channel = WebhookChannel.Sms
            }
        };

        return WebhookHttpResult.Ok(incomingEvents, 204);
    }


    private static WebhookEventCategory? GetCategory(string eventType) =>
        EventCategories.TryGetValue(eventType, out var category) ? category : null;

    private static bool EventSucceeded(string eventType) {
        return SucceededStatuses.Contains(eventType);
    }
    private bool IsSignatureInvalid(IEnumerable<KeyValuePair<string, StringValues>> requestParameters) {
        if (string.IsNullOrWhiteSpace(_settings.WebhookSecret)) {
            return false;
        }

        var parameters = requestParameters.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
        var hmacToken = parameters.GetValueOrDefault("hmac");
        if (string.IsNullOrWhiteSpace(hmacToken)) {
            hmacToken = parameters.GetValueOrDefault("signature");
        }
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
        } catch (FormatException) {
            return true;
        }
    }

    private static async Task<Dictionary<string, string>> BuildParametersAsync(
        IDictionary<string, StringValues> requestHeaders,
        IEnumerable<KeyValuePair<string, StringValues>> requestParameters,
        Stream requestBody,
        CancellationToken cancellationToken) {
        var parameters = requestParameters.ToDictionary(p => p.Key, p => p.Value.ToString(), StringComparer.OrdinalIgnoreCase);

        if (requestBody is null || requestBody == Stream.Null) {
            return parameters;
        }
        if (requestBody.CanSeek && requestBody.Length == 0) {
            return parameters;
        }

        if (requestBody.CanSeek) {
            requestBody.Position = 0;
        }

        using var reader = new StreamReader(requestBody, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var body = await reader.ReadToEndAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(body)) {
            return parameters;
        }

        var contentType = requestHeaders.TryGetValue("Content-Type", out var contentTypeValues)
            ? contentTypeValues.ToString()
            : string.Empty;

        if (IsFormUrlEncoded(contentType)) {
            foreach (var pair in ParseFormUrlEncoded(body)) {
                parameters[pair.Key] = pair.Value;
            }
            return parameters;
        }

        try {
            var json = JsonNode.Parse(body) as JsonObject;
            if (json is null) {
                return parameters;
            }

            foreach (var item in json.Where(item => item.Value is not null)) {
                parameters[item.Key] = item.Value!.ToString();
            }
        } catch (JsonException) {
            // Ignore malformed/non-JSON body and fallback to query parameters only.
        }

        return parameters;
    }

    private static bool IsFormUrlEncoded(string? contentType) {
        return !string.IsNullOrWhiteSpace(contentType) &&
               contentType.IndexOf(MediaTypeNames.Application.FormUrlEncoded, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static IEnumerable<KeyValuePair<string, string>> ParseFormUrlEncoded(string body) {
        foreach (var segment in body.Split('&', StringSplitOptions.RemoveEmptyEntries)) {
            var separatorIndex = segment.IndexOf('=');
            var encodedKey = separatorIndex >= 0 ? segment[..separatorIndex] : segment;
            var encodedValue = separatorIndex >= 0 ? segment[(separatorIndex + 1)..] : string.Empty;
            var key = Uri.UnescapeDataString(encodedKey.Replace('+', ' '));
            var value = Uri.UnescapeDataString(encodedValue.Replace('+', ' '));
            if (!string.IsNullOrWhiteSpace(key)) {
                yield return new KeyValuePair<string, string>(key, value);
            }
        }
    }

    private static DateTimeOffset ParseTimestamp(IDictionary<string, string> parameters) {
        var unixTimestamp = FirstNonEmpty(parameters, "timestamp");
        if (!string.IsNullOrWhiteSpace(unixTimestamp) &&
            long.TryParse(unixTimestamp, NumberStyles.Integer, CultureInfo.InvariantCulture, out var epoch)) {
            if (epoch >= DateTimeOffset.MinValue.ToUnixTimeSeconds() && epoch <= DateTimeOffset.MaxValue.ToUnixTimeSeconds()) {
                return DateTimeOffset.FromUnixTimeSeconds(epoch);
            }
            if (epoch >= DateTimeOffset.MinValue.ToUnixTimeMilliseconds() && epoch <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()) {
                return DateTimeOffset.FromUnixTimeMilliseconds(epoch);
            }
        }

        var date = FirstNonEmpty(parameters, "datetime", "date", "done_at", "sent_at", "created_at");
        if (!string.IsNullOrWhiteSpace(date) &&
            DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedDate)) {
            return parsedDate;
        }

        return DateTimeOffset.UtcNow;
    }

    private static string FirstNonEmpty(IDictionary<string, string> parameters, params string[] keys) {
        foreach (var key in keys) {
            if (parameters.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)) {
                return value;
            }
        }
        return string.Empty;
    }

}


internal class SmsUpRequest
{
    [JsonPropertyName("api_key")]
    public string ApiKey { get; set; } = default!;

    [JsonPropertyName("report_url")]
    public string? ReportUrl { get; set; }

    [JsonPropertyName("concat")]
    public int Concat { get; set; }

    [JsonPropertyName("fake")]
    public int Fake { get; set; }

    [JsonPropertyName("messages")]
    public List<SmsUpMessage> Messages { get; set; } = new();
}

internal class SmsUpMessage
{
    [JsonPropertyName("from")]
    public string From { get; set; } = default!;

    [JsonPropertyName("to")]
    public string To { get; set; } = default!;

    [JsonPropertyName("text")]
    public string Text { get; set; } = default!;

    [JsonPropertyName("custom")]
    public string? Custom { get; set; }

    [JsonPropertyName("send_at")]
    public string? SendAt { get; set; }
}


internal class SmsApiResponse
{
    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("result")]
    public List<SmsApiResultItem>? Result { get; set; }

    [JsonPropertyName("error_id")]
    public string? ErrorId { get; set; }

    [JsonPropertyName("error_msg")]
    public string? ErrorMsg { get; set; }
}

internal class SmsApiResultItem
{
    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("sms_id")]
    public string? SmsId { get; set; }

    [JsonPropertyName("custom")]
    public string? Custom { get; set; }

    [JsonPropertyName("error_id")]
    public string? ErrorId { get; set; }

    [JsonPropertyName("error_msg")]
    public string? ErrorMsg { get; set; }
    public string GetEffectiveErrorId(SmsApiResponse response) =>
       !string.IsNullOrWhiteSpace(ErrorId) ? ErrorId : response.ErrorId ?? string.Empty;
    public string GetEffectiveErrorMsg(SmsApiResponse response) =>
        !string.IsNullOrWhiteSpace(ErrorMsg) ? ErrorMsg : response.ErrorMsg ?? string.Empty;

    public string GetUserFriendlyError()
        => ErrorId switch {
            "INVALID_CONTENT_TYPE" => "Invalid content type. Ensure 'application/json' is used.",
            "JSON_PARSE_ERROR" => "Malformed JSON. Check your request format.",
            "MISSING_PARAMS" => "Request is missing mandatory parameters.",
            "BAD_PARAMS" => "One or more parameters are invalid.",
            "UNAUTHORIZED" => "Invalid API key or blocked IP. Check your API access settings.",
            "INVALID_SENDER" => "The sender value is not allowed.",
            "INVALID_DESTINATION" => "Invalid recipient number format. Must be MSISDN format.",
            "INVALID_TEXT" => "Message text is empty or corrupted.",
            "INVALID_DATETIME" => "Datetime format must be: YYYY-MM-DD HH:MM:SS.",
            "NOT_ENOUGH_BALANCE" => "Insufficient balance to send SMS.",
            "LIMIT_EXCEEDED" => "Exceeded maximum SMS messages per batch (1000).",
            _ => ErrorMsg ?? "Unknown error occurred."
        };
}
