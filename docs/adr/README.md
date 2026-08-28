# Architecture Decision Records

Решения по проекту Rocket Claude. Один файл — одно решение.

| # | Решение | Статус |
|---|---|---|
| [0001](0001-client-rest-access.md) | Клиентский REST-доступ к Rocket.Chat вместо админских механизмов | Accepted |
| [0002](0002-http-polling-radar.md) | HTTP-поллинг с радаром вместо DDP/WebSocket | Accepted |
| [0003](0003-own-sync-watermark.md) | Собственная отметка синхронизации вместо серверной прочитанности | Accepted |
| [0004](0004-dotnet-over-python.md) | .NET 10 вместо Python | Accepted |
| [0005](0005-two-binaries-token-isolation.md) | Два бинаря: изоляция токена от агента | Accepted |
| [0006](0006-single-sqlite-file.md) | Один файл SQLite; состояние агента вне архива | Accepted |
| [0007](0007-fts5-over-vectors.md) | FTS5 вместо векторного поиска | Accepted |
| [0008](0008-threads-generated-column.md) | Треды как генерируемая колонка, без FK на `tmid` | Accepted |
| [0009](0009-message-revisions.md) | Хранить историю правок сообщений | Accepted |
| [0010](0010-history-boundaries-tiers.md) | Временные границы, ярусная выкачка и приоритет комнат | Superseded by 0012 |
| [0011](0011-request-budget-pacing.md) | Бюджет запросов на уровне ручной работы | Accepted |
| [0012](0012-lazy-ingestion-coverage.md) | Ленивая выкачка по активности вместо систематического бэкфилла | Accepted |
| [0013](0013-delegated-analysis.md) | Делегирование анализа кандидатов внешней команде | Accepted |
| [0014](0014-sync-watermarks-request-log.md) | Две отметки синхронизации и учёт бюджета по журналу запросов | Accepted |

Реализация: [SPEC-rocket-client.md](../../SPEC-rocket-client.md).

## Соглашения

- Новый ADR получает следующий свободный номер, номера не переиспользуются.
- Принятый ADR не редактируется по существу. Изменение решения — новый ADR со
  статусом `Accepted`, старый переводится в `Superseded by ADR-NNNN`.
- Отменённое до реализации решение — `Deprecated` с одной строкой причины.
