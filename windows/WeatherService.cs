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
                else if (IsDistrictName(city))
                {
                    if (!string.IsNullOrWhiteSpace(ipInfo.Region) &&
                        ipInfo.Region.EndsWith("市", StringComparison.Ordinal) &&
                        !city.StartsWith(ipInfo.Region.Trim(), StringComparison.Ordinal))
                    {
                        city = $"{ipInfo.Region.Trim()}{city}";
                    }
                    else
                    {
                        string geocoded = await ReverseGeocodeAsync(ipInfo.Latitude, ipInfo.Longitude, cancellationToken)
                            .ConfigureAwait(false);
                        if (!geocoded.Contains(','))
                        {
                            city = geocoded;
                        }
                    }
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
        // Primary: OpenStreetMap Nominatim (respects 1 req/sec policy between zoom levels)
        try
        {
            var addr = await FetchNominatimAddressAsync(lat, lon, 8, cancellationToken).ConfigureAwait(false);
            if (addr is not null)
            {
                string? formatted = FormatLocationName(addr);
                if (!string.IsNullOrWhiteSpace(formatted))
                {
                    if (IsDistrictName(formatted) &&
                        !formatted.Contains("市", StringComparison.Ordinal) &&
                        ResolveParentCity(addr) is null)
                    {
                        foreach (int zoom in new[] { 7, 6 })
                        {
                            await Task.Delay(1100, cancellationToken).ConfigureAwait(false);
                            var parentAddr = await FetchNominatimAddressAsync(lat, lon, zoom, cancellationToken)
                                .ConfigureAwait(false);
                            string? parentCity = ExtractParentCityFromAddress(parentAddr, formatted);
                            if (!string.IsNullOrWhiteSpace(parentCity))
                            {
                                return $"{parentCity}{formatted}";
                            }
                        }
                    }

                    return formatted;
                }
            }
        }
        catch
        {
            // Fall through to secondary reverse geocoder
        }

        // Secondary: BigDataCloud free reverse geocoder (no strict 1 req/sec limit, great right after boot)
        try
        {
            string url = string.Format(
                CultureInfo.InvariantCulture,
                "https://api.bigdatacloud.net/data/reverse-geocode-client?latitude={0}&longitude={1}&localityLanguage=zh",
                lat,
                lon);

            var response = await Http.GetFromJsonAsync<BigDataCloudResponse>(url, cancellationToken).ConfigureAwait(false);
            if (response is not null)
            {
                string? city = FirstNonEmpty(response.City, response.PrincipalSubdivision, response.CountryName);
                string? locality = FirstNonEmpty(response.Locality);

                if (!string.IsNullOrWhiteSpace(city) &&
                    IsDistrictName(locality) &&
                    !city.Contains(locality!, StringComparison.Ordinal))
                {
                    return $"{city}{locality}";
                }

                if (!string.IsNullOrWhiteSpace(city))
                {
                    return city;
                }

                if (!string.IsNullOrWhiteSpace(locality))
                {
                    return locality;
                }
            }
        }
        catch
        {
            // Fallback to coordinates if both reverse geocoders fail
        }

        return string.Format(CultureInfo.InvariantCulture, "{0:F2}, {1:F2}", lat, lon);
    }

    private static async Task<NominatimAddress?> FetchNominatimAddressAsync(
        double lat,
        double lon,
        int zoom,
        CancellationToken cancellationToken)
    {
        string url = string.Format(
            CultureInfo.InvariantCulture,
            "https://nominatim.openstreetmap.org/reverse?format=json&lat={0}&lon={1}&zoom={2}&accept-language=zh-CN",
            lat,
            lon,
            zoom);

        var response = await Http.GetFromJsonAsync<NominatimResponse>(url, cancellationToken).ConfigureAwait(false);
        return response?.Address;
    }

    private static string? ExtractParentCityFromAddress(NominatimAddress? addr, string districtName)
    {
        if (addr is null)
        {
            return null;
        }

        string? candidate = FirstNonEmpty(addr.City, addr.Municipality, addr.Town);
        if (!string.IsNullOrWhiteSpace(candidate) &&
            !IsDistrictName(candidate) &&
            !districtName.StartsWith(candidate, StringComparison.Ordinal))
        {
            return candidate;
        }

        return ResolveParentCity(addr);
    }

    private static string? FormatLocationName(NominatimAddress addr)
    {
        string? primary = FirstNonEmpty(
            addr.City,
            addr.Town,
            addr.Municipality,
            addr.County,
            addr.StateDistrict,
            addr.Village,
            addr.Suburb,
            addr.State,
            addr.Region,
            addr.Country);

        if (string.IsNullOrWhiteSpace(primary))
        {
            return null;
        }

        string? district = FirstNonEmpty(addr.County, addr.StateDistrict, addr.Suburb);

        // Case 1: zoom=8 returned city = "深圳市", county = "南山区"
        if (!IsDistrictName(primary) &&
            IsDistrictName(district) &&
            !primary.Contains(district!, StringComparison.Ordinal))
        {
            return $"{primary}{district}";
        }

        // Case 2: Nominatim returned district as "city" (e.g. "浦东新区", "朝阳区")
        if (IsDistrictName(primary))
        {
            string? parentCity = ResolveParentCity(addr);
            if (!string.IsNullOrWhiteSpace(parentCity) &&
                !primary.StartsWith(parentCity, StringComparison.Ordinal))
            {
                return $"{parentCity}{primary}";
            }
        }

        return primary;
    }

    private static bool IsDistrictName(string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        (name.EndsWith("区", StringComparison.Ordinal) || name.EndsWith("區", StringComparison.Ordinal));

    private static string? ResolveParentCity(NominatimAddress addr)
    {
        if (!string.IsNullOrWhiteSpace(addr.State) && addr.State.EndsWith("市", StringComparison.Ordinal))
        {
            return addr.State.Trim();
        }

        if (!string.IsNullOrWhiteSpace(addr.Municipality))
        {
            return addr.Municipality.Trim();
        }

        return addr.Iso3166Lvl4 switch
        {
            "CN-BJ" => "北京市",
            "CN-SH" => "上海市",
            "CN-TJ" => "天津市",
            "CN-CQ" => "重庆市",
            _ => null
        };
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
