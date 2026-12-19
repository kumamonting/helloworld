using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Windows.Devices.Geolocation;

namespace HelloWorld;

internal sealed class WeatherService
{
    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HelloWorldWeather/1.0 (Windows 11)");
        return client;
    }

    public async Task<(LocationInfo Location, WeatherInfo Weather)> FetchCurrentCityWeatherAsync(
        CancellationToken cancellationToken = default)
    {
        var location = await ResolveLocationAsync(cancellationToken).ConfigureAwait(false);
        var weather = await FetchWeatherAsync(location, cancellationToken).ConfigureAwait(false);
        return (location, weather);
    }

    private static async Task<LocationInfo> ResolveLocationAsync(CancellationToken cancellationToken)
    {
        // Try native Windows 11 Location Service first (equivalent to macOS CoreLocation)
        try
        {
            var access = await Geolocator.RequestAccessAsync();
            if (access == GeolocationAccessStatus.Allowed)
            {
                var geolocator = new Geolocator
                {
                    DesiredAccuracy = PositionAccuracy.Default
                };

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

                var position = await geolocator
                    .GetGeopositionAsync(TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(8))
                    .AsTask(timeoutCts.Token)
                    .ConfigureAwait(false);

                double lat = position.Coordinate.Point.Position.Latitude;
                double lon = position.Coordinate.Point.Position.Longitude;
                string city = await ReverseGeocodeAsync(lat, lon, cancellationToken).ConfigureAwait(false);
                return new LocationInfo(city, lat, lon, "本机定位");
            }
        }
        catch
        {
            // Fall back to IP geolocation if Windows Location Service is disabled or unavailable
        }

        // Fallback: IP-based geolocation so desktops without Wi-Fi/location still work
        try
        {
            var ipInfo = await Http
                .GetFromJsonAsync<IpWhoIsResponse>("https://ipwho.is/?lang=zh-CN", cancellationToken)
                .ConfigureAwait(false);

            if (ipInfo is { Success: true })
            {
                string? city = FirstNonEmpty(ipInfo.City, ipInfo.Region, ipInfo.Country);
                if (string.IsNullOrWhiteSpace(city))
                {
                    city = await ReverseGeocodeAsync(ipInfo.Latitude, ipInfo.Longitude, cancellationToken)
                        .ConfigureAwait(false);
                }

                return new LocationInfo(city, ipInfo.Latitude, ipInfo.Longitude, "网络定位");
            }
        }
        catch
        {
            // Re-throw a friendly Chinese message below
        }

        throw new InvalidOperationException("定位失败，请在「系统设置 → 隐私和安全性 → 位置」中开启定位服务或检查网络");
    }

    private static async Task<string> ReverseGeocodeAsync(double lat, double lon, CancellationToken cancellationToken)
    {
        try
        {
            string url = string.Format(
                CultureInfo.InvariantCulture,
                "https://nominatim.openstreetmap.org/reverse?format=json&lat={0}&lon={1}&zoom=10&accept-language=zh-CN",
                lat,
                lon);

            var response = await Http.GetFromJsonAsync<NominatimResponse>(url, cancellationToken).ConfigureAwait(false);
            var addr = response?.Address;
            string? city = FirstNonEmpty(
                addr?.City,
                addr?.Town,
                addr?.Municipality,
                addr?.Village,
                addr?.Suburb,
                addr?.County,
                addr?.StateDistrict,
                addr?.State,
                addr?.Region,
                addr?.Country);

            if (!string.IsNullOrWhiteSpace(city))
            {
                return city;
            }
        }
        catch
        {
            // Fallback to coordinates if reverse geocoding fails
        }

        return string.Format(CultureInfo.InvariantCulture, "{0:F2}, {1:F2}", lat, lon);
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }

    private static async Task<WeatherInfo> FetchWeatherAsync(LocationInfo location, CancellationToken cancellationToken)
    {
        string url = string.Format(
            CultureInfo.InvariantCulture,
            "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}" +
            "&current=temperature_2m,relative_humidity_2m,apparent_temperature,weather_code,wind_speed_10m" +
            "&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1",
            location.Latitude,
            location.Longitude);

        OpenMeteoResponse? decoded;
        try
        {
            decoded = await Http.GetFromJsonAsync<OpenMeteoResponse>(url, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("解析天气数据失败");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"获取天气数据失败：{ex.Message}");
        }

        if (decoded?.Current is null)
        {
            throw new InvalidOperationException("天气接口返回为空");
        }

        return new WeatherInfo(
            Temperature: decoded.Current.Temperature2m,
            ApparentTemperature: decoded.Current.ApparentTemperature,
            Humidity: decoded.Current.RelativeHumidity2m,
            WindSpeed: decoded.Current.WindSpeed10m,
            WeatherCode: decoded.Current.WeatherCode,
            MaxTemp: decoded.Daily?.Temperature2mMax?.FirstOrDefault(),
            MinTemp: decoded.Daily?.Temperature2mMin?.FirstOrDefault());
    }
}
