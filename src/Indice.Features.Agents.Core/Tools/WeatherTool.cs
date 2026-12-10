using System.ComponentModel;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Indice.Features.Agents.Core.Tools;

/// <summary>
/// The <c>get_weather</c> tool: a ready-made capability for the <c>knowledge</c> agent, turned on by configuring
/// <c>Dex:Weather:ApiKey</c> (or with <c>AddWeatherTool()</c>). It reads the current weather of a city from WeatherAPI.com (API key in
/// <see cref="WeatherToolOptions"/>) and its result is drawn in the chat by the
/// <see cref="AgentsConstants.ClientFunctions.ShowWeather"/> client function.
/// </summary>
/// <remarks>
/// Flow: the model calls the tool while composing the answer → the tool calls the API → the result goes back to the
/// model and, because the tool names a client function, to the chat UI as a one-way function call. Nothing waits for
/// the user. The service's terms ask for a credit and a disclaimer wherever its data is shown: the card of the chat
/// app carries both, and a host that draws the result itself has to show them too.
/// </remarks>
public class WeatherTool(IHttpClientFactory httpClientFactory, IOptions<WeatherToolOptions> options)
{
    /// <summary>The name the model calls the tool by.</summary>
    public const string Name = "get_weather";

    /// <summary>How many cities one answer may look up.</summary>
    public const int MaxLookups = 3;

    private const int MaxCityLength = 80;

    /// <summary>Reads the current weather of a city.</summary>
    /// <param name="city">The city name, for example "Athens".</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The current weather, or <c>null</c> when the city is not found.</returns>
    [Description("Gets the current weather of a city.")]
    public async Task<WeatherReport?> GetWeatherAsync([Description("The city name in English, for example \"Athens\". One city per call, and no more than three calls for one question.")] string city, CancellationToken cancellationToken = default) {
        // The place of this call in its round of tool calls, plus the rounds before it: what one message can cost stays bounded.
        if (FunctionInvokingChatClient.CurrentContext is { } invocation && invocation.Iteration + invocation.FunctionCallIndex >= MaxLookups) {
            throw new InvalidOperationException($"No more than {MaxLookups} weather lookups for one answer.");
        }
        // The model writes this text and it leaves for an outside service, so it is held to a name. That also keeps out
        // the other things the service takes as a place, such as coordinates, IP addresses and "auto:ip".
        city = city.Trim();
        if (city.Length is 0 or > MaxCityLength || !city.All(character => char.IsLetter(character) || character is ' ' or '-' or '\'' or '.' or ',')) {
            return null;
        }
        var http = httpClientFactory.CreateClient(nameof(WeatherTool));
        using var response = await http.GetAsync($"current.json?key={Uri.EscapeDataString(options.Value.ApiKey)}&q={Uri.EscapeDataString(city)}", cancellationToken);
        // The service answers a place it does not know with 400 and its error code 1006.
        if (response.StatusCode == HttpStatusCode.BadRequest && (await response.Content.ReadFromJsonAsync<ErrorResponse>(cancellationToken))?.Error?.Code == 1006) {
            return null;
        }
        response.EnsureSuccessStatusCode();
        var weather = await response.Content.ReadFromJsonAsync<CurrentResponse>(cancellationToken);
        var place = weather?.Location;
        var current = weather?.Current;
        if (place is null || current is null) {
            return null;
        }
        return new WeatherReport {
            City = place.Name,
            Country = place.Country,
            Condition = current.Condition?.Text ?? string.Empty,
            Icon = Icon(current.Condition?.Code ?? 0, current.IsDay == 1),
            Temperature = current.Temperature,
            FeelsLike = current.FeelsLike,
            Humidity = current.Humidity,
            WindSpeed = current.WindSpeed,
            ObservedAt = current.LastUpdated
        };
    }

    /// <summary>The service's condition code as one of the icon names the client function draws.</summary>
    private static string Icon(int code, bool isDay) => code switch {
        1000 => isDay ? "sun" : "moon",
        1003 or 1006 or 1009 => "cloud",
        >= 1012 and <= 1048 or 1135 or 1147 => "fog",
        1087 or >= 1273 and <= 1282 => "storm",
        1066 or 1069 or 1114 or 1117 or >= 1204 and <= 1237 or >= 1249 and <= 1264 => "snow",
        1063 or 1072 or >= 1150 and <= 1201 or >= 1240 and <= 1246 => "rain",
        _ => "cloud"
    };

    private sealed class CurrentResponse
    {
        public Place? Location { get; set; }
        public Conditions? Current { get; set; }
    }

    private sealed class Place
    {
        public string Name { get; set; } = string.Empty;
        public string? Country { get; set; }
    }

    private sealed class Conditions
    {
        [JsonPropertyName("last_updated")]
        public string? LastUpdated { get; set; }
        [JsonPropertyName("temp_c")]
        public double Temperature { get; set; }
        [JsonPropertyName("feelslike_c")]
        public double FeelsLike { get; set; }
        public int Humidity { get; set; }
        [JsonPropertyName("wind_kph")]
        public double WindSpeed { get; set; }
        [JsonPropertyName("is_day")]
        public int IsDay { get; set; }
        public Condition? Condition { get; set; }
    }

    private sealed class Condition
    {
        public string? Text { get; set; }
        public int Code { get; set; }
    }

    private sealed class ErrorResponse
    {
        public ErrorDetail? Error { get; set; }
    }

    private sealed class ErrorDetail
    {
        public int Code { get; set; }
    }
}

/// <summary>Settings of the <see cref="WeatherTool"/>, bound from the <c>Dex:Weather</c> configuration section.</summary>
public class WeatherToolOptions
{
    /// <summary>The configuration section the settings are bound from.</summary>
    public const string ConfigurationSection = "Dex:Weather";

    /// <summary>The WeatherAPI.com API key. Required. The service's terms allow one application per key, so every deployment has its own.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>The base address of the API.</summary>
    public string Endpoint { get; set; } = "https://api.weatherapi.com/v1/";
}

/// <summary>The current weather of a city: what the model reads and what the <see cref="AgentsConstants.ClientFunctions.ShowWeather"/> client function draws.</summary>
public class WeatherReport
{
    /// <summary>The city, as the weather service names it.</summary>
    public string City { get; set; } = string.Empty;

    /// <summary>The country of the city.</summary>
    public string? Country { get; set; }

    /// <summary>The conditions in words, for example "Partly cloudy".</summary>
    public string Condition { get; set; } = string.Empty;

    /// <summary>The icon to draw: sun, moon, cloud, fog, rain, snow or storm.</summary>
    public string Icon { get; set; } = string.Empty;

    /// <summary>The temperature in °C.</summary>
    public double Temperature { get; set; }

    /// <summary>The temperature it feels like, in °C.</summary>
    public double FeelsLike { get; set; }

    /// <summary>The relative humidity in %.</summary>
    public int Humidity { get; set; }

    /// <summary>The wind speed in km/h.</summary>
    public double WindSpeed { get; set; }

    /// <summary>The local time of the reading, as the service gives it (<c>yyyy-MM-dd HH:mm</c>).</summary>
    public string? ObservedAt { get; set; }
}
