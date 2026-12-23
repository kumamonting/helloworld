using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace HelloWorld;

internal sealed class WeatherPopupForm : Form
{
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;
    private const int HorizontalPadding = 18;
    private const int VerticalPadding = 14;
    private const int PopupWidth = 232;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attr,
        ref int attrValue,
        int attrSize);

    private readonly System.Windows.Forms.Timer _animTimer;
    private readonly List<Particle> _particles = new();
    private readonly Random _rng = new();

    private readonly Font _titleFont;
    private readonly Font _titleEmojiFont;
    private readonly Font _bodyFont;
    private readonly Font _bodyEmojiFont;
    private readonly Font _mutedFont;
    private readonly Font _actionFont;

    private string _summaryText = "正在获取本机定位与天气...";
    private string? _rangeText;
    private string? _feelsLikeText;
    private string? _humidityText;
    private string? _windText;
    private string? _updatedText;
    private bool _refreshEnabled = true;
    private int _weatherCode = 0;
    private bool _hasWeather = false;

    private float _phase;
    private float _lightningAlpha;
    private int _hoveredAction = -1; // 0 = refresh, 1 = quit
    private Rectangle _refreshRect;
    private Rectangle _quitRect;

    public event Action? RefreshRequested;
    public event Action? QuitRequested;

    public WeatherPopupForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Opacity = 0.88; // Soft translucency: weather texture shines through while text stays crisp
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;

        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);

        _titleFont = CreateArtisticTitleFont();
        _titleEmojiFont = new Font("Segoe UI Emoji", 16f, FontStyle.Regular, GraphicsUnit.Point);
        _bodyFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        _bodyEmojiFont = new Font("Segoe UI Emoji", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        _mutedFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point);
        _actionFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);

        _animTimer = new System.Windows.Forms.Timer { Interval = 33 }; // ~30 FPS
        _animTimer.Tick += (_, _) => StepAnimation();

        SeedParticles(0);
        RecalculateLayout();

        Deactivate += (_, _) => HidePopup();
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                HidePopup();
            }
        };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // Subtle drop shadow + tool window (never appears in Alt+Tab)
            cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
            cp.ExStyle |= 0x00000080;    // WS_EX_TOOLWINDOW
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int pref = DwmwcpRound;
            DwmSetWindowAttribute(Handle, DwmwaWindowCornerPreference, ref pref, sizeof(int));
        }
        catch
        {
            // Older OS versions silently skip rounded corners
        }
    }

    public void SetLoadingState(bool hasExistingWeather)
    {
        _refreshEnabled = false;
        if (!hasExistingWeather)
        {
            _summaryText = "正在刷新当前城市天气...";
            _rangeText = null;
            _feelsLikeText = null;
            _humidityText = null;
            _windText = null;
        }
        RecalculateLayout();
        Invalidate();
    }

    public void SetWeather(LocationInfo location, WeatherInfo weather)
    {
        var (emoji, condText) = weather.Condition;
        string tempText = $"{weather.Temperature:0}°C";

        _hasWeather = true;
        _refreshEnabled = true;
        _summaryText = $"{emoji} {location.City} · {condText}  {tempText}";

        _rangeText = (weather.MaxTemp is double maxT && weather.MinTemp is double minT)
            ? $"🌡️ {minT:0}° ~ {maxT:0}°C"
            : null;

        _feelsLikeText = $"🧥 体感 {weather.ApparentTemperature:0}°C";
        _humidityText = $"💧 湿度 {weather.Humidity}%";
        _windText = $"💨 风速 {weather.WindSpeed:F1} km/h";
        _updatedText = $"{location.Source} · 更新于 {DateTime.Now:HH:mm:ss}";

        if (_weatherCode != weather.WeatherCode)
        {
            _weatherCode = weather.WeatherCode;
            SeedParticles(_weatherCode);
        }

        RecalculateLayout();
        Invalidate();
    }

    public void SetError(string message)
    {
        _hasWeather = false;
        _refreshEnabled = true;
        _summaryText = $"⚠️ {message}";
        _rangeText = null;
        _feelsLikeText = null;
        _humidityText = null;
        _windText = null;
        _updatedText = $"更新失败 · {DateTime.Now:HH:mm:ss}";
        RecalculateLayout();
        Invalidate();
    }

    public void ShowNearCursor()
    {
        RecalculateLayout();

        var cursor = Cursor.Position;
        var workArea = Screen.FromPoint(cursor).WorkingArea;

        int x = Math.Clamp(cursor.X - Width / 2, workArea.Left + 8, workArea.Right - Width - 8);
        int y = Math.Clamp(workArea.Bottom - Height - 10, workArea.Top + 8, workArea.Bottom - Height - 8);
        Location = new Point(x, y);

        Show();
        Activate();
        _animTimer.Start();
        Invalidate();
    }

    public void HidePopup()
    {
        _animTimer.Stop();
        _hoveredAction = -1;
        Hide();
    }

    private void RecalculateLayout()
    {
        int y = VerticalPadding;
        // Title row: Hello World! 😄 (16pt artistic bold)
        y += 38;
        // Separator 1
        y += 12;

        // Weather detail lines (each on its own line)
        y += MeasureBodyLineHeight(_summaryText);
        if (!string.IsNullOrEmpty(_rangeText)) y += 26;
        if (!string.IsNullOrEmpty(_feelsLikeText)) y += 26;
        if (!string.IsNullOrEmpty(_humidityText)) y += 26;
        if (!string.IsNullOrEmpty(_windText)) y += 26;

        // Separator 2
        y += 14;

        // Updated timestamp placed below separator 2, adjacent to Refresh
        if (!string.IsNullOrEmpty(_updatedText))
        {
            y += 22;
        }

        // Action rows (aligned flush and spaced consistently with weather lines above)
        _refreshRect = new Rectangle(HorizontalPadding, y, PopupWidth - HorizontalPadding * 2, 26);
        y += 26;
        _quitRect = new Rectangle(HorizontalPadding, y, PopupWidth - HorizontalPadding * 2, 26);
        y += 26 + VerticalPadding - 4;

        Size = new Size(PopupWidth, y);
    }

    private int MeasureBodyLineHeight(string text)
    {
        int maxTextWidth = PopupWidth - HorizontalPadding * 2;
        var size = TextRenderer.MeasureText(
            text,
            _bodyFont,
            new Size(maxTextWidth, 200),
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
        return Math.Max(26, size.Height + 6);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int next = -1;
        if (_refreshEnabled && _refreshRect.Contains(e.Location)) next = 0;
        else if (_quitRect.Contains(e.Location)) next = 1;

        if (next != _hoveredAction)
        {
            _hoveredAction = next;
            Cursor = next >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoveredAction != -1)
        {
            _hoveredAction = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;

        if (_refreshEnabled && _refreshRect.Contains(e.Location))
        {
            RefreshRequested?.Invoke();
        }
        else if (_quitRect.Contains(e.Location))
        {
            HidePopup();
            QuitRequested?.Invoke();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        var palette = GetThemePalette(_weatherCode, _hasWeather);
        var bounds = new Rectangle(0, 0, Width, Height);

        // 1. Weather gradient backdrop
        using (var bgBrush = new LinearGradientBrush(bounds, palette.TopBg, palette.BottomBg, LinearGradientMode.Vertical))
        {
            g.FillRectangle(bgBrush, bounds);
        }

        // 2. Animated weather texture
        DrawWeatherAnimation(g, palette);

        // 3. Subtle border
        using (var borderPen = new Pen(palette.Border, 1f))
        {
            g.DrawRectangle(borderPen, 0, 0, Width - 1, Height - 1);
        }

        // 4. Content layout
        int y = VerticalPadding;
        DrawTitle(g, palette, ref y);
        DrawSeparator(g, palette.Separator, ref y);

        // Weather lines (each on its own line)
        DrawWrappedLine(g, _summaryText, _bodyFont, palette.PrimaryText, ref y);
        if (!string.IsNullOrEmpty(_rangeText)) DrawEmojiLine(g, _rangeText, palette.PrimaryText, ref y);
        if (!string.IsNullOrEmpty(_feelsLikeText)) DrawEmojiLine(g, _feelsLikeText, palette.PrimaryText, ref y);
        if (!string.IsNullOrEmpty(_humidityText)) DrawEmojiLine(g, _humidityText, palette.PrimaryText, ref y);
        if (!string.IsNullOrEmpty(_windText)) DrawEmojiLine(g, _windText, palette.PrimaryText, ref y);

        // Separator 2
        y += 4;
        DrawSeparator(g, palette.Separator, ref y);

        // Location source + updated timestamp directly below Separator 2, next to Refresh
        if (!string.IsNullOrEmpty(_updatedText))
        {
            using var mutedBrush = new SolidBrush(palette.MutedText);
            g.DrawString(_updatedText, _mutedFont, mutedBrush, new PointF(HorizontalPadding, y));
            y += 22;
        }

        // Action rows
        DrawActionRow(
            g,
            _refreshRect,
            "刷新天气",
            _hoveredAction == 0,
            _refreshEnabled ? palette.PrimaryText : palette.MutedText,
            palette.HoverBg);

        DrawActionRow(
            g,
            _quitRect,
            "退出",
            _hoveredAction == 1,
            palette.PrimaryText,
            palette.HoverBg);
    }

    private void DrawTitle(Graphics g, ThemePalette palette, ref int y)
    {
        const string title = "Hello World!";
        const string emoji = "😘";

        using var brush = new SolidBrush(palette.PrimaryText);
        var titleSize = g.MeasureString(title, _titleFont, new PointF(0, 0), StringFormat.GenericTypographic);
        g.DrawString(title, _titleFont, brush, new PointF(HorizontalPadding, y), StringFormat.GenericTypographic);

        // Place emoji tightly beside the 16pt title
        float emojiX = HorizontalPadding + titleSize.Width + 5f;
        float emojiY = y + 3f;
        g.DrawString(emoji, _titleEmojiFont, brush, new PointF(emojiX, emojiY), StringFormat.GenericTypographic);

        y += 38;
    }

    private void DrawSeparator(Graphics g, Color color, ref int y)
    {
        y += 4;
        using var pen = new Pen(color, 1f);
        g.DrawLine(pen, HorizontalPadding, y, Width - HorizontalPadding, y);
        y += 8;
    }

    private void DrawWrappedLine(Graphics g, string text, Font font, Color color, ref int y)
    {
        int maxTextWidth = Width - HorizontalPadding * 2;
        var rect = new Rectangle(HorizontalPadding, y, maxTextWidth, 200);
        TextRenderer.DrawText(
            g,
            text,
            font,
            rect,
            color,
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
        var measured = TextRenderer.MeasureText(
            text,
            font,
            new Size(maxTextWidth, 200),
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
        y += Math.Max(26, measured.Height + 6);
    }

    private void DrawEmojiLine(Graphics g, string line, Color color, ref int y)
    {
        int spaceIdx = line.IndexOf(' ');
        if (spaceIdx > 0)
        {
            string emoji = line[..spaceIdx];
            string rest = line[(spaceIdx + 1)..];
            using var brush = new SolidBrush(color);
            g.DrawString(emoji, _bodyEmojiFont, brush, new PointF(HorizontalPadding, y + 1f), StringFormat.GenericTypographic);
            g.DrawString(rest, _bodyFont, brush, new PointF(HorizontalPadding + 22f, y + 1f), StringFormat.GenericTypographic);
        }
        else
        {
            using var brush = new SolidBrush(color);
            g.DrawString(line, _bodyFont, brush, new PointF(HorizontalPadding, y + 1f), StringFormat.GenericTypographic);
        }

        y += 26;
    }

    private void DrawActionRow(Graphics g, Rectangle rect, string text, bool hovered, Color textColor, Color hoverBg)
    {
        if (hovered)
        {
            using var path = CreateRoundedRect(rect, 5);
            using var hoverBrush = new SolidBrush(hoverBg);
            g.FillPath(hoverBrush, path);
        }

        using var textBrush = new SolidBrush(textColor);
        var format = new StringFormat { LineAlignment = StringAlignment.Center };
        var textRect = new RectangleF(rect.X, rect.Y, rect.Width, rect.Height);
        g.DrawString(text, _actionFont, textBrush, textRect, format);
    }

    private void StepAnimation()
    {
        _phase += 0.045f;
        var kind = GetWeatherKind(_weatherCode);

        for (int i = 0; i < _particles.Count; i++)
        {
            var p = _particles[i];
            switch (kind)
            {
                case WeatherKind.Sunny:
                    p.Y -= p.Speed * 0.25f;
                    p.X += (float)Math.Sin(_phase + p.Offset) * 0.25f;
                    if (p.Y < -10) { p.Y = Height + 10; p.X = _rng.Next(0, Width); }
                    break;

                case WeatherKind.Cloudy:
                case WeatherKind.Fog:
                    p.X += p.Speed * 0.35f;
                    if (p.X - p.Size > Width + 20) { p.X = -p.Size - 20; p.Y = _rng.Next(8, Math.Max(40, Height - 40)); }
                    break;

                case WeatherKind.Rain:
                case WeatherKind.Storm:
                    p.Y += p.Speed * 3.8f;
                    p.X -= p.Speed * 0.85f;
                    if (p.Y > Height + 16) { p.Y = -_rng.Next(10, 40); p.X = _rng.Next(0, Width + 50); }
                    break;

                case WeatherKind.Snow:
                    p.Y += p.Speed * 0.7f;
                    p.X += (float)Math.Sin(_phase * 1.3f + p.Offset) * 0.45f;
                    if (p.Y > Height + 10) { p.Y = -10; p.X = _rng.Next(0, Width); }
                    break;
            }
            _particles[i] = p;
        }

        if (kind == WeatherKind.Storm)
        {
            if (_lightningAlpha > 0f)
            {
                _lightningAlpha = Math.Max(0f, _lightningAlpha - 0.045f);
            }
            else if (_rng.NextDouble() < 0.008)
            {
                _lightningAlpha = 0.28f;
            }
        }
        else
        {
            _lightningAlpha = 0f;
        }

        Invalidate();
    }

    private void DrawWeatherAnimation(Graphics g, ThemePalette palette)
    {
        var kind = GetWeatherKind(_weatherCode);
        switch (kind)
        {
            case WeatherKind.Sunny:
                {
                    // Warm glowing sun halo + slowly rotating rays in top-right corner
                    var center = new PointF(Width - 36f, 34f);
                    float pulse = 1f + (float)Math.Sin(_phase) * 0.06f;

                    using (var haloBrush = new SolidBrush(Color.FromArgb(46, 251, 191, 36)))
                    {
                        float r = 56f * pulse;
                        g.FillEllipse(haloBrush, center.X - r, center.Y - r, r * 2, r * 2);
                    }
                    using (var rayPen = new Pen(Color.FromArgb(34, 245, 158, 11), 2.5f))
                    {
                        for (int i = 0; i < 10; i++)
                        {
                            double angle = (_phase * 0.22) + i * (Math.PI * 2 / 10);
                            float x1 = center.X + (float)Math.Cos(angle) * 32f;
                            float y1 = center.Y + (float)Math.Sin(angle) * 32f;
                            float x2 = center.X + (float)Math.Cos(angle) * (72f * pulse);
                            float y2 = center.Y + (float)Math.Sin(angle) * (72f * pulse);
                            g.DrawLine(rayPen, x1, y1, x2, y2);
                        }
                    }
                    foreach (var p in _particles)
                    {
                        using var moteBrush = new SolidBrush(Color.FromArgb(55, 251, 191, 36));
                        g.FillEllipse(moteBrush, p.X, p.Y, p.Size, p.Size);
                    }
                    break;
                }

            case WeatherKind.Cloudy:
                foreach (var p in _particles)
                {
                    DrawSoftCloud(g, p.X, p.Y, p.Size, Color.FromArgb(48, 255, 255, 255));
                }
                break;

            case WeatherKind.Fog:
                foreach (var p in _particles)
                {
                    using var fogBrush = new SolidBrush(Color.FromArgb(42, 255, 255, 255));
                    g.FillEllipse(fogBrush, p.X - p.Size * 0.7f, p.Y, p.Size * 1.9f, 22f);
                }
                break;

            case WeatherKind.Rain:
            case WeatherKind.Storm:
                using (var rainPen = new Pen(Color.FromArgb(95, 147, 197, 253), 1.4f))
                {
                    foreach (var p in _particles)
                    {
                        g.DrawLine(rainPen, p.X, p.Y, p.X - 3.5f, p.Y + p.Size);
                    }
                }
                if (_lightningAlpha > 0f)
                {
                    int alpha = Math.Clamp((int)(_lightningAlpha * 255), 0, 255);
                    using var flashBrush = new SolidBrush(Color.FromArgb(alpha, 254, 249, 195));
                    g.FillRectangle(flashBrush, 0, 0, Width, Height);
                }
                break;

            case WeatherKind.Snow:
                foreach (var p in _particles)
                {
                    using var snowBrush = new SolidBrush(Color.FromArgb(140, 255, 255, 255));
                    g.FillEllipse(snowBrush, p.X, p.Y, p.Size, p.Size);
                }
                break;
        }
    }

    private static void DrawSoftCloud(Graphics g, float x, float y, float size, Color color)
    {
        using var brush = new SolidBrush(color);
        g.FillEllipse(brush, x, y, size, size * 0.42f);
        g.FillEllipse(brush, x + size * 0.22f, y - size * 0.14f, size * 0.56f, size * 0.44f);
        g.FillEllipse(brush, x + size * 0.45f, y - size * 0.04f, size * 0.48f, size * 0.36f);
    }

    private void SeedParticles(int code)
    {
        _particles.Clear();
        var kind = GetWeatherKind(code);
        int count = kind switch
        {
            WeatherKind.Sunny => 12,
            WeatherKind.Cloudy => 5,
            WeatherKind.Fog => 7,
            WeatherKind.Rain => 28,
            WeatherKind.Storm => 36,
            WeatherKind.Snow => 24,
            _ => 8
        };

        for (int i = 0; i < count; i++)
        {
            _particles.Add(new Particle
            {
                X = _rng.Next(0, PopupWidth),
                Y = _rng.Next(0, 260),
                Size = kind switch
                {
                    WeatherKind.Sunny => (float)(3 + _rng.NextDouble() * 5),
                    WeatherKind.Cloudy => (float)(64 + _rng.NextDouble() * 52),
                    WeatherKind.Fog => (float)(90 + _rng.NextDouble() * 80),
                    WeatherKind.Rain or WeatherKind.Storm => (float)(11 + _rng.NextDouble() * 12),
                    WeatherKind.Snow => (float)(3 + _rng.NextDouble() * 4.5),
                    _ => 4f
                },
                Speed = (float)(1.0 + _rng.NextDouble() * 1.4),
                Offset = (float)(_rng.NextDouble() * Math.PI * 2)
            });
        }
    }

    private static WeatherKind GetWeatherKind(int code) => code switch
    {
        0 => WeatherKind.Sunny,
        1 or 2 or 3 => WeatherKind.Cloudy,
        45 or 48 => WeatherKind.Fog,
        51 or 53 or 55 or 56 or 57 or 61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => WeatherKind.Rain,
        71 or 73 or 75 or 77 or 85 or 86 => WeatherKind.Snow,
        95 or 96 or 99 => WeatherKind.Storm,
        _ => WeatherKind.Cloudy
    };

    private static ThemePalette GetThemePalette(int code, bool hasWeather)
    {
        if (!hasWeather)
        {
            return new ThemePalette(
                TopBg: Color.FromArgb(241, 245, 249),
                BottomBg: Color.FromArgb(226, 232, 240),
                PrimaryText: Color.FromArgb(30, 41, 59),
                MutedText: Color.FromArgb(100, 116, 139),
                Separator: Color.FromArgb(55, 100, 116, 139),
                HoverBg: Color.FromArgb(30, 15, 23, 42),
                Border: Color.FromArgb(80, 148, 163, 184));
        }

        return GetWeatherKind(code) switch
        {
            WeatherKind.Sunny => new ThemePalette(
                TopBg: Color.FromArgb(255, 249, 230),
                BottomBg: Color.FromArgb(224, 242, 254),
                PrimaryText: Color.FromArgb(30, 41, 59),
                MutedText: Color.FromArgb(100, 116, 139),
                Separator: Color.FromArgb(55, 180, 130, 60),
                HoverBg: Color.FromArgb(28, 245, 158, 11),
                Border: Color.FromArgb(90, 217, 170, 90)),

            WeatherKind.Rain => new ThemePalette(
                TopBg: Color.FromArgb(30, 41, 59),
                BottomBg: Color.FromArgb(15, 23, 42),
                PrimaryText: Color.FromArgb(248, 250, 252),
                MutedText: Color.FromArgb(148, 163, 184),
                Separator: Color.FromArgb(65, 148, 163, 184),
                HoverBg: Color.FromArgb(40, 255, 255, 255),
                Border: Color.FromArgb(80, 148, 163, 184)),

            WeatherKind.Storm => new ThemePalette(
                TopBg: Color.FromArgb(30, 27, 75),
                BottomBg: Color.FromArgb(15, 23, 42),
                PrimaryText: Color.FromArgb(248, 250, 252),
                MutedText: Color.FromArgb(165, 180, 252),
                Separator: Color.FromArgb(70, 165, 180, 252),
                HoverBg: Color.FromArgb(40, 255, 255, 255),
                Border: Color.FromArgb(90, 129, 140, 248)),

            WeatherKind.Snow => new ThemePalette(
                TopBg: Color.FromArgb(224, 242, 254),
                BottomBg: Color.FromArgb(203, 213, 225),
                PrimaryText: Color.FromArgb(15, 23, 42),
                MutedText: Color.FromArgb(71, 85, 105),
                Separator: Color.FromArgb(60, 71, 85, 105),
                HoverBg: Color.FromArgb(35, 255, 255, 255),
                Border: Color.FromArgb(100, 148, 163, 184)),

            _ => new ThemePalette( // Cloudy / Fog
                TopBg: Color.FromArgb(226, 232, 240),
                BottomBg: Color.FromArgb(203, 213, 225),
                PrimaryText: Color.FromArgb(30, 41, 59),
                MutedText: Color.FromArgb(71, 85, 105),
                Separator: Color.FromArgb(60, 100, 116, 139),
                HoverBg: Color.FromArgb(30, 15, 23, 42),
                Border: Color.FromArgb(90, 148, 163, 184))
        };
    }

    private static Font CreateArtisticTitleFont()
    {
        string[] candidates = ["Segoe Print", "Segoe Script", "Georgia"];
        foreach (var familyName in candidates)
        {
            try
            {
                using var probe = new FontFamily(familyName);
                if (probe.IsStyleAvailable(FontStyle.Bold))
                {
                    return new Font(familyName, 16f, FontStyle.Bold, GraphicsUnit.Point);
                }
            }
            catch
            {
                // Font family not installed on this system; try next candidate
            }
        }
        return new Font(FontFamily.GenericSerif, 16f, FontStyle.Bold | FontStyle.Italic, GraphicsUnit.Point);
    }

    private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
    {
        int diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _animTimer.Stop();
            _animTimer.Dispose();
            _titleFont.Dispose();
            _titleEmojiFont.Dispose();
            _bodyFont.Dispose();
            _bodyEmojiFont.Dispose();
            _mutedFont.Dispose();
            _actionFont.Dispose();
        }
        base.Dispose(disposing);
    }

    private enum WeatherKind { Sunny, Cloudy, Fog, Rain, Snow, Storm }

    private struct Particle
    {
        public float X;
        public float Y;
        public float Size;
        public float Speed;
        public float Offset;
    }

    private sealed record ThemePalette(
        Color TopBg,
        Color BottomBg,
        Color PrimaryText,
        Color MutedText,
        Color Separator,
        Color HoverBg,
        Color Border);
}
