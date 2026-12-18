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

// MARK: - Menu Bar App Delegate

final class AppDelegate: NSObject, NSApplicationDelegate {
    private var statusItem: NSStatusItem!
    private let weatherService = WeatherService()
    private var refreshTimer: Timer?
    private var isLoading = false

    private let menu = NSMenu()
    private let greetingItem = NSMenuItem(title: "hello world! 😄", action: nil, keyEquivalent: "")
    private let summaryItem = NSMenuItem(title: "正在获取本机定位与天气...", action: nil, keyEquivalent: "")
    private let rangeItem = NSMenuItem(title: "", action: nil, keyEquivalent: "")
    private let metricsItem = NSMenuItem(title: "", action: nil, keyEquivalent: "")
    private let updatedItem = NSMenuItem(title: "", action: nil, keyEquivalent: "")
    private var refreshMenuItem: NSMenuItem!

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

        greetingItem.isEnabled = false
        summaryItem.isEnabled = false
        rangeItem.isEnabled = false
        metricsItem.isEnabled = false
        updatedItem.isEnabled = false

        rangeItem.isHidden = true
        metricsItem.isHidden = true
        updatedItem.isHidden = true

        refreshMenuItem = NSMenuItem(title: "刷新天气", action: #selector(refreshClicked), keyEquivalent: "r")
        refreshMenuItem.target = self

        let quitItem = NSMenuItem(title: "退出 HelloWorld", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")

        menu.addItem(greetingItem)
        menu.addItem(NSMenuItem.separator())
        menu.addItem(summaryItem)
        menu.addItem(rangeItem)
        menu.addItem(metricsItem)
        menu.addItem(updatedItem)
        menu.addItem(NSMenuItem.separator())
        menu.addItem(refreshMenuItem)
        menu.addItem(quitItem)

        statusItem.menu = menu
    }

    @objc private func refreshClicked() {
        loadWeather()
    }

    private func loadWeather() {
        guard !isLoading else { return }
        isLoading = true
        refreshMenuItem.isEnabled = false
        if statusItem.button?.title.contains("°C") != true {
            statusItem.button?.title = "🌤️ 定位中..."
        }
        summaryItem.title = "正在刷新当前城市天气..."

        weatherService.fetchCurrentCityWeather { [weak self] result in
            guard let self = self else { return }
            self.isLoading = false
            self.refreshMenuItem.isEnabled = true

            switch result {
            case .success(let (location, weather)):
                let cond = weather.condition
                let tempText = String(format: "%.0f°C", weather.temperature)

                // Menu bar display: weather emoji + city + temperature
                self.statusItem.button?.title = "\(cond.emoji) \(location.city) \(tempText)"
                self.statusItem.button?.toolTip = "\(location.city) · \(cond.text) \(tempText)"

                // Dropdown menu details
                self.summaryItem.title = "\(cond.emoji) \(location.city) · \(cond.text)  \(tempText)"

                if let maxT = weather.maxTemp, let minT = weather.minTemp {
                    self.rangeItem.title = String(format: "今日 %.0f° ~ %.0f°C  |  体感 %.0f°C", minT, maxT, weather.apparentTemperature)
                } else {
                    self.rangeItem.title = String(format: "体感温度 %.0f°C", weather.apparentTemperature)
                }
                self.rangeItem.isHidden = false

                self.metricsItem.title = String(format: "湿度 %d%%  |  风速 %.1f km/h", weather.humidity, weather.windSpeed)
                self.metricsItem.isHidden = false

                let formatter = DateFormatter()
                formatter.dateFormat = "HH:mm:ss"
                self.updatedItem.title = "本机定位 · 更新于 \(formatter.string(from: Date()))"
                self.updatedItem.isHidden = false

            case .failure(let error):
                self.statusItem.button?.title = "⚠️ 天气"
                self.statusItem.button?.toolTip = error.localizedDescription
                self.summaryItem.title = "⚠️ \(error.localizedDescription)"
                self.rangeItem.isHidden = true
                self.metricsItem.isHidden = true
                self.updatedItem.isHidden = true
            }
        }
    }
}

let app = NSApplication.shared
app.setActivationPolicy(.accessory)
let delegate = AppDelegate()
app.delegate = delegate
app.run()
