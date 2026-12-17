import SwiftUI

struct IpswFirmwareItem: Identifiable, Decodable {
    var id: String { "\(version)-\(buildid)" }
    let version: String
    let buildid: String
    let signed: Bool
    let releasedate: String?
    let url: String
}

private struct IpswDeviceResponse: Decodable {
    let name: String
    let firmwares: [IpswFirmwareItem]
}

struct IpswCheckerView: View {
    let modelIdentifier: String
    @State private var firmwares: [IpswFirmwareItem] = []
    @State private var loading = false
    @State private var errorMsg: String?

    var body: some View {
        NavigationStack {
            List {
                if loading {
                    ProgressView("Consultando servidores oficiais ipsw.me…")
                } else if let err = errorMsg {
                    Text(err).foregroundStyle(.red)
                } else {
                    ForEach(firmwares.prefix(15)) { fw in
                        HStack {
                            VStack(alignment: .leading, spacing: 3) {
                                Text("iOS \(fw.version) (\(fw.buildid))")
                                    .font(.headline)
                                Text(fw.releasedate?.prefix(10) ?? "Apple Oficial")
                                    .font(.caption)
                                    .foregroundStyle(.secondary)
                            }
                            Spacer()
                            Text(fw.signed ? "Assinado" : "Expirado")
                                .font(.caption.bold())
                                .padding(.horizontal, 8)
                                .padding(.vertical, 4)
                                .background((fw.signed ? Color.green : Color.secondary).opacity(0.15), in: Capsule())
                                .foregroundStyle(fw.signed ? .green : .secondary)
                        }
                    }
                }
            }
            .navigationTitle("IPSW Oficial")
            .toolbar {
                Button("Atualizar") { Task { await loadCatalog() } }
            }
            .task { await loadCatalog() }
        }
    }

    private func loadCatalog() async {
        loading = true
        errorMsg = nil
        let targetId = (modelIdentifier.hasPrefix("iPhone") || modelIdentifier.hasPrefix("iPad")) ? modelIdentifier : "iPhone13,2"
        guard let url = URL(string: "https://api.ipsw.me/v4/device/\(targetId)?type=ipsw") else {
            loading = false
            return
        }
        do {
            let (data, _) = try await URLSession.shared.data(from: url)
            let decoded = try JSONDecoder().decode(IpswDeviceResponse.self, from: data)
            firmwares = decoded.firmwares.sorted { ($0.signed ? 1 : 0) > ($1.signed ? 1 : 0) }
        } catch {
            errorMsg = "Falha ao consultar ipsw.me: \(error.localizedDescription)"
        }
        loading = false
    }
}
