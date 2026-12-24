using System.Drawing;
using System.Reflection;

namespace HelloWorld;

internal static class EmojiStore
{
    private static readonly Dictionary<string, Image?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static Image? Get(string name)
    {
        if (Cache.TryGetValue(name, out var cached))
        {
            return cached;
        }

        var assembly = Assembly.GetExecutingAssembly();
        string resourceName = $"HelloWorld.assets.emoji.{name}.png";
        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            Cache[name] = null;
            return null;
        }

        // Copy stream into a persistent MemoryStream so Bitmap stays valid for process lifetime
        var memory = new MemoryStream();
        stream.CopyTo(memory);
        memory.Position = 0;

        var image = Image.FromStream(memory);
        Cache[name] = image;
        return image;
    }

    public static string GetWeatherEmojiName(int weatherCode) => weatherCode switch
    {
        0 => "sun",
        1 or 2 => "sun_behind_cloud",
        3 => "cloud",
        45 or 48 => "fog",
        51 or 53 or 55 => "sun_behind_rain_cloud",
        56 or 57 => "cloud_with_rain",
        61 or 63 or 65 => "cloud_with_rain",
        66 or 67 => "cloud_with_snow",
        71 or 73 or 75 or 77 => "snowflake",
        80 or 81 or 82 => "sun_behind_rain_cloud",
        85 or 86 => "cloud_with_snow",
        95 or 96 or 99 => "cloud_with_lightning_and_rain",
        _ => "sun_behind_small_cloud"
    };
}
