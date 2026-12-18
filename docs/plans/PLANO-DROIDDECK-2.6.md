# Plano Mestre e Catálogo Completo — DroidDeck 2.6.0

## 1. Correção Crítica de Conexão iPhone (Diagnóstico ao Vivo)
- **Causa raiz identificada no iPhone 12 (`iPhone13,2`, `Rd7`, iOS `27.0`):**
  1. `irecovery -q` era executado em todo ciclo mesmo com iPhone em Modo Normal conectado, disputando o handle USB com o `usbmuxd`.
  2. Qualquer atraso momentâneo do `lockdownd` zerava `_activeIos = null`, derrubando o iPhone para `Offline`.
  3. Abas como **Arquivos**, **Aplicativos**, **Backups**, **Capturar tela** e **Reiniciar** exigiam apenas Android ADB (`TryGetDevice`), desconectando/bloqueando ações no iPhone.
- **Solução aplicada na v2.6.0:**
  - `IosService.GetDevicesStableAsync`: consulta `irecovery` apenas quando não há iPhone em Modo Normal; mantém cache resiliente e exige 2 leituras vazias consecutivas antes de marcar offline.
  - Roteamento nativo completo para iPhone em todas as abas: **Arquivos** via `afcclient.exe` (`/`, `/DCIM`, `/Downloads`, `/Books`, `/Music`), **Aplicativos** via `ideviceinstaller.exe` (`-l`, `-i .ipa`, `-U`), **Backups** via `idevicebackup2.exe`, **Captura** via `idevicescreenshot.exe` e **Reiniciar** via `idevicediagnostics.exe`.

## 2. Visual Apple Liquid Glass (suave, sem AI slop) + Modo Pro Distinto
- **Modo Básico (Normal):** estética **Apple Liquid Glass** clara e refinada (superfícies translúcidas com `backdrop-filter: blur(18px) saturate(160%)`, borda especular superior de `1px`, sombra diurna suave, zero neon/aurora/slop), mostrando apenas o essencial.
- **Modo Pro (Gratuito — contraste visual e funcional claro):** ativa a **Barra Pro Studio** no topo com atalhos diretos (`Smart Flash IPSW`, `ADB Wi-Fi`, `Clipboard`, `Notificações`, `scrcpy Pro`, `Terminal ADB`, `MCP Studio`), selo `PRO` destacado na marca, ficha técnica expandida (`ECID`, `Wi-Fi MAC`, `Modelo Placa`, `RAM`, `IP`) e todos os módulos técnicos desbloqueados.

## 3. Smart Flash / IPSW Oficial integrado (`api.ipsw.me` → CDN Apple)
- Download direto de firmwares oficiais Apple (`updates.cdn-apple.com`) consultados em tempo real via **`https://api.ipsw.me/v4/device/{ProductType}?type=ipsw`**, com status **Assinado (Apple Oficial)**, tamanho, Build ID, progresso em tempo real e instalação direta via `idevicerestore.exe` (mantendo dados ou restauração limpa com confirmação).

### Faixa completa de modelos de iPhone suportados (ID de hardware → Modelo → Versões iOS)
| ID (`ProductType`) | Modelo de Lançamento | Tela / Recorte | Faixa de Versões iOS |
| --- | --- | --- | --- |
| `iPhone17,1` / `17,2` | iPhone 16 Pro / Pro Max | Dynamic Island · Titânio | iOS 18.0 – 27.x (Atual) |
| `iPhone17,3` / `17,4` / `17,5` | iPhone 16 / 16 Plus / 16e | Dynamic Island / Notch | iOS 18.0 – 27.x (Atual) |
| `iPhone16,1` / `16,2` | iPhone 15 Pro / Pro Max | Dynamic Island · Titânio | iOS 17.0 – 27.x (Atual) |
| `iPhone15,4` / `15,5` | iPhone 15 / 15 Plus | Dynamic Island | iOS 17.0 – 27.x (Atual) |
| `iPhone15,2` / `15,3` | iPhone 14 Pro / Pro Max | Dynamic Island | iOS 16.0 – 27.x (Atual) |
| `iPhone14,7` / `14,8` | iPhone 14 / 14 Plus | Notch | iOS 16.0 – 27.x (Atual) |
| `iPhone14,2` / `14,3` / `14,4` / `14,5` | iPhone 13 / mini / Pro / Pro Max | Notch | iOS 15.0 – 27.x (Atual) |
| `iPhone14,6` | iPhone SE (3ª geração) | Clássico | iOS 15.4 – 27.x (Atual) |
| `iPhone13,1` / `13,2` / `13,3` / `13,4` | iPhone 12 / mini / Pro / Pro Max | Notch | iOS 14.1 – 27.x (Atual) |
| `iPhone12,1` / `12,3` / `12,5` | iPhone 11 / Pro / Pro Max | Notch | iOS 13.0 – 27.x (Atual) |
| `iPhone12,8` | iPhone SE (2ª geração) | Clássico | iOS 13.4 – 18.x |
| `iPhone11,2` / `11,4` / `11,6` / `11,8` | iPhone XS / XS Max / XR | Notch | iOS 12.0 – 18.x |
| `iPhone10,1` – `10,6` | iPhone 8 / 8 Plus / X | Clássico / Notch | iOS 11.0 – 16.7.x |

## 4. Conta Apple / Google Play para instalação de aplicativos
- **iPhone (iOS):** integração com **Apple ID via `ipatool`** (autenticação oficial com 2FA sem salvar senha em texto puro no app) para buscar e baixar `.ipa` oficial + instalação direta via `ideviceinstaller.exe` (`Instalar .ipa`).
- **Android:** busca direta integrada à **Google Play Store logada no aparelho** (`market://search?q=...`) para instalação oficial em 1 toque + instalação de `.apk`.

## 5. Validação Funcional Real (iPhone 12 + Emulador Android `Small_Phone` + Agente Testador)
- Teste ao vivo no **iPhone 12 conectado** (estabilidade contínua, tela 3uTools, catálogo `api.ipsw.me`, AFC Arquivos, `ideviceinstaller` Apps).
- Boot do **Emulador Android (`Small_Phone`)** conectado via ADB como dispositivo USB real + testes funcionais reais (status, arquivos, apps, captura, teclas, MCP CRUD).
- **Agente Testador de Todos os Botões e Revisão Geral:** audita todos os `data-action`, `data-page`, `data-folder`, `data-key`, fluxos de UI e resultados reais de execução.
