# Зависимости 1.1.0

| Компонент | Условия и применение |
|---|---|
| Windows x64, Win32, SCM, DPAPI, Windows PowerShell | По лицензии Microsoft для Windows. Системные API и среда сборки, не поставляются |
| .NET Framework 4.8/4.8.1, WPF и csc | Лицензия Microsoft .NET Framework. Используются установленные компоненты Windows. См. [поддерживаемые версии](https://learn.microsoft.com/en-us/dotnet/framework/install/versions-and-dependencies) |
| WireGuard для Windows, wireguard.exe и wg.exe | Внешнее приложение. Исходники [клиента Windows](https://git.zx2c4.com/wireguard-windows/about/) распространяются по MIT. Драйвер, служба и сторонние файлы в архив не включены, сохраняют свои условия |
| GitHub REST API | Сетевой сервис, используется только после настройки издателем и ручного запроса. [Документация](https://docs.github.com/en/rest/releases/releases) |
| Git | Инструмент подготовки исходников. GPL-2.0, не требуется для работы клиента, не включён в поставку |

Сборки .NET перечислены в Build.ps1. Пакетов NuGet, внешних библиотек из сети, встроенного WireGuard или AmneziaWG нет. Графика генерируется кодом проекта. Перед публикацией подтвердите права на фирменные материалы, исходники и лицензию.

## WebSetup

С вашего согласия WebSetup загружает только недостающие компоненты с официальных сайтов по HTTPS. Установщик проверяет подписи через WinVerifyTrust, для .NET проверяет имя издателя Microsoft Corporation, для WireGuard дополнительно сверяет SHA-256. Сами компоненты не включены в выпуск.

- [Адрес .NET Framework 4.8 в манифесте Microsoft](https://github.com/microsoft/dotnet-framework-docker/blob/main/manifest.versions.json)
- [Установщики WireGuard](https://download.wireguard.com/windows-client/) и [контрольная сумма WireGuard 1.1.1 x64 в WinGet](https://github.com/microsoft/winget-pkgs/blob/master/manifests/w/WireGuard/WireGuard/1.1.1/WireGuard.WireGuard.installer.yaml)

Реальная установка компонентов и UAC не проверялись. При недоступности конкретного пакета установите компоненты вручную из официальных источников и снова запустите WebSetup.