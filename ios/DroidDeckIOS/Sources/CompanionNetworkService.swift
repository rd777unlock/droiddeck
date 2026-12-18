import Foundation
import UIKit

@MainActor
final class CompanionNetworkService: ObservableObject {
    @Published var hardwareIdentifier: String = "iPhone"
    @Published var batterySummary: String = "—"
    @Published var storageSummary: String = "—"
    @Published var thermalSummary: String = "Normal"
    @Published var localIp: String = "—"
    @Published var desktopStatus: String = "Aguardando teste de conexão"

    init() {
        UIDevice.current.isBatteryMonitoringEnabled = true
        refreshTelemetry()
    }

    func refreshTelemetry() {
        hardwareIdentifier = Self.readModelIdentifier()
        let lvl = UIDevice.current.batteryLevel
        batterySummary = lvl >= 0 ? "\(Int(lvl * 100))%" : "Simulador / Indisponível"
        storageSummary = Self.readStorageSummary()
        thermalSummary = switch ProcessInfo.processInfo.thermalState {
        case .nominal: "Normal"
        case .fair: "Morno"
        case .serious: "Quente"
        case .critical: "Crítico"
        @unknown default: "Normal"
        }
        localIp = Self.readWifiIp() ?? "Offline"
    }

    func pingDesktop(host: String) async {
        let trimmed = host.trimmingCharacters(in: .whitespacesAndNewlines)
        guard let url = URL(string: "http://\(trimmed):47820/") else {
            desktopStatus = "IP inválido."
            return
        }
        desktopStatus = "Conectando a \(trimmed):47820…"
        do {
            let (_, resp) = try await URLSession.shared.data(from: url)
            if let http = resp as? HTTPURLResponse, (200...299).contains(http.statusCode) {
                desktopStatus = "Conectado ao DroidDeck Desktop em \(trimmed)!"
            } else {
                desktopStatus = "Computador respondeu, mas o serviço LAN do DroidDeck não está aberto."
            }
        } catch {
            desktopStatus = "Não foi possível alcançar \(trimmed):47820 (verifique Wi-Fi e firewall)."
        }
    }

    private static func readModelIdentifier() -> String {
        var sys = utsname()
        uname(&sys)
        return Mirror(reflecting: sys.machine).children.reduce(into: "") { acc, elem in
            guard let val = elem.value as? Int8, val != 0 else { return }
            acc.append(Character(UnicodeScalar(UInt8(val))))
        }
    }

    private static func readStorageSummary() -> String {
        let url = URL(fileURLWithPath: NSHomeDirectory())
        if let vals = try? url.resourceValues(forKeys: [.volumeAvailableCapacityForImportantUsageKey, .volumeTotalCapacityKey]),
           let free = vals.volumeAvailableCapacityForImportantUsage,
           let total = vals.volumeTotalCapacity {
            let fmt = ByteCountFormatter()
            fmt.countStyle = .decimal
            return "\(fmt.string(fromByteCount: free)) livres de \(fmt.string(fromByteCount: Int64(total)))"
        }
        return "—"
    }

    private static func readWifiIp() -> String? {
        var address: String?
        var ifaddr: UnsafeMutablePointer<ifaddrs>?
        if getifaddrs(&ifaddr) == 0, let first = ifaddr {
            defer { freeifaddrs(ifaddr) }
            var ptr: UnsafeMutablePointer<ifaddrs>? = first
            while let p = ptr {
                let flags = Int32(p.pointee.ifa_flags)
                if let sa = p.pointee.ifa_addr,
                   let ifaName = p.pointee.ifa_name,
                   (flags & (IFF_UP | IFF_RUNNING | IFF_LOOPBACK)) == (IFF_UP | IFF_RUNNING),
                   sa.pointee.sa_family == UInt8(AF_INET) {
                    var hostname = [CChar](repeating: 0, count: Int(NI_MAXHOST))
                    if getnameinfo(sa, socklen_t(sa.pointee.sa_len), &hostname, socklen_t(hostname.count), nil, 0, NI_NUMERICHOST) == 0 {
                        let name = String(cString: ifaName)
                        if name == "en0" { address = String(cString: hostname); break }
                    }
                }
                ptr = p.pointee.ifa_next
            }
        }
        return address
    }
}
