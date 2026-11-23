# UnderMine Launcher

Avalonia-лаунчер для игровых серверов UnderMine: вход, выбор сервера, синхронизация
клиента по манифесту, установка Java и запуск Minecraft.

## Стек

- .NET 9, Avalonia 11
- `Microsoft.Extensions.Hosting` / DI
- Serilog (консоль + файл)
- Velopack (упаковка Windows-релиза)
- xUnit

## Структура

```
UnderMineLauncher/
├── Core/Game/       синхронизация файлов, Java, natives, запуск процесса
├── Core/Network/    AuthService / UserClient, ошибки API
├── IU/              Avalonia-окна, контролы, стили
├── Models/          DTO и настройки
├── Services/        системная информация, профиль, сессия, прогресс
└── Program.cs       bootstrap, DI, логирование
UnderMine.Tests/     unit-тесты
```

## Запуск для разработки

1. Запустите свой API авторизации с нужными эндпоинтами `/api/v1.0/*` (или укажите
   адрес уже работающего API).
2. Скопируйте `.env.example` в `.env` и укажите свой `API__BaseUrl`
   (в примерах используется заглушка `https://api.example.com`).
3. Соберите и запустите:

```bash
dotnet build UnderMineLauncher.sln
dotnet run --project UnderMineLauncher/UnderMineLauncher.csproj
```

Конфигурация читается из `appsettings.json` и переменных окружения (`API__*`);
`.env` рядом с исполняемым файлом имеет приоритет. Укажите адрес своего API
в `appsettings.json` (`Api:BaseUrl`) или в `.env`.

Java ищется в таком порядке: путь из настроек → `<InstallationPath>/runtime/jre-*` →
системная Java → API (`/api/v1.0/java/{major}`). Скачанный с API архив проверяется по
размеру и SHA-256 и распаковывается в `runtime/jre-<major>`; прямой доступ к Adoptium
из лаунчера больше не используется.

## Тесты

Полный прогон одной командой (restore → build → test, остановка при первой ошибке):

```powershell
# Windows / PowerShell
.\run-tests.ps1
.\run-tests.ps1 -Configuration Release
.\run-tests.ps1 -Filter "FullyQualifiedName~ReportService"
```

```bash
# Linux / macOS / CI (нужен .NET 9 SDK)
./run-tests.sh
./run-tests.sh Release
./run-tests.sh Debug "FullyQualifiedName~ReportService"
```

`-NoRestore` / `NO_RESTORE=1` пропускает `dotnet restore`.

Ручной вариант:

```bash
dotnet test UnderMineLauncher.sln
```

Покрыты: разбор манифеста/classpath, безопасность путей, prune-политики, Java runtime,
профиль, прогресс, системные метаданные.

## Сборка и релиз

CI находится в `.github/workflows/build-release.yml`: по тегу `vX.Y.Z` собирается
Windows-версия (`win-x64`) и упаковывается Velopack (`vpk pack`). Linux/macOS-упаковка
пока отложена.

Локально:

```bash
dotnet publish UnderMineLauncher/UnderMineLauncher.csproj -c Release -r win-x64 --self-contained true -o publish
dotnet tool install --global vpk
vpk pack --packId UnderMine --packVersion 1.0.0 --packDir publish --mainExe UnderMineLauncher.exe --outputDir Releases
```

## Хранение данных

- `%AppData%/UnderMine/settings.json` — настройки (память, Java, папка установки).
- `%AppData%/UnderMine/session.json` — сохранённый JWT для автологина.
- `%AppData%/UnderMine/launcher-logs/` — подробные логи запуска.
- `%AppData%/UnderMine/runtime/jre-<major>/` — скачанные с API JRE.
- Игровые инстансы: `<InstallationPath>/instances/<ServerName>/`.
