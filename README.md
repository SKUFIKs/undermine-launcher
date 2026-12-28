# UnderMine Launcher

Настольный лаунчер для игровых серверов **UnderMine**. Отвечает за вход игрока, выбор
сервера и его live-статус, синхронизацию клиента Minecraft по манифесту, установку Java,
запуск игры и отправку краш-репортов.

Лаунчер работает в паре с [`undermine-api`](https://github.com/SKUFIKs/undermine-api):
API выдаёт JWT, список серверов, статусы, клиентский манифест и Java runtime, а файлы
сборки раздаются через CDN/S3.

---

## Содержание

- [Возможности](#возможности)
- [UI и навигация](#ui-и-навигация)
- [Архитектура](#архитектура)
- [Стек](#стек)
- [Требования](#требования)
- [Структура проекта](#структура-проекта)
- [Быстрый старт](#быстрый-старт)
- [Конфигурация](#конфигурация)
- [Контракт с API](#контракт-с-api)
- [Статусы серверов](#статусы-серверов)
- [Как работает запуск](#как-работает-запуск)
- [Синхронизация файлов](#синхронизация-файлов)
- [Java runtime](#java-runtime)
- [Краш-репорты](#краш-репорты)
- [Где хранятся данные](#где-хранятся-данные)
- [Безопасность и приватность](#безопасность-и-приватность)
- [Тесты](#тесты)
- [Сборка и релиз](#сборка-и-релиз)
- [Диагностика](#диагностика)
- [Известные ограничения](#известные-ограничения)
- [Связанные документы](#связанные-документы)

---

## Возможности

- Вход и регистрация через API UnderMine с подтверждением аккаунта в Telegram;
  ссылка для бота показывается также в виде QR-кода.
- Автологин по сохранённому JWT с проверкой токена на сервере.
- «Запомнить логин»: имя пользователя сохраняется в `settings.json` для
  автозаполнения; пароль на диск не записывается.
- Список активных серверов с кэшем на диске и выбором сервера по умолчанию.
- Live-статусы серверов из `/servers/status`:
  - зелёная/красная/серая точка и число игроков в списке;
  - статус и число игроков в шапке выбранного сервера;
  - обновление раз в минуту;
  - при недоступности статусов — «Нет данных», список продолжает работать.
- Синхронизация клиента по манифесту:
  - параллельная загрузка файлов;
  - ZIP-чанки для мелких файлов;
  - проверка размера и SHA-256;
  - атомарная замена через `.tmp`;
  - защита от path traversal;
  - политики `FORCE_SYNC` / `DOWNLOAD_ONCE` / `PRESERVE`;
  - сохранение пользовательских файлов в `config`, `saves`, `shaderpacks` и других
    защищённых папках.
- Офлайн-фолбэк на кэшированный список серверов и последний успешный манифест.
- Подбор Java:
  - путь, указанный пользователем;
  - ранее скачанный runtime;
  - системная Java (`JAVA_HOME`, `PATH`, стандартные каталоги);
  - скачивание Temurin JRE с API с проверкой размера и SHA-256.
- Запуск Minecraft:
  - classpath и module path из профиля загрузчика;
  - извлечение natives под текущую ОС/архитектуру;
  - подстановка `${...}`-плейсхолдеров;
  - передача `realName` (оригинального написания), а не lower-case логина;
  - добавление выбранного сервера в `servers.dat`;
  - первый запуск с включённым fullscreen.
- Защита от повторного запуска второго клиента.
- Краш-окно с локальным отчётом, копированием, открытием папки и **опциональной**
  отправкой логов в API только после согласия игрока.
- Настройки памяти, Java и папки установки.
- Кроссплатформенная упаковка Velopack: Windows Setup/MSI, Linux AppImage,
  macOS `.pkg`/portable zip.
- Фоновые обновления через Velopack с загрузкой в фоне и применением после
  перезапуска лаунчера.

---

## UI и навигация

Интерфейс построен на Avalonia 11.3.10 с собственной тёмной темой и дизайн-токенами
(`Styles/DesignTokens.axaml`, `Styles/Controls.axaml`). Окна создаются кодом (через DI
и явные конструкторы), а не через runtime XAML loader.

### AuthWindow

- Вход: логин, пароль, показать/скрыть пароль, «Запомнить логин».
- Регистрация: логин 3–16 символов (латиница и цифры), пароль не короче 8 символов;
  подтверждение пароля.
- Telegram: QR-код со ссылкой на бота, кнопка **«Открыть Telegram»**, копирование
  команды, ввод 6-значного кода, повторная отправка ссылки с cooldown и возврат ко входу.
- Автологин: при наличии `session.json` токен проверяется через `/validate-token`;
  при ошибке показывается обычный вход.

### MenuWindow

Левая панель:

- **Серверы** — стартовая вкладка;
- **Профиль**;
- **Настройки**;
- выход из аккаунта;
- версия лаунчера.

Вкладка **Серверы**:

- список серверов: иконка, название, версия, загрузчик, цветная точка статуса и число
  игроков;
- hero-карточка выбранного сервера: название, загрузчик, версия, статус, игроки,
  адрес (копируется по клику), блок «О сборке»;
- нижняя панель запуска: статусная строка, прогресс-бар, кнопка **ИГРАТЬ**.
  Во время установки кнопка превращается в **ОТМЕНА**, после запуска — в **ЗАПУЩЕНА**.

Вкладка **Профиль**:

- имя игрока, роль, UUID с кнопкой копирования;
- общее время игры, пройденная дистанция, убийства мобов и игроков, нанесённый и
  полученный урон, смерти; статистика обновляется при открытии вкладки.

Вкладка **Настройки**:

- память (слайдер);
- путь к Java;
- папка установки;
- **Сохранить**, **Сбросить**, **Открыть логи**.

### Статусы в интерфейсе

- Зелёная точка — `Онлайн`.
- Красная точка — `Офлайн`.
- Серая точка — `Нет данных` (статус ещё не получен или `/servers/status` недоступен).
- В списке и шапке показываются только статус и число игроков.
- Пинг, TPS, аптайм и время последней проверки в лаунчере **не отображаются** — они
  доступны в API и админ-панели.
- Офлайн-статус не блокирует **ИГРАТЬ**: сервер может быть ещё не запущен.

### CrashWindow и уведомления

- `CrashWindow` показывает контекст ошибки, пути к логам, кнопки копирования и открытия
  папки, а также чекбокс согласия на отправку.
- Короткие ошибки и успешные действия показываются через `ToastControl`.
- Статусная строка внизу локализуется `StatusTextLocalizer`; длинные сообщения
  обрезаются, JSON/DTO-дампы не показываются.

---

## Архитектура

```text
┌────────────────────┐
│     AuthWindow     │  вход / регистрация / Telegram / автологин
└─────────┬──────────┘
          │ JWT
          ▼
┌────────────────────┐   GET /servers, /servers/status,
│     MenuWindow     │   /user_data, /manifest
│  серверы, профиль, │ ────────────────────────────────────────┐
│  настройки, PLAY   │                                         ▼
└─────────┬──────────┘                              ┌──────────────────┐
          │                                         │   UnderMine API  │
          ▼                                         │ auth / statuses  │
┌────────────────────┐    manifest + file URLs      │ builds / Java    │
│     InstallGame    │ ◀─────────────────────────────────────────────┘
│ manifest → sync →  │
│ natives → Java →   │       HTTPS / CDN
│ launch             │ ───────────────────────────▶ S3 / CDN
└─────────┬──────────┘
          │ ProcessStartInfo
          ▼
┌────────────────────┐
│  Minecraft (Java)  │
└────────────────────┘
```

Основные сервисы создаются через `Microsoft.Extensions.Hosting` / DI в `Program.cs`:

| Сервис | Ответственность |
|---|---|
| `AuthService` | login / register / Telegram confirm / resend / validate-token |
| `UserClient` | user_data, statistics, servers, statuses, manifest |
| `SessionStore` | сохранение JWT между запусками |
| `ProfileManager` | настройки лаунчера и запоминание логина |
| `ServerListCache` | кэш последнего списка серверов |
| `ClientSyncService` | синхронизация, ZIP-чанки и prune файлов |
| `JavaRuntimeService` | поиск/скачивание JRE |
| `ProcessLauncher` | сборка аргументов и запуск Java-процесса |
| `InstallGame` | полный сценарий установки и запуска |
| `ProgressService` | прогресс, логи, системная информация |
| `StatusTextLocalizer` | локализация статусов нижней панели |
| `ReportService` / `CrashReporter` | краш-репорты и отправка |
| `SystemService` | пути хранения, device id, память, железо |

---

## Стек

- **.NET 9**, C#.
- **Avalonia 11.3.10** — кроссплатформенный UI.
- **Microsoft.Extensions.Hosting** / DI / Configuration.
- **Serilog** — консоль, rolling-логи и отдельный лог на каждый запуск.
- **Velopack 0.0.1298** — установка, фоновые обновления и упаковка
  Windows/Linux/macOS-релизов.
- **GitInfo** — версия и commit в UI/логах.
- **xUnit** — тесты.
- **DotNetEnv** — конфигурация только через `.env`.
- **Montserrat** — шрифты интерфейса.

---

## Требования

- Windows 10/11, Linux x64 (AppImage) или macOS x64/arm64.
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) для сборки.
- Доступ к API UnderMine. URL задаётся в `.env`; локальные `.env.debug` /
  `.env.release` не коммитятся, а CI получает их из GitHub Secret `ENV_FILE`.
- Java не обязательна: лаунчер может скачать JRE через API, но для этого нужен
  действующий JWT.
- Свободное место под клиент, JRE и инстансы.

---

## Структура проекта

```text
UnderMineLauncher/
├── Program.cs                 bootstrap, DI, Serilog, Velopack hooks
├── App.axaml / App.axaml.cs   Avalonia application, crash dispatcher
├── Core/
│   ├── Network/
│   │   ├── AuthService.cs     login/register/telegram/validate-token
│   │   ├── UserClient.cs      user data, servers, statuses, manifest
│   │   ├── ApiException.cs    статус + код + сообщение API
│   │   ├── TelegramLink.cs    разбор/нормализация ссылок бота
│   │   └── TelegramQr.cs      клиентская генерация QR для подтверждения
│   └── Game/
│       ├── InstallGame.cs     сценарий установки и запуска
│       ├── ClientSyncService.cs
│       ├── JavaRuntimeService.cs
│       ├── ProcessLauncher.cs
│       ├── NativesExtractor.cs
│       ├── GameServerList.cs  servers.dat
│       ├── FirstLaunchSettings.cs
│       ├── Nbt.cs
│       └── PathSafety.cs
├── Models/
│   ├── ContextData.cs         DTO конфигурации и пользователя
│   ├── BuildManifest.cs       манифест, файлы и ZIP-чанки
│   ├── ServerInfo.cs          сервер и конфиг
│   ├── ServerStatus.cs        статус API + bindable ServerListItem
│   ├── JavaRuntimeDescriptor.cs
│   └── SystemMetadata.cs
├── Services/
│   ├── UpdateService.cs        фоновые проверки/загрузка Velopack
│   ├── ProfileManager.cs
│   ├── SessionStore.cs
│   ├── ServerListCache.cs
│   ├── ProgressServices.cs
│   ├── SystemService.cs
│   ├── StatusTextLocalizer.cs
│   ├── CrashReporter.cs
│   ├── ReportBundle.cs
│   └── ReportService.cs
├── IU/
│   ├── Views/                 AuthWindow, MenuWindow, CrashWindow
│   └── Controls/              ProgressView, ToastControl, TitleBar
├── Styles/
│   ├── DesignTokens.axaml     цвета, отступы, радиусы, типографика
│   └── Controls.axaml         стили контролов, карточек, списка серверов
├── Assets/                    шрифты, изображения, старые стили
UnderMine.Tests/               xUnit-тесты
new icon/                      исходные SVG для иконок (встроены в App.axaml)
.env.example                   шаблон локального .env (реальные env — gitignored)
build-installers.ps1           локальная сборка установщиков
```

---

## Быстрый старт

```bash
git clone https://github.com/SKUFIKs/undermine-launcher.git
cd undermine-launcher

dotnet restore UnderMineLauncher.sln
dotnet build UnderMineLauncher.sln
```

Перед запуском создайте локальный `.env` из шаблона и укажите API:

```powershell
Copy-Item .env.example .env
# открой .env и задай API__BaseUrl
```

Для локальных установщиков создайте `.env.debug` / `.env.release` из того же
шаблона — эти файлы gitignored и в репозиторий не попадают.

```powershell
dotnet run --project UnderMineLauncher/UnderMineLauncher.csproj
```

`appsettings.json` больше не используется: все настройки API читаются из `.env`.
Для локального API укажите в `.env`:

```env
API__BaseUrl=http://127.0.0.1:5000
```

При первом запуске можно войти существующим аккаунтом или зарегистрировать новый.
Для регистрации: логин 3–16 символов, только латиница и цифры; пароль 8–72 байта.
Логин при входе намеренно не проверяется по этим правилам, чтобы старые аккаунты
с другими параметрами могли войти.

После создания аккаунта лаунчер открывает шаг подтверждения: кнопка **«Открыть Telegram»**
запускает deep link бота, а полученный от бота 6-значный код вводится в лаунчере. Только
после этого API выдаёт JWT и открывает главное окно. Если аккаунт уже создан, но не
подтверждён, при входе лаунчер автоматически предложит тот же шаг и новую ссылку.

---

## Конфигурация

Настройки читаются только из `.env` (и переменных окружения процесса):

1. `.env` рядом с `UnderMineLauncher.exe`;
2. если его нет — `.env` в текущем каталоге (удобно при `dotnet run`);
3. переменные окружения процесса (например, `API__BaseUrl=...`).

`appsettings.json` не используется. `DotNetEnv` загружает `.env` **до** построения
конфигурации, а `Program.cs` очищает стандартные источники и оставляет только
переменные окружения. Если `API__BaseUrl` не задан, лаунчер завершается с понятной
ошибкой, а не обращается к placeholder-URL.

### Параметры API

| Переменная `.env` | По умолчанию | Назначение |
|---|---|---|
| `API__BaseUrl` | — (обязательно) | Базовый URL API |
| `API__LoginEndpoint` | `/api/v1.0/login` | Вход |
| `API__RegisterEndpoint` | `/api/v1.0/register` | Регистрация |
| `API__ValidateTokenEndpoint` | `/api/v1.0/validate-token` | Проверка токена |
| `API__TelegramConfirmEndpoint` | `/api/v1.0/auth/telegram/confirm` | Подтверждение кода из Telegram |
| `API__TelegramResendEndpoint` | `/api/v1.0/auth/telegram/resend` | Новая ссылка на бота |
| `API__UserInfoEndpoint` | `/api/v1.0/user_data` | Профиль |
| `API__UserStatsEndpoint` | `/api/v1.0/user_data/statistics` | Статистика |
| `API__ServerListEndpoint` | `/api/v1.0/servers` | Серверы |
| `API__ServerStatusEndpoint` | `/api/v1.0/servers/status` | Статусы серверов |
| `API__ServerAssertionEndpoint` | `/api/v1.0/auth/server-assertion` | Выпуск server proof для authmod v3 |
| `API__JavaRuntimeEndpoint` | `/api/v1.0/java` | Java runtime |
| `API__ReportsEndpoint` | `/api/v1.0/reports` | Краш-репорты |

### Параметры обновлений

| Переменная `.env` | По умолчанию | Назначение |
|---|---|---|
| `Update__Enabled` | `true` | Проверять обновления в фоне |
| `Update__RepositoryUrl` | GitHub-репозиторий лаунчера | Источник релизов Velopack |
| `Update__Prerelease` | авто по тегу | `true` — pre-release (debug/beta/dev), `false` — только stable |
| `Update__InitialDelaySeconds` | `12` | Пауза перед первой проверкой |
| `Update__CheckIntervalMinutes` | `360` | Интервал повторных проверок |

Пример `.env`:

```env
# Debug / staging
API__BaseUrl=https://staging.undermine.click/
# Release / production
# API__BaseUrl=https://api.undermine.click/

API__ServerStatusEndpoint=/api/v1.0/servers/status
API__ServerAssertionEndpoint=/api/v1.0/auth/server-assertion
API__ReportsEndpoint=/api/v1.0/reports

# Velopack background updates (defaults are suitable for production)
# Update__Enabled=true
# Update__InitialDelaySeconds=12
# Update__CheckIntervalMinutes=360

Logging__LogLevel__Default=Information
Logging__LogLevel__Microsoft.AspNetCore=Warning
```

`.env.example` — единственный шаблон в репозитории. Локальные `.env`,
`.env.debug` и `.env.release` gitignored. В CI `release.yml` записывает
`publish\.env` из GitHub Secret `ENV_FILE` окружения `debug` или `release`.
Не добавляйте в env-файлы реальные токены и пароли.

### GitHub Secrets

Для сборок используются **environment secrets**, а не файлы в репозитории:

| Окружение | Секрет | Содержимое |
|---|---|---|
| `debug` | `ENV_FILE` | staging-конфигурация `.env` |
| `release` | `ENV_FILE` | production-конфигурация `.env` |

Секреты уже созданы. Обновить их можно так:

```powershell
Get-Content .env.debug -Raw |
  gh secret set ENV_FILE --env debug --repo SKUFIKs/undermine-launcher

Get-Content .env.release -Raw |
  gh secret set ENV_FILE --env release --repo SKUFIKs/undermine-launcher
```

`release.yml` сам определяет окружение по тегу и записывает секрет в
`publish\.env`:

- `v1.2.0` → `release`;
- `v1.2.0-debug.3`, `v1.2.0-beta.1`, `v1.2.0-dev.1` → `debug`.

В окружении `release` включён required reviewer, поэтому production-сборка
ждёт подтверждения в GitHub.

> `ENV_FILE` попадает внутрь установщика и portable zip, поэтому в нём должны
> быть только публичные настройки API. Пароли, JWT, приватные ключи и
> сертификаты подписи храните в отдельных секретах окружения и не записывайте
> в `publish\.env`.

### Настройки в UI

Вкладка **Settings**:

| Настройка | Поведение |
|---|---|
| **Memory** | По умолчанию `6144` МБ; минимум `2048` МБ, максимум `floor((RAM − 2048) / 1024) × 1024`; шаг `512`; на шкале 5 подписей в GB; значение сохраняется в `settings.json` |
| **Game installation path** | Корень для `instances/<Server>` и `runtime`; по умолчанию каталог хранения лаунчера |
| **Java executable** | Необязательный путь к `java.exe`/`java`; если пусто — автопоиск/скачивание |
| **Save** | Сохраняет память, Java и путь установки |
| **Default** | Сбрасывает память на `6144`, очищает Java и путь установки |
| **Open logs** | Открывает каталог сессионных логов `launcher-logs/` |

«Запомнить логин» находится в окне входа: при успешном логине сохраняется только имя
пользователя. Пароль не записывается; автологин использует `session.json`.

Статусы серверов обновляются раз в **60 секунд**; отдельной настройки интервала нет.

---

## Контракт с API

Базовый формат — JSON, `camelCase`. Авторизованные запросы:

```http
Authorization: Bearer <jwt>
X-Launcher-Version: <version>
User-Agent: UnderMineLauncher/<version>
```

`X-Launcher-Version` и `User-Agent` добавляются к запросам общего `HttpClient`.
Краш-репорты отправляются отдельным клиентом и тоже добавляют эти заголовки.
Серверная проверка минимальной версии лаунчера пока не реализована.

### Используемые эндпоинты

| Метод | Путь | Назначение |
|---|---|---|
| `POST` | `/api/v1.0/register` | Регистрация: `{login, password, deviceID}` → `{userId, login}`; при включённой верификации — ещё `requiresVerification, challengeId, botLink, expiresAt` |
| `POST` | `/api/v1.0/login` | Вход: `{login, password}` → `{token, userId, login}`; для неподтверждённого аккаунта — `403 TELEGRAM_NOT_VERIFIED` + `challengeId, botLink, expiresAt` |
| `POST` | `/api/v1.0/auth/telegram/confirm` | Подтверждение: `{challengeId, code}` → `{token, userId, login}` |
| `POST` | `/api/v1.0/auth/telegram/resend` | Новая ссылка: `{challengeId}` → `{challengeId, botLink, expiresAt}` |
| `POST` | `/api/v1.0/validate-token` | Проверка сохранённого JWT |
| `GET` | `/api/v1.0/user_data` | `{username, realName, uuid}` |
| `GET` | `/api/v1.0/user_data/statistics` | `{realName, uuid, role, statistics:{...}}` |
| `GET` | `/api/v1.0/servers` | Список активных серверов |
| `GET` | `/api/v1.0/servers/status` | Статусы серверов: online, игроки, пинг, TPS, аптайм |
| `GET` | `/api/v1.0/servers/{id}` | Детали сервера |
| `GET` | `/api/v1.0/servers/{id}/manifest` | Клиентский манифест |
| `POST` | `/api/v1.0/auth/server-assertion` | Короткоживущее доказательство для игрового сервера; вызывается authmod с пользовательским Bearer только к API |
| `GET` | `/api/v1.0/java/{major}?os=&arch=` | Метаданные JRE |
| `GET` | `/api/v1.0/java/{major}/download?os=&arch=` | Архив JRE |
| `POST` | `/api/v1.0/reports` | Краш-репорт (`multipart/form-data`) |

### Статус сервера

`GET /servers/status` возвращает массив статусов только активных серверов. Основные
поля:

| Поле | Смысл |
|---|---|
| `serverId` | ID сервера из `/servers` |
| `serverName`, `address` | Название и адрес |
| `isOnline` | Сервер ответил на Server List Ping |
| `playersOnline`, `playersMax` | Игроки онлайн |
| `versionName`, `motd` | Версия и MOTD из ping-ответа |
| `latencyMs` | Пинг |
| `lastCheckedAt` | Время последней проверки; `null` — сервер ещё не проверялся |
| `lastSuccessAt` | Время последнего успешного ping |
| `lastError` | Причина, если сервер офлайн |
| `metricsConfigured` | Настроен ли Prometheus exporter |
| `tps`, `mspt`, `uptimeSeconds` | Метрики exporter, если он доступен |
| `apiUptimeSeconds`, `onlineSince` | Аптайм по наблюдению API |
| `metricsCheckedAt`, `metricsLastSuccessAt`, `metricsError` | Состояние scrape метрик |

Важно:

- `lastCheckedAt == null` — статус ещё неизвестен, а не «офлайн».
- `isOnline == false` при `lastCheckedAt != null` — сервер офлайн; причина в `lastError`.
- `tps`, `mspt`, `uptimeSeconds` заполняются только при настроенном `MetricsUrl` у сервера.
- `GET /servers/status` требует JWT; если запрос не удался, лаунчер показывает
  «Нет данных» и продолжает работать со списком серверов.

### Java runtime descriptor

`GET /java/{major}?os=&arch=` возвращает:

```json
{
  "major": 21,
  "os": "windows",
  "arch": "x64",
  "version": "21.0.5+11",
  "fileName": "OpenJDK21U-jre_x64_windows_hotspot_21.0.5_11.zip",
  "sizeBytes": 51234567,
  "sha256": "…",
  "downloadUrl": "https://api.undermine.click/api/v1.0/java/21/download?…"
}
```

Лаунчер проверяет `major`, `os`, `arch`, размер и SHA-256, затем распаковывает архив.
`downloadUrl` принимается только с тем же хостом, схемой и портом, что и `API__BaseUrl`.

### Важные поля

- **`realName`** — оригинальное написание имени (`SKUF`). Именно оно передаётся в игру
  как `${username}` / `--username` и показывается в профиле.
- **`username`** — lower-case логин (`skuf`), используется для входа.
- **`uuid`** — offline-UUID, вычисленный API по `realName`.
- **`deviceId`** — SHA-256 от стабильного идентификатора машины; генерируется
  `SystemService`, а не вводится вручную.

### Адрес сервера и SRV

`server_manifests.ip_address` поддерживает `host`, `host:port` и `[ipv6]:port`.

- Лаунчер передаёт адрес в `servers.dat` как есть; для адреса без порта Minecraft сам
  резолвит SRV-запись `_minecraft._tcp.<host>`.
- В актуальной версии API монитор статусов тоже резолвит SRV, если порт не указан;
  явный `host:port` имеет приоритет. Это описано в README API.
- Если статус «онлайн», а сервер выключен, проверьте, что домен/SRV указывают на нужный
  сервер, а не на другой сервер на порту 25565.

### Ошибки API

`UserClient`, `JavaRuntimeService` и `ReportService` разбирают JSON-ответ и выбрасывают
`ApiException` с HTTP-статусом, кодом и сообщением. UI показывает серверный текст:

| Статус | Поведение |
|---|---|
| `401` | «Session expired. Please sign in again.» / возврат к входу |
| `403` | Причина бана или «Access denied» |
| `429` | «Too many requests. Please try again later.» |
| `503` | «Server is under maintenance…» |
| `5xx` | Общая ошибка сервера + запись в лог |

`AuthService` отдельно обрабатывает ответы login/register/confirm/resend и возвращает
`LoginResult { Success, ErrorMessage, RequiresVerification, ChallengeId, BotLink, ExpiresAt }`.
Коды `INVALID_CODE`, `CODE_EXPIRED`, `TOO_MANY_ATTEMPTS`, `RESEND_COOLDOWN` и остальные
ошибки подтверждения показываются в окне верификации; при `TELEGRAM_NOT_VERIFIED` вход
продолжается на шаге подтверждения, а не завершается ошибкой.

---

## Статусы серверов

### Как загружаются

1. Лаунчер запрашивает `/servers` и сохраняет список в `servers.json`.
2. Затем запрашивает `/servers/status` и сопоставляет статусы по `serverId`.
3. Список отображается с точками статуса и числом игроков.
4. Каждые 60 секунд статусы обновляются; элементы списка обновляются на месте, поэтому
   выделение и позиция не сбрасываются.
5. Если `/servers/status` недоступен, показывается «Нет данных»; сам список и запуск
   игры продолжают работать.

### Что показывается

- В списке: цветная точка и `playersOnline/playersMax` (например, `1/7`).
- В шапке выбранного сервера: точка, `Онлайн` / `Офлайн` / `Нет данных` и число игроков.
- Пинг, TPS, аптайм и время последней проверки в лаунчере не показываются. Они есть в
  админ-панели API и в ответе `/servers/status`.
- Офлайн-статус не блокирует **ИГРАТЬ**.

### TPS

TPS не входит в Server List Ping. Он появляется только если у сервера в API настроен
`MetricsUrl` на Prometheus exporter. Если TPS не отображается в админке, проверьте
`MetricsUrl`, доступность exporter с хоста API и `metricsError` в статусе. Лаунчер TPS
не показывает.

---

## Как работает запуск

`InstallGame.InstallAndLaunchGame` выполняет шаги:

1. **Сервер.** Запрашивает `/servers/{id}`. Если API недоступен — использует имя
   сервера из UI/кэша.
2. **Инстанс.** Определяет `<InstallationPath>/instances/<ServerName>/`; имя папки
   очищается от недопустимых символов.
3. **Манифест.** Запрашивает `/servers/{id}/manifest`. При ошибке читает
   `<instance>/manifest.json` из прошлого успешного запуска. Без кэша запуск
   прекращается с понятной ошибкой.
4. **Синхронизация.** `ClientSyncService.SyncAsync` скачивает/проверяет файлы и
   удаляет устаревшие (см. ниже).
5. **Natives.** Из `libraries/**-natives-<classifier>.jar` извлекаются файлы под
   текущую ОС/архитектуру в `<instance>/natives`.
6. **Java.** `JavaRuntimeService` подбирает JRE с версией не ниже `javaVersion` из
   манифеста.
7. **Первый запуск.** Если маркера `launched.marker` нет, в `options.txt`
   выставляется `fullscreen:true`. Дальше лаунчер не трогает выбор игрока.
8. **servers.dat.** Выбранный сервер добавляется/обновляется в списке multiplayer:
   запись ставится первой, существующие записи сохраняются, скрытая запись с тем же
   именем/адресом снова становится видимой.
9. **Заголовок окна.** Если в инстансе есть FancyMenu, лаунчер записывает имя
   сервера в `S:custom_window_title` файла `config/fancymenu/options.txt`, когда там
   ещё не задан свой заголовок. Уже заполненный заголовок (например,
   `TerraFirmaGreg-Modern` у Tfcraft) сохраняется. Остальные настройки FancyMenu не
   меняются.
10. **Процесс.** `ProcessLauncher` собирает аргументы и запускает Java. Пока процесс
    жив, повторный запуск заблокирован; после выхода UI показывает результат, а при
    ошибке открывает `CrashWindow`.

### Аргументы и окружение

- `-Xmx` — из настроек памяти (минимум 1024 МБ).
- `-Xms` — `max(512, min(память / 2, 2048))` МБ.
- `-Djava.library.path` и `-Dorg.lwjgl.librarypath` указывают на `natives/`.
- Classpath строится по version JSON цепочке `inheritsFrom`: версия + библиотеки
  загрузчика, без natives-архивов и без дублей module path.
- Для Forge/NeoForge при необходимости добавляется `--add-modules ALL-MODULE-PATH`,
  если такого аргумента ещё нет.
- `--username` / `${auth_player_name}` получают **`realName`**, а не lower-case логин.
- Поддерживаются плейсхолдеры `${version}`, `${game_directory}`, `${assets_root}`,
  `${assets_index_name}`, `${auth_uuid}`, `${user_type}`, `${version_type}`,
  `${library_directory}`, `${classpath_separator}`, `${natives_directory}`,
  `${launcher_name}`, `${launcher_version}` и другие.
- В окружение игры передаются:
  - `UNDERMINE_AUTH_TOKEN` — JWT (единственный канал передачи токена в игру);
  - `UNDERMINE_API_URL` — базовый URL API;
  - `UNDERMINE_DEVICE_ID` — device id;
  - `UNDERMINE_SERVER_ID` — ID выбранного сервера;
  - `UNDERMINE_SERVER_ASSERTION_ENDPOINT` — путь API для выпуска server proof;
  - `UNDERMINE_SERVER_PUBLIC_KEY` и `UNDERMINE_SERVER_KEY_FINGERPRINT` — зарегистрированный
    публичный ключ и fingerprint выбранного сервера, если API их вернул;
  - `UNDERMINE_TRUSTED_SERVERS` — JSON-массив доверенных серверов
    `{serverId, serverName, serverPublicKey, serverKeyFingerprint}`; передаётся,
    только если API вернул ключи/fingerprint хотя бы для одного сервера;
  - `JAVA_HOME` — каталог выбранной JRE;
  - `GAME_DIR` — каталог инстанса.

Манифесты, ссылающиеся на `${accessToken}`, `${auth_access_token}` или
`${auth_session}` в аргументах, сохраняют совместимость со старыми сборками:
вместо реального JWT подставляется безопасная заглушка `0`. Пользовательский токен
передаётся игре только через `UNDERMINE_AUTH_TOKEN` и не попадает в командную строку.
В логах запуска JWT-подобные значения дополнительно маскируются на `***`.
Префикс токена также не пишется в журнал при запросах профиля.

Метаданные личности сервера (`serverPublicKey`, `serverKeyFingerprint`) читаются из
`/servers`, `/servers/{id}` (включая вложенный `config`) и клиентского манифеста.
Лаунчер не придумывает ключи и не передаёт их для серверов без такой привязки: при
отсутствии метаданных `UNDERMINE_TRUSTED_SERVERS` не задаётся, чтобы authmod мог
использовать временный режим совместимости.

В минимальном режиме JWT по-прежнему передаётся игре через
`UNDERMINE_AUTH_TOKEN`, но authmod v3 должен использовать его только для вызова
`UNDERMINE_API_URL` + `UNDERMINE_SERVER_ASSERTION_ENDPOINT` и отправлять серверу
только полученный короткоживущий proof. Долгосрочный локальный token broker в этой
версии лаунчера не входит в минимальный объём миграции.

---

## Синхронизация файлов

`ClientSyncService` сравнивает локальные файлы с манифестом:

1. Загружает кэш хэшей `.undermine/sync-cache.json` (см. ниже) и проверяет
   свободное место (верхняя оценка по сумме размеров манифеста).
2. Для каждого файла манифеста (локальная проверка идёт параллельно, до 8 потоков):
   - `PRESERVE` — не перезаписывает существующий, восстанавливает только отсутствующий;
   - `DOWNLOAD_ONCE` — скачивает только если файла нет;
   - `FORCE_SYNC` — сравнивает размер; если размер совпал, проверяет кэш по
     размеру и `LastWriteTimeUtc`, а при промахе считает SHA-256. При отличии
     файл скачивается заново.
   - Файлы в `config/` дополнительно считаются `DOWNLOAD_ONCE`, даже если
     старый манифест помечает их `FORCE_SYNC`.
3. Собирает устаревшие локальные файлы только в `libraries`, `assets`, `versions`,
   `mods` и удаляет их; защищённые и пользовательские деревья не обходятся.
4. Если API прислал `bundles[]`, сначала скачивает ZIP-чанки (до 6 параллельно).
   Если из чанка нужен только один файл и у него есть прямой URL, скачивается прямой
   файл; иначе — чанк. Проверяются SHA-256 чанка и каждого файла, распаковываются
   только недостающие элементы (до 4 потоков на чанк; у каждого потока свой
   read-only `ZipArchive`). При ошибке чанка его файлы скачиваются по прямым URL
   параллельно.
5. Остальные файлы (крупные и не попавшие в чанки) скачиваются параллельно (до 16
   потоков через `Parallel.ForEachAsync`) с 3 попытками и экспоненциальной паузой;
   запись идёт во временный `.tmp` с атомарной заменой.
   SHA-256 считается **во время потоковой записи** (и для чанков, и для отдельных
   файлов, и для элементов чанка), без повторного чтения файла с диска. Пул
   HTTP-соединений — до 64 на сервер.
6. После загрузки обновляет кэш хэшей и удаляет опустевшие каталоги после prune.
   `*.tmp` перезаписываются следующей загрузкой, а лишние `.tmp` в build-managed
   каталогах удаляются вместе с obsolete-файлами.

### Ускорение проверки файлов

- **Параллельная проверка.** Размер, `LastWriteTimeUtc` и SHA-256 проверяются
  параллельно (до `min(CPU, 8)` потоков), а не по одному файлу в цикле.
- **Кэш хэшей.** В `<instance>/.undermine/sync-cache.json` хранится размер,
  `LastWriteTimeUtc` и SHA-256 каждого проверенного/скачанного файла. Если файл не
  менялся, лаунчер доверяет кэшу и не читает его содержимое. Изменённый файл
  (другой размер или mtime) перехешируется; после скачивания его хэш сразу
  записывается в кэш. Повреждённый кэш игнорируется и пересоздаётся.
- **Prune только по нужным корням.** Обход для prune ограничен
  `libraries/assets/versions/mods`, поэтому большие пользовательские деревья
  (`kubejs`, `saves`, `xaero`, `fancymenu_data`, `tacz`) не сканируются. Полный
  рекурсивный поиск `*.tmp` по всему инстансу убран.
- **Очистка пустых каталогов** выполняется один раз на уникальный каталог (сначала
  самые глубокие), а не для каждого удалённого файла.

### Прогресс синхронизации

Прогресс стадии `sync` делится на фазы:

- проверка локальных файлов — `0–25%`;
- ZIP-чанки и крупные файлы — `25–98%`;
- удаление устаревших файлов — `98–100%`.

Во время проверки локальных файлов статус обновляется каждые 100 файлов:
`Проверка локальных файлов 100/4139...`. Затем нижняя панель показывает:

- `Загрузка чанков: 18 (129,6 MB)...`
- `Загрузка чанков: 100/3801`
- `Чанки загружены: 129,6 MB / 129,6 MB at 2,6 MB/s`
- `Загрузка файлов: 338 (1,1 GB)...`
- `Загружено 338/338 (1,1 GB) at 4,7 MB/s`
- `Удаление устаревших файлов: 12...`
- `Файлы синхронизированы.`

Скорость и счётчики обновляются в той же строке; сообщения о загрузке не скрываются.
Локализация вынесена в `StatusTextLocalizer` и покрыта тестами.

### Защищённые пути

Prune выполняется **только внутри каталогов, которыми владеет сборка**. Обход
идёт только по `libraries`, `assets`, `versions`, `mods` (`natives` и `runtime`
дополнительно защищены и не удаляются):

Все остальные каталоги и файлы в корне инстанса считаются пользовательскими и
**не удаляются**, даже если их нет в манифесте. Это включает, например:

```text
tacz/, fancymenu_data/, xaero/, gtceu/, data/, ESM/,
patchouli_data.json, rhino.local.properties
```

Также никогда не удаляются:

```text
saves, screenshots, logs, crash-reports, backups, local,
emblems, playerdata, stats, advancements, realms,
config, defaultconfigs, shaderpacks, resourcepacks
```

и файлы:

```text
servers.dat, usercache.json, usernamecache.json,
options.txt, optionsof.txt, launcher_profiles.json,
manifest.json, launched.marker
```

Практические следствия:

- конфиги из сборки в `config/` **не перезаписываются**, если файл уже
  существует (политика `DOWNLOAD_ONCE`); отсутствующие файлы восстанавливаются;
- другие конфиги в `config/`, которых нет в манифесте, **не удаляются**;
- настройки и данные модов в неизвестных корневых папках (`tacz`, `fancymenu_data`,
  `xaero`, `gtceu` и т.п.) сохраняются между запусками;
- удалённый из сборки конфиг останется у игрока (защита от потери пользовательских
  настроек);
- лишние моды в `mods/` не защищены и будут удалены, если их нет в манифесте;
- пользовательские шейдеры/ресурспаки в `shaderpacks/` и `resourcepacks/`
  сохраняются.

### Безопасность путей

`PathSafety.ResolveUnderRoot` нормализует путь и проверяет, что он остаётся строго
внутри каталога инстанса. Абсолютные пути, `..` и сам корень отклоняются — скомпрометированный
манифест не сможет записать или удалить файл вне игры. Имя папки инстанса дополнительно
проверяется как безопасный дочерний сегмент, а имена файлов natives очищаются от
разделителей, дисковых префиксов и dot-сегментов.

---

## Java runtime

Порядок выбора:

1. Путь из настроек, если файл существует и версия не ниже требуемой (или версию
   определить не удалось).
2. Ранее скачанный runtime в `<InstallationPath>/runtime`.
3. Системная Java:
   - `JAVA_HOME`;
   - каталоги из `PATH`;
   - Windows: `Program Files` / `Program Files (x86)` для Java, Eclipse Adoptium,
     AdoptOpenJDK, Microsoft, Amazon Corretto, Zulu, BellSoft, IBM/Semeru, Oracle;
   - Linux: `/usr/lib/jvm/*`;
   - macOS: `/Library/Java/JavaVirtualMachines/*/Contents/Home`.
4. Скачивание с API:
   - `GET /api/v1.0/java/{major}?os=...&arch=...` с Bearer-токеном;
   - проверка размера и SHA-256 архива;
   - распаковка `.zip` или `.tar.gz` в `runtime/jre-<major>`;
   - используется ближайшая подходящая версия (например, 21 вместо 25).

API скачивает Temurin с Adoptium один раз и кэширует архив; лаунчер не обращается к
Adoptium/GitHub напрямую. Ссылка `downloadUrl` принимается только с тем же хостом,
схемой и портом, что и `API__BaseUrl`, поэтому JWT не уйдёт на чужой сервер.

---

## Краш-репорты

### Локальные отчёты

- `CrashReporter` пишет `crash-<timestamp>.log` в `%AppData%/UnderMine/logs`.
- Ошибки Avalonia dispatcher перехватываются и открывают `CrashWindow`; фатальные
  ошибки процесса показывают нативное окно.
- Ошибки запуска игры (ненулевой exit code или найденный crash report) также открывают
  `CrashWindow` с описанием и путями к логам.

### Отправка в API

Отправка **только по явному согласию** (чекбокс). `ReportService`:

- формирует `multipart/form-data`:
  - `kind` — `launcher` / `minecraft`;
  - `title`, `summary`, версии, ОС, `serverName`, `deviceId`, `consent=true`,
    `consentVersion`;
  - файлы `launcherLog`, `minecraftDebug`, `minecraftCrash`, `minecraftLatest`;
- объединяет лог лаунчера (до 4 МБ) и локальный краш-репорт (до 2 МБ) в один
  `launcherLog`;
- каждый Minecraft-файл читается с хвоста и ограничивается 6 МБ;
- вырезает JWT, `--accessToken`, `Bearer`-токены и `password=...` из текста;
- использует Bearer-токен, если сессия есть; иначе API принимает анонимный отчёт с
  `deviceId`.

API принимает не более 4 файлов, 10 МБ на файл и 30 МБ суммарно; для `launcher`
обязателен `launcherLog`, для `minecraft` — `launcherLog` и хотя бы один
Minecraft-файл. Файлы хранятся в PostgreSQL и доступны только через админский API.

---

## Где хранятся данные

Базовый каталог `SystemService.GetStorageDirectory()`:

| ОС | Путь |
|---|---|
| Windows | `%AppData%/UnderMine/` |
| macOS | `~/Library/Application Support/UnderMine/` |
| Linux | `~/.config/UnderMine/` |

Содержимое:

```text
settings.json          настройки: память, Java, папка установки, сохранённый логин
session.json           сохранённый JWT + userId + login
servers.json           кэш последнего списка серверов
device-id              fallback device id (если ОС не дала стабильный id)
logs/                  rolling-логи Serilog + crash-*.log
launcher-logs/         один полный лог на запуск (до 10 файлов)
runtime/jre-<major>/   скачанные JRE (если InstallationPath не задан)
instances/<Server>/    игровые инстансы
```

При заданном `InstallationPath` инстансы и `runtime` находятся под ним:

```text
<InstallationPath>/
├── instances/<ServerName>/
│   ├── manifest.json          последний успешный манифест
│   ├── launched.marker        инстанс уже запускался
│   ├── options.txt            настройки Minecraft
│   ├── servers.dat            список серверов
│   ├── natives/               извлечённые natives
│   ├── mods/
│   ├── config/
│   └── ...
└── runtime/jre-<major>/
```

Старые сборки хранили `settings.json` во вложенной папке `UnderMine/UnderMine/`;
`ProfileManager` переносит его в `UnderMine/settings.json` при первом запуске.

Удаление `settings.json` сбрасывает настройки, `session.json` — сессию,
`servers.json` — кэш серверов. Удаление `instances/<Server>/` заставляет лаунчер
заново скачать клиент.

---

## Безопасность и приватность

| Мера | Реализация |
|---|---|
| Path traversal | `PathSafety` для загрузки, prune и natives |
| Проверка файлов | Размер + SHA-256 перед заменой |
| Атомарность | Скачивание в `.tmp`, затем `File.Move(overwrite)` |
| JWT в логах | Аргументы запуска маскируются; отчёты вычищают токены |
| Краш-репорты | Только с согласия; секреты вырезаются; файлы в PostgreSQL |
| Device ID | SHA-256 от стабильного идентификатора; исходное значение не уходит |
| Java | Проверка размера/SHA-256; `downloadUrl` ограничен хостом API |
| Обновления | Velopack проверяет размер и SHA-256 пакета; источник — HTTPS GitHub Releases |
| Повторный запуск | Один игровой процесс на лаунчер |
| Сессия | JWT можно отозвать на сервере (`token_version`) |

### Ограничения хранения секретов

- `session.json` хранит JWT **в открытом виде** (на Unix — права `600`; на Windows
  действуют ACL `%AppData%`). Это компромисс ради автологина без системного
  хранилища секретов.
- Пароль для «запомнить логин» **не сохраняется**. Старые версии могли оставить в
  `settings.json` поле `EncryptedPassword`; при загрузке оно удаляется и больше не
  используется. Для автологина применяется `session.json` с серверно отзываемым JWT.
- Лаунчер не проверяет подпись манифеста: доверие строится на HTTPS и на том, что URL
  API задан доверенной конфигурацией.

---

## Тесты

```powershell
# Windows / PowerShell
.\run-tests.ps1
.\run-tests.ps1 -Configuration Release
.\run-tests.ps1 -Filter "FullyQualifiedName~ClientSync"
```

```bash
# Linux / macOS / CI
./run-tests.sh
./run-tests.sh Release
./run-tests.sh Debug "FullyQualifiedName~ClientSync"
```

Ручной вариант:

```bash
dotnet test UnderMineLauncher.sln
```

Сейчас **166 тестов**. Покрыто:

- path safety и prune-политики;
- синхронизация, classpath, ZIP-чанки, параллельная загрузка и кэш хэшей;
- локализация статусов прогресса;
- live-статусы серверов и их форматирование;
- извлечение natives;
- Java runtime и API-загрузка JRE;
- настройки/профиль и сессия;
- прогресс и системные метаданные;
- `UserDto.realName`;
- краш-репорты и `servers.dat`;
- first-launch и заголовок окна FancyMenu;
- auth/Telegram-ссылки.

---

## Сборка и релиз

### Локальная упаковка

```powershell
# Debug (staging)
.\build-installers.ps1 -Target Debug -DebugVersion 1.2.0-debug.3 -Channel win-debug

# Release (production)
.\build-installers.ps1 -Target Release -ReleaseVersion 1.2.0 -Channel win
```

Скрипт определяет текущую ОС и создаёт self-contained пакет для переданного
runtime:

| ОС | Runtime | Результат |
|---|---|---|
| Windows | `win-x64` | `*Setup.exe`, `*Portable.zip`, `*-win-x64-Setup.msi` |
| Linux | `linux-x64` | `*.AppImage` |
| macOS Intel | `osx-x64` | `*.pkg`, portable zip |
| macOS Apple Silicon | `osx-arm64` | `*.pkg`, portable zip |

Скрипт:

- делает publish с выбранной конфигурацией и runtime;
- берёт `.env.debug` / `.env.release` (gitignored) или пути из
  `-DebugEnvFile` / `-ReleaseEnvFile` и копирует файл в `.env` рядом с
  исполняемым файлом;
- упаковывает Velopack с `--channel`;
- на Windows дополнительно собирает GUI MSI-обёртку через WiX;
- ставит `vpk` (и WiX на Windows) глобально, если их нет.

Разные pack ID (`UnderMineDebug` / `UnderMine`) позволяют устанавливать debug и
release рядом. CI использует отдельные каналы по ОС, архитектуре и типу сборки.

На Linux/macOS скрипт запускается через PowerShell 7 (`pwsh`) и требует явно
передать соответствующий `-Runtime` (например, `linux-x64` или `osx-arm64`).

### Путь установки Velopack

`Setup.exe` от Velopack — one-click installer: окна выбора папки нет. По
умолчанию приложение ставится в:

```text
%LocalAppData%\UnderMineDebug   # Debug
%LocalAppData%\UnderMine        # Release
```

Путь можно задать при запуске установщика:

```powershell
.\undermine-launcher-v1.2.0-debug.3-win-x64-setup.exe --installto "D:\Games\UnderMine"
# или
.\undermine-launcher-v1.2.0-debug.3-win-x64-setup.exe -t "D:\Games\UnderMine"
```

`Setup.exe` устанавливает приложение для текущего пользователя и не запрашивает
повышение прав, поэтому путь в `Program Files` может быть недоступен.
`build-installers.ps1` на Windows дополнительно собирает MSI-обёртку, которая
позволяет выбрать папку через WiX UI:

```text
artifacts/release/releases/UnderMine-win-x64-Setup.msi
```

MSI запускает Velopack `Setup.exe --silent --installto ...`; дальнейшие
обновления всё равно идут через Velopack.

Если нужен именно `Setup.exe` без MSI, используйте `--installto`. Если нужен
свой wizard выбора папки, потребуется отдельная обёртка над `Setup.exe`.

### Ручная сборка

Windows:

```powershell
dotnet publish UnderMineLauncher/UnderMineLauncher.csproj `
  -c Release -r win-x64 --self-contained true -o publish
Copy-Item .env.release publish\.env

dotnet tool install --global vpk
vpk pack `
  --packId UnderMine `
  --packVersion 1.0.0 `
  --packDir publish `
  --channel win `
  --mainExe UnderMineLauncher.exe `
  --icon UnderMineLauncher\256x256.ico `
  --outputDir Releases
```

Linux:

```bash
dotnet publish UnderMineLauncher/UnderMineLauncher.csproj \
  -c Release -r linux-x64 --self-contained true -o publish
cp .env.release publish/.env

vpk pack \
  --packId UnderMine \
  --packVersion 1.0.0 \
  --packDir publish \
  --channel linux-x64 \
  --icon UnderMineLauncher/256x256.png \
  --outputDir Releases
```

macOS (Intel или Apple Silicon):

```bash
RID=osx-arm64   # или osx-x64
dotnet publish UnderMineLauncher/UnderMineLauncher.csproj \
  -c Release -r "$RID" --self-contained true -o publish
cp .env.release publish/.env

vpk pack \
  --packId UnderMine \
  --packVersion 1.0.0 \
  --packDir publish \
  --channel "$RID" \
  --icon UnderMineLauncher/AppIcon.icns \
  --outputDir Releases
```

### Теги и GitHub Actions

| Тег | Конфигурация | API | GitHub Release |
|---|---|---|---|
| `v1.2.0` | Release | `https://api.undermine.click/` | обычный релиз |
| `v1.2.0-debug.3` | Debug | `https://staging.undermine.click/` | Pre-release |
| `v1.2.0-beta.1` | Debug | `https://staging.undermine.click/` | Pre-release |
| `v1.2.0-dev.1` | Debug | `https://staging.undermine.click/` | Pre-release |

Workflow `.github/workflows/release.yml` собирает матрицу:

- Windows x64 (`win-x64`) → Setup, portable zip, MSI;
- Linux x64 (`linux-x64`) → AppImage;
- macOS Intel (`osx-x64`) и Apple Silicon (`osx-arm64`) → `.pkg` и portable zip.

Каналы Velopack:

| Платформа | Release | Debug |
|---|---|---|
| Windows x64 | `win` | `win-debug` |
| Linux x64 | `linux-x64` | `linux-x64-debug` |
| macOS x64 | `osx-x64` | `osx-x64-debug` |
| macOS arm64 | `osx-arm64` | `osx-arm64-debug` |

В релиз публикуются:

```text
undermine-launcher-<tag>-win-x64-setup.exe
undermine-launcher-<tag>-win-x64-setup.msi
undermine-launcher-<tag>-win-x64-portable.zip
undermine-launcher-<tag>-linux-x64.AppImage
undermine-launcher-<tag>-osx-x64.pkg
undermine-launcher-<tag>-osx-arm64.pkg
undermine-launcher-<tag>-osx-*-portable.zip
```

Служебные файлы Velopack (`releases.<channel>.json`, `*.nupkg`, `RELEASES*`)
остаются с исходными именами — по ним работают фоновые обновления.

- `.github/workflows/ci.yml` — restore/build/test на `windows-latest` для push в
  `main`/`master` и pull request.
- `.github/workflows/release.yml` — по тегу `v*`:
  - определяет Debug/Release по суффиксу `-debug` / `-dev` / `-beta`;
  - записывает `.env` из GitHub Secret `ENV_FILE` окружения `debug` или
    `release` и передаёт его всем платформенным сборкам;
  - собирает пакеты на Windows, Linux и macOS;
  - публикует GitHub Release (для Debug — Pre-release).
- `.github/workflows/ci-security.yml` — сборка Debug/Release, проверка уязвимых
  NuGet-пакетов и Gitleaks. CodeQL работает через GitHub default setup
  (**Settings → Code security → Code scanning → Default**).
- `.github/dependabot.yml` — еженедельные обновления NuGet и GitHub Actions.
- `scripts/setup-github.ps1` — tag ruleset `release-tags`, окружения `debug` /
  `release`, read-only `GITHUB_TOKEN`, Dependabot alerts. Подробности:
  [`docs/RELEASE.md`](docs/RELEASE.md).

Версия в UI и логах берётся из GitInfo (`ThisAssembly.Git.BaseTag`).

### Фоновые обновления

Обновления работают через Velopack и GitHub Releases:

1. После запуска `UpdateService` ждёт 12 секунд и проверяет
   `GithubSource` своего канала.
2. Если доступна новая версия, она скачивается в фоне; прогресс виден в
   боковой панели.
3. Лаунчер **не перезапускается сам**. После загрузки появляется надпись
   «Обновление загружено. Перезапустите лаунчер» и кнопка «Перезапустить».
4. При следующем запуске `VelopackApp` автоматически применяет скачанный пакет
   до открытия UI. Кнопка «Перезапустить» делает то же самое сразу по действию
   пользователя.
5. Повторная проверка выполняется каждые 6 часов.

Особенности:

- обновления работают только для **установленной** версии; portable zip и
  запуск из `bin/Debug` их не получают;
- debug/beta/dev-сборки читают GitHub **pre-release**, stable — обычные релизы;
- канал задаётся при упаковке (`--channel`) и хранится в установленной версии;
- Windows Setup/MSI, Linux AppImage и macOS `.app/.pkg` обновляются одним и тем
  же механизмом;
- без подписи кода Windows SmartScreen и macOS Gatekeeper могут блокировать
  установщик или обновление;
- первый переход на версию с `UpdateService` нужно выполнить вручную: старые
  сборки ещё не умеют проверять обновления.

---

## Диагностика

| Симптом | Что проверить |
|---|---|
| `API base URL is not configured` | Нет `.env` рядом с `UnderMineLauncher.exe` или не задан `API__BaseUrl`; создайте `.env` из `.env.example` |
| `Login failed` / `401` | Логин/пароль, доступность API, `API__BaseUrl` |
| `403 ACCOUNT_BANNED` | Причина и срок в тексте; обратиться к администрации |
| `429` | Подождать; сработал rate limit API |
| `503 MAINTENANCE` | API на техработах; повторить позже |
| `Session expired` | Удалить `session.json` или войти заново |
| Сервер не найден | `/servers` пуст/недоступен; проверить кэш `servers.json` |
| Статус «Нет данных» | `/servers/status` недоступен, истёк JWT или API не отвечает; список при этом работает |
| Статус «Онлайн», хотя сервер выключен | API пингует не тот адрес/порт; проверить SRV и `ip_address` в API |
| Статус не обновляется | Обновление раз в 60 с; проверить `/servers/status` и логи API |
| TPS не отображается | Лаунчер TPS не показывает; в API нужен `MetricsUrl` и доступный exporter |
| `Java ... not found` | Указать Java в настройках или дать лаунчеру скачать JRE |
| `Java archive checksum mismatch` | Повторить; проверить сеть/прокси |
| Игра сразу закрылась | Открыть `CrashWindow`, `logs/latest.log`, `crash-reports` |
| Не хватает места | Освободить диск; лаунчер проверяет место до загрузки |
| `Manifest path escapes...` | Повреждённый/недоверенный манифест; сообщить администратору |
| Не запускается после обновления | Проверить Velopack-установку, логи в `%AppData%/UnderMine/logs` |

Полезные пути:

```text
%AppData%\UnderMine\logs\
%AppData%\UnderMine\launcher-logs\
%AppData%\UnderMine\session.json
%AppData%\UnderMine\servers.json
<InstallationPath>\instances\<Server>\
```

Если `.exe` заблокирован запущенным лаунчером, для проверки сборки используйте:

```bash
dotnet build UnderMineLauncher.sln -p:UseAppHost=false
```

---

## Известные ограничения

- Portable zip не обновляется автоматически: для него нужно скачать новый архив.
- Пакеты собираются без подписи кода; для production нужны сертификаты Windows
  и Apple Developer ID/notarization.
- macOS App Sandbox не поддерживается Velopack: приложение должно
  распространяться вне Mac App Store.
- Автообновление проверяет только GitHub Releases и не поддерживает собственный
  HTTP-сервер без изменения `Update__RepositoryUrl`/кода.
- Нет кнопки принудительной остановки уже запущенной игры (только блокировка второго
  запуска).
- Офлайн-режим ограничен: кэшированные серверы/манифест работают, если сессия уже
  открыта; автологин при следующем запуске требует доступного `validate-token`.
- Нет серверного контроля минимальной версии лаунчера.
- ZIP-чанки не кэшируются между запусками: при обрыве/ошибке чанк скачивается
  заново, затем срабатывает откат на прямые URL. Это сделано намеренно, чтобы не
  занимать диск клиента и не усложнять инвалидацию.
- Нет докачки файлов по HTTP Range: при обрыве файл скачивается заново (с 3
  попытками).
- JWT и сохранённый пароль хранятся недостаточно строго (см.
  [безопасность](#безопасность-и-приватность)).
- Пользовательские файлы в `config/`, `defaultconfigs/`, `shaderpacks/`,
  `resourcepacks/` не удаляются; если нужна строгая очистка устаревших конфигов,
  это требует отдельного механизма.
- Логи и отчёты могут содержать пути и имена файлов; перед публикацией проверяйте
  их вручную.
- Лаунчер показывает только онлайн/офлайн и число игроков; пинг, TPS, аптайм и
  время последней проверки доступны в API/админке, но не в UI лаунчера.
- Статусы обновляются раз в 60 секунд; офлайн-статус не блокирует запуск игры.
- Для адреса без порта SRV резолвит Minecraft (а в актуальной версии API — и
  монитор статусов); если нужен фиксированный порт, укажите `host:port` в админке API.

---

## Связанные документы

- [UnderMine API](https://github.com/SKUFIKs/undermine-api) — backend, эндпоинты,
  сборки, статусы, админ-панель.
- [`CLIENT_SYNC.md`](https://github.com/SKUFIKs/undermine-api/blob/master/CLIENT_SYNC.md) —
  подробно о манифесте и синхронизации.
- [`BUILD_SERVICE.md`](https://github.com/SKUFIKs/undermine-api/blob/master/BUILD_SERVICE.md) —
  как API собирает клиенты.
- [`UI_POLISH.md`](UI_POLISH.md) — дизайн-система и правила UI.
- [`docs/RELEASE.md`](docs/RELEASE.md) — теги, GitHub Environments, tag protection,
  CI/security-проверки и CODEOWNERS.
- [`TASK.md`](TASK.md) — история задач и ревизий лаунчера.

---

## Лицензия

Проект распространяется под лицензией MIT. Текст лицензии — в файле
[`LICENSE.txt`](LICENSE.txt).
