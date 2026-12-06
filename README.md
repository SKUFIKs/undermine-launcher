# UnderMine Launcher

Настольный лаунчер для игровых серверов **UnderMine**. Отвечает за вход игрока, выбор
сервера, синхронизацию клиента Minecraft по манифесту, установку Java, запуск игры и
отправку краш-репортов.

Лаунчер работает в паре с [`undermine-api`](https://github.com/SKUFIKs/undermine-api):
API выдаёт JWT, список серверов, клиентский манифест и Java runtime, а файлы сборки
раздаются через CDN/S3.

---

## Содержание

- [Возможности](#возможности)
- [Архитектура](#архитектура)
- [Стек](#стек)
- [Требования](#требования)
- [Структура проекта](#структура-проекта)
- [Быстрый старт](#быстрый-старт)
- [Конфигурация](#конфигурация)
- [Контракт с API](#контракт-с-api)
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

- Вход и регистрация через API UnderMine с подтверждением аккаунта в Telegram.
- Автологин по сохранённому JWT с проверкой токена на сервере.
- «Запомнить меня» для логина; пароль хранится в зашифрованном виде (см.
  [ограничения](#известные-ограничения)).
- Список активных серверов с кэшем на диске и выбором сервера по умолчанию.
- Живые статусы серверов из `/servers/status`: онлайн/офлайн, игроки, пинг, TPS,
  аптайм и время последней проверки; список обновляется раз в минуту.
- Синхронизация клиента по манифесту:
  - параллельная загрузка файлов;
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
  - скачивание Temurin JRE с API с проверкой SHA-256.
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
- Windows-релиз через Velopack.

---

## Архитектура

```text
┌────────────────────┐
│     AuthWindow     │  вход / регистрация / Telegram / автологин
└─────────┬──────────┘
          │ JWT
          ▼
┌────────────────────┐       GET /servers, /user_data, /manifest
│     MenuWindow     │ ────────────────────────────────────────┐
│  серверы, профиль, │                                         │
│  настройки, PLAY   │                                         ▼
└─────────┬──────────┘                              ┌──────────────────┐
          │                                         │   UnderMine API  │
          ▼                                         │  auth / builds   │
┌────────────────────┐    manifest + file URLs      └────────┬─────────┘
│     InstallGame    │ ◀─────────────────────────────────────┘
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
| `AuthService` | login / register / Telegram confirm / validate-token |
| `UserClient` | user_data, statistics, servers, manifest |
| `SessionStore` | сохранение JWT между запусками |
| `ProfileManager` | настройки лаунчера |
| `ServerListCache` | кэш списка серверов |
| `ClientSyncService` | синхронизация и prune файлов |
| `JavaRuntimeService` | поиск/скачивание JRE |
| `ProcessLauncher` | сборка аргументов и запуск Java-процесса |
| `InstallGame` | полный сценарий установки и запуска |
| `ProgressService` | прогресс, логи, системная информация |
| `ReportService` / `CrashReporter` | краш-репорты и отправка |

---

## Стек

- **.NET 9**, C#.
- **Avalonia 11.3.10** — кроссплатформенный UI (релиз сейчас Windows-only).
- `Microsoft.Extensions.Hosting` / DI / Configuration.
- **Serilog** — консоль + файлы.
- **Velopack** — установка, обновление и упаковка Windows-релиза.
- **GitInfo** — версия и commit в UI/логах.
- **xUnit** — тесты.
- `DotNetEnv` — `.env` для разработки и локальных переопределений.

---

## Требования

- Windows 10/11 для готового релиза.
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) для сборки.
- Доступ к API UnderMine (`https://staging.undermine.click/` по умолчанию в
  `appsettings.json`; для продакшена укажите `https://api.undermine.click/`).
- Java не обязательна: лаунчер может скачать JRE через API, но для этого нужен
  действующий JWT.
- Свободное место под клиент, JRE и инстансы.

---

## Структура проекта

```text
UnderMineLauncher/
├── Program.cs                 bootstrap, DI, Serilog, Velopack hooks
├── App.axaml / App.axaml.cs   Avalonia application, crash dispatcher
├── appsettings.json           конфигурация API по умолчанию
├── Core/
│   ├── Network/
│   │   ├── AuthService.cs     login/register/telegram/validate-token
│   │   ├── UserClient.cs      user data, servers, manifest
│   │   └── ApiException.cs    статус + код + сообщение API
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
│   ├── BuildManifest.cs       манифест и политики
│   ├── ServerInfo.cs
│   ├── JavaRuntimeDescriptor.cs
│   └── SystemMetadata.cs
├── Services/
│   ├── ProfileManager.cs
│   ├── SessionStore.cs
│   ├── ServerListCache.cs
│   ├── ProgressServices.cs
│   ├── SystemService.cs
│   ├── CrashReporter.cs
│   ├── ReportBundle.cs
│   └── ReportService.cs
└── IU/
    ├── Views/                 AuthWindow, MenuWindow, CrashWindow
    └── Controls/              progress, toast
UnderMine.Tests/               xUnit-тесты
```

---

## Быстрый старт

```bash
git clone https://github.com/SKUFIKs/undermine-launcher.git
cd undermine-launcher

dotnet restore UnderMineLauncher.sln
dotnet build UnderMineLauncher.sln

dotnet run --project UnderMineLauncher/UnderMineLauncher.csproj
```

Для локального API:

```env
# .env рядом с UnderMineLauncher.exe или в корне репозитория при dotnet run
API__BaseUrl=http://127.0.0.1:5000
```

Без `.env` используется `Api:BaseUrl` из `appsettings.json` — по умолчанию
`https://staging.undermine.click/`.

При первом запуске можно войти существующим аккаунтом или зарегистрировать новый.
Для регистрации: логин 3–16 символов, только латиница и цифры; пароль 8–72 байта.

После создания аккаунта лаунчер открывает шаг подтверждения: кнопка **«Открыть Telegram»**
запускает deep link бота, а полученный от бота 6-значный код вводится в лаунчере. Только после
этого API выдаёт JWT и открывает главное окно. Если аккаунт уже создан, но не подтверждён,
при входе лаунчер автоматически предложит тот же шаг и новую ссылку.

---

## Конфигурация

Источники:

1. `appsettings.json` рядом с приложением;
2. переменные окружения (включая значения, загруженные из `.env`);
3. `.env` рядом с исполняемым файлом; если его нет — `.env` в текущем каталоге
   (удобно при `dotnet run`).

`.env` загружается через `DotNetEnv` **до** построения конфигурации, поэтому его
значения перекрывают `appsettings.json`.

### Параметры API

| Ключ `appsettings` | Переменная `.env` | По умолчанию | Назначение |
|---|---|---|---|
| `Api:BaseUrl` | `API__BaseUrl` | `https://staging.undermine.click/` | Базовый URL API |
| `Api:LoginEndpoint` | `API__LoginEndpoint` | `/api/v1.0/login` | Вход |
| `Api:RegisterEndpoint` | `API__RegisterEndpoint` | `/api/v1.0/register` | Регистрация |
| `Api:ValidateTokenEndpoint` | `API__ValidateTokenEndpoint` | `/api/v1.0/validate-token` | Проверка токена |
| `Api:TelegramConfirmEndpoint` | `API__TelegramConfirmEndpoint` | `/api/v1.0/auth/telegram/confirm` | Подтверждение кода из Telegram |
| `Api:TelegramResendEndpoint` | `API__TelegramResendEndpoint` | `/api/v1.0/auth/telegram/resend` | Новая ссылка на бота |
| `Api:UserInfoEndpoint` | `API__UserInfoEndpoint` | `/api/v1.0/user_data` | Профиль |
| `Api:UserStatsEndpoint` | `API__UserStatsEndpoint` | `/api/v1.0/user_data/statistics` | Статистика |
| `Api:ServerListEndpoint` | `API__ServerListEndpoint` | `/api/v1.0/servers` | Серверы |
| `Api:ServerStatusEndpoint` | `API__ServerStatusEndpoint` | `/api/v1.0/servers/status` | Статусы серверов |
| `Api:JavaRuntimeEndpoint` | `API__JavaRuntimeEndpoint` | `/api/v1.0/java` | Java runtime |
| `Api:ReportsEndpoint` | `API__ReportsEndpoint` | `/api/v1.0/reports` | Краш-репорты |

Пример `.env`:

```env
API__BaseUrl=https://api.undermine.click/
API__ReportsEndpoint=/api/v1.0/reports
Logging__LogLevel__Default=Information
Logging__LogLevel__Microsoft.AspNetCore=Warning
```

Не коммитьте `.env` с реальными токенами и паролями.

### Настройки в UI

Вкладка **Settings**:

| Настройка | Поведение |
|---|---|
| **Memory** | По умолчанию `6144` МБ; слайдер строится от `4096` до `min(RAM, 16384)`; значение сохраняется в `settings.json` |
| **Game installation path** | Корень для `instances/<Server>` и `runtime`; по умолчанию каталог хранения лаунчера |
| **Java executable** | Необязательный путь к `java.exe`/`java`; если пусто — автопоиск/скачивание |
| **Save** | Сохраняет память, Java и путь установки |
| **Default** | Сбрасывает память на `6144`, очищает Java и путь установки |
| **Open logs** | Открывает каталог текущих сессионных логов |

---

## Контракт с API

Базовый формат — JSON, `camelCase`. Авторизованные запросы:

```http
Authorization: Bearer <jwt>
X-Launcher-Version: <version>
User-Agent: UnderMineLauncher/<version>
```

`X-Launcher-Version` и `User-Agent` добавляются ко всем запросам `HttpClient`.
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
| `GET` | `/api/v1.0/java/{major}?os=&arch=` | Метаданные JRE |
| `GET` | `/api/v1.0/java/{major}/download?os=&arch=` | Архив JRE |
| `POST` | `/api/v1.0/reports` | Краш-репорт (`multipart/form-data`) |

### Важные поля

- **`realName`** — оригинальное написание имени (`SKUF`). Именно оно передаётся в игру
  как `${username}` / `--username` и показывается в профиле.
- **`username`** — lower-case логин (`skuf`), используется для входа.
- **`uuid`** — offline-UUID, вычисленный API по `realName`.
- **`deviceId`** — SHA-256 от стабильного идентификатора машины; генерируется
  `SystemService`, а не вводится вручную.

### Ошибки API

`UserClient` и `ReportService` разбирают JSON-ответ и выбрасывают `ApiException` с
HTTP-статусом, кодом и сообщением. UI показывает серверный текст:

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
5. **Natives.** Из `libraries/**-natives-<platform>.jar` извлекаются файлы под
   текущую ОС/архитектуру в `<instance>/natives`.
6. **Java.** `JavaRuntimeService` подбирает JRE с версией не ниже `javaVersion` из
   манифеста.
7. **Первый запуск.** Если маркера `launched.marker` нет, в `options.txt`
   выставляется `fullscreen:true`. Дальше лаунчер не трогает выбор игрока.
8. **servers.dat.** Выбранный сервер добавляется/обновляется в списке multiplayer,
   существующие записи сохраняются.
9. **Процесс.** `ProcessLauncher` собирает аргументы и запускает Java. Пока процесс
   жив, повторный запуск заблокирован; после выхода UI показывает результат.

### Аргументы и окружение

- `-Xmx` — из настроек памяти (минимум 1024 МБ), `-Xms` — половина, но не более
  2048 МБ.
- `-Djava.library.path` и `-Dorg.lwjgl.librarypath` указывают на `natives/`.
- Classpath строится по version JSON цепочке `inheritsFrom`: версия + библиотеки
  загрузчика, без natives-архивов и без дублей module path.
- Для Forge/NeoForge при необходимости добавляется `--add-modules ALL-MODULE-PATH`.
- `--username` / `${auth_player_name}` получают **`realName`**, а не lower-case логин.
- В окружение игры передаются:
  - `UNDERMINE_AUTH_TOKEN` — JWT;
  - `UNDERMINE_API_URL` — базовый URL API;
  - `UNDERMINE_DEVICE_ID` — device id;
  - `JAVA_HOME` — каталог выбранной JRE;
  - `GAME_DIR` — каталог инстанса.

Токен маскируется в логах запуска.

---

## Синхронизация файлов

`ClientSyncService` сравнивает локальные файлы с манифестом:

1. Удаляет старые `*.tmp`.
2. Проверяет свободное место (верхняя оценка по сумме размеров манифеста).
3. Для каждого файла манифеста:
   - `PRESERVE` — не перезаписывает существующий, восстанавливает только отсутствующий;
   - `DOWNLOAD_ONCE` — скачивает только если файла нет;
   - `FORCE_SYNC` — сравнивает размер и SHA-256, при отличии скачивает.
4. Собирает локальные файлы, которых нет в манифесте и которые не защищены, и
   удаляет их.
5. Если API прислал `bundles[]`, сначала скачивает ZIP-чанки (до 4 параллельно),
   проверяет SHA-256 чанка и каждого файла и распаковывает только недостающие
   элементы. Один файл из чанка скачивается напрямую; при ошибке чанка — откат на
   прямые URL.
6. Остальные файлы (крупные и не попавшие в чанки) скачиваются параллельно (до 10
   потоков) с 3 попытками и экспоненциальной паузой; запись идёт во временный `.tmp`
   с атомарной заменой.
7. Удаляет опустевшие каталоги после prune.

### Защищённые пути

Помимо политик API, лаунчер **никогда не удаляет** пользовательские файлы в корнях:

```text
saves, screenshots, logs, crash-reports, backups, local,
emblems, playerdata, stats, advancements, realms,
config, defaultconfigs, shaderpacks, resourcepacks,
natives, runtime
```

и файлы:

```text
servers.dat, usercache.json, usernamecache.json,
options.txt, optionsof.txt, launcher_profiles.json,
manifest.json, launched.marker
```

Практические следствия:

- конфиги из сборки в `config/` **перезаписываются** (политика `FORCE_SYNC`);
- другие конфиги в `config/`, которых нет в манифесте, **не удаляются**;
- удалённый из сборки конфиг останется у игрока (защита от потери пользовательских
  настроек);
- лишние моды в `mods/` не защищены и будут удалены, если их нет в манифесте;
- пользовательские шейдеры/ресурспаки в `shaderpacks/` и `resourcepacks/`
  сохраняются.

### Безопасность путей

`PathSafety.ResolveUnderRoot` нормализует путь и проверяет, что он остаётся внутри
каталога инстанса. Абсолютные пути и `..` отклоняются — скомпрометированный манифест
не сможет записать или удалить файл вне игры.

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
     Microsoft, Amazon Corretto, Zulu;
   - Linux: `/usr/lib/jvm/*`.
4. Скачивание с API:
   - `GET /api/v1.0/java/{major}?os=...&arch=...` с Bearer-токеном;
   - проверка размера и SHA-256 архива;
   - распаковка `.zip` или `.tar.gz` в `runtime/jre-<major>`;
   - используется ближайшая подходящая версия (например, 21 вместо 25).

API скачивает Temurin с Adoptium один раз и кэширует архив; лаунчер не обращается к
Adoptium/GitHub напрямую. Ссылка `downloadUrl` принимается только с тем же хостом,
схемой и портом, что и `Api:BaseUrl`, поэтому JWT не уйдёт на чужой сервер.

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
- вырезает JWT, `--accessToken`, `Bearer`-токены и `password=...` из текста;
- ограничивает каждое вложение 6 МБ; лог лаунчера — 4 МБ + краш-репорт 2 МБ;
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
settings.json          настройки: память, Java, папка установки, remember-me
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
| Повторный запуск | Один игровой процесс на лаунчер |
| Сессия | JWT можно отозвать на сервере (`token_version`) |

### Ограничения хранения секретов

- `session.json` хранит JWT **в открытом виде** (на Unix — права `600`; на Windows
  действуют ACL `%AppData%`). Это компромисс ради автологина без системного
  хранилища секретов.
- Пароль для «запомнить меня» шифруется AES-CBC с **фиксированным ключом и IV,
  встроенными в сборку**. Это обратимая обфускация, а не надёжное хранилище: любой,
  кто получил файл и бинарник, может его расшифровать. Не включайте «Запомнить меня»
  на общих машинах.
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

Сейчас **97 тестов**. Покрыто: path safety и prune-политики, синхронизация/classpath,
ZIP-чанки и их распаковка, локализация статусов прогресса, статусы серверов,
извлечение natives, Java runtime и API-загрузка JRE, настройки/профиль, сессия,
прогресс, системные метаданные, `UserDto.realName`, краш-репорты, `servers.dat`,
first-launch.

---

## Сборка и релиз

### Локально

```bash
dotnet publish UnderMineLauncher/UnderMineLauncher.csproj \
  -c Release -r win-x64 --self-contained true -o publish

dotnet tool install --global vpk
vpk pack \
  --packId UnderMine \
  --packVersion 1.0.0 \
  --packDir publish \
  --mainExe UnderMineLauncher.exe \
  --outputDir Releases
```

### CI/CD

- `.github/workflows/ci.yml` — restore/build/test на `windows-latest` для push в
  `main`/`master` и pull request.
- `.github/workflows/build-release.yml` — по тегу `vX.Y.Z`:
  - publish `win-x64`, self-contained;
  - `vpk pack`;
  - загрузка артефактов `Releases/**`.
- Linux/macOS-упаковка пока не настроена.

Версия в UI и логах берётся из GitInfo (`ThisAssembly.Git.BaseTag`).

---

## Диагностика

| Симптом | Что проверить |
|---|---|
| `Login failed` / `401` | Логин/пароль, доступность API, `API__BaseUrl` |
| `403 ACCOUNT_BANNED` | Причина и срок в тексте; обратиться к администрации |
| `429` | Подождать; сработал rate limit API |
| `503 MAINTENANCE` | API на техработах; повторить позже |
| `Session expired` | Удалить `session.json` или войти заново |
| Сервер не найден | `/servers` пуст/недоступен; проверить кэш `servers.json` |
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

---

## Известные ограничения

- Релиз собирается только под **Windows x64**; Linux/macOS-пакеты отложены.
- Автообновление Velopack не реализовано: `VelopackApp` используется только для
  install/uninstall-хуков.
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

---

## Связанные документы

- [UnderMine API](https://github.com/SKUFIKs/undermine-api) — backend, эндпоинты,
  сборки, админ-панель.
- [`CLIENT_SYNC.md`](https://github.com/SKUFIKs/undermine-api/blob/master/CLIENT_SYNC.md) —
  подробно о манифесте и синхронизации.
- [`BUILD_SERVICE.md`](https://github.com/SKUFIKs/undermine-api/blob/master/BUILD_SERVICE.md) —
  как API собирает клиенты.
- [`TASK.md`](TASK.md) — история задач и ревизий лаунчера.
