# Релизы, теги и безопасность

Документ описывает release-процесс лаунчера: теги, GitHub Actions, окружения,
защиту тегов и базовые проверки безопасности.

## Схема тегов

| Тег | Конфигурация | API | GitHub Release |
|---|---|---|---|
| `v1.2.0` | Release | `https://api.undermine.click/` | обычный релиз |
| `v1.2.0-debug.1` | Debug | `https://staging.undermine.click/` | Pre-release |
| `v1.2.0-beta.1` | Debug | `https://staging.undermine.click/` | Pre-release |
| `v1.2.0-dev.1` | Debug | `https://staging.undermine.click/` | Pre-release |

Workflow `.github/workflows/release.yml`:

- определяет конфигурацию по суффиксу `-debug` / `-dev` / `-beta`;
- берёт содержимое `.env` из GitHub Secret `ENV_FILE` окружения `debug` или
  `release`;
- собирает self-contained `win-x64`;
- собирает Velopack-установщик (`UnderMineDebug` или `UnderMine`);
- публикует в релиз файлы с понятными именами:
  `undermine-launcher-<tag>-setup.exe` и
  `undermine-launcher-<tag>-portable.zip`;
- сохраняет служебные файлы Velopack (`RELEASES`, `*.nupkg`, `*.json`) для
  автообновлений;
- публикует GitHub Release, для Debug с флагом **Pre-release**.

## Защита тегов

В GitHub: **Settings → Rules → Rulesets → New ruleset → New tag ruleset**.

- Target tags: **Include by pattern** → `v*`.
- Включить **Restrict deletions**.
- Включить **Restrict updates**.
- При необходимости включить **Restrict creations** и добавить в **Bypass list**
  только администраторов/мейнтейнеров.

Автоматически то же самое создаёт:

```powershell
.\scripts\setup-github.ps1
```

Скрипт создаёт ruleset `release-tags` с запретом удаления и изменения тегов `v*`.
Он не ограничивает создание тегов, чтобы разработчики могли выпускать debug-теги.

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

`release.yml` записывает секрет в `publish\.env` перед упаковкой. Секрет должен
содержать только конфигурацию, которая допустима в установщике: он попадает в
portable zip и Velopack-пакет. Пароли, токены и приватные ключи в `ENV_FILE`
хранить нельзя.

> GitHub environment policies используют glob-паттерны (`*`, `?`), а не regex.
> Поэтому `v*` для release — широкая маска; реальное разделение обеспечивает
> выражение `environment:` в `release.yml`, которое отправляет `-debug`/`-dev`/
> `-beta` теги в окружение `debug`.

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

## Локальные установщики

```powershell
.\build-installers.ps1            # Debug + Release
.\build-installers.ps1 -Target Debug
.\build-installers.ps1 -Target Release -ReleaseVersion 1.2.0
```

Результаты:

```text
artifacts\debug\releases\UnderMineDebug-win-Setup.exe
artifacts\release\releases\UnderMine-win-Setup.exe
```

## Ручные шаги, которые нельзя безопасно автоматизировать

- **Settings → Collaborators and teams**: разработчикам выдавать `Write`, не `Admin`.
- **Settings → Environments → release**: проверить required reviewers и добавить
  production-секреты (сертификат подписи, пароль).
- **Settings → Code security**: проверить, что secret scanning/push protection и
  Dependabot включены.
- При смене владельца/мейнтейнера обновить `.github/CODEOWNERS` и reviewer в
  окружении `release`.
