# DroidDeck iOS (Beta 2.7.0)

Projeto nativo em **SwiftUI (Apple Liquid Glass)** utilizando apenas APIs oficiais da Apple.

## Como compilar o `.ipa` (macOS ou GitHub Actions)
1. **No macOS com Xcode 16+:**
   ```bash
   brew install xcodegen
   xcodegen generate
   open DroidDeckIOS.xcodeproj
   ```
   Selecione seu Apple ID em **Signing & Capabilities** e clique em **Run** ou **Archive**.

2. **Sem Mac (via GitHub Actions):**
   Suba este repositório para o GitHub — o workflow `.github/workflows/build-ios.yml` compila automaticamente um artefato `DroidDeckIOS-unsigned.ipa` no runner `macos-15`.
