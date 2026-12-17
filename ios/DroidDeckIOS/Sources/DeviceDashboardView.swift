import SwiftUI
import UIKit

struct DeviceDashboardView: View {
    @ObservedObject var bridge: CompanionNetworkService

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(spacing: 16) {
                    VStack(alignment: .leading, spacing: 10) {
                        HStack {
                            Image(systemName: "iphone.gen3")
                                .font(.system(size: 32, weight: .semibold))
                                .foregroundStyle(.blue)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(UIDevice.current.name)
                                    .font(.headline)
                                Text("ID: \(bridge.hardwareIdentifier) · iOS \(UIDevice.current.systemVersion)")
                                    .font(.subheadline)
                                    .foregroundStyle(.secondary)
                            }
                            Spacer()
                            Text("Beta 2.8")
                                .font(.caption.bold())
                                .padding(.horizontal, 10)
                                .padding(.vertical, 4)
                                .background(.blue.opacity(0.12), in: Capsule())
                                .foregroundStyle(.blue)
                        }

                        Divider()

                        SpecLine(label: "Identificador exato", value: bridge.hardwareIdentifier)
                        SpecLine(label: "Bateria", value: bridge.batterySummary)
                        SpecLine(label: "Armazenamento", value: bridge.storageSummary)
                        SpecLine(label: "Estado térmico", value: bridge.thermalSummary)
                        SpecLine(label: "IP local (Wi-Fi)", value: bridge.localIp)
                    }
                    .padding(18)
                    .background(.ultraThinMaterial, in: RoundedRectangle(cornerRadius: 20, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 20, style: .continuous)
                            .stroke(.white.opacity(0.65), lineWidth: 1)
                    )

                    Button {
                        bridge.refreshTelemetry()
                    } label: {
                        Label("Atualizar Telemetria", systemImage: "arrow.clockwise")
                            .frame(maxWidth: .infinity)
                            .padding(.vertical, 12)
                    }
                    .buttonStyle(.borderedProminent)
                    .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
                }
                .padding(18)
            }
            .background(Color(.systemGroupedBackground))
            .navigationTitle("DroidDeck iOS")
        }
    }
}

private struct SpecLine: View {
    let label: String
    let value: String

    var body: some View {
        HStack {
            Text(label)
                .font(.subheadline)
                .foregroundStyle(.secondary)
            Spacer()
            Text(value)
                .font(.subheadline.monospaced())
                .foregroundStyle(.primary)
        }
    }
}
