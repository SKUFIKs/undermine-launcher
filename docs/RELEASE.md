# Релизы, теги и безопасность

Документ описывает release-процесс лаунчера: теги, GitHub Actions, окружения,
защиту тегов и базовые проверки безопасности.

## Схема тегов

| Тег | Конфигурация | API | GitHub Release |
|---|---|---|---|
| `v1.2.0` | Release | `https://api.undermine.click/` | обычный релиз |
| `v1.2.0-debug.3` | Debug | `https://staging.undermine.click/` | Pre-release |
| `v1.2.0-beta.1` | Debug | `https://staging.undermine.click/` | Pre-release |
| `v1.2.0-dev.1` | Debug | `https://staging.undermine.click/` | Pre-release |

Workflow `.github/workflows/release.yml`:

- проверяет тег по строгому шаблону версии и один раз классифицирует его как
  stable (`vX.Y.Z`) или debug (`vX.Y.Z-debug.N` / `-dev.N` / `-beta.N`);
- берёт содержимое `.env` из GitHub Secret `ENV_FILE` окружения `debug` или
  `release` и передаёт его всем платформенным сборкам;
- собирает матрицу:
  - Windows x64 — Setup.exe, portable zip и MSI;
  - Linux x64 — AppImage;
  - macOS Intel и Apple Silicon — `.pkg` и portable zip;
- собирает Velopack-пакеты с отдельным каналом для каждой ОС/архитектуры;
- публикует в релиз файлы с понятными именами:
  `undermine-launcher-<tag>-win-x64-setup.exe`,
  `undermine-launcher-<tag>-win-x64-portable.zip`,
  `undermine-launcher-<tag>-win-x64-setup.msi`,
  `undermine-launcher-<tag>-linux-x64.AppImage`,
  `undermine-launcher-<tag>-osx-*.pkg` и portable zip;
- сохраняет служебные файлы Velopack (`releases.<channel>.json`, `RELEASES*`,
  `*.nupkg`, `assets.*.json`) для автообновлений;
- публикует GitHub Release, для Debug с флагом **Pre-release**.

## Каналы и фоновые обновления

| Платформа | Release | Debug |
|---|---|---|
| Windows x64 | `win` | `win-debug` |
| Linux x64 | `linux-x64` | `linux-x64-debug` |
| macOS x64 | `osx-x64` | `osx-x64-debug` |
| macOS arm64 | `osx-arm64` | `osx-arm64-debug` |

Установленный лаунчер помнит свой канал и ищет `releases.<channel>.json` в
последнем подходящем GitHub Release (`GithubSource`). Debug/beta/dev-сборки
смотрят pre-release, stable — обычные релизы.

`UpdateService` скачивает обновление в фоне и **не перезапускает лаунчер**. Пакет
применяется при следующем запуске через `VelopackApp` (auto-apply) либо по
кнопке «Перезапустить» в боковой панели. Portable zip автоматически не
обновляется.

## Защита тегов

В GitHub: **Settings → Rules → Rulesets → New ruleset → New tag ruleset**.

- Target tags: **Include by pattern** → `v*`.
- Включить **Restrict creations**, **Restrict deletions** и **Restrict updates**.
- Добавить в **Bypass list** только release-мейнтейнера (или администраторов
  репозитория, если они отвечают за выпуск).

Автоматически то же самое создаёт:

```powershell
.\scripts\setup-github.ps1
```

Скрипт создаёт ruleset `release-tags` с запретом создания, удаления и изменения
тегов `v*`. Создавать и изменять такие теги может только пользователь
`-ReleaseReviewerId` (по умолчанию `@SKUFIKs`) через bypass list.

## GitHub Environments

Скрипт создаёт два окружения:

| Окружение | Назначение | Deployment tags |
|---|---|---|
| `debug` | staging-сборки, тестовые секреты | `v*-*` |
| `release` | production-сборки, боевые секреты | `v*` |

В `release` добавлен required reviewer `@SKUFIKs`: production-сборка ждёт
подтверждения в GitHub UI. В `release` храните только production-секреты
(например, сертификат подписи `.pfx` и пароль). В `debug` — staging/тестовые
значения.

### Секрет `ENV_FILE`

Содержимое `.env` не коммитится в репозиторий. В каждом окружении создан секрет
`ENV_FILE`:

```powershell
Get-Content .env.debug -Raw |
  gh secret set ENV_FILE --env debug --repo SKUFIKs/undermine-launcher

Get-Content .env.release -Raw |
  gh secret set ENV_FILE --env release --repo SKUFIKs/undermine-launcher
```

`release.yml` записывает секрет в `.env`, передаёт его всем платформенным
сборкам и копирует в `publish/.env` перед упаковкой. Секрет должен содержать
только конфигурацию, которая допустима в установщике: он попадает в portable
zip, AppImage, `.pkg` и Velopack-пакет. Пароли, токены и приватные ключи в
`ENV_FILE` хранить нельзя.

> GitHub environment policies используют glob-паттерны (`*`, `?`), а не regex.
> Поэтому `v*` для release — широкая маска; реальное разделение обеспечивает
> единый классификатор тега в `release.yml`: окружение, конфигурация, pack id,
> prerelease-флаг и канал берутся из одного результата проверки. Теги с
> несовпадающим регистром или лишними символами отклоняются до сборки.

Проверьте в **Settings → Environments**, что для `release` включены
**Required reviewers** и нужные **Deployment branches and tags**.

## Права GITHUB_TOKEN

В **Settings → Actions → General → Workflow permissions**:

- **Read repository contents and packages permissions**;
- **Allow GitHub Actions to create and approve pull requests** — выключено.

Скрипт выставляет эти настройки через API. Запись (`contents: write`) выдаётся
только внутри `release.yml`; CodeQL отдельно получает `security-events: write`.

## CODEOWNERS и branch protection

Файл `.github/CODEOWNERS` закрепляет `.github/`, `scripts/`, `*.csproj`,
`Directory.Build.*` и `build-installers.ps1` за `@SKUFIKs`.

Чтобы включить обязательный code-owner review в существующем branch ruleset:

```powershell
.\scripts\setup-github.ps1 -RequireCodeOwnerReview
```

Не включайте этот режим, если в репозитории только один мейнтейнер: GitHub не
засчитывает автору PR его собственное одобрение, и собственные PR могут
заблокироваться.

## CI и анализаторы

### Roslyn analyzers

`Directory.Build.props` включает:

```xml
<EnableNETAnalyzers>true</EnableNETAnalyzers>
<AnalysisLevel>latest-recommended</AnalysisLevel>
<EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>
```

Анализаторы работают при каждой сборке и в `.github/workflows/ci-security.yml`.

### CI & Security

`.github/workflows/ci-security.yml`:

- собирает Debug и Release;
- проверяет уязвимые NuGet-пакеты (`dotnet list package --vulnerable`);
- запускает **Gitleaks** по полной истории.

**CodeQL** работает через GitHub default setup
(**Settings → Code security → Code scanning → Default**). Отдельный advanced
CodeQL workflow не добавлен: GitHub не разрешает одновременно default setup и
загрузку результатов из advanced-конфигурации.

Gitleaks использует `.gitleaks.toml`; тестовый фейковый JWT в
`ReportServiceTests.cs` добавлен в allowlist.

### Dependabot

`.github/dependabot.yml` еженедельно проверяет NuGet и GitHub Actions.
В **Settings → Code security** включите Dependabot alerts и security updates
(скрипт `setup-github.ps1` включает их через API).

### Secret scanning / push protection

Для публичного репозитория включите в **Settings → Code security**:
**Secret scanning** и **Push protection**. Скрипт пытается включить их через API;
если репозиторий приватный и нет GitHub Code Security, включите вручную
доступные альтернативы (Gitleaks в CI уже покрывает историю).

## Локальная упаковка

```powershell
.\build-installers.ps1 -Target Debug -DebugVersion 1.2.0-debug.3 -Channel win-debug
.\build-installers.ps1 -Target Release -ReleaseVersion 1.2.0 -Channel win
```

Скрипт определяет ОС и упаковывает подходящий runtime. Windows дополнительно
получает MSI-обёртку, Linux — AppImage, macOS — `.pkg` и portable zip.

Примеры результатов:

```text
artifacts\debug\releases\UnderMineDebug-win-debug-Setup.exe
artifacts\debug\releases\UnderMineDebug-win-x64-Setup.msi
artifacts\release\releases\UnderMine-win-Setup.exe
artifacts\release\releases\UnderMine-win-x64-Setup.msi
artifacts\release\releases\*.AppImage
artifacts\release\releases\*.pkg
```

Для macOS/Windows production-релиза обязательно настроить подпись кода и
нотаризацию; текущие CI-сборки не подписаны.

## Ручные шаги, которые нельзя безопасно автоматизировать

- **Settings → Collaborators and teams**: разработчикам выдавать `Write`, не `Admin`.
- **Settings → Environments → release**: проверить required reviewers и добавить
  production-секреты для подписи Windows и macOS.
- **Windows**: сертификат Authenticode и пароль (`signtool`), иначе SmartScreen
  будет предупреждать пользователей.
- **macOS**: Apple Developer ID Application, Developer ID Installer, notarization
  credentials; без подписи Gatekeeper заблокирует `.pkg`/обновление.
- **Settings → Code security**: проверить, что secret scanning/push protection и
  Dependabot включены.
- При смене владельца/мейнтейнера обновить `.github/CODEOWNERS` и reviewer в
  окружении `release`.
