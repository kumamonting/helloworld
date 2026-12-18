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

// MARK: - Main Window & App Delegate

final class AppDelegate: NSObject, NSApplicationDelegate {
    private var window: NSWindow!
    private let weatherService = WeatherService()

    private let weatherEmojiLabel = NSTextField(labelWithString: "🌤️")
    private let tempLabel = NSTextField(labelWithString: "--°C")
    private let cityLabel = NSTextField(labelWithString: "正在获取本机定位...")
    private let conditionLabel = NSTextField(labelWithString: "正在查询当前城市天气信息")
    private let detailsLabel = NSTextField(labelWithString: "")
    private let footerLabel = NSTextField(labelWithString: "")
    private let spinner = NSProgressIndicator()
    private let refreshButton = NSButton(title: "刷新天气", target: nil, action: nil)

    func applicationDidFinishLaunching(_ notification: Notification) {
        setupAppIcon()
        setupMenu()
        setupWindow()
        loadWeather()
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        return true
    }

    private func loadAppIconImage() -> NSImage? {
        if let path = Bundle.main.path(forResource: "AppIcon", ofType: "icns") {
            return NSImage(contentsOfFile: path)
        }
        if FileManager.default.fileExists(atPath: "AppIcon.png") {
            return NSImage(contentsOfFile: "AppIcon.png")
        }
        return nil
    }

    private func setupAppIcon() {
        if let icon = loadAppIconImage() {
            NSApp.applicationIconImage = icon
        }
    }

    private func setupMenu() {
        let mainMenu = NSMenu()
        let appMenuItem = NSMenuItem()
        mainMenu.addItem(appMenuItem)

        let appMenu = NSMenu()
        appMenu.addItem(withTitle: "刷新天气", action: #selector(refreshClicked), keyEquivalent: "r")
        appMenu.addItem(NSMenuItem.separator())
        appMenu.addItem(withTitle: "退出 HelloWorld", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        appMenuItem.submenu = appMenu

        NSApp.mainMenu = mainMenu
    }

    private func setupWindow() {
        let rect = NSRect(x: 0, y: 0, width: 420, height: 330)
        window = NSWindow(
            contentRect: rect,
            styleMask: [.titled, .closable, .miniaturizable],
            backing: .buffered,
            defer: false
        )
        window.title = "HelloWorld · 当前天气"
        window.center()

        let contentView = NSView(frame: rect)
        window.contentView = contentView

        // Header: App Icon + Greeting
        let headerStack = NSStackView()
        headerStack.orientation = .horizontal
        headerStack.alignment = .centerY
        headerStack.spacing = 10

        if let icon = loadAppIconImage() {
            let iconView = NSImageView(image: icon)
            iconView.imageScaling = .scaleProportionallyUpOrDown
            iconView.translatesAutoresizingMaskIntoConstraints = false
            NSLayoutConstraint.activate([
                iconView.widthAnchor.constraint(equalToConstant: 36),
                iconView.heightAnchor.constraint(equalToConstant: 36)
            ])
            headerStack.addArrangedSubview(iconView)
        }

        let greetingLabel = NSTextField(labelWithString: "hello world! 😄")
        greetingLabel.font = NSFont.systemFont(ofSize: 16, weight: .semibold)
        headerStack.addArrangedSubview(greetingLabel)

        // Weather Card
        let cardBox = NSBox()
        cardBox.boxType = .custom
        cardBox.cornerRadius = 14
        cardBox.borderWidth = 1
        cardBox.borderColor = NSColor.separatorColor.withAlphaComponent(0.35)
        cardBox.fillColor = NSColor.controlBackgroundColor
        cardBox.contentViewMargins = NSSize(width: 20, height: 18)

        weatherEmojiLabel.font = NSFont.systemFont(ofSize: 48)
        tempLabel.font = NSFont.systemFont(ofSize: 42, weight: .bold)

        let topWeatherRow = NSStackView(views: [weatherEmojiLabel, tempLabel])
        topWeatherRow.orientation = .horizontal
        topWeatherRow.alignment = .centerY
        topWeatherRow.spacing = 14

        cityLabel.font = NSFont.systemFont(ofSize: 18, weight: .semibold)
        cityLabel.alignment = .center

        conditionLabel.font = NSFont.systemFont(ofSize: 13.5, weight: .regular)
        conditionLabel.textColor = .secondaryLabelColor
        conditionLabel.alignment = .center
        conditionLabel.lineBreakMode = .byWordWrapping
        conditionLabel.maximumNumberOfLines = 3

        detailsLabel.font = NSFont.systemFont(ofSize: 12.5, weight: .regular)
        detailsLabel.textColor = .secondaryLabelColor
        detailsLabel.alignment = .center
        detailsLabel.lineBreakMode = .byWordWrapping
        detailsLabel.maximumNumberOfLines = 2

        spinner.style = .spinning
        spinner.controlSize = .small
        spinner.isDisplayedWhenStopped = false

        let cardStack = NSStackView(views: [topWeatherRow, cityLabel, conditionLabel, detailsLabel, spinner])
        cardStack.orientation = .vertical
        cardStack.alignment = .centerX
        cardStack.spacing = 8
        cardStack.translatesAutoresizingMaskIntoConstraints = false

        let cardContent = NSView()
        cardContent.addSubview(cardStack)
        NSLayoutConstraint.activate([
            cardStack.topAnchor.constraint(equalTo: cardContent.topAnchor),
            cardStack.bottomAnchor.constraint(equalTo: cardContent.bottomAnchor),
            cardStack.leadingAnchor.constraint(equalTo: cardContent.leadingAnchor),
            cardStack.trailingAnchor.constraint(equalTo: cardContent.trailingAnchor)
        ])
        cardBox.contentView = cardContent

        // Footer: Update time + Refresh button
        footerLabel.font = NSFont.systemFont(ofSize: 11.5)
        footerLabel.textColor = .tertiaryLabelColor

        refreshButton.bezelStyle = .rounded
        refreshButton.target = self
        refreshButton.action = #selector(refreshClicked)

        let footerStack = NSStackView(views: [footerLabel, NSView(), refreshButton])
        footerStack.orientation = .horizontal
        footerStack.alignment = .centerY

        // Main vertical stack
        let mainStack = NSStackView(views: [headerStack, cardBox, footerStack])
        mainStack.orientation = .vertical
        mainStack.alignment = .leading
        mainStack.spacing = 16
        mainStack.translatesAutoresizingMaskIntoConstraints = false

        contentView.addSubview(mainStack)
        NSLayoutConstraint.activate([
            mainStack.topAnchor.constraint(equalTo: contentView.topAnchor, constant: 20),
            mainStack.bottomAnchor.constraint(equalTo: contentView.bottomAnchor, constant: -18),
            mainStack.leadingAnchor.constraint(equalTo: contentView.leadingAnchor, constant: 22),
            mainStack.trailingAnchor.constraint(equalTo: contentView.trailingAnchor, constant: -22),
            cardBox.widthAnchor.constraint(equalTo: mainStack.widthAnchor),
            footerStack.widthAnchor.constraint(equalTo: mainStack.widthAnchor)
        ])

        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    @objc private func refreshClicked() {
        loadWeather()
    }

    private func loadWeather() {
        refreshButton.isEnabled = false
        spinner.startAnimation(nil)
        cityLabel.stringValue = "正在获取本机定位..."
        conditionLabel.stringValue = "正在查询当前城市天气信息"
        detailsLabel.stringValue = ""

        weatherService.fetchCurrentCityWeather { [weak self] result in
            guard let self = self else { return }
            self.spinner.stopAnimation(nil)
            self.refreshButton.isEnabled = true

            switch result {
            case .success(let (location, weather)):
                let cond = weather.condition
                self.weatherEmojiLabel.stringValue = cond.emoji
                self.tempLabel.stringValue = String(format: "%.0f°C", weather.temperature)
                self.cityLabel.stringValue = "\(location.city) · \(cond.text)"

                var parts: [String] = [
                    String(format: "体感 %.0f°C", weather.apparentTemperature),
                    "湿度 \(weather.humidity)%",
                    String(format: "风速 %.1f km/h", weather.windSpeed)
                ]
                if let maxT = weather.maxTemp, let minT = weather.minTemp {
                    parts.insert(String(format: "今日 %.0f° ~ %.0f°C", minT, maxT), at: 0)
                }
                self.conditionLabel.stringValue = parts.prefix(2).joined(separator: "  |  ")
                self.detailsLabel.stringValue = parts.dropFirst(2).joined(separator: "  |  ")

                let formatter = DateFormatter()
                formatter.dateFormat = "HH:mm:ss"
                self.footerLabel.stringValue = "本机定位 · 更新于 \(formatter.string(from: Date()))"

            case .failure(let error):
                self.weatherEmojiLabel.stringValue = "⚠️"
                self.tempLabel.stringValue = "--°C"
                self.cityLabel.stringValue = "获取天气失败"
                self.conditionLabel.stringValue = error.localizedDescription
                self.detailsLabel.stringValue = "确认权限与网络后可点击右下角「刷新天气」重试"
                self.footerLabel.stringValue = ""
            }
        }
    }
}

let app = NSApplication.shared
app.setActivationPolicy(.regular)
let delegate = AppDelegate()
app.delegate = delegate
app.run()
