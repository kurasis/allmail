# Приёмка SecureBrowser 0.1.71

Поводом стали четыре пользовательских отчёта `0.1.68` от 2026-12-21 — 2026-12-28
на WebView2 `159.0.4402.72` / `159.0.4402.78` (Windows build 26300):

- `2026-12-21`: `StartupFailed / AutoTimeZoneBootstrap.DiscoverAsync` (`0x80131620`,
  сетевой отказ прокси при автоопределении IP; исправление корреляции URL и
  классификации `ConnectionFailed` уже вошло в `0.1.69`/`0.1.70`);
- `2026-12-23`: `StartupFailed / 0x80131501` (`InvalidDataException` из
  `GeoIpTimeZoneDatabase.Resolve` без типизированной причины и с нерелевантным
  советом проверять WebView2 Runtime);
- `2026-12-26` (`OpenTabs: 74`, `46.8s`, `StartupCompleted: true`) и `2026-12-28`
  (`OpenTabs: 55`, `15.95s`, `StartupCompleted: false`): `ProtectionFailed /
  PrivacyProtection` без `HResult` и `ManagedFrames` (потеря исключений в
  `UserAgentHintsProtocol` / `NewWindowRequested`, одновременное восстановление и
  загрузка 55–74 вкладок, жёсткий таймаут 10 с для `service_worker`, отправка
  `Target.setAutoAttach` неподдерживаемым типам target'ов).

## Изменения

- **Ленивое восстановление вкладок и единая модель `TabSlot` (`Guid`):** при
  открытии профиля создаётся и загружается только активная вкладка (на ней же
  проходит стартовая проверка прокси). Остальные сохранённые вкладки добавляются
  за один UI-проход (`AttachDeferred` / `AddDeferred`) как отложенные без
  контроллеров `WebView2` и сетевых запросов и инициализируются с полным набором
  защит и SmartScreen при выборе. Перестановка, закрытие и сохранение списка
  работают без пробуждения отложенных вкладок; формат `tabs.json` v1 сохранён.
- **Усиление `UserAgentHintsProtocol` и `ResidualWorkerProtocol`:**
  `Target.setAutoAttach` отправляется только контейнерным типам (`page`, `iframe`,
  `worker`, `shared_worker`, `service_worker`); для остальных типов (`worklet`,
  `other`) снимается только `Runtime.runIfWaitingForDebugger`. Для
  `service_worker` бюджет ожидания увеличен до 30 с, а при таймауте fail-closed
  останавливается только этот воркер через `Target.closeTarget`, не закрывая весь
  профиль. Добавлена защита от гонки доставки `Target.detachedFromTarget`.
- **Нативные страницы ошибок браузера:** `PageDocumentTracker` отслеживает
  доверенный флаг `ContentLoading.IsErrorPage` на основном документе и фреймах,
  чтобы `chrome-error://` не вызывал ложный `Violation` для WebRTC/Web Audio;
  пустой дубль `WebRtcDocumentTracker` удалён.
- **Закрытие гонки старта и остановки:** `IBrowserSession` экспонирует `IsClosing`
  и `FailureReason`; `ProfileLifecycleService.StartGenerationAsync` больше не
  переводит уже закрывающуюся сессию в `Open` и не записывает `LastAppliedRevision`
  в SQLite.
- **Типизированная диагностика (allowlist, `SchemaVersion: 1`):**
  - во все вызовы `StopAfterPrivacyFailureAsync` передаются исходное `Exception`
    (`HResult` + `ManagedFrames`) и закрытая структура `PrivacyProtectionFailure`
    (`Trigger`, `Scope`, `Step`, `TimedOut`) без URL, IP и текстов исключений;
  - локальные отказы `GeoIpTimeZoneDatabase.Resolve` и `LegacyGeoIpCityReader`
    выделены в `GeoIpResolutionException` (`GeoIpResolutionFailure`); окно ошибки
    показывает заголовок «Ошибка определения часового пояса» и конкретную причину
    без ложного совета проверять WebView2 Runtime.

## Проверки

- Локально: сборки `Core`, `ExperimentalProxy` и `ProtonProfiles.WebView2.Smoke`
  в `Release` — **0 ошибок, 0 предупреждений**; **726 / 726** unit-тестов ядра
  (+8 новых тестов: `PrivacyProtectionFailure`, 5 категорий `GeoIpResolutionReason`,
  `PageDocumentTracker.ContentLoading(isErrorPage)`, гонка `IsClosing` при старте).
- [Push CI 52315525136](https://github.com/kurasis/allmail/actions/runs/52315525136),
  [PR #20 CI 52315536558](https://github.com/kurasis/allmail/actions/runs/52315536558) и
  [Main CI 52318145616](https://github.com/kurasis/allmail/actions/runs/52318145616)
  (Windows 11 ARM64 Workstation, win-x64 через эмуляцию, WebView2 Runtime
  **`159.0.4402.78`**, Node 24) полностью прошли:
  - **726** core-тестов и **117** JS-тестов;
  - полный нативный набор WebView2, включая проверку ленивого восстановления 3
    вкладок и пробуждения по выбору в `ProfileTabsSmoke`, `ProfileCrashSmoke`,
    `TimeZoneSmoke`, `GeoIpTimeZoneSmoke`, `DownloadsSmoke`, DPI 100/125/150/200%;
  - p95 каталога в `main` CI `52318145616`: **120.03 ms** при пороге 200 ms;
  - сборка и проверка установщика (`Test-Installer.ps1`).

## Ограничения

- Windows-проверки выполняются на Windows 11 ARM64 с эмуляцией `win-x64`;
  реальное оборудование Windows 11 x64 и полная ручная приёмка интерфейса не
  завершены.
- DPI 100/125% проверяются через `DesktopScale`, 150/200% — через синтетический
  `WM_DPICHANGED`.
- Цифровая подпись релиза не применяется без сертификата (`NotSigned`).
- Режим прокси по-прежнему использует экспериментальный флаг WebView2 и не
  гарантирует изоляцию всех протоколов.
