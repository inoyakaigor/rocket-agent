# Спецификация: `rocket-client`

Фоновый read-only сборщик сообщений Rocket.Chat в локальную SQLite-базу.
Выкачка ленивая: архив наполняется по факту активности, а не систематическим
обходом истории.

Версия документа: 4. Целевой рантайм: .NET 10, Windows 11 x64.

Обоснования решений — в [docs/adr](docs/adr/README.md). Спецификация описывает
*что* реализовать; ADR отвечают на *почему именно так*. При расхождении приоритет
у спецификации, а расхождение — повод завести новый ADR.

Частично закрытые проверки (по OpenAPI-описанию RC) — в
[docs/verify-report.md](docs/verify-report.md). Оно источник свидетельств, а не
истины: OpenAPI у Rocket.Chat отстаёт от реализации, поэтому наличие поля —
сильное свидетельство, отсутствие — слабое.

---

## 1. Назначение и границы

`rocket-client` подключается к Rocket.Chat под личным токеном пользователя,
поддерживает локальный архив тех сообщений, до которых дотянулся, и честно
записывает, какие периоды в архиве закрыты, а какие нет.

База знаний поверх архива в задачу **не входит**. Требование к архиву —
пригодность для её построения позже: полнота фиксируется явно, сырые данные не
теряются, интерпретация не запекается.

### Делает

- Инвентаризация доступных комнат.
- **Первый контакт**: комната впервые проявила активность — забрать последнюю
  страницу сообщений.
- **Догон**: новые сообщения, правки, удаления по уже известным комнатам.
- **Учёт покрытия**: интервалы времени, для которых история заведомо полна.
- **Кандидаты**: пометка сообщений, адресованных пользователю, и добор контекста
  вокруг них.
- **Делегирование**: запуск анализа кандидата внешней командой (`claude -p`) с
  фиксированным промптом и приём результата как документа.
- **Заявки на выкачку**: исполнение запросов «нужна комната X с даты Y».
- **Оппортунистическое углубление**: трата неиспользованного суточного бюджета на
  историю приоритетных комнат.
- Полнотекстовый индекс поверх сообщений.

### Не делает

- **Не пишет в Rocket.Chat.** Никаких сообщений, реакций, статусов.
- **Не помечает сообщения прочитанными.**
- **Не интерпретирует текст сообщений** (И-7).
- Не обращается к LLM напрямую: только запуск внешней команды с неизменяемым
  промптом (§8.8).
- Не скачивает файлы. Ведёт очередь `pending_files` на будущее.
- Не предоставляет интерфейс для агента — это `agent-provider`, вне спецификации.
- Не расшифровывает E2EE-комнаты.
- **Не обходит историю систематически.**

### Известное состояние окружения (проверено вручную)

- Сервер `https://workzone.chat/`, RC 8.6. Personal Access Token работает,
  `/api/v1/me` → `i.zviagintsev`. 92 личных чата (`im.list?count=0`).
- Чтение `im.history` не меняет `unread`/`alert`/`ls` — замерено до и после.

---

## 2. Компоненты

| Артефакт | Роль |
|---|---|
| `Rc.Core` | Схема, миграции, DTO, слой запросов. Библиотека. |
| `rocket-client.exe` | Настоящая спецификация. Держит токен, ходит в сеть, пишет в базу. |
| `agent-provider.exe` | Доступ агента к базе, read-only, без токена. Не спроектирован. |

Миграции применяет только `rocket-client`. Читатели сверяют `schema_meta.version`
и падают при несовпадении (код 4).

---

## 3. Инварианты безопасности

Жёсткие требования. Каждый закрыт тестом.

### И-1. Только GET

HTTP-слой физически не умеет отправлять ничего, кроме GET. Метод не является
параметром публичного API слоя. Тест: `HttpMethod.Post/Put/Delete` в проекте не
используются.

### И-2. Allowlist эндпоинтов

Обращение к эндпоинту вне списка — исключение при построении запроса.

```
/api/v1/me
/api/v1/channels.list.joined
/api/v1/groups.list
/api/v1/im.list
/api/v1/rooms.get
/api/v1/subscriptions.get
/api/v1/subscriptions.getOne
/api/v1/channels.history
/api/v1/groups.history
/api/v1/im.history
/api/v1/chat.syncMessages
/api/v1/chat.getMessage
/api/v1/chat.getThreadMessages
```

### И-3. Запрещённые эндпоинты

Deny-list, проверяемый тестом, падающим при появлении любой из строк в коде:

```
/api/v1/subscriptions.read
/api/v1/subscriptions.unread
/api/v1/chat.postMessage
/api/v1/chat.sendMessage
/api/v1/chat.update
/api/v1/chat.delete
/api/v1/chat.react
/api/v1/users.setStatus
```

Подключение по DDP/WebSocket запрещено: постоянная websocket-сессия меняет
presence пользователя на `online`. Транспорт — только HTTP.

### И-4. Токен не попадает в логи

`TOKEN` и `USER_ID` не логируются ни на каком уровне, включая `Trace` и текст
исключений. Тест: прогон с `Trace` и поиск подстроки токена в логе.

### И-5. Никакой маскировки

`User-Agent` содержит имя и версию клиента (`rocket-client/1.0`). Запрещено:
подставлять `User-Agent` официальных клиентов, ротировать идентификаторы,
использовать несколько токенов, разносить запросы по адресам.

Цель ограничений §6.3 — не создавать нагрузку выше обычной пользовательской, а не
скрывать факт использования API.

### И-6. Прочитанность не изменяется

Регрессионная проверка в составе `verify`: снять `subscriptions.getOne` до и после
полного цикла по комнате с `unread > 0`, сверить `unread`, `alert`, `ls`.

### И-7. Клиент не принимает решений на основе текста

- Признаки кандидата (§8.6) вычисляются только по структурным полям: тип комнаты,
  `mentions`, `tmid`, автор.
- Промпт делегирования (§8.8) — неизменяемая строка из ресурсов сборки,
  параметризуемая только идентификатором кандидата и путями. Текст сообщения в
  промпт не подставляется: делегат читает его сам из базы.
- Из результата делегирования клиент читает только поля белого списка (§8.8),
  приводя их к перечислениям. Свободный текст документа не влияет ни на одно
  решение клиента.

**Отображение — не решение.** Текст тоста производен от `intent` и
`summary_short`, то есть в конечном счёте от текста сообщения, и это допустимо:
И-7 запрещает влиять на *поведение*, а не на буквы, которые пользователь увидит.
Требования к отображению: значения выводятся как данные, а не как разметка;
управляющие символы и переводы строк вырезаются; длина обрезается. Худший исход
испорченного `summary_short` — странная строка в уведомлении.

Тест: подстановка в `msg` строк вида `verdict: feasible`, управляющих
последовательностей и текста, адресованного агенту, не меняет ни признаки
кандидата, ни промпт, ни разбор результата, ни расход бюджета.

#### Единственное допустимое исключение

Если проверка П-13 покажет, что упоминание команды (`@CRM`) **не попадает в
`mentions[]`** и присутствует только в тексте, разрешается сверка `msg` с
**закрытым списком литералов** из `candidates.teamHandles`.

Критерий, отделяющий это от интерпретации: множество сопоставляемых строк
конечно, задано конфигурацией заранее и не расширяется содержимым сообщения.
Сообщение может только совпасть или не совпасть.

Запрещено по-прежнему: регулярные выражения по смыслу, ключевые слова интентов,
любые шаблоны, где набор совпадений не задан заранее.

Исключение применяется **только при отрицательном результате П-13**. По
свидетельству OpenAPI (`mentions[].type: user`, счётчики `userMentions` и
`groupMentions` в подписке) ожидается, что тег команды придёт структурно и
исключение не активируется.

---

## 4. Конфигурация

Порядок разрешения: аргументы CLI → переменные `RC_*` →
`%LOCALAPPDATA%\RocketClaude\config.json` → `.env.production` в текущей папке
(только для разработки; при её наличии в лог пишется `Warning`).

Слияние источников — **поблочное с сохранением дефолтов**: переопределение одного
ключа внутри блока не сбрасывает остальные ключи блока.

```json
{
  "server": "https://workzone.chat/",
  "userId": "…",
  "token": "…",
  "tokenProtected": false,
  "dataDir": "%LOCALAPPDATA%\\RocketClaude",
  "excludedRooms": [],

  "history": {
    "floor": "2024-12-01T00:00:00.000Z",
    "firstContactMessages": 100,
    "catchUpMaxPages": 20,
    "pageSize": 100,
    "syncDeltaPageSize": 100
  },

  "pacing": {
    "maxConcurrency": 1,
    "minDelayMs": 20000,
    "jitterPct": 40,
    "requestsPerHour": 120,
    "dailyCap": 1200,
    "syncReservePerDay": 400,
    "activeHours": { "from": "09:00", "to": "20:00", "days": "Mon-Fri" }
  },

  "watch": { "intervalSeconds": 90 },

  "candidates": {
    "enabled": true,
    "signals": ["dm", "mention", "team_mention", "own_thread"],
    "teamHandles": ["CRM"],
    "roomDenylist": [],
    "contextPagesBack": 1
  },

  "delegation": {
    "enabled": false,
    "command": "claude",
    "argsTemplate": ["-p", "--output-format", "json", "{prompt}"],
    "workingDirectory": "%LOCALAPPDATA%\\RocketClaude\\work",
    "timeoutSeconds": 300,
    "maxConcurrent": 1,
    "maxTeamMentionRunsPerDay": 10,
    "readOnlyProfileArgs": []
  },

  "opportunistic": {
    "enabled": true,
    "maxRequestsPerDay": 200,
    "maxPagesPerRoomPerDay": 3
  },

  "fetchRequests": {
    "enabled": true,
    "maxRequestsPerDay": 200,
    "maxPagesPerRequest": 20
  }
}
```

- `server` нормализуется: хвостовой `/` обрезается. Непустой путь в базовом URL
  (`https://host/rc/`) поддерживается: эндпоинты строятся как
  `{server}/api/v1/…`.
- SHOULD: при `tokenProtected: true` токен зашифрован Windows DPAPI
  (`ProtectedData`, `CurrentUser`). Команда `config protect` переводит открытый
  токен в защищённый и выставляет флаг сама; рассогласование флага и значения —
  ошибка конфигурации (код 2), а не попытка угадать.
- Отсутствие `server`, `userId`, `token` — выход с кодом 2 без stack trace.
- `maxConcurrency` больше 1 зажимается до 1 с `Warning`; меньше 1 — код 2.
- `requestsPerHour > 300` или `dailyCap > 3000` — код 2: повышение бюджета выше
  обоснованного в ADR-0011 должно быть осознанным изменением документа, а не
  правкой конфига.
- **Флаги `enabled`** (`candidates`, `delegation`, `opportunistic`,
  `fetchRequests`) проверяются первым условием соответствующего алгоритма. При
  `false` подсистема не выполняется и запросов не тратит.
- Настройки, разрешающей ночное углубление или отключающей блокировку углубления
  при `429`, **не существует**: ADR-0011 запрещает то и другое прямо, а
  конфигурируемый запрет — не запрет.

### Файловая раскладка

```
%LOCALAPPDATA%\RocketClaude\
  archive.db            основная база (+ -wal, -shm)
  config.json
  logs\rocket-client-YYYYMMDD.log
  inbox\                документы по кандидатам (пишет делегат, правит агент)
  fetch-requests\       заявки на выкачку (кладёт агент, исполняет клиент)
  work\                 рабочая папка делегата
  bin\                  rocket-client.exe, agent-provider.exe
```

---

## 5. Модель данных

### Общие правила

- Все метки времени — epoch milliseconds UTC, `INTEGER`. Строк с датами в базе нет.
- Парсинг и форматирование — только `CultureInfo.InvariantCulture`,
  `DateTimeOffset`. Локаль машины на поведение не влияет.
- Соединение: `journal_mode=WAL`, `synchronous=NORMAL`, `foreign_keys=ON`,
  `busy_timeout=5000`.
- Миграции — при старте, в транзакции, версия в `schema_meta`.

### DDL

```sql
CREATE TABLE schema_meta (
  id          INTEGER PRIMARY KEY CHECK (id = 1),   -- единственная строка
  version     INTEGER NOT NULL,
  applied_at  INTEGER NOT NULL
);

CREATE TABLE rooms (
  rid                TEXT PRIMARY KEY,
  type               TEXT NOT NULL,      -- c | p | d  (см. §8.1 про 'l')
  name               TEXT,
  fname              TEXT,
  usernames          TEXT,               -- JSON, для type='d'
  topic              TEXT,
  prid               TEXT,               -- родитель, если это дискуссия
  team_id            TEXT,
  encrypted          INTEGER NOT NULL DEFAULT 0,
  favorite           INTEGER NOT NULL DEFAULT 0,   -- subscription.f, см. П-8
  sidebar_open       INTEGER NOT NULL DEFAULT 0,   -- subscription.open
  lm                 INTEGER,            -- ts последнего сообщения (сервер)
  server_updated_at  INTEGER,            -- _updatedAt записи комнаты, из радара
  msgs               INTEGER,            -- счётчик сервера
  -- Две отметки, а не одна: они в разных шкалах и путать их нельзя. ADR-0014.
  last_message_ts      INTEGER NOT NULL DEFAULT 0,  -- max(ts); сравнивается с lm
  last_sync_updated_at INTEGER NOT NULL DEFAULT 0,  -- max(updated_at); в lastUpdate
  first_contact_at   INTEGER,            -- попытка первого контакта состоялась
  deepen_oldest_ts   INTEGER,            -- курсор углубления вниз
  deepen_exhausted   INTEGER NOT NULL DEFAULT 0,
  deepen_at_floor    INTEGER NOT NULL DEFAULT 0,
  sync_error_count   INTEGER NOT NULL DEFAULT 0,   -- очередь повторов, §8.2
  sync_last_error_at INTEGER,
  excluded           INTEGER NOT NULL DEFAULT 0,
  exclude_reason     TEXT,               -- config | left_room | unsupported_type
  first_seen_at      INTEGER NOT NULL,
  updated_at         INTEGER NOT NULL    -- время последней записи строки локально
);

CREATE TABLE messages (
  id           TEXT PRIMARY KEY,
  rid          TEXT NOT NULL REFERENCES rooms(rid),
  ts           INTEGER NOT NULL,
  updated_at   INTEGER NOT NULL,          -- RC _updatedAt; драйвер догона
  edited_at    INTEGER,                   -- RC editedAt, справочно
  edited_by    TEXT,                      -- RC editedBy.username, справочно
  user_id      TEXT,
  username     TEXT,
  name         TEXT,
  msg          TEXT,
  type         TEXT,                      -- RC 't'; NULL = обычное сообщение
  tmid         TEXT,                      -- корень треда; FK НЕ объявлять, §5.1
  tshow        INTEGER,                   -- «также в канал»; против задвоения
  tcount       INTEGER,                   -- у корня треда
  tlm          INTEGER,                   -- у корня треда
  thread_id    TEXT GENERATED ALWAYS AS (COALESCE(tmid, id)) VIRTUAL,
  attachments  TEXT,                      -- JSON как пришёл
  reactions    TEXT,                      -- JSON как пришёл
  mentions     TEXT,                      -- JSON как пришёл (нужен type записи)
  is_e2e       INTEGER NOT NULL DEFAULT 0,
  deleted      INTEGER NOT NULL DEFAULT 0,
  deleted_at   INTEGER,
  ingested_at  INTEGER NOT NULL
);

CREATE INDEX ix_messages_room_ts     ON messages(rid, ts);
CREATE INDEX ix_messages_thread      ON messages(thread_id, ts);
CREATE INDEX ix_messages_updated     ON messages(rid, updated_at);
CREATE INDEX ix_messages_username_ts ON messages(username, ts);

CREATE TABLE message_revisions (
  message_id  TEXT NOT NULL,
  revision    INTEGER NOT NULL,
  msg         TEXT,
  updated_at  INTEGER NOT NULL,
  captured_at INTEGER NOT NULL,
  PRIMARY KEY (message_id, revision)
);

-- Интервалы, для которых история комнаты заведомо полна. См. §8.3.
CREATE TABLE coverage (
  rid      TEXT NOT NULL REFERENCES rooms(rid),
  from_ts  INTEGER NOT NULL,
  to_ts    INTEGER NOT NULL,
  source   TEXT NOT NULL,   -- first_contact|catchup|context|fetch_request|deepen|merged
  PRIMARY KEY (rid, from_ts)
);
CREATE INDEX ix_coverage_room ON coverage(rid, to_ts);

CREATE TABLE thread_coverage (
  thread_id    TEXT PRIMARY KEY,
  rid          TEXT NOT NULL,
  complete_at  INTEGER NOT NULL,   -- когда тред был выкачан целиком
  known_tlm    INTEGER,            -- tlm корня на момент выкачки; для инвалидации
  root_missing INTEGER NOT NULL DEFAULT 0
);

-- Ровно одна строка на сообщение: признаки складываются в signals.
CREATE TABLE candidates (
  message_id      TEXT PRIMARY KEY REFERENCES messages(id),
  rid             TEXT NOT NULL,
  signals         TEXT NOT NULL,   -- JSON: dm|mention|team_mention|own_thread
  deep_link       TEXT NOT NULL,
  detected_at     INTEGER NOT NULL,
  context_state   TEXT NOT NULL DEFAULT 'pending',  -- pending|done|partial|failed
  context_attempts INTEGER NOT NULL DEFAULT 0,
  delegated_at    INTEGER,
  delegation_state TEXT,           -- running|done|timeout|error|skipped|deferred
  session_id      TEXT,
  inbox_file      TEXT,
  verdict         TEXT,
  intent          TEXT,
  summary_short   TEXT
);

CREATE TABLE unresolved_roots (
  tmid            TEXT PRIMARY KEY,
  rid             TEXT,
  attempts        INTEGER NOT NULL DEFAULT 0,
  last_attempt_at INTEGER,
  reason          TEXT             -- not_found|no_access|below_floor|error
);

CREATE TABLE pending_files (
  message_id  TEXT NOT NULL,
  file_id     TEXT NOT NULL,
  name        TEXT,
  size        INTEGER,
  mime        TEXT,
  url         TEXT,
  noted_at    INTEGER NOT NULL,
  PRIMARY KEY (message_id, file_id)
);

-- Журнал запросов: учёт бюджета (скользящие окна считаются по нему),
-- аудит пейсинга на приёмке и переживание перезапуска. ADR-0014.
CREATE TABLE request_log (
  id       INTEGER PRIMARY KEY AUTOINCREMENT,
  at       INTEGER NOT NULL,
  endpoint TEXT NOT NULL,
  mode     TEXT NOT NULL,   -- inventory|radar|first_contact|catchup|edit_sweep
                            -- |context|fetch_request|deepen|verify
  rid      TEXT,
  status   INTEGER,         -- HTTP-код
  retry_of INTEGER          -- id исходного запроса, если это ретрай
);
CREATE INDEX ix_request_log_at ON request_log(at);

CREATE TABLE sync_state (
  key         TEXT PRIMARY KEY,
  value       TEXT NOT NULL,
  updated_at  INTEGER NOT NULL
);
-- ключи: rooms_updated_since, subs_updated_since, last_sync_ok_at,
--        last_edit_sweep_at, deepen_blocked_until, schema_notes
-- Счётчиков бюджета здесь НЕТ: бюджет считается по request_log (ADR-0014).
```

### 5.1. Почему у `tmid` нет FK

Осиротевший `tmid` — легальное и при ленивой выкачке **типичное** состояние:
корень треда обычно старше окна первого контакта. Объявленный FK отвергал бы
корректные данные. Оставляем индекс. `thread_id` осиротевшего ответа указывает на
отсутствующую строку — тред собирается без первой реплики, факт фиксируется в
`thread_coverage.root_missing`.

### 5.2. Полнотекстовый поиск

```sql
CREATE VIRTUAL TABLE messages_fts USING fts5(
  msg, content='messages', content_rowid='rowid',
  tokenize="unicode61 remove_diacritics 2", prefix='2 3 4'
);

CREATE VIRTUAL TABLE messages_tri USING fts5(
  msg, content='messages', content_rowid='rowid', tokenize='trigram'
);
```

Индексируются только строки с `type IS NULL AND deleted = 0 AND is_e2e = 0`.
Синхронизация — триггерами по стандартному паттерну external content. Триггеры
обязаны удалять запись из обоих индексов, когда `type` стал не-NULL или `deleted`
стал 1.

Единица индексирования — **сообщение**; единица выборки — тред (`thread_id`).
Проверить наличие `trigram` в бандле до реализации (П-4).

---

## 6. Слой Rocket.Chat API

### 6.1. Аутентификация

Заголовки `X-Auth-Token`, `X-User-Id` на каждом запросе. Никаких cookie, никаких
`login`/`logout`.

### 6.2. Разбор дат

RC отдаёт даты то ISO-строкой, то объектом `{"$date": <epoch ms>}`. Нужен единый
`JsonConverter<DateTimeOffset?>`, принимающий оба варианта и возвращающий UTC.
Для параметров запроса — ISO-8601 с миллисекундами и `Z`.

Эквивалентная пара для фикстур:

```
"2026-08-03T13:14:34.123Z"   ==   {"$date": 1785762874123}
```

Пару сверить вычислением при написании теста, а не переписать отсюда на веру.

Нераспознанное значение даты — **исключение, а не молчаливый `0`**. Ноль
эквивалентен `1970-01-01`, то есть значению ниже `history.floor`, и сообщение было
бы молча отброшено (§8.0).

### 6.3. Бюджет запросов и пейсинг

Проектное требование: **суммарная активность не превышает нагрузку, которую даёт
человек, вручную открывающий и прокручивающий чаты.** Это ограничение
приоритетнее скорости наполнения архива.

- **`maxConcurrency = 1`** (см. §4). Параллелизм — самый заметный признак
  автоматизации.
- Минимальная пауза `minDelayMs` (20 с) между любыми двумя запросами, а не по
  эндпоинтам. Джиттер `jitterPct` применяется **только вверх**:
  `delay = minDelayMs * (1 + rand(0, jitterPct/100))`. Иначе «минимальная пауза»
  минимальной не является.
- **Учёт по журналу.** Оба окна считаются запросом к `request_log`:
  `requestsPerHour` = число записей за последние 3 600 000 мс, `dailyCap` = за
  последние 86 400 000 мс. Окна **скользящие**, календарных границ нет. Отдельных
  счётчиков не существует — журнал в базе, поэтому перезапуск процесса на учёт не
  влияет.
- **Ретраи считаются** отдельными запросами: сервер видит их как запросы. Связь с
  исходным — в `retry_of`.
- **«Сутки» везде — скользящие 24 часа.** Это касается `dailyCap`,
  `deepen_blocked_until` (`= now + 86 400 000`), лимитов на комнату,
  `maxTeamMentionRunsPerDay` и лимитов заявок. Календарного дня в документе нет.
- `syncReservePerDay` (400) — **неприкосновенный остаток, а не вычитаемая
  величина**: добор контекста, заявки и углубление не запускаются, если
  `dailyCap − (запросов за сутки) < syncReservePerDay`. Расход догона уже учтён в
  журнале, второй раз его вычитать нельзя.
- **Приоритет расхода:** инвентаризация → радар → первый контакт и догон
  (включая `edit_sweep`) → добор контекста кандидата → заявки → углубление.
  Первые три уровня расходуют резерв, остальные — только остаток.
- `activeHours` ограничивает **только углубление**. Всё остальное работает
  круглосуточно: кандидат может прийти в любое время, а его пропуск дороже ровного
  низкого фона запросов. `activeHours` трактуются в локальном времени машины,
  включая переход на летнее время; праздники не учитываются.
- Неиспользованный бюджет не накапливается: скользящее окно этого не позволяет.
- `request_log` чистится от записей старше 48 часов при старте прохода.
- Таймстемп каждого запроса попадает в `request_log` и в лог — иначе соблюдение
  пейсинга нечем подтвердить на приёмке.

Обработка ответов, **для всех режимов**:

- Читать `X-RateLimit-Limit`, `X-RateLimit-Remaining`, `X-RateLimit-Reset`, если
  сервер их отдаёт, и снижать темп при `Remaining` ниже половины.
- **`429`, общее правило:** уважать `Retry-After`, при его отсутствии —
  экспоненциальный бэкофф от 30 с до 10 мин, не более 5 попыток. По исчерпании
  попыток — прекратить текущий режим, код выхода 3.
- **Дополнительно к общему правилу:** `429`, полученный в режиме `deepen`,
  выставляет `deepen_blocked_until = now + 24ч`. Углубление — единственный
  необязательный режим, и штатная работа не должна генерировать `429` вообще;
  единичный означает неверно подобранный бюджет.
- **`429` в режиме `verify` исключение не выставляет** и `deepen_blocked_until` не
  двигает: проверка П-5 провоцирует лимит намеренно. `verify` завершается кодом 0
  с зафиксированным результатом.
- `5xx` — бэкофф, до 3 попыток. `401`/`403` — немедленный выход с кодом 2.
- Ретраи — `Microsoft.Extensions.Http.Resilience`; пейсинг и бюджеты — свой
  компонент поверх.

Размер страницы истории — `history.pageSize` (100). Дельта догона запрашивается с
явным `count = history.syncDeltaPageSize`: **у `chat.syncMessages` дефолт `count`
равен 20**, то есть без явного параметра дельта усекается молча (см.
`docs/verify-report.md`, П-3).

### 6.4. Используемые эндпоинты

| Задача | Вызов |
|---|---|
| Проверка токена | `me` |
| Инвентарь | `channels.list.joined?count=0`, `groups.list?count=0`, `im.list?count=0` |
| Флаги `f`/`open`, новые подписки | `subscriptions.get?updatedSince={iso}` |
| Радар изменений | `rooms.get?updatedSince={iso}` |
| Первый контакт, углубление, заявки, доводка | `channels.history` / `groups.history` / `im.history` |
| Догон | `chat.syncMessages?roomId={rid}&lastUpdate={iso}&count={n}` |
| Корень треда | `chat.getMessage?msgId={id}` |
| Тред целиком | `chat.getThreadMessages?tmid={id}&count={n}` |
| Контроль прочитанности | `subscriptions.getOne?roomId={rid}` (только `verify`) |

Выбор history-эндпоинта по `rooms.type`: `c` → `channels.history`, `p` →
`groups.history`, `d` → `im.history`.

**Обязательные параметры history-вызовов:** `count`, `oldest`, `latest`,
`inclusive=false`, `unreads=false` и **`showThreadMessages=true`**.

Последний критичен: без него ответы в тредах в историю **не попадают** (см.
`docs/verify-report.md`, П-1). Именно в тредах живут просьбы, поэтому его
отсутствие означало бы систематическую потерю самого ценного. Для
`groups.history` параметр в OpenAPI не описан — проверить живьём (П-1); если он
там не поддерживается, приваты требуют обхода через `chat.getThreadsList` и
`chat.getThreadMessages`, и §8.2.1 меняется.

---

## 7. CLI

Общие флаги: `--json`, `--verbose`, `--config <path>`, `--data-dir <path>`.

| Команда | Назначение |
|---|---|
| `verify` | Проверки §11. Пишет в `request_log`, `sync_state` и — в рамках И-6 — в `messages`/`coverage`/`rooms` по одной выбранной комнате. |
| `inventory` | Обновляет `rooms` из list-эндпоинтов и `subscriptions.get`. Идемпотентна. |
| `sync` | Один проход: радар, первый контакт, догон, `edit_sweep`, кандидаты, добор контекста, заявки. |
| `watch [--interval <sec>]` | `sync` в цикле (дефолт `watch.intervalSeconds` = 90); между проходами — делегирование и углубление. |
| `fetch --room <rid> [--from <iso>] [--pages <n>]` | Явная выкачка комнаты. Рычаг для комнат, которые молчат. |
| `deepen [--max-requests <n>]` | Оппортунистическое углубление вручную. |
| `status` | Комнаты, сообщения, покрытие, бюджет за час и сутки, кандидаты и делегирования по состояниям, комнаты в очереди повторов, состояние углубления. |
| `coverage [--room <rid>]` | Интервалы покрытия и дырки между ними. |
| `config protect` | Перевод токена в DPAPI-форму. |

Интервал `watch` определяет и задержку реакции, и расход радара: два запроса на
тик при 90 с — около 1920 запросов в сутки, что **выше `dailyCap`**. Поэтому радар
подчинён общему пейсингу (§6.3) наравне со всем остальным: при исчерпании часового
окна тик пропускается с записью в лог, а не выполняется. Уменьшать интервал ниже
90 с без пересмотра `dailyCap` бессмысленно.

### Требования к выводу

- При `--json` — единственный JSON-объект в stdout, включая случаи ошибок: при
  кодах 2, 3, 4, 5 выводится объект `{ "success": false, "code": N, "error": "…" }`.
  Прогресс, предупреждения и логи — в stderr и файл.
- При `Console.IsOutputRedirected` ANSI-разметка и прогресс-бары отключаются.
  `NO_COLOR` уважается.

### Коды выхода

| Код | Значение |
|---|---|
| 0 | Успех, включая штатный выход по исчерпании бюджета |
| 1 | Общая ошибка |
| 2 | Ошибка конфигурации или аутентификации |
| 3 | Прерван из-за rate limit (исчерпаны попытки) |
| 4 | Несовпадение версии схемы БД |
| 5 | База заблокирована другим процессом |

---

## 8. Алгоритмы

### 8.0. Временная граница

**`history.floor` = `2024-12-01T00:00:00Z`, абсолютная.** Сообщения с `ts` раньше
не запрашиваются и не сохраняются никогда, ни одним режимом, включая резолв корней
тредов и заявки. Флагами CLI не переопределяется.

1. **Фильтр по `ts`, не по `updated_at`.** Правка старого сообщения приходит с
   новым `_updatedAt`, но `ts` остаётся прежним; сообщение ниже границы
   отбрасывается независимо от режима.
2. В `*.history` граница передаётся параметром `oldest` — сервер режет сам.
   Локальная проверка при upsert дублирует защитно: у `chat.syncMessages`
   параметра `oldest` нет.
3. `deleted[]` для сообщений ниже границы игнорируется молча.
4. Комната, углубление которой дошло до границы, получает `deepen_at_floor = 1` и
   больше не углубляется. То же выставляется, когда первый контакт вернул неполную
   страницу с `oldest = floor`: история кончилась не сама, а упёрлась в границу.

Систематического диапазона выкачки нет: ярусы отменены (ADR-0012).

### 8.1. `inventory`

1. `channels.list.joined?count=0`, `groups.list?count=0`, `im.list?count=0`.
2. `subscriptions.get?updatedSince=` — забрать `f` (избранное), `open`, `_updatedAt`.
   Ответ приходит в полях `update[]` и `remove[]`. Сохранить максимальный
   `_updatedAt` в `sync_state[subs_updated_since]`.
3. Upsert в `rooms`: `type` из `t`, `name`/`fname`, `usernames` для `d`, `topic`,
   `prid`, `team_id`, `encrypted`, `favorite`, `sidebar_open`, `lm`, `msgs`,
   **`server_updated_at` из `_updatedAt` записи комнаты**, `first_seen_at` при
   вставке, `updated_at` всегда.
4. `encrypted = 1` выставляется, но `excluded` не трогается: метаданные
   синхронизируются, содержимое не индексируется.
5. Исключения различимы по `exclude_reason`: `config` — комната из
   `config.excludedRooms`; `left_room` — исчезла из ответа или пришла в `remove[]`
   (строку **не удалять**, записать в лог); `unsupported_type` — `type` не из
   `c`/`p`/`d` (например `l`, omnichannel): для такой комнаты нет ни
   history-эндпоинта, ни формата deep link, поэтому она исключается сразу.

Если `subscriptions.get` не отдаёт `f` (см. П-8), `favorite` остаётся `0`, и
приоритет §8.10.1 теряет своё старшее слагаемое. Это ухудшает порядок обхода, но
не ломает ни один алгоритм.

### 8.2. `sync`: радар, первый контакт, догон

Ключевое: **своя отметка, а не серверная прочитанность** (ADR-0003). Пользователь
читает чаты вручную; если использовать `unread`/`alert` как сигнал, прочитанное
человеком раньше синка будет потеряно навсегда.

```
1. since = sync_state[rooms_updated_since] ?? (now - 7d)
2. rooms.get?updatedSince=since      -> поля update[] и remove[]; в update[] есть lm и _updatedAt
3. subscriptions.get?updatedSince=…  -> новые подписки, изменения f/open
   неизвестные rid -> inventory для них (mode='inventory')
4. кандидаты на обработку = комнаты из update[], где excluded = 0 и
       lm > last_message_ts                 -- появились новые сообщения
    ИЛИ _updatedAt > server_updated_at      -- запись комнаты изменилась
   плюс комнаты из очереди повторов (sync_error_count > 0), независимо от шага 2
5. для каждого кандидата:
     если first_contact_at IS NULL:  ПЕРВЫЙ КОНТАКТ (§8.2.1)
     иначе:                          ДОГОН (§8.2.2)
     при успехе: server_updated_at = _updatedAt из шага 2; sync_error_count = 0
6. EDIT SWEEP (§8.2.3), если пора
7. sync_state[rooms_updated_since] = max(_updatedAt) из ответа шага 2
   sync_state[last_sync_ok_at] = now
```

Режим определяется по `first_contact_at`, а **не** по наличию строк в `coverage`:
первый контакт может закончиться пустой страницей и не создать интервала, и тогда
гейт по покрытию выбирал бы первый контакт бесконечно, тратя бюджет на молчащие
старые комнаты.

#### Две отметки, а не одна

`lm` — время сообщения, `updated_at` — время его последнего изменения. Разные
шкалы (ADR-0014):

- **`last_message_ts`** = `max(ts)` забранного; сравнивается с `lm`.
- **`last_sync_updated_at`** = `max(updated_at)`; передаётся в
  `chat.syncMessages(lastUpdate=…)`.
- **`server_updated_at`** = `_updatedAt` записи комнаты; вторая половина гейта.
  Присваивается в §8.1 и в шаге 5. Без присваивания условие было бы истинно всегда,
  что вернуло бы отвергнутый в ADR-0014 вариант «звать `syncMessages` по любой
  изменившейся комнате».

**Зависимости от проверок фазы 0.** §8.2 не реализуется до П-7 и П-12:

- **П-7** — отдаёт ли `rooms.get` личные чаты и все ли комнаты. Описание
  эндпоинта говорит «all opened rooms»; если «opened» означает `open: true` в
  подписке, комнаты, закрытые в сайдбаре, в радар не попадают, и механизм
  обнаружения требует замены (кандидат на замену — периодический
  `subscriptions.get` как радар, поскольку он отдаёт `_updatedAt` подписки).
- **П-12** — двигается ли `_updatedAt` записи комнаты при правке и удалении. Если
  нет, второе условие гейта бесполезно, и обнаружение правок целиком ложится на
  `edit_sweep` (§8.2.3).

#### Продвижение курсоров и сбои

- `rooms_updated_since` берётся из **серверных** `_updatedAt`, не из локальных
  часов.
- Сбой по комнате не двигает её отметки, но **общий `rooms_updated_since`
  продвигается**: иначе одна постоянно сбойная комната навсегда останавливает
  обнаружение во всех остальных.
- Сбойная комната попадает в очередь повторов: `sync_error_count += 1`,
  `sync_last_error_at = now`. Очередь обрабатывается каждым проходом независимо от
  радара, с экспоненциальным разрежением (1, 2, 4, … проходов), максимум раз в
  сутки после десятой неудачи. `status` показывает такие комнаты.
- Пробуждение из сна и суточный простой обрабатываются тем же кодом.

#### 8.2.1. Первый контакт

Одна страница `history(rid, count=firstContactMessages, oldest=floor,
inclusive=false, showThreadMessages=true, unreads=false)`.

- `first_contact_at = now` выставляется **в любом случае**, включая пустую
  страницу и ошибку после исчерпания ретраев.
- Upsert сообщений (§8.4).
- `coverage`: интервал `[min(ts), max(ts)]`, `source='first_contact'`. **`to_ts` —
  `max(ts)`, а не `now`:** механизм гарантирует полноту только до последнего
  фактически полученного сообщения (§8.3 п. 1).
- Страница неполная (сообщений меньше запрошенного) — история упёрлась в границу:
  `from_ts = floor`, `deepen_exhausted = 1`, `deepen_at_floor = 1`.
- Пустая страница интервала **не создаёт**: покрывать нечего. `deepen_exhausted = 1`,
  `deepen_at_floor = 1`, `deepen_oldest_ts` остаётся `NULL`.
- `deepen_oldest_ts = min(ts)`, `last_message_ts = max(ts)`,
  `last_sync_updated_at = max(updated_at)`.

#### 8.2.2. Догон

`chat.syncMessages(rid, lastUpdate = last_sync_updated_at, count = syncDeltaPageSize)`.

- Ответ приходит как `result.updated[]` и `result.deleted[]`.
- **`count` обязателен:** дефолт эндпоинта равен 20, то есть без явного параметра
  дельта усекается молча.
- Upsert `updated[]` (§8.4), tombstone `deleted[]` (§8.5).
- `last_sync_updated_at = max(updated_at)` обработанных;
  `last_message_ts = max(last_message_ts, max(ts))`.
- **Признак усечения:** размер `updated[]` равен запрошенному `count`. Тогда
  дельта добирается тем же вызовом со сдвинутым `lastUpdate`, не более
  `catchUpMaxPages` раз. Альтернативный путь — курсорный режим (`next`/`previous`
  в миллисекундах плюс обязательный `type = UPDATED | DELETED`, несовместимый с
  `lastUpdate`); он требует двух отдельных цепочек для правок и удалений. Выбор
  между путями — по результату П-3.
- `coverage`: расширить интервал с наибольшим `to_ts` для этой комнаты до нового
  `max(ts)` — **при условии**, что этот `to_ts` равен прежнему `last_message_ts`,
  то есть между покрытым и новым нет разрыва. Иначе завести новый интервал,
  `source='catchup'`.
- Если после `catchUpMaxPages` дельта не исчерпана — **интервал не расширять, а
  завести новый**: между старым и новым остаётся честная дырка (§8.3).
- Граница `lastUpdate` считается исключающей. Если П-3 покажет обратное, повторно
  прилетающую запись надо исключить из подсчёта «дельта не пуста», иначе цикл.

#### 8.2.3. `edit_sweep`

Резервный механизм обнаружения правок, обязательный при отрицательном П-12 и
безвредный при положительном.

Раз в скользящие сутки (`sync_state[last_edit_sweep_at]`) — `chat.syncMessages` по
комнатам, у которых были сообщения за последние 30 дней, в порядке приоритета
§8.10.1, в рамках резерва `syncReservePerDay`. `mode='edit_sweep'`.

### 8.3. Учёт покрытия

`coverage` отвечает на вопрос «есть ли у нас всё, что было в комнате X между T1 и
T2». Без него архив — набор сообщений с неизвестными дырками, и построенная поверх
база знаний не сможет отличить «об этом не говорили» от «мы тогда не смотрели»
(ADR-0012).

1. Интервал добавляется только когда полнота **гарантирована механизмом**:
   страница history отдала непрерывный отрезок; дельта `syncMessages` не усечена.
2. Слияние допускается **только при фактическом касании или перекрытии**.
3. Любое усечение, лимит страниц или ошибка посередине закрывают текущий интервал
   там, где данные заведомо есть, и начинают новый.
4. Треды учитываются отдельно (`thread_coverage`): тред может быть полон, когда
   окружающая комната — нет.
5. `coverage --room` печатает интервалы и дырки; `status` — суммарную долю
   покрытия по активным комнатам.

Алгоритм добавления интервала `[a, b]`:

```
если b < a -> исключение (ошибка программиста)
выбрать интервалы комнаты, где to_ts >= a и from_ts <= b   -- касающиеся
если таких нет: вставить [a, b] с source источника
иначе:
    a' = min(a, min(from_ts выбранных)); b' = max(b, max(to_ts выбранных))
    удалить выбранные; вставить [a', b'] с source = 'merged'
```

- Касание по `>=`/`<=`: `[100,200]` + `[200,300]` сливаются; `[100,200]` +
  `[201,300]` — **нет**, между ними дырка в миллисекунду, и врать про неё нельзя.
- Вложенный интервал поглощается.
- Конфликт по `(rid, from_ts)` невозможен: строки сначала удаляются, потом
  вставляется одна, всё в одной транзакции.
- `source = 'merged'` — происхождение объединённого интервала не сводится к одному
  источнику; исходные остаются в логе. Значение объявлено в DDL наравне с
  остальными, потому что встречается с первого же догона.

### 8.4. Upsert сообщения

```sql
INSERT INTO messages (…) VALUES (…)
ON CONFLICT(id) DO UPDATE SET …
WHERE excluded.updated_at > messages.updated_at;
```

- Идемпотентность обязательна: повторный прогон той же страницы не меняет базу.
- Сообщение с неизвестной `rid` не вставляется (FK): сначала `inventory` для этой
  комнаты, затем повтор. Такой случай пишется в `Warning`.
- Факт правки определяется сравнением `msg`, а не полями `editedAt`/`editedBy`:
  они сохраняются справочно, но не участвуют в решении. Прежний `msg` пишется в
  `message_revisions` с инкрементом `revision`, в той же транзакции (ADR-0009).
- `is_e2e = 1`, если `t == 'e2e'` или комната `encrypted`. Содержимое не
  индексируется; `msg` сохраняется как есть.
- `mentions` сохраняется **сырым JSON**: записи содержат `type` (`user` и,
  предположительно, `team`), который нужен §8.6.
- `attachments`, `reactions` — сырой JSON без нормализации. Цитаты приезжают как
  `attachments` с `message_link`; разбор — задача потребителя.
- Вложения с файлами регистрируются в `pending_files`. Файлы не скачиваются.
- Системные сообщения (`t` не NULL) сохраняются полностью, в FTS не попадают.

### 8.5. Удаления

`chat.syncMessages` возвращает `deleted[]` с `_id` и `_deletedAt`: `deleted = 1`,
`deleted_at`, **текст сохраняется**. Строка не удаляется никогда: архив намеренно
переживает серверные удаления и retention. Из FTS запись убирается триггером.

Если то же сообщение позже придёт в `updated[]` (восстановление, правка после
удаления), tombstone снимается: `deleted = 0`, `deleted_at = NULL`, запись
возвращается в FTS. Сервер — источник истины о существовании сообщения.

### 8.6. Кандидаты

Выполняется при `candidates.enabled`. Только структурные признаки (И-7).

Сообщение становится кандидатом, если выполнено любое из `candidates.signals`:

- `dm` — комната `type = 'd'`;
- `mention` — собственный `username` среди записей `mentions` с `type = 'user'`,
  **исключая `all` и `here`**;
- `team_mention` — упоминание команды из `candidates.teamHandles`. Способ
  обнаружения по результату П-13: если записи `mentions` содержат тег команды (с
  собственным `type`), сверка идёт по этому массиву и текст не читается; если тег
  только в тексте — сверка `msg` с закрытым списком по правилу исключения из И-7,
  по границе слова после `@`, регистронезависимо;
- `own_thread` — сообщение с `tmid`, для которого в базе есть собственное
  сообщение того же `thread_id`.

Дополнительно: автор не равен собственному `username`; `rid` не в
`candidates.roomDenylist`; `type IS NULL`; `is_e2e = 0`.

Сравнение `username` — регистронезависимое по инвариантной культуре.

Allowlist авторов **не применяется**: тегнуть может кто угодно, и об этом стоит
знать. Ограничение «чью просьбу можно исполнять» — вопрос момента исполнения, то
есть агентской стороны.

**Одно сообщение — один кандидат.** Признаки складываются в массив `signals`;
первичный ключ — `message_id`. Иначе личка с упоминанием дала бы два добора
контекста, два запуска делегата, два документа и два тоста. Правка сообщения
повторного кандидата не порождает.

Deep link по типу комнаты: `c` → `{server}/channel/{name}?msg={id}`; `p` →
`{server}/group/{name}?msg={id}`; `d` → `{server}/direct/{rid}?msg={id}`. Для `c`
и `p` при `name IS NULL` используется `rid` вместо имени; комнаты с типом вне
`c`/`p`/`d` исключены на этапе `inventory` (§8.1 п. 5).

Клиент **не уведомляет** о появлении кандидата: об упоминании и личке
Rocket.Chat уже уведомил сам. Уведомление шлётся только по результату
делегирования (§8.8).

### 8.7. Добор контекста кандидата

Кандидат без окружения бесполезен: реплика «выкатываем релизы» вне треда не
интерпретируется. Сразу после создания кандидата, независимо от того, включено ли
делегирование:

1. Если у сообщения есть `tmid` и корня нет в базе — `chat.getMessage?msgId=`.
   Корень ниже `floor` не сохраняется, и это **терминальный** исход:
   `unresolved_roots.reason = 'below_floor'`, повторов нет. Остальные неудачи —
   не чаще раза в сутки, максимум 3 попытки, затем `reason` фиксируется терминально.
2. `chat.getThreadMessages?tmid=` — тред целиком, страницами при необходимости.
   `thread_coverage` заполняется, `known_tlm` = `tlm` корня на момент выкачки,
   `root_missing` — по факту. Если позже придёт ответ с `tlm` больше `known_tlm`,
   тред считается неполным и доборается заново.
3. `contextPagesBack` страниц истории комнаты назад от кандидата.
   `coverage` расширяется с `source='context'`.

Состояния (`context_state`):

- `done` — все применимые шаги выполнены: тред выкачан либо `tmid` отсутствует,
  корень получен либо терминально недостижим, страницы назад забраны.
- `partial` — бюджет исчерпан посередине; `context_attempts += 1`, повтор на
  следующем проходе.
- `failed` — `context_attempts` достиг 3 либо все шаги терминально невозможны.
  Дальше кандидат не доборается и делегированию не подлежит.

Бюджет: расход после догона и до заявок (§6.3). Срабатывания редки, поэтому 3–5
запросов на кандидата не заметны.

### 8.8. Делегирование анализа

Выполняется при `delegation.enabled`. Клиент не интерпретирует текст, но может
передать кандидата тому, кто может.

```
для каждого кандидата с context_state = 'done' и delegation_state IS NULL,
    не более delegation.maxConcurrent одновременно:
  если signals содержит team_mention и запусков team_mention за сутки
       >= maxTeamMentionRunsPerDay:
     delegation_state = 'deferred'; следующий кандидат
  prompt = шаблон_из_ресурсов(candidate_id, inbox_path)
  запуск delegation.command с argsTemplate + readOnlyProfileArgs
  delegation_state = 'running', delegated_at = now
  ждать не более timeoutSeconds
```

Состояния: `running` → `done` (документ разобран), `timeout`, `error`, `skipped`
(`context_state = 'failed'`), `deferred` (суточный лимит `team_mention`).
**`deferred` — единственное нетерминальное состояние**: такой кандидат снова
попадает в выборку, когда лимит освободится. Счёт запусков ведётся по
`candidates.delegated_at` и `signals` за скользящие сутки — запуски делегата в
`request_log` не попадают, там только HTTP.

Требования:

- **Промпт неизменяем** и лежит в ресурсах сборки. Подставляются только
  `candidate_id` и пути. Текст сообщения в промпт не попадает (И-7).
- **Профиль делегата read-only.** `readOnlyProfileArgs` обязателен при
  `enabled = true`; пустой список — ошибка конфигурации (код 2), а не «без
  ограничений». Делегат читает базу, репозитории, Jira и CI, пишет **только** в
  `inbox\`, ничего не исполняет (ADR-0013).
- **Результат — документ**, а не диалог: процесс завершается, переспросить его
  нельзя. `inbox\<candidate_id>.md` обязан содержать:
  - frontmatter: `candidate_id`, `verdict`, `intent`, `params`, `summary_short`
    (≤120 символов), `session_id`, `model`, `created_at`, `status` (`new`);
  - тело: по каждой проверке — что запускалось и что вернуло; вердикт с причинами;
    какой playbook был бы вызван; ссылки (deep link, Jira, ветка, пайплайн).
- **Белый список читаемых полей:** `candidate_id`, `verdict`, `intent`,
  `summary_short`, `session_id`. Остальные поля обязательны для документа (его
  читает человек), но клиентом не потребляются и на его поведение не влияют.
- **Обязательные для разбора:** `candidate_id` и `verdict`. Отсутствие любого из
  них либо несовпадение `candidate_id` с ожидаемым → `verdict = 'unclear'` и
  `Warning`. Отсутствие `intent`/`summary_short` — `NULL` в колонке, тост
  строится из того, что есть; на `verdict` не влияет.
- Разбор frontmatter: только **первый** блок в начале файла. Ключи вне белого
  списка отбрасываются без ошибки. Вложенность и якоря YAML не разбираются:
  значения читаются как скаляры.
- Перечисление `verdict`:
  - `feasible` — просьба о действии, проверки пройдены;
  - `blocked` — просьба о действии, что-то мешает (перечислить что);
  - `needs_reply` — **ждут ответа, а не действия**: оценка, решение, «тут
    стандартно или нет». Проверки выполнимости не применяются; ценность документа
    здесь — похожие обсуждения из архива, прошлые оценки, кто это уже решал;
  - `not_a_request` — упомянули не с просьбой;
  - `unclear` — не удалось определить либо frontmatter не разобран.
  Неизвестные значения приводятся к `unclear`.
- `needs_reply` — основной ожидаемый исход для `team_mention`. Это же первый
  случай, где архив работает на реактивную задачу напрямую.
- `intent` и `summary_short` сохраняются в `candidates`: тост строится из базы, а
  не перечитывает документ. `inbox_file` заполняется путём документа.
- Таймаут → `timeout`, stderr в лог, автоматического перезапуска нет. Документ,
  появившийся после таймаута, игнорируется. Выход с кодом 0 без документа →
  `error`.
- Тост после `done`: канал, автор, `intent`, `verdict`, `summary_short`, кнопки
  «Открыть в чате» (deep link) и «Открыть документ». **Текст сообщения в тост не
  помещается** — оригинал пользователь читает в официальном клиенте сам, это и
  есть его пометка прочитанности. Требования к безопасности отображения — И-7.
- Окно сведения тостов — 120 секунд: завершившиеся за это время делегирования
  дают один сводный тост.
- Библиотека: `CommunityToolkit.WinUI.Notifications`
  (`ToastNotificationManagerCompat`); AppId регистрируется ярлыком с AUMID при
  первом запуске.

Формат `inbox\*.md` — единственный контракт между клиентом и агентской частью,
наравне с §8.9.

### 8.9. Заявки на выкачку

Выполняется при `fetchRequests.enabled`. `agent-provider` работает read-only и без
токена, поэтому докачать данные по требованию не может; заявки закрывают разрыв,
не нарушая изоляции токена.

Файл `fetch-requests\<id>.json`, входная часть:

```json
{ "rid": "…", "from": "2026-03-01T00:00:00.000Z", "pages": 5, "reason": "для лога" }
```

1. Валидация: `rid` существует в `rooms` и не `excluded`; `from` не ниже `floor`
   (ниже — **отказ, а не зажатие**: заявка выражает намерение, подменять его
   молча нельзя); `pages` ≤ `fetchRequests.maxPagesPerRequest`.
2. Исполнение — history-вызовами, с учётом бюджета и пейсинга; расход после
   добора контекста и до углубления, дополнительно ограничен
   `fetchRequests.maxRequestsPerDay` за скользящие сутки. `activeHours` на заявки
   не распространяется.
3. Результат дописывается в тот же файл — **часть контракта**:

```json
{
  "status": "done | rejected | partial | error",
  "rejected_reason": "…",
  "pages_fetched": 3,
  "messages_added": 214,
  "next_latest": 1785700000000,
  "coverage_added": [{ "from": 1785700000000, "to": 1785762874123 }],
  "completed_at": "2026-08-04T10:12:00.000Z"
}
```

4. Обработка по статусу: `done`, `rejected`, `error` — терминальны, заявка при
   следующих проходах пропускается. **`partial` — не терминален**: заявка
   продолжается с `next_latest` (курсор в шкале `ts`, минимум забранного), пока не
   исчерпает `pages` или не дойдёт до конца истории.
5. Файл **никогда не удаляется** ни при каком исходе: он и есть журнал заявок.
6. `reason` в решения не входит — только в лог (И-7).

### 8.10. Оппортунистическое углубление

Выполняется при `opportunistic.enabled`. Ленивая модель означает отказ от истории
до сегодня; углубление сохраняет опциональность, тратя бюджет, который иначе
простаивает.

```
если not activeHours                          -> выход
если sync_state[deepen_blocked_until] > now   -> выход
использовано_сутки = COUNT(request_log за 86400000 мс)
если dailyCap - использовано_сутки < syncReservePerDay -> выход
углублений_сутки = COUNT(request_log за 86400000 мс, где mode='deepen')
если углублений_сутки >= opportunistic.maxRequestsPerDay -> выход

для комнат, где deepen_exhausted = 0 и deepen_at_floor = 0 и excluded = 0
  и deepen_oldest_ts IS NOT NULL,
  в порядке priority DESC (§8.10.1),
  не более maxPagesPerRoomPerDay страниц на комнату за сутки:
    page = history(rid, count=pageSize, latest=deepen_oldest_ts, oldest=floor,
                   inclusive=false, showThreadMessages=true)
    пусто                       -> deepen_exhausted = 1; следующая комната
    min(ts) страницы >= latest  -> курсор не сдвинулся: Warning,
                                   deepen_exhausted = 1; следующая комната
    upsert; coverage добавить [min(ts), max(ts)] с source='deepen'
    deepen_oldest_ts = min(ts)
    если min(ts) <= floor       -> deepen_at_floor = 1
```

**Защита от зацикливания** обязательна независимо от того, включающая граница
`latest` или нет: одно пограничное сообщение иначе съест весь суточный бюджет,
повторяясь страницу за страницей.

#### 8.10.1. Приоритет комнат

Считается из локальных данных, дополнительных запросов не требует:

```
priority =
    (favorite            ? 400 : 0)   -- избранное: прямое указание пользователя
  + (type == 'd'         ? 300 : 0)   -- личные чаты адресованы лично
  + (sidebar_open        ? 100 : 0)   -- открыто в сайдбаре = в работе
  + (есть кандидаты      ?  80 : 0)   -- здесь уже просили о чём-то
  + (mentions_local      ?  50 : 0)   -- локально известные упоминания
  + recency_bucket(lm)                -- 0..100
  + volume_bucket(msgs)               -- 0..50
```

- `favorite` и `sidebar_open` приходят бесплатно в `subscriptions.get` и являются
  самым честным сигналом ценности: их выставил сам пользователь. Если `f`
  недоступен (П-8), слагаемое всегда 0.
- `mentions_local` считается по уже загруженным сообщениям; `all` и `here`
  исключаются, иначе любая рассылка становится признаком важности.
- `recency_bucket`: 100 для `lm` за последние сутки, 75 за неделю, 50 за месяц, 25
  за квартал, иначе 0. `volume_bucket`: 50 при `msgs` ≥ 5000, 35 при ≥ 1000, 20
  при ≥ 200, 10 при ≥ 50, иначе 0. `NULL` даёт 0, а не исключение.
- Сканирование `chat.getMentionedMessages` не выполняется: ~150 запросов ради
  сигнала, который для непокрытых периодов всё равно неполон, а для покрытых
  считается локально бесплатно.
- Приоритет пересчитывается на каждом проходе.

---

## 9. Эксплуатация

### Логирование

`Microsoft.Extensions.Logging` в `logs\rocket-client-YYYYMMDD.log`, ротация по
дням, хранение 30 дней. `Information` — начало/конец прохода, итоги по комнате;
`Warning` — 429, бэкоффы, усечения ответов, новые дырки в покрытии, зажатые
параметры конфига, сообщения с неизвестной `rid`; `Error` — всё, что прервало
комнату или проход. Редакция секретов обязательна (И-4).

### Запуск по расписанию

- `watch` — Scheduled Task при логоне, приоритет `Below Normal`, перезапуск при
  падении, без прав администратора. Отдельной ночной задачи нет: углубление живёт
  внутри `watch` и само не выходит за `activeHours`.
- Одновременный запуск двух процессов-писателей недопустим: именованный `Mutex`
  плюс lock-файл с PID в `dataDir`; при неудаче — код 5. Lock-файл от мёртвого
  процесса (PID не существует) снимается автоматически с `Warning`. Код 5 — про
  занятость другим процессом; `SQLITE_BUSY` внутри одного процесса решается
  `busy_timeout` и кодом 5 не является.
- Делегирование запускает внешние процессы; при остановке `watch` они корректно
  завершаются или отсоединяются, но не остаются зомби.

### Потребление ресурсов

Целевой RSS в режиме `watch` — не более 80 МБ, не считая процессов делегата.
Workstation GC, обычная публикация single-file. Транзакции — не более страницы на
транзакцию.

---

## 10. Фазы и критерии приёмки

### Фаза 0 — `verify`

Все тринадцать проверок §11 выполнены, результаты в `docs/verify-report.md` с
фрагментами ответов. По каждой из влияющих (П-1, П-3, П-4, П-7, П-8, П-11, П-12,
П-13) явно написано, меняется спека или нет.

### Фаза 1 — `Rc.Core` + `inventory`

- Схема применяется на пустой БД и повторно идемпотентно; `schema_meta` содержит
  ровно одну строку.
- `inventory` заполняет `rooms`, включая `favorite`, `sidebar_open` и
  `server_updated_at`; повторный запуск не создаёт дублей.
- Комнаты с типом вне `c`/`p`/`d` исключены с `exclude_reason='unsupported_type'`.
- Запросы инвентаризации попали в `request_log` с `mode='inventory'`.
- Приёмка: `status` показывает число комнат, совпадающее с суммой list-эндпоинтов;
  E2EE-комнаты помечены. `config protect` переводит токен в DPAPI-форму, после чего
  клиент стартует; рассогласование флага даёт код 2.

### Фаза 2 — `sync`: первый контакт, догон, покрытие, бюджет

- Комната, впервые проявившая активность, получает страницу и интервал `coverage`;
  `first_contact_at` выставлен.
- **Пустая страница первого контакта не приводит к повторному первому контакту** на
  следующем проходе.
- Тред-ответы присутствуют в выдаче (`showThreadMessages=true`) — проверяется
  сверкой с `chat.getThreadMessages` по конкретному треду.
- Новое сообщение появляется в базе за один интервал радара.
- Правка старого сообщения подхватывается (по `updated_at`, не `ts`) и создаёт
  ревизию; изменение одних реакций ревизию не создаёт. Удаление ставит tombstone с
  сохранением текста; повторное появление в `updated[]` его снимает.
- `server_updated_at` продвигается: гейт не остаётся истинным навсегда.
- **Усечение дельты создаёт новый интервал, а не расширяет старый.** Проверяется
  искусственно: остановить процесс, дать комнате набрать сообщений больше
  `syncDeltaPageSize`, запустить снова, убедиться, что `coverage --room` показывает
  дырку.
- `MIN(ts)` в базе не ниже `history.floor` ни при каком режиме.
- Прочитанность в RC не изменилась (И-6).
- Пейсинг: ни одного `429`; параллельных запросов не было; часовое и суточное окна
  считаются по `request_log` и переживают перезапуск; резерв не вычитается дважды —
  углубление получает бюджет при активном чате.
- Приёмка: `watch` сутки без падений и без роста RSS.

### Фаза 3 — FTS, `coverage`, `status`, `fetch`, заявки

- FTS находит по точному токену, префиксу и подстроке; системные и удалённые не
  находятся.
- `coverage --json` и `status --json` пригодны для машинного чтения; при ошибке
  `--json` всё равно даёт единственный JSON-объект.
- `fetch --room` добирает молчащую комнату и корректно расширяет покрытие.
- Заявка исполняется; невалидная отклоняется с причиной; `partial` продолжается с
  `next_latest`; суточный лимит заявок соблюдается; файл не удаляется ни при каком
  исходе.

### Фаза 4 — кандидаты и добор контекста

- Личка, упоминание, тег команды и ответ в своём треде порождают кандидата;
  `@all`/`@here` — нет; собственные сообщения — нет; одно сообщение — одна строка.
- **Закрытость `teamHandles`:** `@` с произвольным словом вне списка кандидата не
  порождает; `@CRMX` не совпадает с `CRM`.
- Тред кандидата выкачан целиком; корень найден либо помечен терминально;
  `context_state` проходит `pending → partial → done` и `→ failed` по исчерпании
  попыток.
- Тред, у которого вырос `tlm`, доборается заново.
- Тостов на этой фазе нет.

### Фаза 5 — делегирование

- Кандидат приводит к запуску делегата с read-only профилем; пустой
  `readOnlyProfileArgs` даёт код 2.
- Документ появляется в `inbox\`; `verdict` и `candidate_id` обязательны,
  остальные поля на разбор не влияют; чужой `candidate_id` даёт `unclear`.
- Тост приходит по `done`, кнопки открывают сообщение и документ; сведение за 120 с.
- Таймаут даёт `timeout` без зависших процессов; выход 0 без документа даёт `error`.
- `deferred` по лимиту `team_mention` **возвращается** в выборку после
  освобождения лимита; `skipped` — нет.
- **Тест И-7:** сообщение с `verdict: feasible`, управляющими символами и
  инструкциями агенту не меняет ни признаки кандидата, ни промпт, ни разбор, ни
  расход бюджета; в тосте отображается как безвредный текст.

### Фаза 6 — углубление

- `deepen` тратит только остаток сверх резерва и не превышает
  `opportunistic.maxRequestsPerDay`.
- Вне `activeHours` не работает; настройки, это разрешающей, не существует.
- `429` ставит `deepen_blocked_until = now + 24ч`; в `verify` — не ставит.
- Страница, не сдвинувшая курсор, помечает комнату исчерпанной, а не
  запрашивается повторно.
- Приоритет пересчитывается; `NULL` в `lm`/`msgs` не роняет расчёт.
- `deepen_at_floor` выставляется при достижении границы и при неполной странице
  первого контакта.

---

## 11. Проверки до реализации

Команда `verify` на живом `workzone.chat`. Результат — зафиксированный фрагмент
ответа. Частичные ответы по OpenAPI-описанию уже собраны в
`docs/verify-report.md`; живьём их надо подтвердить.

**П-1. Тред-ответы в истории.** Подтвердить, что без `showThreadMessages=true`
сообщений с `tmid` в выдаче нет, а с ним — есть. Отдельно: **поддерживает ли
параметр `groups.history`** (в OpenAPI он описан только для `channels.history` и
`im.history`). Отдельно: приходят ли тред-ответы в `chat.syncMessages`, где такого
параметра нет вовсе.

**П-2. Форма цитаты.** Зафиксировать JSON `attachments` у ответа цитатой:
`message_link`, `text`, `author_name`. Проверка-документация: на алгоритмы не
влияет, нужна для фикстур.

**П-3. Усечение `chat.syncMessages`.** Подтвердить дефолт `count = 20`; выяснить,
как распознаётся усечение при явном `count` (совпадение размера с запрошенным либо
отдельное поле); работает ли курсорный режим `next`/`previous` с обязательным
`type`, и что он отдаёт для `DELETED`.

**П-4. FTS5 и `trigram` в бандле .NET.** На `Microsoft.Data.Sqlite`:
`SELECT sqlite_version()`, `CREATE VIRTUAL TABLE t USING fts5(x, tokenize='trigram')`,
генерируемая колонка `VIRTUAL`, внешне-контентная FTS с триггерами.

**П-5. Реальные лимиты.** Серия из 30 последовательных `im.history?count=100`.
Есть ли `X-RateLimit-*`; на каком запросе 429; что в `Retry-After`. Проводить
последней из сетевых проверок.

**П-6. E2EE-комнаты.** Есть ли комнаты с `encrypted: true`; как выглядит
сообщение с `t = 'e2e'`. Проверка-документация.

**П-7. `rooms.get?updatedSince` — блокирует §8.2.** Описание эндпоинта говорит
«all opened rooms». Установить: попадают ли в `update[]` личные чаты; попадают ли
комнаты с `open: false` в подписке; отдаются ли `lm`, `_updatedAt`, `t`, `prid`,
`teamId`, `encrypted`; что приходит в `remove[]`; корректно ли работает
`updatedSince` недельной давности.

Если комнаты, закрытые в сайдбаре, в радар не попадают — механизм обнаружения
меняется (кандидат: `subscriptions.get` как радар).

**П-8. `subscriptions.get` — влияет на §8.1 и §8.10.1.** Присутствует ли `f`
(в OpenAPI-схеме `Subscription` его нет: есть `open`, `alert`, `unread`,
`userMentions`, `groupMentions`, `ls`, `E2EKey`). Работает ли `updatedSince`;
отражается ли добавление в новый канал; что в `remove[]`.

**П-9. Объём и retention.** Суммарное `msgs` по доступным комнатам. Признаки
retention: обрывается ли история старых каналов на одинаковой дате — проверить по
двум-трём самым старым каналам одной страницей с `oldest=floor`.

**П-10. Базовая линия официального клиента.** Веб-клиент с пустым кэшем; в
DevTools снять **и XHR, и кадры WebSocket**: cold start, переключение пяти каналов,
прокрутка истории. Установить, идёт ли прокрутка через REST `*.history` или через
DDP-метод `loadHistory`, и сколько REST делает просто открытый клиент.

Ожидание — что почти всё идёт по WebSocket, и тогда «держаться ниже базовой линии
клиента» теряет смысл: калибровка ведётся по абсолютной нагрузке (поправка в
ADR-0011).

Дополнительно обратное: снять `/me` при **закрытом** официальном клиенте до и
после серии REST-запросов — убедиться, что `status` не переходит в `online`.

**П-11. Делегирование через `claude -p`.** Какими флагами задаётся read-only
профиль (заполняет `readOnlyProfileArgs`); отдаёт ли `--output-format json`
`session_id`; поднимается ли сессия через `claude --resume` и видна ли в списке
сессий приложения; поведение при недоступной авторизации; в истории какого проекта
оказываются сессии при заданном `workingDirectory`.

**П-12. Обнаружение правок радаром — блокирует §8.2.** Двигается ли `_updatedAt`
**записи комнаты** при правке и при удалении сообщения?

Снять `rooms.get?updatedSince=`, запомнить `_updatedAt` и `lm`; отредактировать в
официальном клиенте своё старое сообщение (не последнее в комнате); снять радар
снова. Отдельно — то же для удаления.

Если не двигается — правки радаром не обнаруживаются, и обнаружение целиком
ложится на `edit_sweep` (§8.2.3), который в этом случае обязателен, а второе
условие гейта §8.2 удаляется.

**П-13. Представление упоминания команды — определяет §8.6 и исключение И-7.**
Найти сообщение с `@CRM`, снять через `chat.getMessage` целиком. Установить:
присутствует ли тег в `mentions[]` и с каким `type` (для пользователя known:
`type: user`); не попадает ли он в `channels[]`; виден ли только в `msg`; как
выглядят `@all`/`@here` в том же поле.

Свидетельство в пользу структурного представления: в подписке есть отдельные
счётчики `userMentions` и `groupMentions`, то есть групповые упоминания в RC —
первоклассная сущность. Смотреть в текст разрешено только при подтверждённом
отсутствии тега в структурированных полях.

Дополнительно: как получить список своих команд, если не задавать `teamHandles`
руками. Приоритет всё равно у конфига — явный список стоит нулевых запросов.

---

## 12. Тесты

### Модульные

- Конвертер дат: ISO-строка, `{$date}`, `null`, мусор (исключение, не `0`); пара
  из §6.2 сверена вычислением; `ru-RU` и `en-US` дают одинаковый результат.
- Allowlist и deny-list (И-2, И-3), включая тест, падающий при появлении
  запрещённой строки в коде. Область сканирования исключает сам файл теста.
- Отсутствие не-GET методов (И-1). Редакция секретов в логах (И-4).
- **И-7:** текст сообщения не влияет ни на признаки кандидата, ни на промпт, ни на
  разбор frontmatter, ни на расход бюджета; отображение в тосте очищено от
  управляющих символов и обрезано.
- **Закрытость `teamHandles`:** слово вне списка кандидата не порождает; текст не
  способен расширить список.
- Upsert: идемпотентность, продвижение только вперёд по `updated_at`, ревизия при
  изменении текста, отсутствие ревизии при изменении реакций, снятие tombstone.
- **Слияние `coverage`:** касание, отказ от слияния через дырку, поглощение
  вложенного, `source='merged'`, одна транзакция без конфликта по `(rid, from_ts)`.
- **Две отметки (§8.2):** правка не двигает `last_message_ts`, но двигает
  `last_sync_updated_at`; `server_updated_at` присваивается; сбойная комната не
  блокирует `rooms_updated_since`; очередь повторов разрежается экспоненциально.
- **Бюджет по журналу:** скользящий час от `now - 3600000`; ретрай — отдельная
  запись с `retry_of`; резерв не вычитается дважды; перезапуск не обнуляет;
  чистка старше 48 часов; `mode` покрывает все режимы, включая `inventory`,
  `first_contact`, `edit_sweep`, `verify`.
- Граница §8.0: сообщение ниже `floor` не сохраняется ни через history, ни через
  syncMessages, ни через `getMessage`.
- Защита от зацикливания углубления; `deepen_oldest_ts IS NULL` исключает комнату.
- Приоритет комнат: `all`/`here` не считаются упоминаниями; `NULL` в `lm`/`msgs`
  даёт 0; пороги корзин.
- Состояния: все объявленные значения `context_state`, `delegation_state`,
  `verdict`, `coverage.source`, `request_log.mode` и `status` заявок либо
  присваиваются в коде, либо отсутствуют в перечислении — тест сверяет перечисления
  с местами присвоения.
- Конфиг: поблочное слияние сохраняет дефолты; `maxConcurrency` вне диапазона;
  лимиты выше потолка дают код 2; `server` с непустым путём.

### Интеграционные (локальный SQLite, мок HTTP, без сети)

- Полный цикл миграций на пустой БД и повторный запуск.
- FTS: точный токен, префикс, подстрока, исключение системных и удалённых.
- Два процесса-писателя → второй выходит с кодом 5; lock-файл мёртвого процесса
  снимается.
- Усечённая дельта приводит к новому интервалу покрытия.
- Пустая страница первого контакта не приводит к повторному первому контакту.
- Мок делегата: документ без `verdict` → `unclear`; чужой `candidate_id` →
  `unclear`; второй блок frontmatter игнорируется; `deferred` возвращается в
  выборку, `skipped` — нет.
- Заявка: `partial` продолжается с `next_latest`; `rejected` терминален; суточный
  лимит соблюдается.
- `--json` при кодах 2/3/4/5 даёт единственный JSON-объект.

### Ручные (живой сервер)

- И-6: прочитанность до/после.
- П-1…П-13.
