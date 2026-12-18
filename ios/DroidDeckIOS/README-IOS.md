# DroidDeck iOS Companion (Beta 2.9.0)

Native SwiftUI companion app for iOS 17+ featuring:
- Live iPhone telemetry dashboard (`DeviceDashboardView.swift`)
- Official Apple-signed firmware checker via IPSW.me (`IpswCheckerView.swift`)
- Local LAN bridge status check with DroidDeck Desktop (`PcBridgeView.swift` + `CompanionNetworkService.swift`)

## Building (macOS / GitHub Actions)

Built automatically on `macos-15` via `.github/workflows/build-ios.yml` (generates `DroidDeck-iOS-Beta-2.9.0-unsigned.ipa`):

```bash
brew install xcodegen
cd ios/DroidDeckIOS
xcodegen generate
xcodebuild -project DroidDeckIOS.xcodeproj -scheme DroidDeckIOS -configuration Release -sdk iphoneos -destination 'generic/platform=iOS' CODE_SIGNING_ALLOWED=NO build
```
