using System.Drawing;

namespace HelloWorld;

internal sealed class TrayAppContext : ApplicationContext
{
    private readonly WeatherService _weatherService = new();
    private readonly NotifyIcon _notifyIcon;
    private readonly WeatherPopupForm _popup;
    private readonly System.Windows.Forms.Timer _refreshTimer;

    private static readonly int NormalRefreshMs = (int)TimeSpan.FromMinutes(30).TotalMilliseconds;
    private static readonly int RetryRefreshMs = (int)TimeSpan.FromSeconds(20).TotalMilliseconds;

    private Icon? _currentIcon;
    private bool _isLoading;
    private bool _hasTemperature;

    public TrayAppContext()
    {
        _popup = new WeatherPopupForm();
        _popup.RefreshRequested += async () => await LoadWeatherAsync();
        _popup.QuitRequested += ExitThread;

        _currentIcon = IconRenderer.CreateBadgeIcon("..", Color.FromArgb(56, 189, 248), Color.White);

        _notifyIcon = new NotifyIcon
        {
            Icon = _currentIcon,
            Text = "🌤️ 定位中...",
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right)
            {
                if (_popup.Visible)
                {
                    _popup.HidePopup();
                }
                else
                {
                    _popup.ShowNearCursor();
                }
            }
        };

        // Automatically refresh weather every 30 minutes (matching macOS version)
        _refreshTimer = new System.Windows.Forms.Timer
        {
            Interval = NormalRefreshMs
        };
        _refreshTimer.Tick += async (_, _) => await LoadWeatherAsync();
        _refreshTimer.Start();

        // Kick off initial load on the UI synchronization context
        _ = LoadWeatherAsync();
    }

    private async Task LoadWeatherAsync()
    {
        if (_isLoading)
        {
            return;
        }

        _isLoading = true;
        if (!_hasTemperature)
        {
            SetTrayText("🌤️ 定位中...");
            SetTrayIcon(IconRenderer.CreateBadgeIcon("..", Color.FromArgb(56, 189, 248), Color.White));
        }
        _popup.SetLoadingState(_hasTemperature);

        try
        {
            var (location, weather) = await _weatherService.FetchCurrentCityWeatherAsync();
            var (_, condText) = weather.Condition;
            string tempText = $"{weather.Temperature:0}°C";
            string shortTemp = $"{weather.Temperature:0}°";

            _hasTemperature = true;
            SetTrayText($"{location.City} · {condText} {tempText}");
            SetTrayIcon(IconRenderer.CreateBadgeIcon(
                shortTemp,
                IconRenderer.GetWeatherAccentColor(weather.WeatherCode),
                Color.White));

            _popup.SetWeather(location, weather);

            // If reverse geocoding temporarily fell back to raw coordinates (e.g. right after reboot), retry soon
            _refreshTimer.Interval = LooksLikeCoordinates(location.City) ? RetryRefreshMs : NormalRefreshMs;
        }
        catch (Exception ex)
        {
            SetTrayText($"天气获取失败：{ex.Message}");
            SetTrayIcon(IconRenderer.CreateBadgeIcon("!", Color.FromArgb(239, 68, 68), Color.White));
            _popup.SetError(ex.Message);
            _refreshTimer.Interval = RetryRefreshMs;
        }
        finally
        {
            _isLoading = false;
        }
    }

    private static bool LooksLikeCoordinates(string text)
    {
        var parts = text.Split(',');
        return parts.Length == 2 &&
               double.TryParse(parts[0].Trim(), out _) &&
               double.TryParse(parts[1].Trim(), out _);
    }

    private void SetTrayText(string text)
    {
        // NotifyIcon.Text throws if longer than 63 chars on older WinForms versions (127 max on newer).
        const int maxLen = 63;
        _notifyIcon.Text = text.Length <= maxLen ? text : string.Concat(text.AsSpan(0, maxLen - 1), "…");
    }

    private void SetTrayIcon(Icon nextIcon)
    {
        var previous = _currentIcon;
        _currentIcon = nextIcon;
        _notifyIcon.Icon = nextIcon;
        previous?.Dispose();
    }

    protected override void ExitThreadCore()
    {
        _refreshTimer.Stop();
        _refreshTimer.Dispose();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _popup.Dispose();
        _currentIcon?.Dispose();
        base.ExitThreadCore();
    }
}
