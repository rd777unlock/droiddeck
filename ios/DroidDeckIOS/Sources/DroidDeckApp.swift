import SwiftUI

@main
struct DroidDeckIOSApp: App {
    @StateObject private var bridge = CompanionNetworkService()

    var body: some Scene {
        WindowGroup {
            TabView {
                DeviceDashboardView(bridge: bridge)
                    .tabItem {
                        Label("Dispositivo", systemImage: "iphone")
                    }

                IpswCheckerView(modelIdentifier: bridge.hardwareIdentifier)
                    .tabItem {
                        Label("IPSW Oficial", systemImage: "arrow.down.circle")
                    }

                PcBridgeView(bridge: bridge)
                    .tabItem {
                        Label("Ponte PC", systemImage: "desktopcomputer")
                    }
            }
            .tint(Color(red: 0.0, green: 0.443, blue: 0.89))
        }
    }
}
