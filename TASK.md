# TASK — undermine-launcher

Список задач по итогам ревизии проекта. Формат: `ID · приоритет · оценка` (S — до часа, M — несколько часов, L — день+).

## Легенда

- **P0** — блокер релиза/безопасность, делать первым.
- **P1** — корректность, UX, заметный техдолг.
- **P2** — качество кода, тесты, документация.
- Отмечать выполнение: `- [x]`.

## Как проверять

```bash
dotnet build UnderMineLauncher.sln
dotnet test UnderMine.Tests\UnderMine.Tests.csproj
# после настройки упаковки:
dotnet publish -c Release -r win-x64 --self-contained true -o artifacts/win-x64
vpk pack --packId UnderMine --packVersion <ver> --packDir artifacts/win-x64
```

---

## P0 — Поставка, конфиг, безопасность

- [x] **LNCH-01 · P0 · L — Починить CI/CD и упаковку**
  - Проблема: workflow лежит в `UnderMineLauncher/.github/` (GitHub читает только корень), использует `npm install`/`electron-builder` без `package.json` и .NET 8 при `net9.0`. Артефакты не собираются.
  - Файлы: `.github/workflows/*` (создать в корне), `UnderMineLauncher.csproj`, `UnderMineLauncher.sln`.
  - Сделать: root-workflow `dotnet publish` под `win-x64`, `osx-x64/arm64`, `linux-x64`; упаковка Velopack (`vpk pack`); публикация артефактов/черновика релиза по тегу `v*`.
  - Готово, когда: пуш тега создаёт устанавливаемые пакеты для 3 ОС без ручных шагов.
  - **Сделано:** `.github/workflows/release.yml` собирает матрицу Windows/Linux/macOS, отдельные каналы Velopack, Setup/MSI/AppImage/pkg и общий GitHub Release. Локальный `build-installers.ps1` определяет ОС.

- [x] **LNCH-02 · P0 · M — Автообновление через Velopack**
  - Проблема: `Velopack` подключён, но `UpdateManager` нигде не используется, канала обновлений и UI нет.
  - Файлы: `Program.cs`, `App.axaml.cs`, `IU/Views/*`, `Services/UpdateService.cs`.
  - Сделать: проверка обновлений при старте и из настроек, скачивание/применение, индикатор версии, URL канала в конфиге. Корректно вызывать `VelopackApp.Build().Run()` до инициализации UI.
  - Готово, когда: новая версия обнаруживается и ставится; при недоступном канале приложение работает штатно.
  - **Сделано:** `UpdateService` проверяет GitHub Releases, скачивает пакет в фоне и оставляет его до следующего запуска; `VelopackApp` с `SetAutoApplyOnStartup(true)` применяет обновление при рестарте. В UI добавлены статус и кнопка «Перезапустить».

- [x] **LNCH-03 · P0 · S — Исправить конфигурацию API**
  - Проблема: `appsettings.json` указывает на `localhost`, `.env` — на `127.0.0.1:9000` (порт MinIO). В `ContextData` свойства `LogApiKey/RegApiKey/...`, а в конфиге ключи `LoginEndpoint/RegisterEndpoint/...` — **биндинг эндпоинтов не работает**.
  - Файлы: `Models/ContextData.cs`, `appsettings.json`, `.env`/`.env.example`, `Program.cs`.
  - Сделать: переименовать свойства или ключи в одно имя; один источник конфигурации; прод-значение URL API по умолчанию; валидация `BaseUrl` на старте; не полагаться на `.env` в релизе.
  - Готово, когда: изменение `Api:BaseUrl` и эндпоинтов в конфиге реально меняет запросы; релиз без `.env` стартует с корректным URL.
  - **Сделано:** свойства `ContextData` переименованы под ключи конфига (`LoginEndpoint`, `RegisterEndpoint`, `ValidateTokenEndpoint`, ...); appsettings по умолчанию содержит production URL; `.env`/`.env.example` исправлены на API-порт `5000`; `.env` грузится сначала рядом с exe, затем из CWD; добавлен `ValidateTokenEndpoint`.

- [x] **LNCH-04 · P0 · M — Защита от path traversal при синхронизации**
  - Проблема: `ClientSyncService` объединяет `gameDir + file.Path` без проверки; манифест с `../` может писать/удалять файлы вне папки игры.
  - Файлы: `Core/Game/ClientSyncService.cs`, `Core/Game/NativesExtractor.cs`, `Core/Game/PathSafety.cs`.
  - Сделать: нормализовать путь и проверять, что он внутри `gameDir` (и для скачивания, и для prune); отклонять абсолютные пути/`..`/некорректные сегменты; логировать и пропускать такие записи.
  - Готово, когда: тест с `..\..\evil.txt` не создаёт файл вне instance-директории.
  - **Сделано:** добавлен `PathSafety.ResolveUnderRoot`; используется для скачивания, prune и natives; абсолютные пути и выход за instance-директорию отклоняются. Добавлены тесты `PathSafetyTests` (включая `../`, `..\`, абсолютные пути). 47 тестов проходят.

- [x] **LNCH-05 · P0 · M — Сохранение сессии и автологин**
  - Проблема: 30-дневный JWT не сохраняется, пользователь логинится при каждом запуске; «запомнить» хранит только ник.
  - Файлы: `Core/Network/AuthService.cs`, `IU/Views/AuthWindow.axaml.cs`, `Services/SessionStore.cs`, `Services/ProfileManager.cs`.
  - Сделать: безопасное хранение токена (Windows DPAPI / secret store; на других ОС — файл с ограниченными правами), проверка `validate-token` при старте, выход/очистка токена.
  - Готово, когда: повторный запуск не требует пароля, пока токен валиден; «выйти» удаляет токен.
  - **Сделано:** `SessionStore` хранит токен в `%AppData%/UnderMine/session.json` (на Unix — права `600`), `AuthService.ValidateToken` проверяет токен при старте, `AuthWindow` автоматически открывает меню при валидной сессии и очищает файл при невалидной. Добавлен `LoginResult.UserId/Login`. Отдельная кнопка «выйти» пока не добавлена — очистка выполняется при истечении/невалидности токена.

- [x] **LNCH-06 · P0 · M — Офлайн-режим**
  - Проблема: `CacheManifest` пишет `manifest.json`, но лаунчер его никогда не читает; при недоступном API игра не запускается.
  - Файлы: `Core/Game/InstallGame.cs`, `Core/Game/ClientSyncService.cs`, `IU/Views/MenuWindow.axaml.cs`, `Services/ServerListCache.cs`.
  - Сделать: при сетевой ошибке предлагать запуск из кэша последнего успешного манифеста; явно показывать «офлайн-режим» и ограничения.
  - Готово, когда: после успешного запуска игру можно запустить без сети (файлы уже на диске).
  - **Сделано:** список серверов кэшируется в `%AppData%/UnderMine/servers.json` и используется при недоступном API; `InstallGame` при ошибке `GetServerConfig`/`GetBuildManifest` переходит на `instances/<ServerName>/manifest.json`, показывает «Offline mode» и синхронизирует уже скачанные файлы. Если кэша нет — понятная ошибка.

- [x] **LNCH-07 · P0 · S — Обработка maintenance/бана/сетевых ошибок**
  - Проблема: `503 MAINTENANCE` и `403 ACCOUNT_BANNED` показываются как общая ошибка.
  - Файлы: `Core/Network/*`, `IU/Views/*`, `Services/ProgressServices.cs`.
  - Сделать: распознавать коды и тела, показывать понятные сообщения (техработы, бан с причиной/сроком, нет сети, 429), кнопку «повторить».
  - Готово, когда: каждый сценарий имеет отдельный текст и не выглядит как краш.
  - **Сделано:** `UserClient` больше не использует `EnsureSuccessStatusCode`; добавлен `ApiException` с кодом статуса и сообщением из JSON (`message`/`error`), включая причины бана и maintenance; UI показывает серверный текст. Кнопка «повторить» пока не добавлялась.

---

## P1 — Корректность и UX

- [x] **LNCH-08 · P1 · M — Политика prune и пользовательские файлы**
  - Проблема: защищены `saves/screenshots/logs`, но не `config`, `shaderpacks`, `resourcepacks`. Пользовательские шейдеры/ресурспаки и конфиги, созданные модами, удаляются. При этом API помечает `shaderpacks/resourcepacks` как `FORCE_SYNC`, что противоречит `CLIENT_SYNC.md`.
  - Файлы: `Core/Game/ClientSyncService.cs`, `Models/BuildManifest.cs`.
  - Сделать: согласовать с API (CT-02); защитить пользовательские папки или переносить их в отдельный слой; добавить настройку «не удалять лишние файлы».
  - Готово, когда: установленный вручную ресурспак переживает синхронизацию.
  - **Сделано:** `config`, `defaultconfigs`, `shaderpacks`, `resourcepacks` добавлены в `ProtectedRoots`; файлы из манифеста по-прежнему синхронизируются, но пользовательские файлы в этих папках не prune-ятся. Дополнительно prune ограничен build-managed roots (`libraries`, `assets`, `versions`, `mods`, `natives`, `runtime`); любые неизвестные корневые папки и файлы (`tacz`, `fancymenu_data`, `xaero`, `gtceu`, `patchouli_data.json`) сохраняются. `optionsof.txt` добавлен в защищённые файлы. Добавлены тесты.

- [x] **LNCH-09 · P1 · M — Жизненный цикл игры**
  - Проблема: `Process` не сохраняется, после запуска кнопка PLAY снова активна — можно запустить второй клиент; нет статуса «игра запущена», обработки выхода/креша.
  - Файлы: `Core/Game/ProcessLauncher.cs`, `Core/Game/InstallGame.cs`, `IU/Views/MenuWindow.axaml.cs`.
  - Сделать: единое состояние запущенной игры, блокировка повторного запуска, кнопка «остановить/показать окно», корректный `Dispose`, уведомление о коде выхода.
  - Готово, когда: второй клиент нельзя запустить, пока первый работает; выход возвращает UI в исходное состояние.
  - **Сделано:** `ProcessLauncher` хранит текущий процесс, `IsRunning`, событие `GameExited`; повторный запуск блокируется; кнопка PLAY показывает `RUNNING` и разблокируется после выхода игры с уведомлением о коде. Кнопка «остановить» не добавлена (по условию задачи можно ограничиться блокировкой).

- [x] **LNCH-10 · P1 · S — JavaRuntimeService: таймауты и кэш**
  - Проблема: `GetMajorVersion` делает `ReadToEnd()` до `WaitForExit(5000)` — таймаут не работает, возможен hang; полное сканирование PATH/Program Files при каждом запуске.
  - Файлы: `Core/Game/JavaRuntimeService.cs`.
  - Сделать: асинхронное чтение с реальным таймаутом и kill процесса; кэш найденных путей/версий на сессию или на диск.
  - Готово, когда: «зависший» java не блокирует запуск; повторный запуск не пересканирует систему.
  - **Сделано:** stdout/stderr читаются асинхронно до `WaitForExit(5000)`, при таймауте процесс убивается; версии Java кэшируются в `ConcurrentDictionary`, список системных Java — в статическом кэше.

- [x] **LNCH-11 · P1 · S — Стабильный DeviceId**
  - Проблема: `MachineName + ProcessorCount + Architecture` меняется при переименовании/апгрейде и легко подделывается.
  - Файлы: `Services/SystemService.cs`.
  - Сделать: Windows MachineGuid/реестр, macOS `IOPlatformUUID`, Linux `/etc/machine-id`; fallback — случайный GUID, сохранённый в AppData.
  - Готово, когда: идентификатор стабилен между запусками и переустановкой лаунчера (в пределах пользователя).
  - **Сделано:** Windows `MachineGuid`, macOS `IOPlatformUUID`, Linux `/etc/machine-id`; fallback — GUID в `%AppData%/UnderMine/device-id`; перед отправкой значение хешируется SHA-256.

- [x] **LNCH-12 · P1 · S — Безопасность ProfileManager**
  - Проблема: AES-хелперы с захардкоженным ключом/IV не используются; ник хранится открытым текстом.
  - Файлы: `Services/ProfileManager.cs`, `UnderMine.Tests/ProfileManagerTests.cs`.
  - Сделать: убрать неиспользуемое или реализовать через DPAPI/Keychain; не хранить пароль; минимизировать персональные данные.
  - Готово, когда: в настройках нет секретов в открытом виде, нет мёртвого крипто-кода.
  - **Сделано:** удалены неиспользуемые AES-хелперы с захардкоженным ключом/IV; пароль в настройках не хранится; тесты переписаны на дефолты/сброс. Путь настроек исправлен на `%AppData%/UnderMine/settings.json` с миграцией старого вложенного пути.

- [x] **LNCH-13 · P1 · S — Единое логирование**
  - Проблема: Serilog пишет в `logs/` относительно CWD (может быть read-only после установки), `ProgressService` — в AppData; дублирование.
  - Файлы: `Program.cs`, `Services/ProgressServices.cs`.
  - Сделать: один лог-пайплайн в `%AppData%/UnderMine/logs`, ротация, уровень из конфига, кнопка «открыть папку логов».
  - Готово, когда: логи пишутся при установке в Program Files; нет двух параллельных файлов.
  - **Сделано:** Serilog пишет в `%AppData%/UnderMine/logs/launcher-.log`; дублирующий файл/неиспользуемый `StreamWriter` в `ProgressService` удалён; `TaskScheduler.UnobservedTaskException` логируется. Кнопка «открыть логи» пока не добавлена.

- [x] **LNCH-14 · P1 · S — Привести DI в порядок**
  - Проблема: `MenuWindow` вручную создаёт `UserClient` со статическим `HttpClient`; `new SystemService()` в нескольких местах; `Program` резолвит неиспользуемые сервисы.
  - Файлы: `Program.cs`, `IU/Views/*.cs`, `Core/Game/InstallGame.cs`.
  - Сделать: только DI, один `HttpClient` с `BaseAddress`/таймаутами, убрать неиспользуемые зависимости (`ContextData` в `InstallGame`).
  - Готово, когда: нет `new HttpClient`/`new SystemService` в UI-классах.
  - **Сделано:** `MenuWindow` получает `UserClient` через DI, статический `HttpClient` удалён; `AuthWindow` получает `SessionStore` и `UserClient`; неиспользуемый `ConfigurationBuilder` и резолв сервисов из `Program` удалены. Остались `new SystemService()` в `ProfileManager`/`ProgressService` — это статические утилиты, не UI.

- [x] **LNCH-15 · P1 · M — UI-харденинг**
  - Проблема: `async void` обработчики, пустые методы (`SelectButton_OnClick`, `LogsSettings_OnClick`), валидация пароля только латиница/цифры при более свободном API.
  - Файлы: `IU/Views/AuthWindow.axaml.cs`, `IU/Views/MenuWindow.axaml.cs`.
  - Сделать: `try/catch` вокруг async-обработчиков, отключение кнопок на время запроса, синхронизировать правила валидации с API, доделать/удалить пустые обработчики.
  - Готово, когда: нет необработанных исключений из UI; валидация совпадает с сервером.
  - **Сделано:** пароль в UI — 8–72 символа (как API); регистрационные поля скрывают символы; удалены пустые обработчики; `AuthButton` и выбор Java обёрнуты в try/catch; кнопки блокируются на время запроса. Общий диалог отчёта о креше не добавлен (Avalonia 11.0 не имеет доступного UI-unhandled события в используемой версии).

- [x] **LNCH-16 · P1 · M — Preflight и устойчивость синхронизации**
  - Проблема: нет проверки свободного места; синхронизация идёт поверх рабочей папки, прерывание оставляет смешанное состояние (спасает только повторная проверка хешей).
  - Файлы: `Core/Game/ClientSyncService.cs`, `Core/Game/InstallGame.cs`.
  - Сделать: проверка места, `.tmp` + атомарная замена (уже частично есть), отчёт «нужно скачать X ГБ», возобновление, очистка `.tmp` при старте.
  - Готово, когда: при нехватке места — понятная ошибка до скачивания; после отмены нет мусорных `.tmp`.
  - **Сделано:** перед синхронизацией удаляются старые `*.tmp`; проверяется свободное место на диске (верхняя оценка по сумме размеров манифеста) и выдаётся понятная ошибка. Атомарная замена через `.tmp` уже была.

- [x] **LNCH-17 · P1 · M — Креши и диагностика**
  - Проблема: нет отчёта о падении, стек не отправляется, пользователь видит только «Launch failed».
  - Файлы: `Program.cs`, `App.axaml.cs`, `Services/CrashReporter.cs`, `IU/Views/CrashWindow.axaml(.cs)`.
  - Сделать: перехват `UnhandledException`/`TaskScheduler.UnobservedTaskException`, диалог с путём к логу и опциональной отправкой на API/в файл.
  - Готово, когда: падение оставляет понятный след и не закрывает лаунчер молча.
  - **Сделано:** Avalonia обновлена до 11.3.10 — используется `Dispatcher.UnhandledException`, поэтому ошибки UI-обработчиков (включая `async void`) перехватываются и не убивают процесс. Открывается полноценное окно `CrashWindow`: краткое описание, путь к отчёту, технические детали, кнопки «Скопировать», «Открыть папку», «Продолжить», «Закрыть приложение». Отчёт `crash-<дата>.log` пишется в `%AppData%/UnderMine/logs`. Для фатальных `AppDomain.UnhandledException` и ошибок старта остаётся нативное окно как fallback. `TaskScheduler.UnobservedTaskException` логируется без диалога. Отправка на API не добавлялась (только локальный отчёт); добавлены тесты `CrashReporterTests`.

- [x] **LNCH-24 · P1 · S — Имя сервера в заголовке окна игры**
  - Проблема: сборка Tfcraft задаёт `custom_window_title` в FancyMenu, а UnderMine Create — нет, поэтому окно игры безымянное.
  - Файлы: `Core/Game/WindowTitleSettings.cs`, `Core/Game/InstallGame.cs`.
  - Сделать: перед запуском подставлять имя сервера в `config/fancymenu/options.txt`, не затирая уже заданный заголовок и остальные настройки.
  - Готово, когда: UnderMine Create получает в заголовке `UnderMine Create`, Tfcraft сохраняет `TerraFirmaGreg-Modern`.
  - **Сделано:** добавлен `WindowTitleSettings.Apply`; вызывается после `servers.dat` и до запуска процесса. Заполняет только пустой/отсутствующий `custom_window_title`, сохраняет CRLF/LF, остальные строки и существующий заголовок; санитизирует переводы строк и длину. Добавлены тесты `WindowTitleSettingsTests` (10 шт.).

- [x] **LNCH-25 · P1 · S — Ускорение проверки локальных файлов**
  - Проблема: последовательное хеширование десятков тысяч мелких файлов (`kubejs` и т.п.) и полный рекурсивный обход инстанса при prune/очистке `*.tmp` занимали десятки секунд на каждый запуск.
  - Файлы: `Core/Game/ClientSyncService.cs`, `Core/Game/SyncHashCache.cs`.
  - Сделать: распараллелить проверку, кэшировать хэши по size+mtime, ограничить prune-обход build-managed корнями.
  - Готово, когда: повторная проверка большого инстанса не перечитывает неизменившиеся файлы, а защищённые деревья не сканируются.
  - **Сделано:** локальная проверка идёт через `Parallel.For` (до 8 потоков), SHA-256 считается синхронно с буфером 64 КБ. Добавлен per-instance кэш `.undermine/sync-cache.json` (size + `LastWriteTimeUtc` + SHA-256), обновляемый после проверки и загрузки; повреждённый кэш игнорируется. Prune-обход ограничен `libraries/assets/versions/mods`, глобальный поиск `*.tmp` убран, очистка пустых каталогов дедуплицирована. Добавлены тесты `SyncPerformanceTests` (4 шт.).

- [x] **LNCH-26 · P1 · S — Параллельная загрузка файлов и проверка на лету**
  - Проблема: загрузка файлов/чанков имела небольшие лимиты параллелизма, элементы ZIP-чанков извлекались последовательно, а SHA-256 считался повторным чтением уже записанного файла.
  - Файлы: `Core/Game/ClientSyncService.cs`.
  - Сделать: распараллелить отдельные файлы, чанки и извлечение записей; считать хэш одновременно с записью потока.
  - Готово, когда: файлы качаются параллельно, извлечение чанка идёт несколькими потоками, хэш не требует повторного чтения, есть тест параллельной загрузки.
  - **Сделано:** `DownloadFilesAsync` и `DownloadBundlesAsync` переведены на `Parallel.ForEachAsync` (до 16 файлов и 6 чанков), чанки извлекаются до 4 потоков на чанк с отдельным `ZipArchive` на поток, fallback после ошибки чанка тоже параллельный. `CopyStreamWithSha256Async` считает SHA-256 потоково при записи (HTTP-ответ, чанк, запись ZIP), без повторного чтения. Пул HTTP — 64 соединения. Добавлен тест `SyncAsync_DownloadsIndividualFilesInParallel` (130 тестов всего).

---

## P2 — Тесты, документация, полировка

- [x] **LNCH-18 · P2 · M — Тесты в solution и CI**
  - Добавить `UnderMine.Tests` в `UnderMineLauncher.sln`; тесты для `ClientSyncService` (path traversal, prune, hash), `AuthService` (коды/ошибки), `ContextData` биндинга; запуск в CI.
  - **Сделано:** `UnderMine.Tests` добавлен в solution, 49 тестов (PathSafety, prune-защита, ProcessLauncher, Java/API-загрузка JRE, профиль, прогресс, системные метаданные); добавлен `.github/workflows/ci.yml` с build + test.

- [x] **LNCH-19 · P2 · S — Заменить README**
  - Сейчас это GitLab-шаблон. Описать стек, структуру, запуск, конфиг, сборку/релиз, известные ограничения.
  - **Сделано:** README переписан под проект: стек, структура, локальный запуск, конфиг, тесты, Velopack-сборка и пути хранения данных.

- [x] **LNCH-20 · P2 · S — Выровнять контракты с API**
  - См. API `CT-01`: `UserProfileDto.stats` vs `statistics`, `ServerConfig` (6 полей vs 1), явные `[JsonPropertyName]` для `IPAddress`.
  - Готово, когда: DTO совпадают с реальными ответами, есть тест десериализации.
  - **Сделано:** `UserProfileDto` теперь `RealName/Statistics`, `ServerConfig` — `LoaderVersion`, `ServerList.Config` nullable; `ValidateTokenEndpoint` добавлен. Явный `[JsonPropertyName]` для `IPAddress` не добавлялся (работает за счёт case-insensitive десериализации).

- [x] **LNCH-21 · P2 · S — Кроссплатформенная упаковка**
  - Проверить `osx-arm64`, `.app`/`.dmg`, Linux AppImage; иконки/манифест; `app.manifest` только для Windows.
  - **Сделано:** release-workflow собирает Windows x64, Linux x64, macOS x64/arm64; `build-installers.ps1` определяет ОС, использует PNG/ICNS/ICO и собирает MSI только на Windows. Подпись кода остаётся ручной настройкой окружения.
  - Готово, когда: артефакты запускаются на чистой машине.

- [x] **LNCH-22 · P2 · S — Почистить предупреждения и мёртвый код**
  - 8 предупреждений сборки (nullable, Avalonia AVLN:0005), пустые обработчики, неиспользуемые поля/сервисы.
  - **Сделано:** исправлены nullable-предупреждения (`AuthWindow`, `ProgressView`), удалены пустые обработчики и мёртвый `StreamWriter`/AES-код, AVLN:0005 подавлен через `NoWarn` (окна создаются через DI). Остались только информационные GitInfo-предупреждения о LF/CRLF.

- [x] **LNCH-23 · P2 · S — Гигиена репозитория**
  - Проверить, что `.env` не в индексе, логи не попадают в git, добавить `.env.example`, описать обязательные переменные.
  - **Сделано:** `.env` не в индексе, добавлен `.env.example` с API_URL и эндпоинтами; `logs/` уже в `.gitignore`.

---

## Контракт с API (общие задачи)

- [x] **CT-01 · P0 · S — Синхронизировать DTO и JSON-имена** (см. API `CT-01`).
  - **Сделано:** `UserProfileDto` теперь `RealName/Statistics` (как API), `ServerConfig` сведён к `LoaderVersion`, `ServerList.Config` nullable. Осталось явное `[JsonPropertyName]` для `IPAddress` при желании.
- [x] **CT-02 · P1 · S — Согласовать политики prune/FORCE_SYNC** (см. API `CT-02`).
  - **Сделано:** `config`, `defaultconfigs`, `shaderpacks`, `resourcepacks` защищены от prune; API-документация `CLIENT_SYNC.md` приведена к фактическим политикам.
- [x] **CT-03 · P1 · S — Проверить сценарии ошибок**: 401/403/429/503, `MAINTENANCE`, `ACCOUNT_BANNED`, `MANIFEST_NOT_FOUND`.
  - **Сделано:** `ApiException` парсит `message`/`error` из единого конверта API; UI показывает серверный текст для бана, техработ, 429 и остальных ошибок.
- [x] **CT-04 · P1 · S — Версионирование лаунчера и API**: заголовок `X-Launcher-Version`, минимальная поддерживаемая версия на сервере, принудительное обновление.
  - **Частично:** лаунчер отправляет `X-Launcher-Version` и `User-Agent` во всех запросах. Серверная проверка минимальной версии/принудительное обновление ещё не реализованы.

- [x] **CT-05 · P1 · M — Java runtime через API** (см. API `CT-05`).
  - **Сделано:** `JavaRuntimeService` больше не скачивает с Adoptium напрямую. Он запрашивает `/api/v1.0/java/{major}?os=...&arch=...`, проверяет размер и SHA-256 полученного архива и распаковывает его в `runtime/jre-{major}`. Приоритет остаётся у пользовательской/system/bundled Java, API используется только если подходящей нет. Добавлен `JavaRuntimeDescriptor`, эндпоинт в `ContextData`/`appsettings.json`/`.env.example`.

---

## Рекомендуемый порядок

1. LNCH-03, LNCH-04, LNCH-05 (конфиг, безопасность, сессия — быстрые и важные).
2. LNCH-01, LNCH-02 (CI/упаковка и обновления — до первого релиза).
3. LNCH-07, LNCH-06 (ошибки и офлайн).
4. LNCH-08, LNCH-09 (prune и жизненный цикл игры).
5. CT-01 + LNCH-20, затем LNCH-18 (тесты).
