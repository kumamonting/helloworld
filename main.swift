import AppKit
import CoreLocation

// MARK: - Models

struct LocationInfo {
    let city: String
    let latitude: Double
    let longitude: Double
}

struct WeatherInfo {
    let temperature: Double
    let apparentTemperature: Double
    let humidity: Int
    let windSpeed: Double
    let weatherCode: Int
    let maxTemp: Double?
    let minTemp: Double?

    var condition: (emoji: String, text: String) {
        switch weatherCode {
        case 0: return ("☀️", "晴朗")
        case 1, 2: return ("⛅", "多云")
        case 3: return ("☁️", "阴天")
        case 45, 48: return ("🌫️", "有雾")
        case 51, 53, 55: return ("🌦️", "毛毛雨")
        case 56, 57: return ("🌧️", "冻毛毛雨")
        case 61, 63, 65: return ("🌧️", "下雨")
        case 66, 67: return ("🌨️", "冻雨")
        case 71, 73, 75, 77: return ("❄️", "降雪")
        case 80, 81, 82: return ("🌦️", "阵雨")
        case 85, 86: return ("🌨️", "阵雪")
        case 95: return ("⛈️", "雷阵雨")
        case 96, 99: return ("⛈️", "雷阵雨伴冰雹")
        default: return ("🌤️", "未知天气")
        }
    }
}

private struct OpenMeteoResponse: Decodable {
    struct Current: Decodable {
        let temperature_2m: Double
        let relative_humidity_2m: Int
        let apparent_temperature: Double
        let weather_code: Int
        let wind_speed_10m: Double
    }
    struct Daily: Decodable {
        let temperature_2m_max: [Double]?
        let temperature_2m_min: [Double]?
    }
    let current: Current
    let daily: Daily?
}

// MARK: - Location & Weather Service

final class WeatherService: NSObject, CLLocationManagerDelegate {
    private let locationManager = CLLocationManager()
    private let geocoder = CLGeocoder()
    private var completion: ((Result<(LocationInfo, WeatherInfo), Error>) -> Void)?
    private var timeoutWorkItem: DispatchWorkItem?
    private var hasResolvedLocation = false

    override init() {
        super.init()
        locationManager.delegate = self
        locationManager.desiredAccuracy = kCLLocationAccuracyKilometer
    }

    func fetchCurrentCityWeather(completion: @escaping (Result<(LocationInfo, WeatherInfo), Error>) -> Void) {
        self.completion = completion
        self.hasResolvedLocation = false
        self.timeoutWorkItem?.cancel()

        guard CLLocationManager.locationServicesEnabled() else {
            finish(.failure(NSError(
                domain: "WeatherService",
                code: 1,
                userInfo: [NSLocalizedDescriptionKey: "系统定位服务未开启，请在「系统设置 → 隐私与安全性 → 定位服务」中开启"]
            )))
            return
        }

        let timeout = DispatchWorkItem { [weak self] in
            guard let self = self, !self.hasResolvedLocation else { return }
            self.locationManager.stopUpdatingLocation()
            self.finish(.failure(NSError(
                domain: "WeatherService",
                code: 2,
                userInfo: [NSLocalizedDescriptionKey: "本机定位超时，请确认已开启 Wi-Fi 并允许 HelloWorld 访问定位服务"]
            )))
        }
        self.timeoutWorkItem = timeout
        DispatchQueue.main.asyncAfter(deadline: .now() + 12.0, execute: timeout)

        let status = locationManager.authorizationStatus
        switch status {
        case .denied, .restricted:
            timeout.cancel()
            finish(.failure(NSError(
                domain: "WeatherService",
                code: 3,
                userInfo: [NSLocalizedDescriptionKey: "未获得定位权限，请在「系统设置 → 隐私与安全性 → 定位服务」中勾选 HelloWorld"]
            )))
        case .notDetermined:
            locationManager.requestWhenInUseAuthorization()
            locationManager.startUpdatingLocation()
        default:
            locationManager.requestLocation()
        }
    }

    func locationManagerDidChangeAuthorization(_ manager: CLLocationManager) {
        guard completion != nil, !hasResolvedLocation else { return }
        switch manager.authorizationStatus {
        case .denied, .restricted:
            timeoutWorkItem?.cancel()
            finish(.failure(NSError(
                domain: "WeatherService",
                code: 3,
                userInfo: [NSLocalizedDescriptionKey: "未获得定位权限，请在「系统设置 → 隐私与安全性 → 定位服务」中勾选 HelloWorld"]
            )))
        case .authorizedAlways, .authorized:
            manager.requestLocation()
        default:
            break
        }
    }

    func locationManager(_ manager: CLLocationManager, didUpdateLocations locations: [CLLocation]) {
        guard !hasResolvedLocation, let location = locations.last else { return }
        hasResolvedLocation = true
        timeoutWorkItem?.cancel()
        manager.stopUpdatingLocation()

        let lat = location.coordinate.latitude
        let lon = location.coordinate.longitude

        geocoder.reverseGeocodeLocation(location, preferredLocale: Locale(identifier: "zh_Hans")) { [weak self] placemarks, _ in
            guard let self = self else { return }
            let placemark = placemarks?.first
            let city = placemark?.locality
                ?? placemark?.subAdministrativeArea
                ?? placemark?.administrativeArea
                ?? placemark?.country
                ?? String(format: "%.2f, %.2f", lat, lon)
            let info = LocationInfo(city: city, latitude: lat, longitude: lon)
            self.fetchWeather(for: info)
        }
    }

    func locationManager(_ manager: CLLocationManager, didFailWithError error: Error) {
        guard !hasResolvedLocation else { return }
        if let clError = error as? CLError, clError.code == .locationUnknown {
            return
        }
        hasResolvedLocation = true
        timeoutWorkItem?.cancel()
        manager.stopUpdatingLocation()
        finish(.failure(NSError(
            domain: "WeatherService",
            code: 4,
            userInfo: [NSLocalizedDescriptionKey: "获取本机定位失败：\(error.localizedDescription)"]
        )))
    }

    private func fetchWeather(for location: LocationInfo) {
        var components = URLComponents()
        components.scheme = "https"
        components.host = "api.open-meteo.com"
        components.path = "/v1/forecast"
        components.queryItems = [
            URLQueryItem(name: "latitude", value: String(location.latitude)),
            URLQueryItem(name: "longitude", value: String(location.longitude)),
            URLQueryItem(name: "current", value: "temperature_2m,relative_humidity_2m,apparent_temperature,weather_code,wind_speed_10m"),
            URLQueryItem(name: "daily", value: "temperature_2m_max,temperature_2m_min"),
            URLQueryItem(name: "timezone", value: "auto"),
            URLQueryItem(name: "forecast_days", value: "1")
        ]

        guard let url = components.url else {
            finish(.failure(NSError(domain: "WeatherService", code: 5, userInfo: [NSLocalizedDescriptionKey: "天气接口地址构建失败"])))
            return
        }

        let request = URLRequest(url: url, timeoutInterval: 10)
        URLSession.shared.dataTask(with: request) { [weak self] data, _, error in
            guard let self = self else { return }
            if let error = error {
                self.finish(.failure(error))
                return
            }
            guard let data = data,
                  let decoded = try? JSONDecoder().decode(OpenMeteoResponse.self, from: data) else {
                self.finish(.failure(NSError(domain: "WeatherService", code: 6, userInfo: [NSLocalizedDescriptionKey: "解析天气数据失败"])))
                return
            }
            let weather = WeatherInfo(
                temperature: decoded.current.temperature_2m,
                apparentTemperature: decoded.current.apparent_temperature,
                humidity: decoded.current.relative_humidity_2m,
                windSpeed: decoded.current.wind_speed_10m,
                weatherCode: decoded.current.weather_code,
                maxTemp: decoded.daily?.temperature_2m_max?.first,
                minTemp: decoded.daily?.temperature_2m_min?.first
            )
            self.finish(.success((location, weather)))
        }.resume()
    }

    private func finish(_ result: Result<(LocationInfo, WeatherInfo), Error>) {
        DispatchQueue.main.async { [weak self] in
            let callback = self?.completion
            self?.completion = nil
            callback?(result)
        }
    }
}

// MARK: - Animated Weather Popover View

private enum WeatherVisualKind {
    case sunny, cloudy, fog, rain, snow, storm
}

private func weatherVisualKind(for code: Int) -> WeatherVisualKind {
    switch code {
    case 0: return .sunny
    case 1, 2, 3: return .cloudy
    case 45, 48: return .fog
    case 51, 53, 55, 56, 57, 61, 63, 65, 66, 67, 80, 81, 82: return .rain
    case 71, 73, 75, 77, 85, 86: return .snow
    case 95, 96, 99: return .storm
    default: return .cloudy
    }
}

private struct WeatherPalette {
    let topTint: NSColor
    let bottomTint: NSColor
    let primaryText: NSColor
    let mutedText: NSColor
    let separator: NSColor
    let hoverBg: NSColor
    let material: NSVisualEffectView.Material
    let appearance: NSAppearance.Name
}

private func weatherPalette(for code: Int, hasWeather: Bool) -> WeatherPalette {
    guard hasWeather else {
        return WeatherPalette(
            topTint: NSColor(calibratedRed: 0.95, green: 0.97, blue: 0.99, alpha: 0.55),
            bottomTint: NSColor(calibratedRed: 0.89, green: 0.92, blue: 0.96, alpha: 0.65),
            primaryText: NSColor(calibratedRed: 0.12, green: 0.16, blue: 0.23, alpha: 1.0),
            mutedText: NSColor(calibratedRed: 0.39, green: 0.45, blue: 0.55, alpha: 1.0),
            separator: NSColor(calibratedRed: 0.39, green: 0.45, blue: 0.55, alpha: 0.25),
            hoverBg: NSColor(calibratedRed: 0.06, green: 0.09, blue: 0.16, alpha: 0.08),
            material: .popover,
            appearance: .aqua
        )
    }

    switch weatherVisualKind(for: code) {
    case .sunny:
        return WeatherPalette(
            topTint: NSColor(calibratedRed: 1.0, green: 0.97, blue: 0.88, alpha: 0.62),
            bottomTint: NSColor(calibratedRed: 0.88, green: 0.95, blue: 1.0, alpha: 0.68),
            primaryText: NSColor(calibratedRed: 0.12, green: 0.16, blue: 0.23, alpha: 1.0),
            mutedText: NSColor(calibratedRed: 0.39, green: 0.45, blue: 0.55, alpha: 1.0),
            separator: NSColor(calibratedRed: 0.71, green: 0.51, blue: 0.24, alpha: 0.24),
            hoverBg: NSColor(calibratedRed: 0.96, green: 0.62, blue: 0.04, alpha: 0.13),
            material: .popover,
            appearance: .aqua
        )
    case .rain:
        return WeatherPalette(
            topTint: NSColor(calibratedRed: 0.12, green: 0.16, blue: 0.23, alpha: 0.72),
            bottomTint: NSColor(calibratedRed: 0.06, green: 0.09, blue: 0.16, alpha: 0.80),
            primaryText: NSColor(calibratedRed: 0.97, green: 0.98, blue: 0.99, alpha: 1.0),
            mutedText: NSColor(calibratedRed: 0.65, green: 0.71, blue: 0.80, alpha: 1.0),
            separator: NSColor(calibratedRed: 0.58, green: 0.64, blue: 0.72, alpha: 0.28),
            hoverBg: NSColor(calibratedWhite: 1.0, alpha: 0.14),
            material: .hudWindow,
            appearance: .darkAqua
        )
    case .storm:
        return WeatherPalette(
            topTint: NSColor(calibratedRed: 0.12, green: 0.11, blue: 0.29, alpha: 0.76),
            bottomTint: NSColor(calibratedRed: 0.06, green: 0.09, blue: 0.16, alpha: 0.84),
            primaryText: NSColor(calibratedRed: 0.97, green: 0.98, blue: 0.99, alpha: 1.0),
            mutedText: NSColor(calibratedRed: 0.65, green: 0.71, blue: 0.99, alpha: 1.0),
            separator: NSColor(calibratedRed: 0.65, green: 0.71, blue: 0.99, alpha: 0.28),
            hoverBg: NSColor(calibratedWhite: 1.0, alpha: 0.14),
            material: .hudWindow,
            appearance: .darkAqua
        )
    case .snow:
        return WeatherPalette(
            topTint: NSColor(calibratedRed: 0.88, green: 0.95, blue: 1.0, alpha: 0.66),
            bottomTint: NSColor(calibratedRed: 0.80, green: 0.84, blue: 0.89, alpha: 0.72),
            primaryText: NSColor(calibratedRed: 0.06, green: 0.09, blue: 0.16, alpha: 1.0),
            mutedText: NSColor(calibratedRed: 0.28, green: 0.33, blue: 0.41, alpha: 1.0),
            separator: NSColor(calibratedRed: 0.28, green: 0.33, blue: 0.41, alpha: 0.24),
            hoverBg: NSColor(calibratedWhite: 1.0, alpha: 0.28),
            material: .popover,
            appearance: .aqua
        )
    case .cloudy, .fog:
        return WeatherPalette(
            topTint: NSColor(calibratedRed: 0.89, green: 0.91, blue: 0.94, alpha: 0.66),
            bottomTint: NSColor(calibratedRed: 0.80, green: 0.84, blue: 0.88, alpha: 0.72),
            primaryText: NSColor(calibratedRed: 0.12, green: 0.16, blue: 0.23, alpha: 1.0),
            mutedText: NSColor(calibratedRed: 0.28, green: 0.33, blue: 0.41, alpha: 1.0),
            separator: NSColor(calibratedRed: 0.39, green: 0.45, blue: 0.55, alpha: 0.24),
            hoverBg: NSColor(calibratedRed: 0.06, green: 0.09, blue: 0.16, alpha: 0.09),
            material: .popover,
            appearance: .aqua
        )
    }
}

private struct WeatherParticle {
    var x: CGFloat
    var y: CGFloat
    var size: CGFloat
    var speed: CGFloat
    var offset: CGFloat
}

final class WeatherBackdropView: NSView {
    private var weatherCode: Int = 0
    private var hasWeather: Bool = false
    private var particles: [WeatherParticle] = []
    private var phase: CGFloat = 0
    private var lightningAlpha: CGFloat = 0
    private var animTimer: Timer?

    override var isFlipped: Bool { true }

    func update(weatherCode: Int, hasWeather: Bool) {
        let changed = (self.weatherCode != weatherCode) || particles.isEmpty
        self.weatherCode = weatherCode
        self.hasWeather = hasWeather
        if changed {
            seedParticles()
        }
        needsDisplay = true
    }

    func startAnimating() {
        guard animTimer == nil else { return }
        if particles.isEmpty {
            seedParticles()
        }
        animTimer = Timer.scheduledTimer(withTimeInterval: 1.0 / 30.0, repeats: true) { [weak self] _ in
            self?.stepAnimation()
        }
    }

    func stopAnimating() {
        animTimer?.invalidate()
        animTimer = nil
    }

    override func setFrameSize(_ newSize: NSSize) {
        super.setFrameSize(newSize)
        if particles.isEmpty && newSize.width > 0 && newSize.height > 0 {
            seedParticles()
        }
    }

    private func seedParticles() {
        particles.removeAll()
        let w = max(bounds.width, 228)
        let h = max(bounds.height, 260)
        let kind = weatherVisualKind(for: weatherCode)
        let count: Int
        switch kind {
        case .sunny: count = 12
        case .cloudy: count = 5
        case .fog: count = 7
        case .rain: count = 28
        case .storm: count = 36
        case .snow: count = 24
        }

        for _ in 0..<count {
            let size: CGFloat
            switch kind {
            case .sunny: size = CGFloat.random(in: 3...8)
            case .cloudy: size = CGFloat.random(in: 64...116)
            case .fog: size = CGFloat.random(in: 90...170)
            case .rain, .storm: size = CGFloat.random(in: 11...23)
            case .snow: size = CGFloat.random(in: 3...7.5)
            }
            particles.append(WeatherParticle(
                x: CGFloat.random(in: 0...w),
                y: CGFloat.random(in: 0...h),
                size: size,
                speed: CGFloat.random(in: 1.0...2.4),
                offset: CGFloat.random(in: 0...(CGFloat.pi * 2))
            ))
        }
    }

    private func stepAnimation() {
        phase += 0.045
        let w = max(bounds.width, 228)
        let h = max(bounds.height, 240)
        let kind = weatherVisualKind(for: weatherCode)

        for i in particles.indices {
            switch kind {
            case .sunny:
                particles[i].y -= particles[i].speed * 0.25
                particles[i].x += sin(phase + particles[i].offset) * 0.25
                if particles[i].y < -10 {
                    particles[i].y = h + 10
                    particles[i].x = CGFloat.random(in: 0...w)
                }
            case .cloudy, .fog:
                particles[i].x += particles[i].speed * 0.35
                if particles[i].x - particles[i].size > w + 20 {
                    particles[i].x = -particles[i].size - 20
                    particles[i].y = CGFloat.random(in: 8...max(40, h - 40))
                }
            case .rain, .storm:
                particles[i].y += particles[i].speed * 3.8
                particles[i].x -= particles[i].speed * 0.85
                if particles[i].y > h + 16 {
                    particles[i].y = -CGFloat.random(in: 10...40)
                    particles[i].x = CGFloat.random(in: 0...(w + 50))
                }
            case .snow:
                particles[i].y += particles[i].speed * 0.7
                particles[i].x += sin(phase * 1.3 + particles[i].offset) * 0.45
                if particles[i].y > h + 10 {
                    particles[i].y = -10
                    particles[i].x = CGFloat.random(in: 0...w)
                }
            }
        }

        if kind == .storm {
            if lightningAlpha > 0 {
                lightningAlpha = max(0, lightningAlpha - 0.045)
            } else if Double.random(in: 0...1) < 0.008 {
                lightningAlpha = 0.28
            }
        } else {
            lightningAlpha = 0
        }

        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        super.draw(dirtyRect)
        let palette = weatherPalette(for: weatherCode, hasWeather: hasWeather)

        if let gradient = NSGradient(starting: palette.topTint, ending: palette.bottomTint) {
            gradient.draw(in: bounds, angle: 90)
        }

        let kind = weatherVisualKind(for: weatherCode)
        switch kind {
        case .sunny:
            let center = NSPoint(x: bounds.width - 36, y: 34)
            let pulse = 1.0 + sin(phase) * 0.06
            let haloRadius = 56 * pulse
            NSColor(calibratedRed: 0.98, green: 0.75, blue: 0.14, alpha: 0.18).setFill()
            NSBezierPath(ovalIn: NSRect(
                x: center.x - haloRadius,
                y: center.y - haloRadius,
                width: haloRadius * 2,
                height: haloRadius * 2
            )).fill()

            NSColor(calibratedRed: 0.96, green: 0.62, blue: 0.04, alpha: 0.15).setStroke()
            let rayPath = NSBezierPath()
            rayPath.lineWidth = 2.5
            for i in 0..<10 {
                let angle = phase * 0.22 + CGFloat(i) * (CGFloat.pi * 2 / 10)
                let p1 = NSPoint(x: center.x + cos(angle) * 32, y: center.y + sin(angle) * 32)
                let p2 = NSPoint(x: center.x + cos(angle) * (72 * pulse), y: center.y + sin(angle) * (72 * pulse))
                rayPath.move(to: p1)
                rayPath.line(to: p2)
            }
            rayPath.stroke()

            NSColor(calibratedRed: 0.98, green: 0.75, blue: 0.14, alpha: 0.22).setFill()
            for p in particles {
                NSBezierPath(ovalIn: NSRect(x: p.x, y: p.y, width: p.size, height: p.size)).fill()
            }

        case .cloudy:
            NSColor(calibratedWhite: 1.0, alpha: 0.22).setFill()
            for p in particles {
                NSBezierPath(ovalIn: NSRect(x: p.x, y: p.y, width: p.size, height: p.size * 0.42)).fill()
                NSBezierPath(ovalIn: NSRect(x: p.x + p.size * 0.22, y: p.y - p.size * 0.14, width: p.size * 0.56, height: p.size * 0.44)).fill()
                NSBezierPath(ovalIn: NSRect(x: p.x + p.size * 0.45, y: p.y - p.size * 0.04, width: p.size * 0.48, height: p.size * 0.36)).fill()
            }

        case .fog:
            NSColor(calibratedWhite: 1.0, alpha: 0.18).setFill()
            for p in particles {
                NSBezierPath(ovalIn: NSRect(x: p.x - p.size * 0.7, y: p.y, width: p.size * 1.9, height: 22)).fill()
            }

        case .rain, .storm:
            NSColor(calibratedRed: 0.58, green: 0.77, blue: 0.99, alpha: 0.38).setStroke()
            let rainPath = NSBezierPath()
            rainPath.lineWidth = 1.4
            for p in particles {
                rainPath.move(to: NSPoint(x: p.x, y: p.y))
                rainPath.line(to: NSPoint(x: p.x - 3.5, y: p.y + p.size))
            }
            rainPath.stroke()

            if lightningAlpha > 0 {
                NSColor(calibratedRed: 1.0, green: 0.98, blue: 0.76, alpha: lightningAlpha).setFill()
                bounds.fill()
            }

        case .snow:
            NSColor(calibratedWhite: 1.0, alpha: 0.55).setFill()
            for p in particles {
                NSBezierPath(ovalIn: NSRect(x: p.x, y: p.y, width: p.size, height: p.size)).fill()
            }
        }
    }
}

final class HoverActionButton: NSView {
    private let titleLabel = NSTextField(labelWithString: "")
    private var trackingArea: NSTrackingArea?
    private var isHovered = false
    private var hoverColor: NSColor = NSColor.black.withAlphaComponent(0.08)
    var isEnabled: Bool = true {
        didSet {
            needsDisplay = true
        }
    }
    var onClick: (() -> Void)?

    init(title: String) {
        super.init(frame: .zero)
        wantsLayer = true
        layer?.cornerRadius = 6

        titleLabel.stringValue = title
        titleLabel.font = NSFont.systemFont(ofSize: 13, weight: .regular)
        titleLabel.translatesAutoresizingMaskIntoConstraints = false
        addSubview(titleLabel)

        NSLayoutConstraint.activate([
            heightAnchor.constraint(equalToConstant: 28),
            titleLabel.leadingAnchor.constraint(equalTo: leadingAnchor, constant: 10),
            titleLabel.trailingAnchor.constraint(lessThanOrEqualTo: trailingAnchor, constant: -10),
            titleLabel.centerYAnchor.constraint(equalTo: centerYAnchor)
        ])
    }

    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    func applyPalette(textColor: NSColor, mutedColor: NSColor, hoverColor: NSColor) {
        self.hoverColor = hoverColor
        titleLabel.textColor = isEnabled ? textColor : mutedColor
        layer?.backgroundColor = (isHovered && isEnabled) ? hoverColor.cgColor : NSColor.clear.cgColor
    }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let existing = trackingArea {
            removeTrackingArea(existing)
        }
        let area = NSTrackingArea(
            rect: bounds,
            options: [.mouseEnteredAndExited, .activeAlways],
            owner: self,
            userInfo: nil
        )
        addTrackingArea(area)
        trackingArea = area
    }

    override func mouseEntered(with event: NSEvent) {
        isHovered = true
        if isEnabled {
            layer?.backgroundColor = hoverColor.cgColor
            NSCursor.pointingHand.set()
        }
    }

    override func mouseExited(with event: NSEvent) {
        isHovered = false
        layer?.backgroundColor = NSColor.clear.cgColor
        NSCursor.arrow.set()
    }

    override func mouseUp(with event: NSEvent) {
        guard isEnabled else { return }
        let point = convert(event.locationInWindow, from: nil)
        if bounds.contains(point) {
            onClick?()
        }
    }
}

final class WeatherPopoverViewController: NSViewController {
    private let effectView = NSVisualEffectView()
    private let backdropView = WeatherBackdropView()
    private let stackView = NSStackView()

    private let titleLabel = NSTextField(labelWithString: "")
    private let sep1 = NSBox()
    private let summaryLabel = NSTextField(wrappingLabelWithString: "正在获取本机定位与天气...")
    private let rangeLabel = NSTextField(labelWithString: "")
    private let feelsLikeLabel = NSTextField(labelWithString: "")
    private let humidityLabel = NSTextField(labelWithString: "")
    private let windLabel = NSTextField(labelWithString: "")
    private let sep2 = NSBox()
    private let updatedLabel = NSTextField(labelWithString: "")
    private let refreshButton = HoverActionButton(title: "刷新天气")
    private let quitButton = HoverActionButton(title: "退出 HelloWorld")

    private var currentWeatherCode: Int = 0
    private var hasWeather: Bool = false

    var onRefresh: (() -> Void)?
    var onQuit: (() -> Void)?

    override func loadView() {
        let root = NSView(frame: NSRect(x: 0, y: 0, width: 228, height: 240))
        root.wantsLayer = true
        root.alphaValue = 0.88 // Soft frosted translucency

        effectView.blendingMode = .behindWindow
        effectView.state = .active
        effectView.material = .popover
        effectView.translatesAutoresizingMaskIntoConstraints = false
        root.addSubview(effectView)

        backdropView.translatesAutoresizingMaskIntoConstraints = false
        effectView.addSubview(backdropView)

        // Artistic bold 16pt "Hello World!" + compact spacing + 16pt 😘
        let titleFont = NSFont(name: "MarkerFelt-Wide", size: 16)
            ?? NSFont(name: "Noteworthy-Bold", size: 16)
            ?? NSFont.boldSystemFont(ofSize: 16)
        let emojiFont = NSFont(name: "AppleColorEmoji", size: 16)
            ?? NSFont.systemFont(ofSize: 16)
        let spacerFont = NSFont.systemFont(ofSize: 10)
        let attributedTitle = NSMutableAttributedString(
            string: "Hello World!",
            attributes: [.font: titleFont]
        )
        attributedTitle.append(NSAttributedString(
            string: " ",
            attributes: [.font: spacerFont]
        ))
        attributedTitle.append(NSAttributedString(
            string: "😘",
            attributes: [.font: emojiFont]
        ))
        titleLabel.attributedStringValue = attributedTitle

        let bodyFont = NSFont.systemFont(ofSize: 13)
        summaryLabel.font = bodyFont
        rangeLabel.font = bodyFont
        feelsLikeLabel.font = bodyFont
        humidityLabel.font = bodyFont
        windLabel.font = bodyFont
        updatedLabel.font = NSFont.systemFont(ofSize: 11.5)

        rangeLabel.isHidden = true
        feelsLikeLabel.isHidden = true
        humidityLabel.isHidden = true
        windLabel.isHidden = true
        updatedLabel.isHidden = true

        sep1.boxType = .separator
        sep2.boxType = .separator

        refreshButton.onClick = { [weak self] in self?.onRefresh?() }
        quitButton.onClick = { [weak self] in self?.onQuit?() }

        stackView.orientation = .vertical
        stackView.alignment = .leading
        stackView.spacing = 6
        stackView.edgeInsets = NSEdgeInsets(top: 14, left: 16, bottom: 12, right: 16)
        stackView.translatesAutoresizingMaskIntoConstraints = false

        let items: [NSView] = [
            titleLabel,
            sep1,
            summaryLabel,
            rangeLabel,
            feelsLikeLabel,
            humidityLabel,
            windLabel,
            sep2,
            updatedLabel,
            refreshButton,
            quitButton
        ]
        items.forEach { stackView.addArrangedSubview($0) }

        stackView.setCustomSpacing(10, after: titleLabel)
        stackView.setCustomSpacing(10, after: sep1)
        stackView.setCustomSpacing(10, after: windLabel)
        stackView.setCustomSpacing(8, after: sep2)
        stackView.setCustomSpacing(4, after: updatedLabel)

        backdropView.addSubview(stackView)

        NSLayoutConstraint.activate([
            effectView.topAnchor.constraint(equalTo: root.topAnchor),
            effectView.bottomAnchor.constraint(equalTo: root.bottomAnchor),
            effectView.leadingAnchor.constraint(equalTo: root.leadingAnchor),
            effectView.trailingAnchor.constraint(equalTo: root.trailingAnchor),

            backdropView.topAnchor.constraint(equalTo: effectView.topAnchor),
            backdropView.bottomAnchor.constraint(equalTo: effectView.bottomAnchor),
            backdropView.leadingAnchor.constraint(equalTo: effectView.leadingAnchor),
            backdropView.trailingAnchor.constraint(equalTo: effectView.trailingAnchor),

            stackView.topAnchor.constraint(equalTo: backdropView.topAnchor),
            stackView.bottomAnchor.constraint(equalTo: backdropView.bottomAnchor),
            stackView.leadingAnchor.constraint(equalTo: backdropView.leadingAnchor),
            stackView.trailingAnchor.constraint(equalTo: backdropView.trailingAnchor),
            stackView.widthAnchor.constraint(equalToConstant: 228),

            sep1.widthAnchor.constraint(equalTo: stackView.widthAnchor, constant: -32),
            sep2.widthAnchor.constraint(equalTo: stackView.widthAnchor, constant: -32),
            summaryLabel.widthAnchor.constraint(lessThanOrEqualTo: stackView.widthAnchor, constant: -32),
            refreshButton.widthAnchor.constraint(equalTo: stackView.widthAnchor, constant: -24),
            quitButton.widthAnchor.constraint(equalTo: stackView.widthAnchor, constant: -24)
        ])

        self.view = root
        applyPalette()
    }

    override func viewDidAppear() {
        super.viewDidAppear()
        backdropView.startAnimating()
    }

    override func viewDidDisappear() {
        super.viewDidDisappear()
        backdropView.stopAnimating()
    }

    func setLoadingState(hasExistingWeather: Bool) {
        refreshButton.isEnabled = false
        if !hasExistingWeather {
            summaryLabel.stringValue = "正在刷新当前城市天气..."
            rangeLabel.isHidden = true
            feelsLikeLabel.isHidden = true
            humidityLabel.isHidden = true
            windLabel.isHidden = true
        }
        applyPalette()
    }

    func setWeather(location: LocationInfo, weather: WeatherInfo) {
        let cond = weather.condition
        let tempText = String(format: "%.0f°C", weather.temperature)

        hasWeather = true
        currentWeatherCode = weather.weatherCode
        refreshButton.isEnabled = true

        summaryLabel.stringValue = "\(cond.emoji) \(location.city) · \(cond.text)  \(tempText)"

        if let maxT = weather.maxTemp, let minT = weather.minTemp {
            rangeLabel.stringValue = String(format: "🌡️ %.0f° ~ %.0f°C", minT, maxT)
            rangeLabel.isHidden = false
        } else {
            rangeLabel.isHidden = true
        }

        feelsLikeLabel.stringValue = String(format: "🧥 体感 %.0f°C", weather.apparentTemperature)
        feelsLikeLabel.isHidden = false

        humidityLabel.stringValue = String(format: "💧 湿度 %d%%", weather.humidity)
        humidityLabel.isHidden = false

        windLabel.stringValue = String(format: "💨 风速 %.1f km/h", weather.windSpeed)
        windLabel.isHidden = false

        let formatter = DateFormatter()
        formatter.dateFormat = "HH:mm:ss"
        updatedLabel.stringValue = "本机定位 · 更新于 \(formatter.string(from: Date()))"
        updatedLabel.isHidden = false

        backdropView.update(weatherCode: currentWeatherCode, hasWeather: true)
        applyPalette()
    }

    func setError(_ message: String) {
        hasWeather = false
        refreshButton.isEnabled = true
        summaryLabel.stringValue = "⚠️ \(message)"
        rangeLabel.isHidden = true
        feelsLikeLabel.isHidden = true
        humidityLabel.isHidden = true
        windLabel.isHidden = true

        let formatter = DateFormatter()
        formatter.dateFormat = "HH:mm:ss"
        updatedLabel.stringValue = "更新失败 · \(formatter.string(from: Date()))"
        updatedLabel.isHidden = false

        backdropView.update(weatherCode: currentWeatherCode, hasWeather: false)
        applyPalette()
    }

    private func applyPalette() {
        let palette = weatherPalette(for: currentWeatherCode, hasWeather: hasWeather)
        effectView.material = palette.material
        view.appearance = NSAppearance(named: palette.appearance)

        if let attributed = titleLabel.attributedStringValue.mutableCopy() as? NSMutableAttributedString {
            attributed.addAttribute(
                .foregroundColor,
                value: palette.primaryText,
                range: NSRange(location: 0, length: attributed.length)
            )
            titleLabel.attributedStringValue = attributed
        }

        [summaryLabel, rangeLabel, feelsLikeLabel, humidityLabel, windLabel].forEach {
            $0.textColor = palette.primaryText
        }
        updatedLabel.textColor = palette.mutedText

        refreshButton.applyPalette(
            textColor: palette.primaryText,
            mutedColor: palette.mutedText,
            hoverColor: palette.hoverBg
        )
        quitButton.applyPalette(
            textColor: palette.primaryText,
            mutedColor: palette.mutedText,
            hoverColor: palette.hoverBg
        )
    }
}

// MARK: - Menu Bar App Delegate

final class AppDelegate: NSObject, NSApplicationDelegate {
    private var statusItem: NSStatusItem!
    private let popover = NSPopover()
    private let popoverController = WeatherPopoverViewController()
    private let weatherService = WeatherService()
    private var refreshTimer: Timer?
    private var isLoading = false

    func applicationDidFinishLaunching(_ notification: Notification) {
        setupStatusBar()
        loadWeather()

        // Automatically refresh weather every 30 minutes
        refreshTimer = Timer.scheduledTimer(withTimeInterval: 1800, repeats: true) { [weak self] _ in
            self?.loadWeather()
        }
    }

    private func setupStatusBar() {
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        statusItem.button?.title = "🌤️ 定位中..."
        statusItem.button?.target = self
        statusItem.button?.action = #selector(togglePopover(_:))

        popoverController.onRefresh = { [weak self] in
            self?.loadWeather()
        }
        popoverController.onQuit = {
            NSApplication.shared.terminate(nil)
        }

        popover.contentViewController = popoverController
        popover.behavior = .transient
        popover.animates = true
    }

    @objc private func togglePopover(_ sender: AnyObject?) {
        guard let button = statusItem.button else { return }
        if popover.isShown {
            popover.performClose(sender)
        } else {
            NSApp.activate(ignoringOtherApps: true)
            popover.show(relativeTo: button.bounds, of: button, preferredEdge: .minY)
        }
    }

    private func loadWeather() {
        guard !isLoading else { return }
        isLoading = true
        let hasTemp = statusItem.button?.title.contains("°C") == true
        if !hasTemp {
            statusItem.button?.title = "🌤️ 定位中..."
        }
        popoverController.setLoadingState(hasExistingWeather: hasTemp)

        weatherService.fetchCurrentCityWeather { [weak self] result in
            guard let self = self else { return }
            self.isLoading = false

            switch result {
            case .success(let (location, weather)):
                let cond = weather.condition
                let tempText = String(format: "%.0f°C", weather.temperature)

                // Menu bar display: weather emoji + city + temperature
                self.statusItem.button?.title = "\(cond.emoji) \(location.city) \(tempText)"
                self.statusItem.button?.toolTip = "\(location.city) · \(cond.text) \(tempText)"

                self.popoverController.setWeather(location: location, weather: weather)

            case .failure(let error):
                self.statusItem.button?.title = "⚠️ 天气"
                self.statusItem.button?.toolTip = error.localizedDescription
                self.popoverController.setError(error.localizedDescription)
            }
        }
    }
}

let app = NSApplication.shared
app.setActivationPolicy(.accessory)
let delegate = AppDelegate()
app.delegate = delegate
app.run()
