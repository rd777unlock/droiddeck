<div align="center">

![DroidDeck 2.9 — Универсальный центр для Android и iOS](docs/assets/hero-banner.jpg)

# DroidDeck 2.9.0

**Лёгкий универсальный комплекс для диагностики Android и iOS, оценки устройств (0–100 в стиле 3uTools), встроенного зеркалирования экрана, очистки от угроз в 1 клик, прошивки, реального Android Enterprise MDM, локального ИИ и MCP-моста.**

[🇺🇸 English](./README.md) · [🇧🇷 Português (Brasil)](./README.pt-BR.md) · **🇷🇺 Русский**

[![Версия](https://img.shields.io/badge/Version-2.9.0-22D3EE?style=for-the-badge)](./CHANGELOG.md)
[![Приватность](https://img.shields.io/badge/100%25%20Local-Zero%20Telemetry-10B981?style=for-the-badge)](#приватность-безопасность-и-прозрачность-mdm)
[![Платформы](https://img.shields.io/badge/Windows%20%7C%20Linux%20%7C%20Android%20%7C%20iOS-6366F1?style=for-the-badge)](#кроссплатформенная-экосистема)
[![Лицензия MIT](https://img.shields.io/badge/License-MIT-F59E0B?style=for-the-badge)](./LICENSE)

[Новое в 2.9.0](#ключевые-возможности-v290) · [Автообновление](#система-автоматических-обновлений) · [Благодарности и scrcpy](#благодарности-open-source-проектам) · [Матрица проверок](./CREDITS.md) · [Архитектура](./ARCHITECTURE.md) · [Релизы](https://github.com/rd777unlock/droiddeck/releases)

</div>

---

## Обзор

![Основные функции DroidDeck 2.9](docs/assets/features-showcase.jpg)

**DroidDeck** создан для **минимального потребления ОЗУ и ЦП без требований к дискретной видеокарте** (плавно работает даже на старых сервисных ПК с DDR2/DDR3). Современный интерфейс **Liquid Glass** (Базовый режим + бесплатный Pro-режим) объединяет реальные, проверенные инструменты для сервисных инженеров, разработчиков и опытных пользователей.

---

## Ключевые возможности (v2.9.0)

| Модуль | Назначение | Статус |
| :--- | :--- | :---: |
| **Стендовый тест и оценка 0–100 (в стиле 3uTools)** | Выполняет 9 реальных ADB-проверок оборудования (циклы и состояние батареи, разрешение/OEM-панель экрана, Samsung Knox `0x0`, Verified Boot, тачскрин, датчики HAL, камеры Camera2 HAL, аудио, Wi-Fi/BT/SIM, память) + тест вибромотора + печатный HTML-отчёт. | ✅ Проверено вживую |
| **Встроенное зеркалирование (`scrcpy`) + умный фокус** | Зеркалирование 60–120 FPS на базе **[Genymobile/scrcpy](https://github.com/Genymobile/scrcpy)** с мгновенным переключением клавиатуры по клику: клик по экрану Android → ввод на Android; клик в любом месте ПК → мгновенный возврат клавиатуры на ПК. | ✅ Проверено вживую |
| **Локальный ИИ на смартфоне (`llama.cpp`)** | Автоматическая загрузка и установка официального бинарника **[ggml-org/llama.cpp](https://github.com/ggml-org/llama.cpp)** (`llama-server` Android ARM64) в 1 клик + запуск GGUF-моделей (Qwen 2.5 / Llama 3.2) прямо на смартфоне с потоковым чатом на ПК. | ✅ Проверено вживую |
| **Выделенная вкладка MDM и рассрочки (Beta)** | Реальный **Android Enterprise Device Owner** (`DroidDeckDeviceAdminReceiver` + `LockOverlayActivity` с прозрачным Kiosk-режимом `startLockTask()`) встроен в `DroidDeck-Android-2.9.0.apk`, с официальным снятием при полной оплате (`clearDeviceOwnerApp`). | ✅ APK проверен |
| **Очистка угроз в 1 клик (по запросу)** | Проверка Android через ADB без root (рекламное ПО, сторонние приложения, злоупотребление правами Спецвозможностей/Администратора, лишние `.apk` в Downloads, Google Play Protect, безопасная очистка кэша) + проверка папки ПК через встроенный Windows Defender. | ✅ Проверено |
| **Палитра команд Spotlight (`Ctrl+K`) + 3 сценария** | Мгновенный поиск по всем функциям и 3 многошаговые автоматизации в 1 клик (*Полный стендовый чек-ап*, *Диагностика USB и драйверов*, *Ультралёгкий режим DDR2/DDR3*). | ✅ Проверено |
| **Прошивка, ядра и прямая установка USB-драйверов** | Инструменты для Samsung (Odin), Motorola, Xiaomi, Pixel и Apple iPhone (официальный каталог **[IPSW.me](https://ipsw.me/)** с проверкой SHA-1), безопасный Fastboot и установка драйверов без переходов в браузер. | ✅ Проверено |
| **Бесплатный помощник очистки Bloatware и MCP-сервер** | Безопасная классификация пакетов Android без платных ограничений, живой SVG-график батареи/температуры, резервные копии с SHA-256 и сервер **`DroidDeck.Mcp`** (stdio + Named Pipe). | ✅ Проверено вживую |

---

## Кроссплатформенная экосистема

![Кроссплатформенная экосистема DroidDeck](docs/assets/multiplatform-ecosystem.jpg)

| Платформа | Пакет / Проект | Возможности |
| :--- | :--- | :--- |
| **Windows 10/11 (x64)** | `DroidDeck-Setup-2.9.0.exe` / Portable ZIP | Основное приложение `.NET 10` + WebView2 Liquid Glass, `scrcpy`, ADB, iOS/IPSW, тест 0–100, очистка угроз, реальный MDM, драйверы, MCP и встроенный APK. |
| **Android (8.0 – 15+)** | `DroidDeck-Android-2.9.0.apk` *(95 КБ, подпись v2+v3)* | Ультралёгкий компаньон (`com.droiddeck.companion`) + реальный **Device Owner MDM** и Kiosk. |
| **Linux (x64)** | `DroidDeck-Linux-2.9.0-x64.tar.gz` | Нативный хост `.NET 10` + полный интерфейс + `DroidDeck.Mcp` + `install-linux.sh`. |
| **iOS (SwiftUI Beta)** | `ios/DroidDeckIOS/` + `.github/workflows/build-ios.yml` | Нативное приложение SwiftUI (телеметрия, проверка IPSW, LAN-мост), собирается в GitHub Actions (`macos-15`). |
| **MCP-сервер** | `DroidDeck.Mcp` *(Windows и Linux)* | UTF-8 stdio MCP-сервер + локальный мост Named Pipe (`DroidDeck_McpBridge`) для ИИ-агентов. |

---

## Система автоматических обновлений

В DroidDeck встроена **замкнутая система автообновления (`UpdateService.cs`)**:

1. **Официальный источник по умолчанию:** приложение автоматически проверяет `https://api.github.com/repos/rd777unlock/droiddeck/releases/latest` при запуске без блокировки интерфейса.
2. **Тихое обновление без ошибок:** установщик Inno Setup (`installer/DroidDeck.iss`) автоматически завершает блокирующие процессы (`DroidDeck.exe`, `DroidDeck.Mcp.exe`, `scrcpy.exe`, `adb.exe`) перед заменой файлов, сохраняя все пользовательские настройки.
3. **Автоматический CI/CD:** `scripts/smart-build.ps1` (инкрементальная сборка по SHA-256) и `.github/workflows/auto-release.yml` автоматически проверяют, собирают и публикуют новые релизы.

---

## Благодарности Open-Source проектам

DroidDeck с уважением использует и указывает авторство всех ключевых открытых проектов (полная таблица и матрица проверок — в **[CREDITS.md](./CREDITS.md)**):

- **[Genymobile/scrcpy](https://github.com/Genymobile/scrcpy)** *(Apache-2.0)* — Зеркалирование экрана Android с минимальной задержкой, запись MP4 и нативный ввод (`LICENSE.txt` сохранён в папке `scrcpy/`).
- **[ggml-org/llama.cpp](https://github.com/ggml-org/llama.cpp)** *(MIT)* — Официальный движок `llama-server` Android ARM64 для локального запуска GGUF-моделей.
- **[Google Android SDK Platform-Tools](https://developer.android.com/tools/releases/platform-tools)** — Официальные `adb` и `fastboot`.
- **[libimobiledevice](https://github.com/libimobiledevice/libimobiledevice)** *(LGPL-2.1+)* и **[IPSW.me](https://ipsw.me/)** — Диагностика iOS и каталог подписанных прошивок Apple.
- **[Android Enterprise DevicePolicyManager](https://developer.android.com/work/dpc/dedicated-devices)**, **[Inno Setup 6](https://jrsoftware.org/isinfo.php)** и **[.NET 10 / WebView2](https://github.com/dotnet/runtime)**.

---

## Приватность, безопасность и прозрачность MDM

- **100% локально · без телеметрии:** никакие личные данные или серийные номера устройств не отправляются на сторонние серверы.
- **Проверенный чистый репозиторий:** автоматические проверки блокируют утечку токенов, приватных ключей и личных данных.
- **Прозрачность MDM и Samsung Knox:** вкладка **MDM (Beta)** использует официальный **Android Enterprise Device Owner** с явным согласием покупателя, прозрачным экраном контактов поддержки/экстренного вызова и полным снятием после оплаты (`clearDeviceOwnerApp`). Работает на чистых сброшенных устройствах Android 8–15 без привязанных аккаунтов. *Samsung Knox Guard / KME* требует официальной корпоративной учётной записи Samsung.
- **Политика безопасности:** DroidDeck **не содержит** инструментов обхода FRP, iCloud, изменения IMEI или взлома защиты устройств.

---

## Сборка из исходного кода

```powershell
# Инкрементальная сборка (Windows, MCP, Linux, Android, iOS)
.\scripts\smart-build.ps1 -NoPublish

# Исполняемый файл Windows x64 (.NET 10 SDK)
dotnet publish .\DeviceHub.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o .\publish-win

# Установщик Windows (Inno Setup 6)
iscc .\installer\DroidDeck.iss
```

Подробная карта исходного кода — в **[ARCHITECTURE.md](./ARCHITECTURE.md)**, история версий (`v2.5.0` → `v2.9.0`) — в **[CHANGELOG.md](./CHANGELOG.md)**, а полная матрица авторства и тестирования — в **[CREDITS.md](./CREDITS.md)**.

---

<div align="center">

Распространяется под лицензией **MIT** — см. [LICENSE](./LICENSE).

</div>
