using System.Globalization;
using System.Linq;
using System.Net.Mime;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using Indice.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Indice.Services;

/// <summary>SMS service implementation using the VONAGE SMS service gateway.</summary>
public class SmsServiceVonage : ISmsService
{
    /// <summary>The VONAGE base URL address.</summary>
    internal static readonly string VONAGE_BASE_URL = "https://rest.nexmo.com";
    /// <summary>The VONAGE SMS API service gateway endpoint.</summary>
    internal static readonly string SERVICE_ENDPOINT = "/sms/json";
    /// <summary>The <see cref="System.Net.Http.HttpClient"/>.</summary>
    protected HttpClient HttpClient { get; }
    /// <summary>Represents a type used to perform logging.</summary>
    protected ILogger<SmsServiceVonage> Logger { get; }
    /// <summary>The settings required to configure the service.</summary>
    protected SmsServiceVonageSettings Settings { get; }

    /// <inheritdoc/>
    public SmsServiceVonage(
        HttpClient httpClient,
        IOptionsSnapshot<SmsServiceVonageSettings> settings,
        ILogger<SmsServiceVonage> logger) {
        Settings = settings?.Value ?? throw new ArgumentNullException(nameof(settings));
        HttpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        Logger = logger ?? throw new ArgumentNullException(nameof(logger));
        if (string.IsNullOrWhiteSpace(Settings.ApiKey)) {
            throw new ArgumentException($"SMS settings {nameof(SmsServiceVonageSettings.ApiKey)} is empty.");
        }
        if (string.IsNullOrWhiteSpace(Settings.SignatureSecret)) {
            throw new ArgumentException($"SMS settings {nameof(SmsServiceVonageSettings.SignatureSecret)} is empty.");
        }
        HttpClient.DefaultRequestHeaders.Add("Accept", MediaTypeNames.Application.Json);
    }

    /// <inheritdoc/>
    public async Task<SendReceipt> SendAsync(string destination, string subject, string? body, SmsSender? sender = null) {
        if (string.IsNullOrWhiteSpace(destination)) {
            throw new ArgumentNullException("Recipient is empty" ,nameof(destination));
        }
        if (destination.IndexOf(',') >= 0) {
            throw new NotSupportedException("Only a single recipient phone number is supported.");
        }
        if (!PhoneNumber.TryParse(destination, out var phone)) {
            throw new ArgumentException("Invalid recipient. Recipient should be valid phone numbers", nameof(destination));
        }
        var request = new VonageSmsRequest(
            apiKey: Settings.ApiKey!,
            from: sender?.Id ?? Settings.Sender ?? Settings.SenderName!,
            to: phone.ToString("D"),
            text: body!,
            ttl: Settings.Ttl
        )
        .ToHttpRequest(new Uri($"{VONAGE_BASE_URL}{SERVICE_ENDPOINT}"), Settings.SignatureSecret!, Settings.SignatureMethod!);
        HttpResponseMessage httpResponse;

        try {
            Logger.LogInformation("The following payload was sent to VONAGE: {RequestPayload}", JsonSerializer.Serialize(request, GetJsonSerializerOptions()));
            httpResponse = await HttpClient.SendAsync(request);
        } catch (HttpRequestException ex) {
            Logger.LogError(ex, "HTTP request error occurred during SMS delivery");
            throw new SmsServiceException("HTTP request error occurred during SMS delivery", ex);
        } catch (TaskCanceledException ex) {
            Logger.LogError(ex, "SMS delivery request timed out");
            throw new SmsServiceException("SMS delivery request timed out", ex);
        } catch (Exception ex) {
            Logger.LogError(ex, "An unexpected error occurred during SMS delivery");
            throw new SmsServiceException("An unexpected error occurred during SMS delivery", ex);
        }

        var responseString = await httpResponse.Content.ReadAsStringAsync();
        if (!httpResponse.IsSuccessStatusCode) {
            Logger.LogInformation("SMS Delivery failed. {StatusCode} : {ResponseString}", httpResponse.StatusCode, responseString);
            throw new SmsServiceException($"SMS Delivery failed. {httpResponse.StatusCode} : {responseString}");
        }

        var response = JsonSerializer.Deserialize<VonageSmsResponse>(responseString, GetJsonSerializerOptions())!;
        if (response.HasError) {
            Logger.LogInformation("SMS Delivery failed with reason: {Reason}", response.ErrorText);
            throw new SmsServiceException($"SMS Delivery failed with reason: {response.ErrorText}");
        } else {
            Logger.LogInformation("SMS message successfully sent");
        }

        var messageIds = string.Join(",", response.Messages.Select(m => m.MessageId));
        return new SendReceipt(messageIds, DateTimeOffset.UtcNow);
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

/// <summary>Extra settings class for configuring VONAGE SMS service client. </summary>
public class SmsServiceVonageSettings : SmsServiceSettings
{
    /// <summary>The signature secret.</summary>
    public string? SignatureSecret { get; set; }
    /// <summary>The signature signing algorithm. Possible values are: <c>hmac-md5</c>, <c>hmac-sha1</c>, <c>hmac-sha256</c>, <c>hmac-sha512</c>. Default is hmac-sha256.</summary>
    public string SignatureMethod { get; set; } = "hmac-sha256";
    /// <summary>Optional username for HTTP Basic authentication on incoming webhooks.</summary>
    public string? WebhookUsername { get; set; }
    /// <summary>Optional password for HTTP Basic authentication on incoming webhooks.</summary>
    public string? WebhookPassword { get; set; }
    /// <summary>The duration in milliseconds the delivery of an SMS will be attempted.</summary>
    public int Ttl { get; set; } = 20000;
}

/// <inheritdoc/>
public sealed class VonageWebhookHttpHandler : IWebhookHttpHandler {
    private readonly SmsServiceVonageSettings _settings;
    private static readonly HashSet<string> SucceededStatuses = new(StringComparer.OrdinalIgnoreCase) {
        "Status:accepted",
        "Status:delivered",
        "Status:buffered"
    };
    private static readonly IReadOnlyDictionary<string, WebhookEventCategory> EventCategories = new Dictionary<string, WebhookEventCategory>(StringComparer.OrdinalIgnoreCase) {
        ["Status:accepted"] = WebhookEventCategory.Sent,
        ["Status:delivered"] = WebhookEventCategory.Delivered
    };


    /// <inheritdoc/>
    public VonageWebhookHttpHandler(IOptionsSnapshot<SmsServiceVonageSettings> settings) {
        _settings = settings?.Value ?? throw new ArgumentNullException(nameof(settings));
    }

    /// <inheritdoc/>
    public async Task<WebhookHttpResult> ParseAsync(
        IDictionary<string, StringValues> requestHeaders,
        IEnumerable<KeyValuePair<string, StringValues>> requestParameters,
        Stream requestBody,
        CancellationToken cancellationToken) {
        var parameters = await BuildParametersAsync(requestHeaders, requestParameters, requestBody, cancellationToken);

        if (IsBasicAuthenticationInvalid(requestHeaders)) {
            return WebhookHttpResult.UnauthorizedRequest("Invalid basic authentication.");
        }

        var messageId = FirstNonEmpty(parameters, "messageId", "message-id", "network-message-id");
        var status = FirstNonEmpty(parameters, "status");
        var isDeliveryReport = !string.IsNullOrWhiteSpace(status);
        var recipient = isDeliveryReport
            ? FirstNonEmpty(parameters, "msisdn", "to")
            : FirstNonEmpty(parameters, "to");

        if (string.IsNullOrWhiteSpace(messageId) || string.IsNullOrWhiteSpace(recipient)) {
            return WebhookHttpResult.BadRequest("Vonage webhook requires a message identifier and a recipient.");
        }

        var sender = isDeliveryReport
            ? FirstNonEmpty(parameters, "from", "to")
            : FirstNonEmpty(parameters, "msisdn", "from");
        var text = FirstNonEmpty(parameters, "text");
        var type = FirstNonEmpty(parameters, "type");

        var timestamp = ParseTimestamp(parameters);
        var eventType = !string.IsNullOrWhiteSpace(status)
            ? $"Status:{status}"
            : !string.IsNullOrWhiteSpace(text)
                ? "InboundSms"
                : !string.IsNullOrWhiteSpace(type)
                    ? type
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
                Provider = "Vonage",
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
                parameters.TryAdd(pair.Key, pair.Value);
            }
            return parameters;
        }

        try {
            var json = JsonNode.Parse(body) as JsonObject;
            if (json is null) {
                return parameters;
            }

            foreach (var item in json.Where(item => item.Value is not null)) {
                parameters.TryAdd(item.Key, item.Value!.ToString());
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

    private bool IsBasicAuthenticationInvalid(IDictionary<string, StringValues> requestHeaders) {
        if (string.IsNullOrWhiteSpace(_settings.WebhookUsername) && string.IsNullOrWhiteSpace(_settings.WebhookPassword)) {
            return false;
        }

        if (!requestHeaders.TryGetValue("Authorization", out var authorizationValues)) {
            return true;
        }

        var authorization = authorizationValues.ToString();
        if (string.IsNullOrWhiteSpace(authorization) || !authorization.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase)) {
            return true;
        }

        return !WebhookAuthentication.IsValidBasicAuthentication(authorization, _settings.WebhookUsername!, _settings.WebhookPassword!);
    }


    private static DateTimeOffset ParseTimestamp(IDictionary<string, string> parameters) {
        var messageTimestamp = FirstNonEmpty(parameters, "message-timestamp");
        if (!string.IsNullOrWhiteSpace(messageTimestamp) && DateTimeOffset.TryParse(messageTimestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedMessageTimestamp)) {
            return parsedMessageTimestamp;
        }

        var unixTimestamp = FirstNonEmpty(parameters, "timestamp");
        if (!string.IsNullOrWhiteSpace(unixTimestamp) && long.TryParse(unixTimestamp, NumberStyles.Integer, CultureInfo.InvariantCulture, out var epoch) &&
            epoch >= DateTimeOffset.MinValue.ToUnixTimeSeconds() && epoch <= DateTimeOffset.MaxValue.ToUnixTimeSeconds()) {
            return DateTimeOffset.FromUnixTimeSeconds(epoch);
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

internal class VonageSmsRequest
{
    private readonly SortedDictionary<string, string> _requestParams;

    public VonageSmsRequest(string apiKey, string from, string to, string text, int ttl) {
        _requestParams = new SortedDictionary<string, string>
        {
            ["api_key"] = apiKey,
            ["to"] = to,
            ["from"] = from,
            ["text"] = text,
            ["ttl"] = ttl.ToString(CultureInfo.InvariantCulture),
            ["type"] = "unicode",
            ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)
        };
    }

    public HttpRequestMessage ToHttpRequest(Uri uri, string signatureSecret, string hashingAlgorithm = "hmac-sha256") {
        var queryString = BuildFormUrlEncoderBody(signatureSecret, hashingAlgorithm);

        
        var content = new StringContent(queryString, Encoding.UTF8, MediaTypeNames.Application.FormUrlEncoded);
        return new HttpRequestMessage(HttpMethod.Post, uri) { Content = content };
    }

    private string BuildFormUrlEncoderBody(string signatureSecret, string hashingAlgorithm) {
        var queryToSign = string.Join("&", _requestParams.Select(kvp =>
            $"{kvp.Key.Replace('=', '_').Replace('&', '_')}={kvp.Value.Replace('=', '_').Replace('&', '_')}"));

        var signature = GenerateSignature(hashingAlgorithm, $"&{queryToSign}", signatureSecret);

        var encodedQuery = string.Join("&", _requestParams.Select(kvp =>
            $"{Uri.EscapeDataString(kvp.Key)}={(kvp.Key == "ids" ? kvp.Value : Uri.EscapeDataString(kvp.Value))}"));

        return $"{encodedQuery}&sig={signature}";
    }

    private static string GenerateSignature(string hashingAlgorithm, string query, string key) {
        var hash = hashingAlgorithm.ToLower() switch {
            "md5" => MD5.HashData(Encoding.UTF8.GetBytes($"{query}{key}")),
            "hmac-md5" => HMACMD5.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(query)),
            "hmac-sha1" => HMACSHA1.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(query)),
            "hmac-sha256" => HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(query)),
            "hmac-sha512" => HMACSHA512.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(query)),
            _ => HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(query)),
        };
        return Convert.ToHexString(hash);
    }
}

internal class VonageSmsResponse {
    [JsonPropertyName("message-count")]
    public string? MessageCount { get; set; }
    [JsonPropertyName("messages")]
    public List<VonageSmsResponseMessage> Messages { get; set; } = [];

    public bool HasError => Messages.Any(x => x.Status != "0");

    public string? ErrorText => Messages.FirstOrDefault()?.ErrorText ?? string.Empty;
}

internal class VonageSmsResponseMessage {
    [JsonPropertyName("to")]
    public string? To { get; set; }
    [JsonPropertyName("message-id")]
    public string? MessageId { get; set; }
    [JsonPropertyName("status")]
    public string? Status { get; set; }
    [JsonPropertyName("network")]
    public string? Network { get; set; }
    [JsonPropertyName("client-ref")]
    public string? ClientRef { get; set; }
    [JsonPropertyName("error-text")]
    public string? ErrorText { get; set; }
}