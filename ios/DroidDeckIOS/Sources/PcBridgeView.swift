import SwiftUI

struct PcBridgeView: View {
    @ObservedObject var bridge: CompanionNetworkService
    @AppStorage("pcHost") private var pcHost = ""

    var body: some View {
        NavigationStack {
            Form {
                Section("Conexão com DroidDeck Desktop (Windows / Linux)") {
                    TextField("Ex.: 192.168.1.50", text: $pcHost)
                        .keyboardType(.numbersAndPunctuation)
                        .autocorrectionDisabled()
                    Button("Testar conexão com o PC") {
                        Task { await bridge.pingDesktop(host: pcHost) }
                    }
                    Text(bridge.desktopStatus)
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                }

                Section("Sobre a versão iOS Beta") {
                    Text("Utiliza exclusivamente APIs oficiais da Apple (SwiftUI, Network, URLSession e catálogo oficial ipsw.me). Para backups locais, transferência AFC e atualização IPSW via USB, conecte o iPhone ao DroidDeck Desktop.")
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                }
            }
            .navigationTitle("Ponte PC")
        }
    }
}
