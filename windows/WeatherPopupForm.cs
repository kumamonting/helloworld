using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace HelloWorld;

internal sealed class WeatherPopupForm : Form
{
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;

    // Base layout constants in 96-DPI logical pixels (scaled by DeviceDpi / 96f)
    private const float BasePadX = 18f;
    private const float BasePadY = 14f;
    private const float BaseMinWidth = 236f;
    private const float BaseTitleEmojiSize = 22f;
    private const float BaseTitleEmojiGap = 6f;
    private const float BaseBodyIconSize = 17f;
    private const float BaseBodyIconGap = 7f;
    private const float BaseRowHeight = 25f;
    private const float BaseActionRowHeight = 25f;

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
    private readonly Font _bodyFont;
    private readonly Font _mutedFont;
    private readonly Font _actionFont;

    private string _summaryEmojiName = "sun_behind_small_cloud";
    private string _summaryText = "正在获取本机定位与天气...";
    private string? _rangeText;
    private string? _feelsLikeText;
    private string? _humidityText;
    private string? _windText;
    private string? _updatedText;
    private bool _refreshEnabled = true;
    private int _weatherCode = 0;
    private bool _hasWeather = false;

    private float _dpiScale = 1f;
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
        _bodyFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        _mutedFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point);
        _actionFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);

        _animTimer = new System.Windows.Forms.Timer { Interval = 33 }; // ~30 FPS
        _animTimer.Tick += (_, _) => StepAnimation();

        UpdateDpiScale();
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

    private int S(float logical) => (int)Math.Round(logical * _dpiScale);
    private float Sf(float logical) => logical * _dpiScale;

    private void UpdateDpiScale()
    {
        int dpi = DeviceDpi > 0 ? DeviceDpi : 96;
        _dpiScale = Math.Clamp(dpi / 96f, 1f, 3f);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        UpdateDpiScale();
        SeedParticles(_weatherCode);
        RecalculateLayout();
        Invalidate();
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
        UpdateDpiScale();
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
            _summaryEmojiName = "sun_behind_small_cloud";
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
        var (_, condText) = weather.Condition;
        string tempText = $"{weather.Temperature:0}°C";

        _hasWeather = true;
        _refreshEnabled = true;
        _summaryEmojiName = EmojiStore.GetWeatherEmojiName(weather.WeatherCode);
        _summaryText = $"{location.City} · {condText}  {tempText}";

        _rangeText = (weather.MaxTemp is double maxT && weather.MinTemp is double minT)
            ? $"{minT:0}° ~ {maxT:0}°C"
            : null;

        _feelsLikeText = $"体感 {weather.ApparentTemperature:0}°C";
        _humidityText = $"湿度 {weather.Humidity}%";
        _windText = $"风速 {weather.WindSpeed:F1} km/h";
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
        _summaryEmojiName = "warning";
        _summaryText = message;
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
        UpdateDpiScale();
        RecalculateLayout();

        var cursor = Cursor.Position;
        var workArea = Screen.FromPoint(cursor).WorkingArea;

        int margin = S(8);
        int x = Math.Clamp(cursor.X - Width / 2, workArea.Left + margin, workArea.Right - Width - margin);
        int y = Math.Clamp(workArea.Bottom - Height - S(10), workArea.Top + margin, workArea.Bottom - Height - margin);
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
        UpdateDpiScale();
        int padX = S(BasePadX);
        int padY = S(BasePadY);
        int iconArea = S(BaseBodyIconSize + BaseBodyIconGap);
        int rowH = S(BaseRowHeight);
        int actionH = S(BaseActionRowHeight);

        using var g = CreateGraphics();
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        // Measure the real rendered width of EVERY line so nothing is ever clipped at any DPI (100%–200%)
        float titleWidth = MeasureGdiTextWidth(g, "Hello World!", _titleFont) + Sf(BaseTitleEmojiGap) + Sf(BaseTitleEmojiSize);
        float maxContentW = titleWidth;

        // Allow long error messages to wrap around ~340 logical px max, while keeping normal city names on ONE line
        float maxAllowedTextW = Sf(340f);
        float summarySingleW = iconArea + MeasureSingleLineWidth(g, _summaryText, _bodyFont);
        maxContentW = Math.Max(maxContentW, Math.Min(summarySingleW, maxAllowedTextW));

        if (!string.IsNullOrEmpty(_rangeText))
            maxContentW = Math.Max(maxContentW, iconArea + MeasureSingleLineWidth(g, _rangeText, _bodyFont));
        if (!string.IsNullOrEmpty(_feelsLikeText))
            maxContentW = Math.Max(maxContentW, iconArea + MeasureSingleLineWidth(g, _feelsLikeText, _bodyFont));
        if (!string.IsNullOrEmpty(_humidityText))
            maxContentW = Math.Max(maxContentW, iconArea + MeasureSingleLineWidth(g, _humidityText, _bodyFont));
        if (!string.IsNullOrEmpty(_windText))
            maxContentW = Math.Max(maxContentW, iconArea + MeasureSingleLineWidth(g, _windText, _bodyFont));
        if (!string.IsNullOrEmpty(_updatedText))
            maxContentW = Math.Max(maxContentW, MeasureSingleLineWidth(g, _updatedText, _mutedFont));

        maxContentW = Math.Max(maxContentW, MeasureSingleLineWidth(g, "刷新天气", _actionFont));
        maxContentW = Math.Max(maxContentW, MeasureSingleLineWidth(g, "退出", _actionFont));

        int popupW = Math.Max(S(BaseMinWidth), (int)Math.Ceiling(maxContentW) + padX * 2 + S(6));

        int y = padY;
        // Title row: measure true title height so descenders never touch the first separator
        int titleH = (int)Math.Ceiling(Math.Max(
            g.MeasureString("Hello World!", _titleFont, new PointF(0, 0), StringFormat.GenericTypographic).Height,
            Sf(BaseTitleEmojiSize)));
        y += titleH + S(6);

        // Separator 1
        y += S(12);

        // Summary line height (wraps gracefully only for very long error messages)
        int maxSummaryTextW = popupW - padX * 2 - iconArea;
        var summaryMeasured = TextRenderer.MeasureText(
            g,
            _summaryText,
            _bodyFont,
            new Size(Math.Max(40, maxSummaryTextW), 400),
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
        y += Math.Max(rowH, summaryMeasured.Height + S(6));

        if (!string.IsNullOrEmpty(_rangeText)) y += rowH;
        if (!string.IsNullOrEmpty(_feelsLikeText)) y += rowH;
        if (!string.IsNullOrEmpty(_humidityText)) y += rowH;
        if (!string.IsNullOrEmpty(_windText)) y += rowH;

        // Separator 2
        y += S(14);

        // Updated timestamp placed below separator 2, adjacent to Refresh
        if (!string.IsNullOrEmpty(_updatedText))
        {
            int updatedH = (int)Math.Ceiling(MeasureSingleLineHeight(g, _updatedText, _mutedFont));
            y += Math.Max(S(21), updatedH + S(5));
        }

        // Action rows (aligned flush and spaced consistently with weather lines above)
        _refreshRect = new Rectangle(padX, y, popupW - padX * 2, actionH);
        y += actionH + S(2);
        _quitRect = new Rectangle(padX, y, popupW - padX * 2, actionH);
        y += actionH + padY - S(2);

        Size = new Size(popupW, y);
    }

    private static float MeasureGdiTextWidth(Graphics g, string text, Font font)
    {
        return g.MeasureString(text, font, new PointF(0, 0), StringFormat.GenericTypographic).Width;
    }

    private static float MeasureSingleLineWidth(Graphics g, string text, Font font)
    {
        return TextRenderer.MeasureText(
            g,
            text,
            font,
            new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
    }

    private static float MeasureSingleLineHeight(Graphics g, string text, Font font)
    {
        return TextRenderer.MeasureText(
            g,
            text,
            font,
            new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Height;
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
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        var palette = GetThemePalette(_weatherCode, _hasWeather);
        var bounds = new Rectangle(0, 0, Width, Height);

        // 1. Weather gradient backdrop
        using (var bgBrush = new LinearGradientBrush(bounds, palette.TopBg, palette.BottomBg, LinearGradientMode.Vertical))
        {
            g.FillRectangle(bgBrush, bounds);
        }

        // 2. Animated weather texture
        DrawWeatherAnimation(g);

        // 3. Subtle border
        using (var borderPen = new Pen(palette.Border, 1f))
        {
            g.DrawRectangle(borderPen, 0, 0, Width - 1, Height - 1);
        }

        int padX = S(BasePadX);
        int y = S(BasePadY);

        // 4. Title row: "Hello World!" (Segoe Print Bold 16pt) + 3D color Fluent 😘
        DrawTitle(g, palette, padX, ref y);
        DrawSeparator(g, palette.Separator, padX, ref y);

        // 5. Weather lines (each with 3D color Fluent emoji + crisp aligned text)
        DrawIconSummaryRow(g, _summaryEmojiName, _summaryText, palette.PrimaryText, padX, ref y);
        if (!string.IsNullOrEmpty(_rangeText)) DrawIconDetailRow(g, "thermometer", _rangeText, palette.PrimaryText, padX, ref y);
        if (!string.IsNullOrEmpty(_feelsLikeText)) DrawIconDetailRow(g, "coat", _feelsLikeText, palette.PrimaryText, padX, ref y);
        if (!string.IsNullOrEmpty(_humidityText)) DrawIconDetailRow(g, "droplet", _humidityText, palette.PrimaryText, padX, ref y);
        if (!string.IsNullOrEmpty(_windText)) DrawIconDetailRow(g, "wind", _windText, palette.PrimaryText, padX, ref y);

        // 6. Separator 2
        y += S(2);
        DrawSeparator(g, palette.Separator, padX, ref y);

        // 7. Location source + updated timestamp directly below Separator 2, next to Refresh
        if (!string.IsNullOrEmpty(_updatedText))
        {
            TextRenderer.DrawText(
                g,
                _updatedText,
                _mutedFont,
                new Point(padX, y),
                palette.MutedText,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            int updatedH = (int)Math.Ceiling(MeasureSingleLineHeight(g, _updatedText, _mutedFont));
            y += Math.Max(S(21), updatedH + S(5));
        }

        // 8. Action rows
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

    private void DrawTitle(Graphics g, ThemePalette palette, int padX, ref int y)
    {
        const string title = "Hello World!";
        var titleSize = g.MeasureString(title, _titleFont, new PointF(0, 0), StringFormat.GenericTypographic);
        float emojiSize = Sf(BaseTitleEmojiSize);
        float rowH = Math.Max(titleSize.Height, emojiSize);

        using var brush = new SolidBrush(palette.PrimaryText);
        float titleY = y + (rowH - titleSize.Height) / 2f;
        g.DrawString(title, _titleFont, brush, new PointF(padX, titleY), StringFormat.GenericTypographic);

        float emojiX = padX + titleSize.Width + Sf(BaseTitleEmojiGap);
        float emojiY = y + (rowH - emojiSize) / 2f;
        var kissImage = EmojiStore.Get("kiss");
        if (kissImage is not null)
        {
            g.DrawImage(kissImage, new RectangleF(emojiX, emojiY, emojiSize, emojiSize));
        }

        y += (int)Math.Ceiling(rowH) + S(6);
    }

    private void DrawSeparator(Graphics g, Color color, int padX, ref int y)
    {
        y += S(4);
        using var pen = new Pen(color, Math.Max(1f, _dpiScale * 0.8f));
        g.DrawLine(pen, padX, y, Width - padX, y);
        y += S(8);
    }

    private void DrawIconSummaryRow(Graphics g, string emojiName, string text, Color color, int padX, ref int y)
    {
        int iconSize = S(BaseBodyIconSize);
        int iconGap = S(BaseBodyIconGap);
        int textX = padX + iconSize + iconGap;
        int maxTextW = Math.Max(40, Width - padX - textX);
        int rowH = S(BaseRowHeight);

        var measured = TextRenderer.MeasureText(
            g,
            text,
            _bodyFont,
            new Size(maxTextW, 400),
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
        int lineH = Math.Max(rowH, measured.Height + S(6));

        var icon = EmojiStore.Get(emojiName);
        if (icon is not null)
        {
            int iconY = y + (Math.Min(lineH, rowH) - iconSize) / 2;
            g.DrawImage(icon, new Rectangle(padX, iconY, iconSize, iconSize));
        }

        var textRect = new Rectangle(textX, y, maxTextW, lineH);
        TextRenderer.DrawText(
            g,
            text,
            _bodyFont,
            textRect,
            color,
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter);

        y += lineH;
    }

    private void DrawIconDetailRow(Graphics g, string emojiName, string text, Color color, int padX, ref int y)
    {
        int iconSize = S(BaseBodyIconSize);
        int iconGap = S(BaseBodyIconGap);
        int textX = padX + iconSize + iconGap;
        int rowH = S(BaseRowHeight);

        var icon = EmojiStore.Get(emojiName);
        if (icon is not null)
        {
            int iconY = y + (rowH - iconSize) / 2;
            g.DrawImage(icon, new Rectangle(padX, iconY, iconSize, iconSize));
        }

        var textRect = new Rectangle(textX, y, Width - padX - textX, rowH);
        TextRenderer.DrawText(
            g,
            text,
            _bodyFont,
            textRect,
            color,
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter);

        y += rowH;
    }

    private void DrawActionRow(Graphics g, Rectangle rect, string text, bool hovered, Color textColor, Color hoverBg)
    {
        if (hovered)
        {
            int pad = S(6);
            var bgRect = new Rectangle(rect.X - pad, rect.Y, rect.Width + pad * 2, rect.Height);
            using var path = CreateRoundedRect(bgRect, S(5));
            using var hoverBrush = new SolidBrush(hoverBg);
            g.FillPath(hoverBrush, path);
        }

        TextRenderer.DrawText(
            g,
            text,
            _actionFont,
            rect,
            textColor,
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter);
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
                    p.Y -= p.Speed * Sf(0.25f);
                    p.X += (float)Math.Sin(_phase + p.Offset) * Sf(0.25f);
                    if (p.Y < -S(10)) { p.Y = Height + S(10); p.X = _rng.Next(0, Math.Max(1, Width)); }
                    break;

                case WeatherKind.Cloudy:
                case WeatherKind.Fog:
                    p.X += p.Speed * Sf(0.35f);
                    if (p.X - p.Size > Width + S(20)) { p.X = -p.Size - S(20); p.Y = _rng.Next(S(8), Math.Max(S(40), Height - S(40))); }
                    break;

                case WeatherKind.Rain:
                case WeatherKind.Storm:
                    p.Y += p.Speed * Sf(3.8f);
                    p.X -= p.Speed * Sf(0.85f);
                    if (p.Y > Height + S(16)) { p.Y = -_rng.Next(S(10), S(40)); p.X = _rng.Next(0, Math.Max(1, Width + S(50))); }
                    break;

                case WeatherKind.Snow:
                    p.Y += p.Speed * Sf(0.7f);
                    p.X += (float)Math.Sin(_phase * 1.3f + p.Offset) * Sf(0.45f);
                    if (p.Y > Height + S(10)) { p.Y = -S(10); p.X = _rng.Next(0, Math.Max(1, Width)); }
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

    private void DrawWeatherAnimation(Graphics g)
    {
        var kind = GetWeatherKind(_weatherCode);
        switch (kind)
        {
            case WeatherKind.Sunny:
                {
                    var center = new PointF(Width - Sf(36f), Sf(34f));
                    float pulse = 1f + (float)Math.Sin(_phase) * 0.06f;

                    using (var haloBrush = new SolidBrush(Color.FromArgb(46, 251, 191, 36)))
                    {
                        float r = Sf(56f) * pulse;
                        g.FillEllipse(haloBrush, center.X - r, center.Y - r, r * 2, r * 2);
                    }
                    using (var rayPen = new Pen(Color.FromArgb(34, 245, 158, 11), Sf(2.5f)))
                    {
                        for (int i = 0; i < 10; i++)
                        {
                            double angle = (_phase * 0.22) + i * (Math.PI * 2 / 10);
                            float x1 = center.X + (float)Math.Cos(angle) * Sf(32f);
                            float y1 = center.Y + (float)Math.Sin(angle) * Sf(32f);
                            float x2 = center.X + (float)Math.Cos(angle) * (Sf(72f) * pulse);
                            float y2 = center.Y + (float)Math.Sin(angle) * (Sf(72f) * pulse);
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
                    DrawSoftCloud(g, p.X, p.Y, p.Size, Color.FromArgb(52, 255, 255, 255));
                }
                break;

            case WeatherKind.Fog:
                foreach (var p in _particles)
                {
                    using var fogBrush = new SolidBrush(Color.FromArgb(42, 255, 255, 255));
                    g.FillEllipse(fogBrush, p.X - p.Size * 0.7f, p.Y, p.Size * 1.9f, Sf(22f));
                }
                break;

            case WeatherKind.Rain:
            case WeatherKind.Storm:
                using (var rainPen = new Pen(Color.FromArgb(95, 147, 197, 253), Sf(1.4f)))
                {
                    foreach (var p in _particles)
                    {
                        g.DrawLine(rainPen, p.X, p.Y, p.X - Sf(3.5f), p.Y + p.Size);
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

        int maxW = Math.Max(Width, S(BaseMinWidth));
        int maxH = Math.Max(Height, S(240));

        for (int i = 0; i < count; i++)
        {
            _particles.Add(new Particle
            {
                X = _rng.Next(0, maxW),
                Y = _rng.Next(0, maxH),
                Size = kind switch
                {
                    WeatherKind.Sunny => Sf((float)(3 + _rng.NextDouble() * 5)),
                    WeatherKind.Cloudy => Sf((float)(64 + _rng.NextDouble() * 52)),
                    WeatherKind.Fog => Sf((float)(90 + _rng.NextDouble() * 80)),
                    WeatherKind.Rain or WeatherKind.Storm => Sf((float)(11 + _rng.NextDouble() * 12)),
                    WeatherKind.Snow => Sf((float)(3 + _rng.NextDouble() * 4.5)),
                    _ => Sf(4f)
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
            _bodyFont.Dispose();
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
