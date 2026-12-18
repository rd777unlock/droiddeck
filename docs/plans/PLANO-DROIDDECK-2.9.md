# DroidDeck 2.9.0 — Edição Criativa, Privacidade & Comunidade

## 1. Novidades da Atualização 2.9.0
1. **Paleta de Comandos Spotlight (`Ctrl+K`) + Rotinas de 1 Clique (`ui/command-palette.js`):**
   - Busca instantânea em português natural para executar qualquer tarefa ou navegar sem caçar menus.
   - **3 Rotinas Multi-Passo Exclusivas:** *Check-up Completo de Bancada*, *Diagnóstico Instantâneo de Conexão & Drivers* e *Modo Ultra-Leve (PC DDR2/DDR3)*.
2. **Mural de Comunidade & Ajuda Mútua (`Sistema → Comunidade`, `ui/community.js`):**
   - Base de soluções verificadas por categoria (`Conexão USB`, `Samsung / Odin`, `iPhone / IPSW`, `Kernels / Fastboot`, `Limpeza Segura`, `Desempenho`) com botão para aplicar a solução direto no app e contagem de votos *"Ajudou"*.
   - **Moderador Automático de Privacidade & Segurança:** impede publicação de e-mails pessoais, telefones, senhas ou instruções inseguras/bypasses.
3. **Assistente Gratuito de Limpeza Segura de Bloatware (`ui/debloat-intel.js`):**
   - Inspirado no que usuários mais elogiam no ADB AppControl — porém **100% gratuito e sem paywall**.
   - Classifica pacotes Android em `Seguro limpar`, `Sistema` e `Essencial` com explicação em português e filtro rápido *"Seguros p/ limpeza (grátis)"*.
4. **Monitor Gráfico SVG ao Vivo de Bateria & Temperatura (`Saúde & Laudo`):**
   - Curva ao vivo em SVG puro (0% GPU, <1 KB de memória) + selo **"100% Local · Zero Telemetria"**.
5. **Gerenciador Direto de Drivers USB sem Redirect (`DriverService.cs` + `ui/device-database.json`):**
   - Baixa e instala Google USB Driver (`pnputil`), Platform-Tools, Samsung USB (WinGet), Apple Mobile Device Support (WinGet) e Zadig WinUSB direto no app.
   - Base ultraleve de aparelhos, chipsets, versões e modos carregada sob demanda (0 KB na inicialização).
6. **Central de Contas, Perfil & Perfis Prontos (`Sistema → Contas & Perfil`):**
   - Perfil local/oficina (usado no cabeçalho dos Laudos de Saúde), perfis prontos de 1 clique, densidade compacta, exportação/importação `.json` e **Tooltips descritivos em 100% dos controles (`ui/tooltips.js`)**.
7. **Auditoria de Privacidade & Instalador sem Erros:**
   - **0 dados pessoais hardcoded** em todo o código-fonte (auditado pelo `guardiao-privacidade-sistema`).
   - Instalador `DroidDeck-Setup-2.9.0.exe` encerra `adb.exe`, `scrcpy.exe`, `DroidDeck.exe` e `DroidDeck.Mcp.exe` automaticamente antes da cópia (`ExitCode=0`, `0` erros) e já inclui o `DroidDeck-Android.apk` (2.9.0) embutido.
8. **Limpar Vírus & Ameaças em 1 Clique (`SecurityCleanerService.cs` · `Dispositivo → Saúde & Laudo` e `Ctrl+K`):**
   - **100% sob demanda (zero processo em segundo plano / zero GPU):** varre pacotes Android via ADB procurando adware, limpadores falsos, apps instalados fora da loja (sideloaded), permissões abusivas de Acessibilidade e Administrador de Dispositivo, e arquivos `.apk` soltos em `/sdcard/Download`.
   - Botão **Limpar Vírus Agora (1 Clique):** desinstala adware conhecido, remove `.apk` suspeitos em Downloads, verifica e reativa o **Google Play Protect** e executa limpeza segura de cache temporário (`pm trim-caches`), tudo sem precisar de root.
   - Inclui varredura sob demanda de pastas no PC utilizando o **Windows Defender nativo (`MpCmdRun.exe`)**.
9. **Vendas Parceladas & Bloqueio Real MDM (`FinanceLockBetaService.cs` · `Sistema → Vendas MDM (Beta)`):**
   - **Funcionamento REAL via Android Enterprise Device Owner** (`DroidDeckDeviceAdminReceiver` + `LockOverlayActivity` com `DevicePolicyManager.setLockTaskPackages` e `startLockTask()` Kiosk transparente) embutido no **`DroidDeck-Android-2.9.0.apk`** (`com.droiddeck.companion`).
   - **Fluxo completo em 5 etapas reais (com consentimento contratual do comprador):**
     1. **Verificar Prontidão MDM:** valida se o aparelho está recém-formatado sem contas Google/Samsung antes de provisionar.
     2. **Provisionar MDM Real (`dpm set-device-owner`):** instala automaticamente o `DroidDeck-Android.apk` embutido e registra o DroidDeck como `Device Owner` oficial do Android.
     3. **Bloquear (Kiosk Real):** ativa a tela contratual de cobrança em modo Kiosk real exibindo o nome da loja, parcelas em aberto, botão de ligar para o suporte da loja e discagem de emergência (190).
     4. **Desbloquear:** libera imediatamente o modo Kiosk (`ACTION_UNLOCK`).
     5. **Quitar & Liberar MDM:** executa `clearDeviceOwnerApp()` oficial para remover definitivamente o vínculo empresarial quando o cliente quita o aparelho.
   - **Nota sobre Samsung Knox Guard / KME:** o Android Enterprise Device Owner funciona de forma real em aparelhos Samsung, Motorola, Xiaomi, Pixel e Android 8–15; já o ecossistema **Samsung Knox Guard / KME** exige credenciamento corporativo oficial junto à Samsung (não pode ser emulado por apps externos). Controle remoto pela internet fora da loja poderá ser conectado a um servidor nuvem dedicado em versão futura.
