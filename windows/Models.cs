using System.Text.Json.Serialization;

namespace HelloWorld;

internal sealed record LocationInfo(
    string City,
    double Latitude,
    double Longitude,
    string Source);

internal sealed record WeatherInfo(
    double Temperature,
    double ApparentTemperature,
    int Humidity,
    double WindSpeed,
    int WeatherCode,
    double? MaxTemp,
    double? MinTemp)
{
    public (string Emoji, string Text) Condition => WeatherCode switch
    {
        0 => ("☀️", "晴朗"),
        1 or 2 => ("⛅", "多云"),
        3 => ("☁️", "阴天"),
        45 or 48 => ("🌫️", "有雾"),
        51 or 53 or 55 => ("🌦️", "毛毛雨"),
        56 or 57 => ("🌧️", "冻毛毛雨"),
        61 or 63 or 65 => ("🌧️", "下雨"),
        66 or 67 => ("🌨️", "冻雨"),
        71 or 73 or 75 or 77 => ("❄️", "降雪"),
        80 or 81 or 82 => ("🌦️", "阵雨"),
        85 or 86 => ("🌨️", "阵雪"),
        95 => ("⛈️", "雷阵雨"),
        96 or 99 => ("⛈️", "雷阵雨伴冰雹"),
        _ => ("🌤️", "未知天气")
    };
}

internal sealed class OpenMeteoResponse
{
    [JsonPropertyName("current")]
    public OpenMeteoCurrent? Current { get; set; }

    [JsonPropertyName("daily")]
    public OpenMeteoDaily? Daily { get; set; }
}

internal sealed class OpenMeteoCurrent
{
    [JsonPropertyName("temperature_2m")]
    public double Temperature2m { get; set; }

    [JsonPropertyName("relative_humidity_2m")]
    public int RelativeHumidity2m { get; set; }

    [JsonPropertyName("apparent_temperature")]
    public double ApparentTemperature { get; set; }

    [JsonPropertyName("weather_code")]
    public int WeatherCode { get; set; }

    [JsonPropertyName("wind_speed_10m")]
    public double WindSpeed10m { get; set; }
}

internal sealed class OpenMeteoDaily
{
    [JsonPropertyName("temperature_2m_max")]
    public List<double>? Temperature2mMax { get; set; }

    [JsonPropertyName("temperature_2m_min")]
    public List<double>? Temperature2mMin { get; set; }
}

internal sealed class NominatimResponse
{
    [JsonPropertyName("address")]
    public NominatimAddress? Address { get; set; }
}

internal sealed class NominatimAddress
{
    [JsonPropertyName("city")]
    public string? City { get; set; }

    [JsonPropertyName("town")]
    public string? Town { get; set; }

    [JsonPropertyName("municipality")]
    public string? Municipality { get; set; }

    [JsonPropertyName("village")]
    public string? Village { get; set; }

    [JsonPropertyName("suburb")]
    public string? Suburb { get; set; }

    [JsonPropertyName("county")]
    public string? County { get; set; }

    [JsonPropertyName("state_district")]
    public string? StateDistrict { get; set; }

    [JsonPropertyName("state")]
    public string? State { get; set; }

    [JsonPropertyName("region")]
    public string? Region { get; set; }

    [JsonPropertyName("country")]
    public string? Country { get; set; }

    [JsonPropertyName("ISO3166-2-lvl4")]
    public string? Iso3166Lvl4 { get; set; }
}

internal sealed class IpWhoIsResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("city")]
    public string? City { get; set; }

    [JsonPropertyName("region")]
    public string? Region { get; set; }

    [JsonPropertyName("country")]
    public string? Country { get; set; }

    [JsonPropertyName("latitude")]
    public double Latitude { get; set; }

    [JsonPropertyName("longitude")]
    public double Longitude { get; set; }
}

internal sealed class BigDataCloudResponse
{
    [JsonPropertyName("city")]
    public string? City { get; set; }

    [JsonPropertyName("locality")]
    public string? Locality { get; set; }

    [JsonPropertyName("principalSubdivision")]
    public string? PrincipalSubdivision { get; set; }

    [JsonPropertyName("countryName")]
    public string? CountryName { get; set; }
}
