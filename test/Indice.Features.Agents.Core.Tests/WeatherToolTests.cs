using System.Net;
using System.Text;
using Indice.Features.Agents.Core.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Indice.Features.Agents.Core.Tests;

public class WeatherToolTests
{
    private const string London = """
        {
          "location": { "name": "London", "region": "City of London, Greater London", "country": "United Kingdom", "localtime": "2026-12-02 09:20" },
          "current": {
            "last_updated": "2026-12-02 09:15", "temp_c": 12.9, "is_day": 1,
            "condition": { "text": "Light rain", "icon": "//cdn.weatherapi.com/weather/64x64/day/296.png", "code": 1183 },
            "wind_kph": 17.3, "humidity": 88, "feelslike_c": 10.7
          }
        }
        """;

    [Fact]
    public async Task KnownCity_IsReadFromTheService() {
        using var service = new StubService(HttpStatusCode.OK, London);

        var report = await Create(service).GetWeatherAsync(" London ", TestContext.Current.CancellationToken);

        Assert.Equal("/v1/current.json?key=test-key&q=London", service.Requests.Single().PathAndQuery);
        Assert.NotNull(report);
        Assert.Equal("London", report.City);
        Assert.Equal("United Kingdom", report.Country);
        Assert.Equal("Light rain", report.Condition);
        Assert.Equal("rain", report.Icon);
        Assert.Equal(12.9, report.Temperature);
        Assert.Equal(10.7, report.FeelsLike);
        Assert.Equal(88, report.Humidity);
        Assert.Equal(17.3, report.WindSpeed);
        Assert.Equal("2026-12-02 09:15", report.ObservedAt);
    }

    [Theory]
    [InlineData(1000, 1, "sun")]
    [InlineData(1000, 0, "moon")]
    [InlineData(1003, 1, "cloud")]
    [InlineData(1009, 0, "cloud")]
    [InlineData(1030, 1, "fog")]
    [InlineData(1135, 1, "fog")]
    [InlineData(1063, 1, "rain")]
    [InlineData(1195, 1, "rain")]
    [InlineData(1246, 1, "rain")]
    [InlineData(1066, 1, "snow")]
    [InlineData(1207, 1, "snow")]
    [InlineData(1225, 1, "snow")]
    [InlineData(1264, 1, "snow")]
    [InlineData(1087, 1, "storm")]
    [InlineData(1282, 1, "storm")]
    [InlineData(4242, 1, "cloud")]
    public async Task ConditionCode_PicksTheIcon(int code, int isDay, string icon) {
        var body = London.Replace("\"code\": 1183", $"\"code\": {code}").Replace("\"is_day\": 1", $"\"is_day\": {isDay}");

        using var service = new StubService(HttpStatusCode.OK, body);
        var report = await Create(service).GetWeatherAsync("London", TestContext.Current.CancellationToken);

        Assert.Equal(icon, report!.Icon);
    }

    [Fact]
    public async Task UnknownCity_IsNothing() {
        using var service = new StubService(HttpStatusCode.BadRequest, """{"error":{"code":1006,"message":"No matching location found."}}""");

        Assert.Null(await Create(service).GetWeatherAsync("Xyzzyville", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, """{"error":{"code":2006,"message":"API key is invalid."}}""")]
    [InlineData(HttpStatusCode.Forbidden, """{"error":{"code":2007,"message":"API key has exceeded calls per month quota."}}""")]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"code":9999,"message":"Internal application error."}}""")]
    public async Task ServiceError_IsAFailureNotAnUnknownCity(HttpStatusCode status, string body) {
        using var service = new StubService(status, body);

        await Assert.ThrowsAsync<HttpRequestException>(() => Create(service).GetWeatherAsync("London", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("auto:ip")]
    [InlineData("100.0.0.1")]
    [InlineData("48.8567,2.3508")]
    [InlineData("id:2801268")]
    [InlineData("London&key=other")]
    [InlineData("Llanfairpwllgwyngyllgogerychwyrndrobwllllantysiliogogogoch and then some more text after it")]
    public async Task TextThatIsNotACityName_NeverLeavesTheHost(string city) {
        using var service = new StubService(HttpStatusCode.OK, London);

        Assert.Null(await Create(service).GetWeatherAsync(city, TestContext.Current.CancellationToken));
        Assert.Empty(service.Requests);
    }

    [Theory]
    [InlineData("Thessaloniki")]
    [InlineData("Θεσσαλονίκη")]
    [InlineData("Saint-Étienne")]
    [InlineData("St. John's")]
    [InlineData("Paris, France")]
    public async Task CityNames_AreSent(string city) {
        using var service = new StubService(HttpStatusCode.OK, London);

        Assert.NotNull(await Create(service).GetWeatherAsync(city, TestContext.Current.CancellationToken));
        Assert.Single(service.Requests);
    }

    private static WeatherTool Create(StubService service) =>
        new(service, Options.Create(new WeatherToolOptions { ApiKey = "test-key" }));

    [Fact]
    public void ConfiguredApiKey_TurnsTheToolOn() {
        using var provider = AgentsCore(apiKey: "config-key");

        Assert.Equal([WeatherTool.Name], KnowledgeToolNames(provider));
        Assert.Equal("config-key", provider.GetRequiredService<IOptions<WeatherToolOptions>>().Value.ApiKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void MissingApiKey_LeavesTheToolOff(string? apiKey) {
        using var provider = AgentsCore(apiKey);

        Assert.Empty(KnowledgeToolNames(provider));
    }

    [Fact]
    public void ExplicitRegistration_AlongsideTheConfiguredKey_AddsTheToolOnceAndAppliesTheSettings() {
        using var provider = AgentsCore(apiKey: "config-key", services => services.AddWeatherTool(options => options.Endpoint = "https://weather.test/v1/"));

        Assert.Equal([WeatherTool.Name], KnowledgeToolNames(provider));
        var options = provider.GetRequiredService<IOptions<WeatherToolOptions>>().Value;
        Assert.Equal("config-key", options.ApiKey);
        Assert.Equal("https://weather.test/v1/", options.Endpoint);
    }

    private static ServiceProvider AgentsCore(string? apiKey, Action<IServiceCollection>? configure = null) {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [$"{WeatherToolOptions.ConfigurationSection}:ApiKey"] = apiKey })
            .Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration);
        services.AddAgentsCore(configuration);
        configure?.Invoke(services);
        return services.BuildServiceProvider();
    }

    private static string[] KnowledgeToolNames(IServiceProvider provider) =>
        [.. provider.GetKeyedServices<AITool>(AgentsConstants.AgentNames.Knowledge).Select(tool => tool.Name)];

    /// <summary>Stands in for the weather service: answers every request the same way and keeps what was asked.</summary>
    private sealed class StubService(HttpStatusCode status, string body) : HttpMessageHandler, IHttpClientFactory
    {
        private readonly List<HttpResponseMessage> _responses = [];

        public List<Uri> Requests { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new Uri("https://weather.test/v1/") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            Requests.Add(request.RequestUri!);
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            _responses.Add(response);
            return Task.FromResult(response);
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                foreach (var response in _responses) {
                    response.Dispose();
                }
                _responses.Clear();
            }
            base.Dispose(disposing);
        }
    }
}
