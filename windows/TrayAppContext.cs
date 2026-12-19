using System.Drawing;
using System.Runtime.InteropServices;

namespace HelloWorld;

internal sealed class TrayAppContext : ApplicationContext
{
    private readonly WeatherService _weatherService = new();
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _greetingItem;
    private readonly ToolStripMenuItem _summaryItem;
    private readonly ToolStripMenuItem _rangeItem;
    private readonly ToolStripMenuItem _metricsItem;
    private readonly ToolStripMenuItem _updatedItem;
    private readonly ToolStripMenuItem _refreshItem;
    private readonly System.Windows.Forms.Timer _refreshTimer;

    private static readonly int NormalRefreshMs = (int)TimeSpan.FromMinutes(30).TotalMilliseconds;
    private static readonly int RetryRefreshMs = (int)TimeSpan.FromSeconds(20).TotalMilliseconds;

    private Icon? _currentIcon;
    private bool _isLoading;
    private bool _hasTemperature;

    public TrayAppContext()
    {
        _menu = new ContextMenuStrip
        {
            Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular),
            ShowImageMargin = false
        };

        _greetingItem = new ToolStripMenuItem("hello world! 😄") { Enabled = false };
        _summaryItem = new ToolStripMenuItem("正在获取本机定位与天气...") { Enabled = false };
        _rangeItem = new ToolStripMenuItem(string.Empty) { Enabled = false, Visible = false };
        _metricsItem = new ToolStripMenuItem(string.Empty) { Enabled = false, Visible = false };
        _updatedItem = new ToolStripMenuItem(string.Empty) { Enabled = false, Visible = false };

        _refreshItem = new ToolStripMenuItem("刷新天气", null, async (_, _) => await LoadWeatherAsync());
        var quitItem = new ToolStripMenuItem("退出 HelloWorld", null, (_, _) => ExitThread());

        _menu.Items.Add(_greetingItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_summaryItem);
        _menu.Items.Add(_rangeItem);
        _menu.Items.Add(_metricsItem);
        _menu.Items.Add(_updatedItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_refreshItem);
        _menu.Items.Add(quitItem);

        _currentIcon = IconRenderer.CreateBadgeIcon("..", Color.FromArgb(56, 189, 248), Color.White);

        _notifyIcon = new NotifyIcon
        {
            Icon = _currentIcon,
            Text = "🌤️ 定位中...",
            ContextMenuStrip = _menu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ShowMenuAtCursor();
            }
        };

        // Automatically refresh weather every 30 minutes (matching macOS version)
        _refreshTimer = new System.Windows.Forms.Timer
        {
            Interval = (int)TimeSpan.FromMinutes(30).TotalMilliseconds
        };
        _refreshTimer.Tick += async (_, _) => await LoadWeatherAsync();
        _refreshTimer.Start();

        // Kick off initial load on the UI synchronization context
        _ = LoadWeatherAsync();
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private void ShowMenuAtCursor()
    {
        if (_menu.Handle != IntPtr.Zero)
        {
            SetForegroundWindow(_menu.Handle);
        }
        _menu.Show(Cursor.Position);
    }

    private async Task LoadWeatherAsync()
    {
        if (_isLoading)
        {
            return;
        }

        _isLoading = true;
        _refreshItem.Enabled = false;
        if (!_hasTemperature)
        {
            SetTrayText("🌤️ 定位中...");
            SetTrayIcon(IconRenderer.CreateBadgeIcon("..", Color.FromArgb(56, 189, 248), Color.White));
        }
        _summaryItem.Text = "正在刷新当前城市天气...";

        try
        {
            var (location, weather) = await _weatherService.FetchCurrentCityWeatherAsync();
            var (emoji, condText) = weather.Condition;
            string tempText = $"{weather.Temperature:0}°C";
            string shortTemp = $"{weather.Temperature:0}°";

            _hasTemperature = true;
            SetTrayText($"{location.City} · {condText} {tempText}");
            SetTrayIcon(IconRenderer.CreateBadgeIcon(
                shortTemp,
                IconRenderer.GetWeatherAccentColor(weather.WeatherCode),
                Color.White));

            _summaryItem.Text = $"{emoji} {location.City} · {condText}  {tempText}";

            if (weather.MaxTemp is double maxT && weather.MinTemp is double minT)
            {
                _rangeItem.Text = $"今日 {minT:0}° ~ {maxT:0}°C  |  体感 {weather.ApparentTemperature:0}°C";
            }
            else
            {
                _rangeItem.Text = $"体感温度 {weather.ApparentTemperature:0}°C";
            }
            _rangeItem.Visible = true;

            _metricsItem.Text = $"湿度 {weather.Humidity}%  |  风速 {weather.WindSpeed:F1} km/h";
            _metricsItem.Visible = true;

            _updatedItem.Text = $"{location.Source} · 更新于 {DateTime.Now:HH:mm:ss}";
            _updatedItem.Visible = true;

            // If reverse geocoding temporarily fell back to raw coordinates (e.g. right after reboot), retry soon
            _refreshTimer.Interval = LooksLikeCoordinates(location.City) ? RetryRefreshMs : NormalRefreshMs;
        }
        catch (Exception ex)
        {
            SetTrayText($"天气获取失败：{ex.Message}");
            SetTrayIcon(IconRenderer.CreateBadgeIcon("!", Color.FromArgb(239, 68, 68), Color.White));
            _summaryItem.Text = $"⚠️ {ex.Message}";
            _rangeItem.Visible = false;
            _metricsItem.Visible = false;
            _updatedItem.Visible = false;
            _refreshTimer.Interval = RetryRefreshMs;
        }
        finally
        {
            _isLoading = false;
            _refreshItem.Enabled = true;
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
        _menu.Dispose();
        _currentIcon?.Dispose();
        base.ExitThreadCore();
    }
}
