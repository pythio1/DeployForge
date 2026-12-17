# DeployForge — Project Context

> Рабочий технический контекст. Обновлён 9 декабря 2026 года.

## Назначение

DeployForge — self-hosted backend CI/CD-платформы на .NET 10. Пользователь регистрируется, создаёт проект для Git-репозитория, описывает pipeline из упорядоченных shell-команд и запускает его через отдельный Runner. Репозиторий клонируется и команды выполняются в разных Docker-контейнерах.

Проект остаётся учебным и компактным, но критический путь строится с учётом изоляции пользователей, защиты секретов, отказоустойчивой доставки заданий и автоматических тестов.

## Решение

- `src/DeployForge.Domain` — `User`, `Project`, `Pipeline`, `PipelineStep`, `PipelineRun`, `PipelineStepRun`, `PipelineRunLog`, `RepositoryCredential`, `PipelineWebhook`, `WebhookDelivery` и правила переходов состояний.
- `src/DeployForge.Application` — сценарии Auth, Projects, Pipelines, PipelineRuns, RepositoryCredentials, Webhooks и интерфейсы портов.
- `src/DeployForge.Infrastructure` — EF Core/PostgreSQL, RabbitMQ, outbox, Docker executor, PBKDF2 и Data Protection.
- `src/DeployForge.Api` — Minimal API, JWT authentication и owner-фильтры.
- `src/DeployForge.Runner` — consumer RabbitMQ, lease/heartbeat, cancellation и выполнение pipeline.
- `tests` — unit- и integration-тесты.

Стек: ASP.NET Core, EF Core 10, PostgreSQL 17, RabbitMQ 4, Docker.DotNet, xUnit, GitHub Actions.

## Реализованный сценарий

1. `POST /api/auth/register` создаёт пользователя с нормализованным email и PBKDF2-SHA256 password hash, затем выдаёт подписанный JWT.
2. Авторизованный пользователь создаёт принадлежащий ему Project.
3. Owner-фильтр защищает pipelines, runs, logs и repository credentials проекта.
4. Пользователь создаёт Pipeline и упорядоченные PipelineStep.
5. При запуске в одной транзакции PostgreSQL создаются PipelineRun, snapshot его PipelineStepRun и OutboxMessage.
6. `OutboxDispatcher` блокирует очередное сообщение через `FOR UPDATE SKIP LOCKED`, публикует его в RabbitMQ и помечает обработанным. При ошибке используется exponential backoff.
7. Runner получает persistent message из `pipeline-runs.v2`, берёт 30-секундный lease и продлевает его каждые 10 секунд.
8. После аварии Runner просроченный lease может забрать другой worker. `AttemptCount` фиксирует число полученных lease.
9. Clone-контейнер получает GitHub token через `GIT_ASKPASS`, клонирует код в named volume и удаляется.
10. Execution-контейнер не получает token, выполняет шаги по порядку и возвращает exit codes и stdout/stderr.
11. Runner сохраняет результаты шагов, логи и итоговый статус.
12. Инфраструктурные ошибки обработки сообщения повторяются до трёх раз; затем сообщение попадает в `pipeline-runs.v2.dead-letter`.
13. Подписанный GitHub `push` webhook проверяет репозиторий и атомарно создаёт PipelineRun, OutboxMessage и запись delivery. Повторный delivery ID не создаёт второй run.

## Авторизация и совместимость

- Для проектов нужен Bearer JWT с активной сессией. Регистрация, вход, обновление токенов, погашение кода сброса и health probes публичны. Webhook проверяет HMAC.
- Список проектов фильтруется по `OwnerId`.
- Доступ к чужому существующему проекту возвращает `403`, отсутствующий проект — `404`.
- Пароль должен содержать не менее 12 символов.
- JWT signing key должен содержать не менее 32 байт.
- В миграции `AddAuthenticationLogsAndReliability` поле `Projects.OwnerId` nullable для безопасного обновления старых БД. Старые проекты с `OwnerId = null` скрыты, пока администратор не назначит существующего пользователя.

## Runs, cancellation и logs

`PipelineRun` хранит:

- `Queued`, `Running`, `Succeeded`, `Failed`, `Cancelled`;
- время создания, старта, завершения и запроса отмены;
- failure message;
- lease ID, expiry и heartbeat;
- attempt count;
- коллекцию step runs со статусом, exit code и временем.

Отмена queued run происходит сразу. Для running run API сохраняет запрос отмены, а heartbeat-monitor Runner отменяет execution token.

Логи имеют монотонный `Sequence`, тип `System`, `StandardOutput` или `StandardError`, сообщение и время. Доступны:

- incremental read через `?afterSequence=N`;
- SSE через `/logs/stream`.

Runner читает stdout/stderr execution-контейнера с Docker Follow и сразу сохраняет непустые строки. Отдельные буферы собирают UTF-8 по кадрам. Строка без перевода строки поступает при следующем разделителе или закрытии потока. Лимит строки — 60 000 единиц UTF-16. Вывод clone-контейнера и маркеры шагов в логи не попадают.

SSE опрашивает БД каждые 500 мс. Отключение клиента не отменяет запуск. Для продолжения передайте последний полученный id в `/logs/stream?afterSequence=N`. Итоговый статус и последняя запись Runner сохраняются одной транзакцией.

## Секреты и Docker

- Поддерживается provider `github`.
- В БД секрет шифруется ASP.NET Core Data Protection.
- API никогда не возвращает plaintext или encrypted secret.
- API и Runner должны использовать общий постоянный key ring.
- Секрет каждого GitHub webhook также шифруется Data Protection и никогда не возвращается API.
- Repository URL обязан быть абсолютным HTTPS URL без userinfo, query и fragment.
- Clone script и аргументы процесса не содержат token.
- Execution-контейнер запускается без privileged mode и capabilities, с `no-new-privileges`, memory/CPU/PID limits и timeout.
- Контейнеры и named volume удаляются после выполнения.

## База данных

Миграции:

1. `20261107211542_InitialCreate`
2. `20261108164938_AddPipelines`
3. `20261108175230_AddPipelineRuns`
4. `20261125162443_AddRepositoryCredentials`
5. `20261207221550_AddAuthenticationLogsAndReliability`
6. `20261209220223_AddPipelineWebhooks`

Пятая миграция добавляет Users, ownership, step runs, logs, lease fields и outbox. Шестая добавляет конфигурацию webhook и уникальный журнал GitHub deliveries.

## API

Полная таблица маршрутов и примеры находятся в корневом `README.md`. Основные новые маршруты:

- `POST /api/auth/register`
- `POST /api/auth/login`
- `POST .../runs/{runId}/cancel`
- `GET .../runs/{runId}/logs`
- `GET .../runs/{runId}/logs/stream`
- `PUT|GET|DELETE .../pipelines/{pipelineId}/webhook`
- `POST /api/webhooks/github/{webhookId}` — публичный callback, защищённый HMAC-подписью GitHub

Swagger включён в Development.

## Тесты и CI

Подтверждено локально на реальном PostgreSQL:

- Release build: 0 ошибок, 0 предупреждений;
- Unit tests: 56/56;
- Integration tests: 38/38.

Integration suite применяет настоящие EF migrations, подменяет RabbitMQ publisher тестовой реализацией и отключает параллельность классов, потому что они используют общую БД и background outbox dispatcher.

GitHub Actions поднимает PostgreSQL и RabbitMQ, выполняет restore, Release build и оба test project при push/PR в `main`.

## Конфигурация

Обязательные значения:

- `ConnectionStrings__DefaultConnection`
- `DEPLOYFORGE_DATAPROTECTION_KEYS_PATH`
- `RabbitMQ__HostName`, `RabbitMQ__Port`, `RabbitMQ__UserName`, `RabbitMQ__Password`
- `Jwt__SigningKey`; при необходимости `Jwt__Issuer`, `Jwt__Audience`, `Jwt__LifetimeMinutes`

Runner дополнительно принимает `Docker__Endpoint` и секцию `DockerExecutor` (`Image`, `MemoryLimitBytes`, `NanoCpus`, `TimeoutSeconds`).

## Эксплуатация и обновление

Миграция Sessions создаёт хранилище хешей одноразовых кодов и refresh-токенов, включает PostgreSQL TOAST EXTERNAL для новых больших сообщений. После обновления потребуется повторный вход. Refresh меняет пару токенов, logout отзывает сессию, сброс пароля отзывает все сессии пользователя. Лимит — 30 запросов авторизации в минуту на IP и экземпляр API.

Параметр OperatorId задаёт администратора для выдачи кодов сброса и GET /api/admin/status (outbox, DLQ, просроченные lease). API предоставляет /health/live и /health/ready. API и Runner экспортируют метрики и трассировки через OTEL_EXPORTER_OTLP_ENDPOINT. Инструкции по подключению внешнего хранилища через DEPLOYFORGE_SECRETS_PATH, сертификатам и ротации приведены в README.

В CI добавлен tests/e2e/restart.py с отдельной БД, RabbitMQ и Docker. Проверяется повторная доставка после принудительной остановки Runner. Этот сценарий требует отдельного запуска на хосте с Docker.

## Правила безопасности

- Не коммитить `.env`, JWT keys, Data Protection keys или repository tokens.
- Для GitHub использовать fine-grained token только с `Contents: Read` для нужного репозитория.
- Не выставлять Docker socket или RabbitMQ Management в недоверенную сеть.
- Перед удалением старой `pipeline-runs` проверить, что в ней нет ожидающих сообщений; новый код использует `pipeline-runs.v2`.
