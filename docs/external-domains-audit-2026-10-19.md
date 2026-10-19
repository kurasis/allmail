# Внешние домены SecureBrowser 0.1.67

Статический аудит от 2026-10-19. Исходный commit и машинные доказательства —
[external-domains-2026-10-19.json](security-evidence/external-domains-2026-10-19.json).
Проверены `src/`, встроенные HTML/JS, параметры браузера, установщик, скрипты,
workflows, графы NuGet приложения/тестов и выбранные DLL.

**Это полный перечень обнаруженных фиксированных адресов в проверенной части,
а не полный список возможного трафика браузера.** Произвольные сайты, их
подресурсы, адреса прокси и системных служб не имеют конечного списка в коде.
Закрытый WebView2 Runtime и Windows не прошли полный аудит исходников или
сетевую трассировку в этой задаче. Отсутствие домена в C# не доказывает
отсутствие подключения из Runtime.

## Адреса прикладного кода

| Домен | Назначение и условие | Сеть и источник |
|---|---|---|
| `mail.proton.me` | Стандартный URL профиля, при его открытии | Сеть профиля; [NavigationPolicy.cs](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.Core/Navigation/NavigationPolicy.cs#L19) |
| `account.proton.me` | Известный домен авторизации Proton, переход определяется сайтом | Сеть профиля; [NavigationPolicy.cs](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.Core/Navigation/NavigationPolicy.cs#L24); отдельного фонового HTTP-запроса к нему нет |
| `proton.me` | Справка `https://proton.me/support/inactive-accounts`, по действию пользователя | Внешний браузер Windows; [ReminderCalculator.cs](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.Core/Reminders/ReminderCalculator.cs#L23), [MainWindow.xaml.cs](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/MainWindow.xaml.cs#L537) |
| `api.ipify.org` | Публичный IPv4: при старте профиля с «Авто по IP» и при сборе диагностики | Сеть профиля; [AutoTimeZoneBootstrap.cs](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/Browser/AutoTimeZoneBootstrap.cs#L13), [fingerprint.html](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/Diagnostics/fingerprint.html#L79) |
| `api6.ipify.org` | Публичный IPv6, те же условия | Сеть профиля; те же файлы |
| `ipinfo.io` | `GET /json`: IP, ASN, город, координаты, часовой пояс — при сборе диагностики | Сеть профиля; [fingerprint.html](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/Diagnostics/fingerprint.html#L78) |
| `httpbin.org` | `GET /headers`: проверка заголовков — при сборе диагностики | Сеть профиля; [fingerprint.html](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/Diagnostics/fingerprint.html#L81) |
| `mailfud.org` | `GET /geoip-legacy/GeoIPCity.dat.gz` и `GeoIPCityv6.dat.gz`: ручная загрузка или включённое автообновление | Системная сеть Windows с её прокси, независимо от прокси профиля; [MailfudGeoIpUpdater.cs](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.Core/Privacy/MailfudGeoIpUpdater.cs#L25) |
| `go.microsoft.com` | Ссылка установки WebView2 при отсутствии Runtime, после согласия пользователя | Внешний браузер Windows; [App.xaml.cs](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/App.xaml.cs#L18) |

Под «сетью профиля» понимается WebView2 environment с настройками данного
профиля. Это не подтверждение маршрута всего системного трафика.

У Mailfud автообновление по умолчанию выключено. После включения успешное
обновление повторяется раз в 7 дней; после ошибки — не раньше чем через день.
Цикл проверяет расписание каждые 15 минут, но не скачивает базы каждые 15 минут.
Ручная загрузка возможна и при выключенном расписании. Redirect запрещён,
cookie и default credentials не используются. IP системного соединения виден
серверу Mailfud/его сетевой инфраструктуре.

«Локальная GeoIP» относится к поиску часового пояса в базе: для определения
публичного IP браузер всё равно делает запросы к ipify. При открытии диагностики
`collectNetwork()` обращается к четырём сервисам выше. Это GET без cookie
(`credentials: omit`) и Referer (`referrerPolicy: no-referrer`); получатель
видит IP выхода и отправленные HTTP-заголовки. Собранный JSON-отчёт этим
сервисам кодом приложения не загружается.

## Библиотеки и WebView2

В релизном графе 13 NuGet-пакетов, включая транзитивные. Ещё 18 уникальных
пакетов относятся только к тестам/сборке тестов. Проверка не ограничена
`PackageReference`: учтены пакеты из `project.assets.json`, build targets и
добавляемые ими managed DLL WebView2 из `lib_manual/`.

Для всех 31 пакета скачаны архивы по HTTPS из `api.nuget.org/v3-flatcontainer`;
их SHA-512 совпали с архивами кэша. Проверенные DLL совпали с содержимым этих
архивов. 15 релизных файлов сторонних компонентов также совпали по SHA-256
с опубликованным ZIP 0.1.67, ранее проверенным по release asset digest.
Это проверка совпадения файлов, не проверка всех исходников Windows или
свидетельство отсутствия уязвимостей.

Декомпилированы 135 managed DLL: выбранные assets, build-пayload, анализаторы,
адаптеры, коллекторы и вложенные зависимости. У 14 native DLL прочитаны PE
import tables, включая ARM64. Список SHA-256 и имён assets приложен в JSON.
Для native-файлов это ограниченная проверка импортов/строк, не полный аудит
машинного кода. WinForms DLL поставляется WebView2 SDK, хотя интерфейс
приложения использует WPF.

### Фиксированные имена в неиспользуемом HTTP-клиенте MaxMind

| Домен | Где найден | Использование SecureBrowser |
|---|---|---|
| `geoip.maxmind.com` | Default Host у `WebServiceClientOptions` / `WebServiceClient` в MaxMind.GeoIP2 6.1.0 | Не вызывается: используется `DatabaseReader` локального файла |
| `geolite.info` | Документированный вариант параметра host того же клиента | Не настроен и не вызывается |
| `sandbox.maxmind.com` | Документированный sandbox host того же клиента | Не настроен и не вызывается |

Проверены вызовы, модульные/статические инициализаторы и наличие динамического
подключения этого клиента в проекте. Сам факт поставки `WebServiceClient` в DLL
не означает обращения к MaxMind. `GeoTimeZone` загружает встроенные
`TZL.dat.gz`/данные карты. `MaxMind.Db` читает MMDB локально. SQLite и
Microsoft.Extensions в используемых путях не добавляют фиксированных
внешних сервисов. В импортах x64 `e_sqlite3.dll` и `WebView2Loader.dll` только
KERNEL32; возможная динамическая загрузка библиотек этим фактом не исключается.

### Собственный сетевой трафик WebView2 Runtime

Версия SDK — `1.0.4258.31`; Runtime устанавливается/обновляется отдельно.
В последнем проверенном выпуске и пользовательском отчёте Runtime
`155.0.4283.62`. Его реализация не содержится в NuGet SDK и не декомпилирована
как открытая C#-библиотека.

По [официальной документации Microsoft](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/data-privacy):

- WebView2 собирает обязательные диагностические данные; optional diagnostics
  зависят от настроек Windows.
- SmartScreen может отправлять данные Microsoft и включён по умолчанию;
  приложение задаёт `IsReputationCheckingRequired` по настройке профиля.
- Runtime может отправлять собственные minidump при сбоях. Чтобы отключить
  эту отправку через API, требуется `IsCustomCrashReportingEnabled = true`.

В [создании environment](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/Browser/WebView2Engine.cs#L122)
`IsCustomCrashReportingEnabled` не установлен. Поэтому локальность наших
JSON-краш-отчётов не является обещанием локальности нативных дампов Runtime.
Это подтверждённая настройка кода и документированное поведение; фактическая
отправка с ПК пользователя в этой задаче не наблюдалась. Изменений настройки
в рамках составления списка не сделано.

Следующие адреса относятся к службам Microsoft, а не к нашему `HttpClient`:

| Домен/шаблон | Статус доказательства |
|---|---|
| `msedge.sf.dl.delivery.mp.microsoft.com` | HEAD-проверка ссылки `go.microsoft.com/fwlink/?LinkId=2124703` во время аудита вернула redirect на этот host; EXE не запускался |
| `*.dl.delivery.mp.microsoft.com` | Официальное семейство CDN загрузки Edge; конкретный redirect может меняться |
| `*.smartscreen.microsoft.com`, `*.smartscreen-prod.microsoft.com`, `*.urs.microsoft.com` | Официальные endpoint families SmartScreen; точный host текущего WebView2 не подтверждён трассировкой |
| `msedge.api.cdp.microsoft.com` | Update Service в официальном списке Edge; справочный адрес для проверки updater, не доказанное обращение именно этой сборки |
| `config.edge.skype.com` | Experimentation/Configuration Service в списке Edge; тот же предел применимости |
| Домены diagnostics / Watson / Windows reporting | Точные получатели текущего Runtime по C#-коду не установлены; документация WebView2 подтверждает эти механизмы, но не даёт здесь конечного списка hosts |

Источник семейств: [Microsoft Edge endpoints](https://learn.microsoft.com/en-us/deployedge/microsoft-edge-security-endpoints).
Этот список Edge нельзя целиком объявлять списком WebView2: функции Edge и
WebView2 отличаются. В частности, не приписываются приложению домены Copilot,
Rewards, Sync и других возможностей только потому, что они есть в списке Edge.
Документация Microsoft также предупреждает, что endpoint list не исчерпывающий.

## Сборка, установка, публикация и инструменты разработки

Эти адреса не являются автоматическими запросами установленного SecureBrowser.

| Домен/шаблон | Когда используется / основание |
|---|---|
| `api.nuget.org` | Restore, загрузка пакетов и NuGet audit; фактический source из restore graph |
| `github.com` | Загрузка Inno Setup 7.1.0 в `scripts/Build-Installer.ps1`; Actions/репозиторий; ссылка издателя в установщике только по действию пользователя |
| `api.github.com`, `uploads.github.com` | GitHub CLI / REST при публикации release и assets в `.github/workflows/release.yml` |
| `release-assets.githubusercontent.com` | Выдача GitHub release assets, host для загрузок определяется GitHub |
| `codeload.github.com`, `*.actions.githubusercontent.com`, `results-receiver.actions.githubusercontent.com`, `*.blob.core.windows.net` | Инфраструктура Actions/артефактов; адреса выдаёт GitHub, список зависит от runner и сервиса |
| `nodejs.org` | Возможная загрузка Node 24 действием setup-node, если нет подходящего cached/GitHub artifact |
| `builds.dotnet.microsoft.com` | Основной feed install-dotnet.ps1 для SDK 10.0.112 |
| `ci.dot.net` | Fallback feed того же install script |
| `aka.ms` | Channel-resolution ветка install-dotnet; с указанным точным Version может не использоваться |
| `go.microsoft.com` и Microsoft CDN выше | Обновление Runtime скриптом `Update-WebView2Runtime.ps1` в CI |
| `timestamp.digicert.com` | Timestamp Authenticode при настроенном подписывании; текущий unsigned release этот путь не использовал |
| `raw.githubusercontent.com` | Загрузка правил Vercel UI skill агентом; не код приложения |

Install script проверен по commit setup-dotnet
`67a3573c9a986a3f9c594539f4ab511d57bb3ce9`, а не только по подвижному имени `v4`.
Остальные SHA Actions из последнего CI сохранены в машинной записи.
[Справка GitHub о сети runner](https://docs.github.com/en/actions/reference/runners/self-hosted-runners)
содержит дополнительные/меняющиеся адреса инфраструктуры; таблица не заменяет
полную allowlist Actions. Собственного npm/package.json и npm-зависимостей
в проекте не обнаружено; Node используется для встроенных JS-тестов.

У .NET SDK также есть [отдельная CLI-телеметрия](https://learn.microsoft.com/en-us/dotnet/core/tools/telemetry).
В workflows не задан глобальный opt-out; возможная настройка runner извне
этим не исключается. Это поведение инструментов сборки, не доказательство
телеметрии из self-contained приложения. Конкретный collector host SDK в этом
аудите не определялся. Полного аудита SDK и vendored JS всех GitHub Actions нет.

Автоматического обновления EXE приложения из собственного сервиса в `src/`
не найдено. Обновляющийся сетевой компонент нашего кода — база Mailfud;
WebView2 Evergreen имеет отдельный механизм обновления Microsoft.

## Адреса сертификатов и проверок доверия

В native-файлах и `.signature.p7s` NuGet-пакетов дополнительно найдены URI
сертификатов. Они извлечены из CMS/Authenticode и X.509 extensions, а не
объявлены сетевыми вызовами по одному совпадению `strings`.

| Домен | Роль в метаданных | Когда может быть сеть |
|---|---|---|
| `cacerts.digicert.com` | AIA: сертификат издателя/цепочки | При загрузке недостающей цепочки доверия |
| `ocsp.digicert.com` | AIA/OCSP | При проверке статуса сертификата |
| `crl3.digicert.com`, `crl4.digicert.com` | CRL | При проверке отзыва сертификата |
| `crl.microsoft.com` | CRL сертификатов Microsoft | При проверке отзыва сертификата |
| `www.microsoft.com` | AIA/CRL и policy URI | При проверке цепочки/отзыва; policy-ссылка сама по себе не HTTP-запрос |
| `www.digicert.com` | CPS/policy URI | Не означает автоматическую загрузку политики |

Это условный системный/инструментальный трафик проверки подписей, в том числе
при restore и работе с подписанными файлами. Фактические запросы зависят от
кэша сертификатов и политик ОС; в этой задаче не трассировались. Все 31 CMS
пакетов и сертификатные таблицы выбранных native DLL удалось разобрать.
Криптографическая валидность подписей этим разбором не устанавливалась.
Вне сертификатных таблиц дополнительных URL в строках 14 native-файлов
не обнаружено; динамический сетевой код это не исключает.

## Тесты и условные сетевые клиенты

Настоящие внешние URL в smoke/diagnostics-коде включают `mail.proton.me`,
`account.proton.me`, `proton.me`, `dash.cloudflare.com`, `github.com` и адреса
сетевой диагностики из первой таблицы. Например, DownloadDiagnosticsSmoke
скачивает `github.com/kurasis/FindCopy/releases/download/v1.0.1/FindCopy-win-x64.exe`;
код теста не запускает этот файл. Дальнейшие redirects определяются GitHub.
Наличие URL в unit-тесте само по себе не означает реальный запрос: многие
тесты только парсят URI или подменяют ответы.

`xunit.runner.visualstudio 3.1.4` поставляет AppVeyor/VSTS HTTP reporters.
AppVeyor берёт base URL из `APPVEYOR_API_URL`. VSTS/Azure DevOps использует
`SYSTEM_TEAMFOUNDATIONCOLLECTIONURI`, проект и `VSTS_ACCESS_TOKEN`.
Их включение зависит от окружения/reporter settings; в workflows репозитория
эти интеграции не настроены. Фиксированного дополнительного host в клиентах
нет, адрес задаёт CI. Значения секретов для проверки не считывались.
VSTest также содержит socket IPC с настраиваемым endpoint; это не фиксированный
внешний домен. Тестовые пакеты не входят в публикацию приложения.

`JsonSchema.Net` содержит `json-schema.org`, `json-everything.lib`,
`json-everything.net`, `json-everything.test` как идентификаторы/примеры схем.
Default Fetch не скачивает внешние схемы; наш тест читает схему с диска и
не задаёт сетевой загрузчик. Аналогично ссылки xUnit/Humanizer/Newtonsoft на
документацию или справку не являются фоновыми HTTP-запросами.

## Служебные адреса, которые не надо считать внешними серверами

- `diagnostics.invalid`, `contexts.invalid` — встроенные страницы диагностики,
  ответ формируется из ресурсов приложения в WebResourceRequested.
- `ua-hints-bootstrap.protonprofiles.invalid` — встроенный bootstrap.
- `protonprofiles.invalid` / его поддомены распознаются очисткой служебных
  заголовков; старое `probe.protonprofiles.invalid` встречается в тестах,
  не используется как нынешний сервер диагностики.
- `schemas.microsoft.com` — XML namespaces XAML/manifest, не команда скачать URL.
- `localhost`, `127.0.0.1`, `::1` — loopback/локальные fixtures и proxy relay.
- `*.test`, `*.invalid`, `*.example`, `example.com`, `example.org` и их поддомены
  в тестах — fixtures/примеры/проверки отклонения URL, не продакшн-сервисы.

## Что остаётся неопределённым

Прикладной код разрешает любые HTTP/HTTPS-вкладки и не содержит общей allowlist
подресурсов сайтов. Пользовательский URL/восстановленные вкладки, redirects,
CDN, iframe, WebSocket, service workers и заданные сайтом STUN/TURN могут
добавлять произвольные адреса в зависимости от защиты и разрешений.
Имя/IP upstream proxy задаётся профилем. ProxyStartupCheck проверяет адрес
страницы профиля, а не отдельный скрытый «проверочный сервер».

Также зависят от ПК и политик системные DNS, proxy/PAC, проверка сертификатов,
Runtime updater, обязательная диагностика и crash reporting Windows/WebView2.
Полного исходного/машинного анализа .NET 10.0.12 / WPF / Windows и закрытого
WebView2 155 в этом отчёте нет. Runtime packs self-contained приложения —
Microsoft.NETCore.App.Runtime.win-x64 и Microsoft.WindowsDesktop.App.Runtime.win-x64
10.0.12; SDK сборки — 10.0.112. Их нельзя считать ещё несколькими полностью
проверенными NuGet-библиотеками из таблицы ниже.

Для списка фактически посещённых hosts конкретной конфигурации нужна отдельная
трассировка Windows 11 с тестовыми профилями: DNS + соединения/SNI + proxy logs
с привязкой к процессам, включая updater/SmartScreen/crash reporting. Один CDP
журнал вкладки не покрывает весь трафик Runtime/Windows. Такая трассировка
в этой задаче не выполнялась; новая Windows-сборка приложения не запускалась.

Код приложения и настройки сети в рамках этого аудита не менялись. Для
документальных изменений проверяются JSON, ссылки/источники и diff; повторная
сборка программы не требуется. Классификации/неоднозначности см. ниже.

## Все NuGet-пакеты проверенных графов

| Пакет | Версия | Область | Сетевой результат |
|---|---|---|---|
| `GeoTimeZone` | 6.1.0 | Релиз | Встроенная карта координаты → timezone; сетевых endpoint нет |
| `MaxMind.Db` | 5.1.0 | Релиз | Локальное чтение MMDB; фиксированных сетевых endpoint нет |
| `MaxMind.GeoIP2` | 6.1.0 | Релиз | DatabaseReader используется локально; HTTP WebServiceClient не вызывается |
| `Microsoft.Data.Sqlite` | 10.0.12 | Релиз | Метапакет SQLite, собственного исполняемого клиента нет |
| `Microsoft.Data.Sqlite.Core` | 10.0.12 | Релиз | Локальные подключения SQLite, внешних серверов нет |
| `Microsoft.Extensions.DependencyInjection.Abstractions` | 10.0.9 | Релиз | DI API, фиксированных сетевых endpoint нет |
| `Microsoft.Extensions.Options` | 10.0.9 | Релиз | Options/validation API и generator, фиксированных сетевых endpoint нет |
| `Microsoft.Extensions.Primitives` | 10.0.9 | Релиз | Базовые вспомогательные типы, фиксированных сетевых endpoint нет |
| `Microsoft.Web.WebView2` | 1.0.4258.31 | Релиз | COM/WPF/WinForms wrappers + native loader; сеть реализует отдельный Runtime |
| `SQLitePCLRaw.bundle_e_sqlite3` | 2.1.12 | Релиз | Инициализирует локальный SQLite provider |
| `SQLitePCLRaw.core` | 2.1.12 | Релиз | Локальный native interop SQLite |
| `SQLitePCLRaw.lib.e_sqlite3` | 2.1.12 | Релиз | Native SQLite; проверены строки/imports, не весь машинный код |
| `SQLitePCLRaw.provider.e_sqlite3` | 2.1.12 | Релиз | P/Invoke SQLite, фиксированных внешних endpoint нет |
| `coverlet.collector` | 6.0.4 | Только тесты | Тестовое покрытие; просмотрены вложенные DLL, внешних фиксированных endpoint не обнаружено |
| `Humanizer.Core` | 3.0.10 | Только тесты | Форматирование + анализаторы; ссылки справки не означают запросы |
| `Json.More.Net` | 3.0.1 | Только тесты | JSON utilities, фиксированных сетевых endpoint нет |
| `JsonPointer.Net` | 7.0.2 | Только тесты | JSON Pointer, фиксированных сетевых endpoint нет |
| `JsonSchema.Net` | 9.4.0 | Только тесты | Локальная schema validation; схемы/URI не скачиваются default Fetch |
| `Microsoft.CodeCoverage` | 17.14.1 | Только тесты | Тестовое покрытие/IPC; native DLL проверены ограниченно |
| `Microsoft.NET.Test.Sdk` | 17.14.1 | Только тесты | Build targets тестового SDK; отдельного HTTP endpoint нет |
| `Microsoft.TestPlatform.ObjectModel` | 17.14.1 | Только тесты | Тестовая модель/вспомогательные типы; фиксированных внешних endpoint нет |
| `Microsoft.TestPlatform.TestHost` | 17.14.1 | Только тесты | Тестовый host/socket IPC; endpoint задаётся runner |
| `Newtonsoft.Json` | 13.0.3 | Только тесты | JSON; ссылки справки/namespace, встроенного HTTP-загрузчика в используемом пути нет |
| `xunit` | 2.9.3 | Только тесты | Тестовая инфраструктура/анализаторы/метапакет; фиксированных внешних сетевых endpoint не обнаружено |
| `xunit.abstractions` | 2.0.3 | Только тесты | Тестовая инфраструктура/анализаторы/метапакет; фиксированных внешних сетевых endpoint не обнаружено |
| `xunit.analyzers` | 1.18.0 | Только тесты | Тестовая инфраструктура/анализаторы/метапакет; фиксированных внешних сетевых endpoint не обнаружено |
| `xunit.assert` | 2.9.3 | Только тесты | Тестовая инфраструктура/анализаторы/метапакет; фиксированных внешних сетевых endpoint не обнаружено |
| `xunit.core` | 2.9.3 | Только тесты | Тестовая инфраструктура/анализаторы/метапакет; фиксированных внешних сетевых endpoint не обнаружено |
| `xunit.extensibility.core` | 2.9.3 | Только тесты | Тестовая инфраструктура/анализаторы/метапакет; фиксированных внешних сетевых endpoint не обнаружено |
| `xunit.extensibility.execution` | 2.9.3 | Только тесты | Тестовая инфраструктура/анализаторы/метапакет; фиксированных внешних сетевых endpoint не обнаружено |
| `xunit.runner.visualstudio` | 3.1.4 | Только тесты | Адаптер + reporters; AppVeyor/VSTS HTTP по настройкам CI, динамический base URL |

## Полный индекс доменных литералов репозитория

Индекс включает ссылки, namespaces и отрицательные тесты. Это не список
фактически сделанных запросов. Дубликаты сведены по host, все места лежат в JSON.
Ложные совпадения отмечены явно. Файлы этого аудита в исходный скан не входили.

| Host/строка | Классификация | Пример места |
|---|---|---|
| `*.allmail-auth.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/GeoIpTimeZoneSmoke.cs:115](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/GeoIpTimeZoneSmoke.cs#L115) |
| `127.0.0.1` | Loopback/fixture | [tests/ProtonProfiles.Core.Tests/PolicyTests.cs:17](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/PolicyTests.cs#L17) |
| `a.example` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/ConnectionLogTests.cs:213](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/ConnectionLogTests.cs#L213) |
| `account.proton.me` | Прикладной код; условия в основной таблице | [src/ProtonProfiles.Core/Navigation/NavigationPolicy.cs:25](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.Core/Navigation/NavigationPolicy.cs#L25) |
| `accounts.proton.me` | Литерал теста; факт обращения не установлен наличием строки | [tests/ProtonProfiles.Core.Tests/InternalPageHeadersTests.cs:18](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/InternalPageHeadersTests.cs#L18) |
| `after-close.example` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/ConnectionLogTests.cs:26](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/ConnectionLogTests.cs#L26) |
| `after-dispose.example` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/ConnectionLogTests.cs:238](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/ConnectionLogTests.cs#L238) |
| `after-rejection.allmail-auth.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/ProfileTabsSmoke.cs:674](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/ProfileTabsSmoke.cs#L674) |
| `allmail-auth.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/ProfileTabsSmoke.cs:727](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/ProfileTabsSmoke.cs#L727) |
| `allmail-frame.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/GeoIpTimeZoneSmoke.cs:68](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/GeoIpTimeZoneSmoke.cs#L68) |
| `allmail-smoke.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/DisplayPostureSmoke.cs:12](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/DisplayPostureSmoke.cs#L12) |
| `allmail-tabs-home.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/ProfileTabsSmoke.cs:23](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/ProfileTabsSmoke.cs#L23) |
| `allmail-tabs-other.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/ProfileTabsSmoke.cs:24](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/ProfileTabsSmoke.cs#L24) |
| `another.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/ProfileStartPageTests.cs:32](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/ProfileStartPageTests.cs#L32) |
| `api` | Placeholder/одночастное имя в примере/тесте | [tests/ProtonProfiles.WebView2.Smoke/ProfileTabsSmoke.cs:661](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/ProfileTabsSmoke.cs#L661) |
| `api.github.com` | Сборка/разработка/публикация или ссылка; не автоматический запрос приложения | [docs/security-audit-2026-10-07.md:281](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/docs/security-audit-2026-10-07.md#L281) |
| `api.ipify.org` | Прикладной код; условия в основной таблице | [src/ProtonProfiles.App/Browser/AutoTimeZoneBootstrap.cs:13](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/Browser/AutoTimeZoneBootstrap.cs#L13) |
| `api.nuget.org` | Сборка/разработка/публикация или ссылка; не автоматический запрос приложения | [docs/security-audit-2026-10-07.md:262](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/docs/security-audit-2026-10-07.md#L262) |
| `api6.ipify.org` | Прикладной код; условия в основной таблице | [src/ProtonProfiles.App/Browser/AutoTimeZoneBootstrap.cs:13](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/Browser/AutoTimeZoneBootstrap.cs#L13) |
| `bootstrap-race.invalid` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/BootstrapNavigationSmoke.cs:28](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/BootstrapNavigationSmoke.cs#L28) |
| `builds.dotnet.microsoft.com` | Сборка/разработка/публикация или ссылка; не автоматический запрос приложения | [docs/security-audit-2026-10-07.md:79](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/docs/security-audit-2026-10-07.md#L79) |
| `chromedevtools.github.io` | Документация/метаданные/справочная ссылка; автоматического вызова не найдено | [FINGERPRINT_DEFAULTS_RESEARCH.md:125](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/FINGERPRINT_DEFAULTS_RESEARCH.md#L125) |
| `chromium.googlesource.com` | Документация/метаданные/справочная ссылка; автоматического вызова не найдено | [FINGERPRINT_DEFAULTS_RESEARCH.md:199](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/FINGERPRINT_DEFAULTS_RESEARCH.md#L199) |
| `contexts.invalid` | Встроенная страница/локальный перехват | [src/ProtonProfiles.App/Browser/FingerprintProbePage.cs:12](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/Browser/FingerprintProbePage.cs#L12) |
| `customer.example.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/FingerprintReportExportTests.cs:9](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/FingerprintReportExportTests.cs#L9) |
| `dash.cloudflare.com` | Документация/метаданные/справочная ссылка; автоматического вызова не найдено | [docs/cloudflare-compatibility.md:4](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/docs/cloudflare-compatibility.md#L4) |
| `dev.maxmind.com` | Документация/метаданные/справочная ссылка; автоматического вызова не найдено | [README.md:789](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/README.md#L789) |
| `developer.mozilla.org` | Документация/метаданные/справочная ссылка; автоматического вызова не найдено | [docs/proton_profiles_windows_spec_en.md:372](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/docs/proton_profiles_windows_spec_en.md#L372) |
| `developers.cloudflare.com` | Документация/метаданные/справочная ссылка; автоматического вызова не найдено | [docs/cloudflare-compatibility.md:57](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/docs/cloudflare-compatibility.md#L57) |
| `diagnostics.invalid` | Встроенная страница/локальный перехват | [src/ProtonProfiles.App/Browser/FingerprintProbePage.cs:11](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/Browser/FingerprintProbePage.cs#L11) |
| `diagnostics.invalid.example.com` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/InternalPageHeadersTests.cs:22](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/InternalPageHeadersTests.cs#L22) |
| `document.allmail-auth.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/GeoIpTimeZoneSmoke.cs:157](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/GeoIpTimeZoneSmoke.cs#L157) |
| `dotnet.microsoft.com` | Документация/метаданные/справочная ссылка; автоматического вызова не найдено | [docs/proton_profiles_windows_spec_en.md:382](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/docs/proton_profiles_windows_spec_en.md#L382) |
| `evilmail.proton.me.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/PolicyTests.cs:275](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/PolicyTests.cs#L275) |
| `example.com` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/InternalPageHeadersTests.cs:23](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/InternalPageHeadersTests.cs#L23) |
| `example.invalid` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/ImportSettingsSmoke.cs:36](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/ImportSettingsSmoke.cs#L36) |
| `example.org` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/MailfudGeoIpUpdaterTests.cs:89](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/MailfudGeoIpUpdaterTests.cs#L89) |
| `example.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/BrowserTabsPolicyTests.cs:9](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/BrowserTabsPolicyTests.cs#L9) |
| `exception-smoke.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/PrivacyExceptionsSmoke.cs:25](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/PrivacyExceptionsSmoke.cs#L25) |
| `first.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/TestProfileTests.cs:103](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/TestProfileTests.cs#L103) |
| `fixture.invalid` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/SecurityAuditTests.cs:50](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/SecurityAuditTests.cs#L50) |
| `geoip-egress.invalid` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/GeoIpTimeZoneSmoke.cs:46](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/GeoIpTimeZoneSmoke.cs#L46) |
| `github.com` | Сборка/разработка/публикация или ссылка; не автоматический запрос приложения | [.agents/skills/web-design-guidelines/README.md:7](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/.agents/skills/web-design-guidelines/README.md#L7) |
| `go.microsoft.com` | Прикладной код; условия в основной таблице | [src/ProtonProfiles.App/App.xaml.cs:18](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/App.xaml.cs#L18) |
| `h2.example` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/ConnectionLogTests.cs:183](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/ConnectionLogTests.cs#L183) |
| `h3.example` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/ConnectionLogTests.cs:183](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/ConnectionLogTests.cs#L183) |
| `h4.example` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/ConnectionLogTests.cs:183](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/ConnectionLogTests.cs#L183) |
| `host` | Placeholder/одночастное имя в примере/тесте | [src/ProtonProfiles.Core/Navigation/NavigationPolicy.cs:35](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.Core/Navigation/NavigationPolicy.cs#L35) |
| `httpbin.org` | Прикладной код; условия в основной таблице | [src/ProtonProfiles.App/Diagnostics/fingerprint.html:81](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/Diagnostics/fingerprint.html#L81) |
| `ipinfo.io` | Прикладной код; условия в основной таблице | [src/ProtonProfiles.App/Diagnostics/fingerprint.html:78](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/Diagnostics/fingerprint.html#L78) |
| `json-schema.org` | Документация/метаданные/справочная ссылка; автоматического вызова не найдено | [schema/profile-settings.schema.json:2](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/schema/profile-settings.schema.json#L2) |
| `jsonschema.net` | Литерал теста; факт обращения не установлен наличием строки | [tests/ProtonProfiles.Core.Tests/ProtonProfiles.Core.Tests.csproj:11](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/ProtonProfiles.Core.Tests.csproj#L11) |
| `learn.microsoft.com` | Документация/метаданные/справочная ссылка; автоматического вызова не найдено | [FINGERPRINT_DEFAULTS_RESEARCH.md:136](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/FINGERPRINT_DEFAULTS_RESEARCH.md#L136) |
| `localhost` | Loopback/fixture | [src/ProtonProfiles.App/App.xaml.cs:97](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/App.xaml.cs#L97) |
| `mail.proton.me` | Прикладной код; условия в основной таблице | [src/ProtonProfiles.Core/Navigation/NavigationPolicy.cs:19](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.Core/Navigation/NavigationPolicy.cs#L19) |
| `mail.proton.me.evil.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/PolicyTests.cs:274](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/PolicyTests.cs#L274) |
| `mailfud.org` | Прикладной код; условия в основной таблице | [src/ProtonProfiles.Core/Privacy/MailfudGeoIpUpdater.cs:25](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.Core/Privacy/MailfudGeoIpUpdater.cs#L25) |
| `microsoft.netcore.app` | Документация/метаданные/справочная ссылка; автоматического вызова не найдено | [docs/security-evidence/runtime-0.1.54.json:11](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/docs/security-evidence/runtime-0.1.54.json#L11) |
| `microsoft.windowsdesktop.app` | Документация/метаданные/справочная ссылка; автоматического вызова не найдено | [docs/security-evidence/runtime-0.1.54.json:15](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/docs/security-evidence/runtime-0.1.54.json#L15) |
| `native-permission*.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/PermissionRequestsSmoke.cs:32](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/PermissionRequestsSmoke.cs#L32) |
| `native-permission-frame.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/PermissionRequestsSmoke.cs:12](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/PermissionRequestsSmoke.cs#L12) |
| `native-permissions.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/PermissionRequestsSmoke.cs:11](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/PermissionRequestsSmoke.cs#L11) |
| `notprotonprofiles.invalid` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/InternalPageHeadersTests.cs:25](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/InternalPageHeadersTests.cs#L25) |
| `opendatacommons.org` | Документация/метаданные/справочная ссылка; автоматического вызова не найдено | [THIRD-PARTY-GEOIP.txt:219](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/THIRD-PARTY-GEOIP.txt#L219) |
| `other-mail.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/ProfileStartPageTests.cs:20](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/ProfileStartPageTests.cs#L20) |
| `other.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/BrowserTabsStoreTests.cs:18](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/BrowserTabsStoreTests.cs#L18) |
| `permission-fixture.invalid` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/ModernUiSmoke.cs:120](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/ModernUiSmoke.cs#L120) |
| `private.example.invalid` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/ProfileCrashReportTests.cs:20](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/ProfileCrashReportTests.cs#L20) |
| `private.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/ProfileStartPageTests.cs:37](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/ProfileStartPageTests.cs#L37) |
| `probe.protonprofiles.invalid` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/InternalPageHeadersTests.cs:8](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/InternalPageHeadersTests.cs#L8) |
| `probe.protonprofiles.invalid.example.com` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/InternalPageHeadersTests.cs:21](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/InternalPageHeadersTests.cs#L21) |
| `proton-profiles.invalid` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [schema/profile-settings.schema.json:3](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/schema/profile-settings.schema.json#L3) |
| `proton.me` | Прикладной код; условия в основной таблице | [src/ProtonProfiles.Core/Reminders/ReminderCalculator.cs:23](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.Core/Reminders/ReminderCalculator.cs#L23) |
| `protonprofiles.app.app` | Имя CLR-класса XAML, ложное совпадение DNS-сканера | [src/ProtonProfiles.App/App.xaml:1](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/App.xaml#L1) |
| `protonprofiles.invalid` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [src/ProtonProfiles.Core/Privacy/InternalPageHeaders.cs:11](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.Core/Privacy/InternalPageHeaders.cs#L11) |
| `proxy` | Placeholder/одночастное имя в примере/тесте | [tests/ProtonProfiles.Core.Tests/PolicyTests.cs:28](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/PolicyTests.cs#L28) |
| `proxy-target.invalid` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/ProxyRoutingSmoke.cs:38](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/ProxyRoutingSmoke.cs#L38) |
| `proxy.example` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [src/ProtonProfiles.Core/Model/ProxyEndpoint.cs:55](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.Core/Model/ProxyEndpoint.cs#L55) |
| `proxy.example.` | Литерал теста; факт обращения не установлен наличием строки | [tests/ProtonProfiles.Core.Tests/PolicyTests.cs:16](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/PolicyTests.cs#L16) |
| `proxy.example.evil.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/PolicyTests.cs:60](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/PolicyTests.cs#L60) |
| `proxy.internal.example` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/InterchangeTests.cs:85](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/InterchangeTests.cs#L85) |
| `proxy.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/ComputePressurePrivacyTests.cs:19](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/ComputePressurePrivacyTests.cs#L19) |
| `raw.githubusercontent.com` | Сборка/разработка/публикация или ссылка; не автоматический запрос приложения | [.agents/skills/web-design-guidelines/README.md:20](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/.agents/skills/web-design-guidelines/README.md#L20) |
| `reject.allmail-auth.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/ProfileTabsSmoke.cs:670](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/ProfileTabsSmoke.cs#L670) |
| `release-assets.githubusercontent.com` | Сборка/разработка/публикация или ссылка; не автоматический запрос приложения | [docs/security-evidence/download-public-exe-0.1.58-baseline.json:36](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/docs/security-evidence/download-public-exe-0.1.58-baseline.json#L36) |
| `residual-control.protonprofiles.invalid` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/Program.cs:200](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/Program.cs#L200) |
| `schemas.microsoft.com` | XML namespace; не HTTP-вызов | [src/ProtonProfiles.App/App.xaml:2](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/App.xaml#L2) |
| `second.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/TestProfileTests.cs:107](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/TestProfileTests.cs#L107) |
| `server401.allmail-auth.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/ProfileTabsSmoke.cs:667](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/ProfileTabsSmoke.cs#L667) |
| `target.invalid` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/AuthenticatedProxyRelayTests.cs:79](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/AuthenticatedProxyRelayTests.cs#L79) |
| `target.proxy-fixture.invalid` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.WebView2.Smoke/ProxyRoutingSmoke.cs:38](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.WebView2.Smoke/ProxyRoutingSmoke.cs#L38) |
| `timestamp.digicert.com` | Сборка/разработка/публикация или ссылка; не автоматический запрос приложения | [scripts/Sign-Release.ps1:18](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/scripts/Sign-Release.ps1#L18) |
| `ua-hints-bootstrap.protonprofiles.invalid` | Встроенная страница/локальный перехват | [src/ProtonProfiles.App/Browser/UserAgentHintsBootstrap.cs:43](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/src/ProtonProfiles.App/Browser/UserAgentHintsBootstrap.cs#L43) |
| `unrelated.test` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/PolicyTests.cs:61](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/PolicyTests.cs#L61) |
| `www.apache.org` | Документация/метаданные/справочная ссылка; автоматического вызова не найдено | [THIRD-PARTY-GEOIP.txt:12](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/THIRD-PARTY-GEOIP.txt#L12) |
| `www.electronjs.org` | Документация/метаданные/справочная ссылка; автоматического вызова не найдено | [docs/proton_profiles_windows_spec_en.md:373](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/docs/proton_profiles_windows_spec_en.md#L373) |
| `www.maxmind.com` | Документация/метаданные/справочная ссылка; автоматического вызова не найдено | [README.md:835](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/README.md#L835) |
| `www.rfc-editor.org` | Документация/метаданные/справочная ссылка; автоматического вызова не найдено | [WEBRTC_FIX_REPORT.md:187](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/WEBRTC_FIX_REPORT.md#L187) |
| `www.sqlite.org` | Документация/метаданные/справочная ссылка; автоматического вызова не найдено | [docs/security-audit-2026-10-07.md:280](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/docs/security-audit-2026-10-07.md#L280) |
| `x.example` | Fixture/пример/служебный идентификатор; не внешний сервис приложения | [tests/ProtonProfiles.Core.Tests/ConnectionLogTests.cs:94](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/ConnectionLogTests.cs#L94) |
| `xn--e1afmkfd.xn--p1ai` (`пример.рф`) | IDN-литерал тестов парсинга URL; не фиксированный сервис | [tests/ProtonProfiles.Core.Tests/BrowserTabsPolicyTests.cs:40](https://github.com/qenuternis2/allmail/blob/72264f267570b87caa8c876215008a740a2cefbc/tests/ProtonProfiles.Core.Tests/BrowserTabsPolicyTests.cs#L40) |

## URL-литералы декомпилированных зависимостей

Здесь также перечислены справка, XML-комментарии, repository metadata,
идентификаторы схем и тексты ошибок. Их наличие не означает HTTP-запрос.
Фиксированный default Host клиента MaxMind дан отдельно выше; CI-клиенты
xUnit получают URL из окружения. Сведения о каждом совпадении находятся в JSON.

| Host | Пакеты с литералом |
|---|---|
| `*.example.com` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `aka.ms` | `Microsoft.TestPlatform.TestHost/17.14.1`, `Microsoft.Web.WebView2/1.0.4258.31`, `coverlet.collector/6.0.4` |
| `appassets.example` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `chromedevtools.github.io` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `contoso.com` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `datatracker.ietf.org` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `dev.maxmind.com` | `MaxMind.GeoIP2/6.1.0` |
| `dev.w3.org` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `developer.microsoft.com` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `developer.mozilla.org` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `developers.google.com` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `docs.microsoft.com` | `Microsoft.Data.Sqlite.Core/10.0.12`, `Microsoft.Web.WebView2/1.0.4258.31` |
| `en.wikipedia.org` | `Humanizer.Core/3.0.10`, `MaxMind.GeoIP2/6.1.0`, `Microsoft.Web.WebView2/1.0.4258.31` |
| `example` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `example.com` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `example2.com` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `fs.spec.whatwg.org` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `github.com` | `GeoTimeZone/6.1.0`, `Humanizer.Core/3.0.10`, `Json.More.Net/3.0.1`, `JsonPointer.Net/7.0.2`, `JsonSchema.Net/9.4.0`, `MaxMind.Db/5.1.0`, `MaxMind.GeoIP2/6.1.0`, `Microsoft.CodeCoverage/17.14.1`, `Microsoft.Data.Sqlite.Core/10.0.12`, `Microsoft.Extensions.DependencyInjection.Abstractions/10.0.9`, `Microsoft.Extensions.Options/10.0.9`, `Microsoft.Extensions.Primitives/10.0.9`, `Newtonsoft.Json/13.0.3`, `SQLitePCLRaw.bundle_e_sqlite3/2.1.12`, `SQLitePCLRaw.core/2.1.12`, `SQLitePCLRaw.provider.e_sqlite3/2.1.12`, `coverlet.collector/6.0.4` |
| `go.microsoft.com` | `Microsoft.Data.Sqlite.Core/10.0.12` |
| `guid.invalid` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `html.spec.whatwg.org` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `james.newtonking.com` | `Newtonsoft.Json/13.0.3`, `coverlet.collector/6.0.4` |
| `json-everything.lib` | `JsonSchema.Net/9.4.0` |
| `json-everything.net` | `JsonSchema.Net/9.4.0` |
| `json-everything.test` | `JsonSchema.Net/9.4.0` |
| `json-schema.org` | `JsonSchema.Net/9.4.0` |
| `lb.wikipedia.org` | `Humanizer.Core/3.0.10` |
| `learn.microsoft.com` | `Humanizer.Core/3.0.10`, `Microsoft.Web.WebView2/1.0.4258.31` |
| `microsoft.com` | `xunit.runner.visualstudio/3.1.4` |
| `security.googleblog.com` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `stackoverflow.com` | `Humanizer.Core/3.0.10`, `Microsoft.Web.WebView2/1.0.4258.31` |
| `techcommunity.microsoft.com` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `tools.ietf.org` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `unicode-explorer.com` | `xunit.assert/2.9.3` |
| `w3c.github.io` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `wicg.github.io` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `wikipedia.org` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `www.beterspellen.nl` | `Humanizer.Core/3.0.10` |
| `www.dotnetjunkies.com` | `xunit.extensibility.core/2.9.3`, `xunit.extensibility.execution/2.9.3` |
| `www.example.com` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `www.example2.com` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `www.iana.org` | `MaxMind.GeoIP2/6.1.0` |
| `www.ietf.org` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `www.newtonsoft.com` | `Newtonsoft.Json/13.0.3`, `coverlet.collector/6.0.4` |
| `www.nuget.org` | `Newtonsoft.Json/13.0.3`, `coverlet.collector/6.0.4` |
| `www.rfc-editor.org` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `www.sqlite.org` | `Microsoft.Data.Sqlite.Core/10.0.12` |
| `www.w3.org` | `Microsoft.Web.WebView2/1.0.4258.31`, `Newtonsoft.Json/13.0.3`, `coverlet.collector/6.0.4` |
| `wwww.example.com` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `xn--bcher-kva.de` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `xn--qei.example` | `Microsoft.Web.WebView2/1.0.4258.31` |
| `xunit.net` | `xunit.analyzers/1.18.0`, `xunit.assert/2.9.3`, `xunit.extensibility.execution/2.9.3`, `xunit.runner.visualstudio/3.1.4` |

## Прочие ссылки в текстах пакетов

Полный индекс обнаруженных hosts в README, nuspec, targets/props, XML docs
и текстовых лицензиях пакетов. Это ссылки/метаданные, а не автоматические
запросы к их владельцам. Некоторые hosts уже присутствуют в таблицах выше.

| Host | Пример пакета/файла |
|---|---|
| `*.example.com` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `actions-badge.atrox.dev` | `xunit.analyzers/1.18.0` / `_content/README.md` |
| `aka.ms` | `Json.More.Net/3.0.1` / `json.more.net.nuspec` |
| `appassets.example` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `arxiv.org` | `Microsoft.Extensions.DependencyInjection.Abstractions/10.0.9` / `THIRD-PARTY-NOTICES.TXT` |
| `blog.notdot.net` | `GeoTimeZone/6.1.0` / `README.md` |
| `chromedevtools.github.io` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `cloud.githubusercontent.com` | `xunit.analyzers/1.18.0` / `_content/README.md` |
| `code.google.com` | `Newtonsoft.Json/13.0.3` / `lib/net20/Newtonsoft.Json.xml` |
| `code.visualstudio.com` | `xunit.runner.visualstudio/3.1.4` / `_content/README.md` |
| `contoso.com` | `Json.More.Net/3.0.1` / `lib/netstandard2.0/Json.More.xml` |
| `creativecommons.org` | `Microsoft.Extensions.DependencyInjection.Abstractions/10.0.9` / `THIRD-PARTY-NOTICES.TXT` |
| `datatracker.ietf.org` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `dev.azure.com` | `Newtonsoft.Json/13.0.3` / `README.md` |
| `dev.maxmind.com` | `MaxMind.GeoIP2/6.1.0` / `README.md` |
| `dev.w3.org` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `devdiv.visualstudio.com` | `Microsoft.NET.Test.Sdk/17.14.1` / `build/net8.0/Microsoft.NET.Test.Sdk.targets` |
| `developer.microsoft.com` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `developer.mozilla.org` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `developers.google.com` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `docs.json-everything.net` | `Json.More.Net/3.0.1` / `README.md` |
| `docs.microsoft.com` | `Humanizer.Core/3.0.10` / `lib/net48/Humanizer.xml` |
| `dot.net` | `Microsoft.Extensions.DependencyInjection.Abstractions/10.0.9` / `microsoft.extensions.dependencyinjection.abstractions.nuspec` |
| `dotnet.microsoft.com` | `xunit.runner.visualstudio/3.1.4` / `_content/README.md` |
| `dotnetfoundation.org` | `xunit.analyzers/1.18.0` / `_content/README.md` |
| `en.wikipedia.org` | `GeoTimeZone/6.1.0` / `README.md` |
| `example` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `example.com` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `example2.com` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `feedz.io` | `xunit.analyzers/1.18.0` / `_content/README.md` |
| `fs.spec.whatwg.org` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `github.com` | `GeoTimeZone/6.1.0` / `README.md` |
| `go.microsoft.com` | `Microsoft.Data.Sqlite.Core/10.0.12` / `lib/net8.0/Microsoft.Data.Sqlite.xml` |
| `guid.invalid` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `html.spec.whatwg.org` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `img.shields.io` | `GeoTimeZone/6.1.0` / `README.md` |
| `json-everything.lib` | `JsonSchema.Net/9.4.0` / `lib/net8.0/JsonSchema.Net.xml` |
| `json-everything.net` | `JsonSchema.Net/9.4.0` / `lib/net8.0/JsonSchema.Net.xml` |
| `json-schema.org` | `JsonSchema.Net/9.4.0` / `README.md` |
| `lb.wikipedia.org` | `Humanizer.Core/3.0.10` / `lib/net10.0/Humanizer.xml` |
| `learn.microsoft.com` | `Humanizer.Core/3.0.10` / `lib/net10.0/Humanizer.xml` |
| `licenses.nuget.org` | `GeoTimeZone/6.1.0` / `geotimezone.nuspec` |
| `llvm.org` | `Microsoft.Extensions.DependencyInjection.Abstractions/10.0.9` / `THIRD-PARTY-NOTICES.TXT` |
| `msdn.microsoft.com` | `Newtonsoft.Json/13.0.3` / `lib/net20/Newtonsoft.Json.xml` |
| `opensource.org` | `Microsoft.Extensions.DependencyInjection.Abstractions/10.0.9` / `THIRD-PARTY-NOTICES.TXT` |
| `raw.github.com` | `xunit.assert/2.9.3` / `_content/README.md` |
| `raw.githubusercontent.com` | `Newtonsoft.Json/13.0.3` / `README.md` |
| `schemas.microsoft.com` | `GeoTimeZone/6.1.0` / `geotimezone.nuspec` |
| `security.googleblog.com` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `semver.org` | `MaxMind.Db/5.1.0` / `README.md` |
| `source.dot.net` | `Humanizer.Core/3.0.10` / `lib/net48/Humanizer.xml` |
| `sourceforge.net` | `Microsoft.Extensions.DependencyInjection.Abstractions/10.0.9` / `THIRD-PARTY-NOTICES.TXT` |
| `stackoverflow.com` | `Humanizer.Core/3.0.10` / `lib/net10.0/Humanizer.xml` |
| `support.maxmind.com` | `MaxMind.GeoIP2/6.1.0` / `README.md` |
| `techcommunity.microsoft.com` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `tools.ietf.org` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `unicode-explorer.com` | `xunit.assert/2.9.3` / `lib/net6.0/xunit.assert.xml` |
| `visualstudio.microsoft.com` | `xunit.runner.visualstudio/3.1.4` / `_content/README.md` |
| `w3c.github.io` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `webassembly.github.io` | `Json.More.Net/3.0.1` / `lib/net10.0/Json.More.xml` |
| `wicg.github.io` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `wikipedia.org` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `www.apache.org` | `Microsoft.Extensions.DependencyInjection.Abstractions/10.0.9` / `THIRD-PARTY-NOTICES.TXT` |
| `www.beterspellen.nl` | `Humanizer.Core/3.0.10` / `lib/net10.0/Humanizer.xml` |
| `www.dotnetfoundation.org` | `xunit.analyzers/1.18.0` / `_content/README.md` |
| `www.dotnetjunkies.com` | `xunit.extensibility.core/2.9.3` / `lib/net452/xunit.core.xml` |
| `www.example.com` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `www.example2.com` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `www.geonames.org` | `MaxMind.GeoIP2/6.1.0` / `README.md` |
| `www.iana.org` | `MaxMind.GeoIP2/6.1.0` / `lib/net10.0/MaxMind.GeoIP2.xml` |
| `www.ietf.org` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `www.jetbrains.com` | `xunit.runner.visualstudio/3.1.4` / `_content/README.md` |
| `www.maxmind.com` | `MaxMind.Db/5.1.0` / `README.md` |
| `www.mono-project.com` | `Microsoft.Extensions.DependencyInjection.Abstractions/10.0.9` / `THIRD-PARTY-NOTICES.TXT` |
| `www.ncrunch.net` | `xunit.runner.visualstudio/3.1.4` / `_content/README.md` |
| `www.ndepend.com` | `xunit.assert/2.9.3` / `_content/README.md` |
| `www.newtonsoft.com` | `Newtonsoft.Json/13.0.3` / `README.md` |
| `www.novell.com` | `Microsoft.Extensions.DependencyInjection.Abstractions/10.0.9` / `THIRD-PARTY-NOTICES.TXT` |
| `www.nuget.org` | `GeoTimeZone/6.1.0` / `README.md` |
| `www.opensource.org` | `Microsoft.Extensions.DependencyInjection.Abstractions/10.0.9` / `THIRD-PARTY-NOTICES.TXT` |
| `www.openstreetmap.org` | `GeoTimeZone/6.1.0` / `README.md` |
| `www.rfc-editor.org` | `JsonPointer.Net/7.0.2` / `README.md` |
| `www.ryanjuckett.com` | `Microsoft.Extensions.DependencyInjection.Abstractions/10.0.9` / `THIRD-PARTY-NOTICES.TXT` |
| `www.sqlite.org` | `Microsoft.Data.Sqlite.Core/10.0.12` / `lib/net8.0/Microsoft.Data.Sqlite.xml` |
| `www.unicode.org` | `Microsoft.Extensions.DependencyInjection.Abstractions/10.0.9` / `THIRD-PARTY-NOTICES.TXT` |
| `www.w3.org` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `www.xamarin.com` | `Microsoft.Extensions.DependencyInjection.Abstractions/10.0.9` / `THIRD-PARTY-NOTICES.TXT` |
| `www.xxhash.com` | `Microsoft.Extensions.DependencyInjection.Abstractions/10.0.9` / `THIRD-PARTY-NOTICES.TXT` |
| `wwww.example.com` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `xn--bcher-kva.de` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `xn--qei.example` | `Microsoft.Web.WebView2/1.0.4258.31` / `lib/net462/Microsoft.Web.WebView2.Core.xml` |
| `xunit.net` | `xunit.analyzers/1.18.0` / `xunit.analyzers.nuspec` |

## Воспроизведение

1. Взять исходный commit из JSON; прочитать csproj, restore graphs и package build targets.
2. Загрузить указанные версии NuGet по source URL в JSON и сверить полные
   SHA-512 архивов, затем SHA-256 выбранных assets. `restoreContentHash` —
   отдельное поле NuGet metadata, его не подменять SHA-512 полного ZIP.
3. Для каждой managed DLL применить ILSpy 11.1.0.9782: `ilspycmd -p -o <out> <assembly>`,
   не загружая DLL в исполняемый контекст приложения. Проверить network APIs,
   статические/модульные инициализаторы, клиенты и реальные места вызовов.
4. Для native DLL прочитать PE imports/строки; зафиксировать ограниченность
   такого анализа. Для WebView2 также проверить build/Common.targets и
   lib_manual: одного раздела runtime в NuGet assets недостаточно.
5. Прочитать текущие официальные privacy/endpoint документы Microsoft,
   проверить redirect Runtime download только HEAD-запросом. Для доказанного
   фактического списка соединений дополнительно выполнить изолированную
   Windows 11 трассировку. Из этого отчёта нельзя получить готовую полную firewall allowlist.
