# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

Отвечай пользователю на русском.

## Язык в коде

- **В коде нет русского текста.** Комментарии, XML-doc, сообщения логов и исключений, тексты ProblemDetails, имена и описания тестов, комментарии в Dockerfile/compose/CI — на английском.
- **Тексты интерфейса — только в файлах локали** (`web/src/i18n/ru.json`), в коде — по ключу: `t.nav.lessons`. Тесты тоже берут строки из `t`, а не пишут их литералами.
- Русский допустим в документации (`*.md`), в учебном контенте (`content/`) и в промптах агентов/Claude.
- Польский в коде — только как данные (название приложения «JużMówię», примеры в тестах).

## Статус проекта

Есть каркас (API с health/version/OpenAPI/логами/трассировкой, React-клиент, Docker, compose, CI) и фичи волны 1: **уроки** (Mianownik, Dopełniacz, Biernik), **шпаргалка** с поиском формы и печатью A4, **задания** (закрытые форматы и перевод; сессия из 10, итог, повтор ошибок, прогресс в IndexedDB с экспортом/импортом), **Claude** (проверка перевода, «Объясни подробнее» потоком по запросу, кэш ответов в Postgres). **Мои ошибки** (ошибки по урокам, исправленные отдельно, повтор в один клик). Волна 1 собрана, включая Claude CLI внутри Docker-образа. Дизайн согласован в макетах (Artifact «Polish App — направления дизайна», страница «Раунд 5 · коллаж»). Пометка «план» — то, чего в коде ещё нет; при реализации убирай её.

## Команды

```powershell
# Разработка: два процесса (или preview «api» и «web» из .claude/launch.json)
dotnet run --project src/Api          # API на http://127.0.0.1:5080, Scalar: /scalar
npm run dev --prefix web              # клиент на http://127.0.0.1:5173, /api и /health проксируются на 5080

# Бэкенд
dotnet build                          # заодно перегенерирует web/openapi.json
dotnet test                           # xUnit v3 на Microsoft.Testing.Platform (см. global.json)
dotnet test --project tests/Api.Tests -- --filter-method "*Version*"   # один тест (тесты кэша поднимают Postgres через Docker)
dotnet run --project src/Api -- --Claude:UseFake=true                # без Claude CLI: фейковые ответы
dotnet tool run dotnet-ef migrations add <Имя> --project src/Api --output-dir Features/Claude/Migrations

# Клиент (из web/)
npm run lint                          # oxlint
npm test                              # vitest run
npx vitest run src/app/AppLayout.test.tsx -t "unavailable"            # один тест
npm run api:generate                  # Orval: клиент и Zod-схемы из openapi.json (после dotnet build)
npm run build

# Собранное приложение + Aspire Dashboard
docker compose up --build             # приложение: http://127.0.0.1:8480 (APP_PORT), дашборд: http://127.0.0.1:18888
```

Порт 8080 на машине автора занят другим проектом — поэтому compose публикует 8480.

## Что это

Локальное веб-приложение для изучения польского языка, интерфейс на русском, уровень **A1–A2**. Разделы: **Уроки**, **Задания**, **Шпаргалка**, **Мои ошибки**. Приложение обращается к локальному **Claude CLI** пользователя (месячная подписка, API-ключа нет). Цель проекта для автора — практика .NET-бэкенда и инфраструктуры (Docker, CI/CD).

## Стек

- **Backend:** ASP.NET Core **.NET 10 (LTS)** Minimal API, организация по фичам (`Features/<Фича>/<Фича>Endpoints.cs` с extension-методом `Map…Endpoints`). ProblemDetails, OpenAPI + Scalar (только Development), Serilog, OpenTelemetry (OTLP включается переменной `OTEL_EXPORTER_OTLP_ENDPOINT`). FluentValidation — план. Слушает только `127.0.0.1`.
  - Пакеты — централизованно в `Directory.Packages.props`. `Microsoft.AspNetCore.*` держим на 10.x: версии 11.x требуют net11.0.
  - `Directory.Build.props`: `TreatWarningsAsErrors`, анализаторы `latest-recommended`.
  - Неизвестный `/api/*` отдаёт 404 ProblemDetails; остальные пути — `index.html` клиента (SPA fallback).
- **Frontend:** React 19 + Vite + TypeScript, Tailwind v4 (токены дизайна в `web/src/index.css` → `@theme`), React Router, TanStack Query, oxlint, Vitest + Testing Library. TS-клиент (хуки TanStack Query) и Zod-схемы генерирует Orval из `web/openapi.json` в `web/src/shared/api/generated/` — руками не правится. Контракт меняется так: правка C# → `dotnet build` → `npm run api:generate` → коммит обоих файлов; CI падает, если они устарели.
- **Хранилище:**
  - Пользовательское состояние (прогресс, ошибки, результаты сессий, позже — интервальное повторение) — **на клиенте** (IndexedDB), с экспортом/импортом JSON. Сервер пользовательских данных не хранит.
  - На сервере — только то, что не относится к пользователю: кэш ответов Claude (PostgreSQL + EF Core, таблица `claude_cache`, миграции применяются при старте; без строки подключения `ConnectionStrings:Cache` — кэш в памяти). Сгенерированные задания — план.
- **Тесты:** xUnit v3 + WebApplicationFactory (`ApiFactory` включает фейковый Claude), Testcontainers (настоящий Postgres в Docker для кэша). Playwright — план.
- **Инфраструктура:**
  - `Dockerfile` — стадии: node собирает `web/dist` → sdk публикует API, кладя клиент в `wwwroot` → официальный установщик ставит Claude Code CLI закреплённой версии (`ARG CLAUDE_CODE_VERSION`) → aspnet-рантайм (Ubuntu), пользователь `$APP_UID`, CLI в `/usr/local/bin/claude`, автообновление выключено. Токена в образе нет.
  - `compose.yaml` — api + Postgres (кэш Claude, порт наружу не публикуется) + Aspire Dashboard.
  - `.github/workflows/ci.yml` — jobs `api`, `web`, `image`; образ публикуется в GHCR только при push в main.
  - Dependabot — nuget, npm, actions, docker. release-please — план.

## Архитектура

```
content/              уроки, шпаргалка (формат — content/README.md), банк заданий exercises/<урок>.yaml, промпты Claude prompts/*.md
src/Api/
  Features/AppInfo/   GET /api/version
  Features/Content/   общий разбор Markdown в разделы и блоки, ошибки контента
  Features/Lessons/   урок (front-matter), каталог курса, GET /api/lessons[/{slug}]
  Features/CheatSheet/ шпаргалка, индекс форм по ячейкам таблиц, GET /api/cheatsheet[/search?q=]
  Features/Exercises/ банк заданий, сессия, проверка (POST /{id}/check), «подробнее» (GET /{id}/explanation, SSE, из кэша для той же ошибки)
  Features/Claude/    IClaudeClient: ClaudeCliClient и FakeClaudeClient; промпты, кэш (память или Postgres), health check CLI
  Infrastructure/     логи, трассировка, health (/health/live, /health/ready)
tests/Api.Tests/      тесты API: парсер, каталог, эндпоинты (на настоящем content/)
web/src/
  app/                роутер и общий layout (шапка с разделами)
  features/content/   рендер блоков (общий для уроков и шпаргалки)
  features/lessons/   навигация по курсу
  features/cheatsheet/ поиск формы и оглавление листа
  features/exercises/ карточка задания, сессия, итог
  shared/storage/     IndexedDB: сессии, история, ошибки; экспорт/импорт JSON
  pages/              страницы разделов: уроки, шпаргалка, задания, мои ошибки
  shared/api/         fetcher + generated/ (Orval)
```

- **Браузер никогда не вызывает Claude напрямую.** CLI запускает только сервер, вся работа с ним — в одном модуле (`IClaudeClient` / `ClaudeCliClient`, фейк для CI).
- **Задания — discriminated union по `type`** (`fill-gap`, `multiple-choice`, `declension-table`, `translation`, `find-error`). Новый формат = ветка схемы + рендерер на клиенте + (опционально) промпт генерации. Статические и сгенерированные задания проходят одну валидацию.
- **Проверка ответов:** закрытые форматы — детерминированно на сервере, без Claude; ответы в браузер не уходят. Регистр, пробелы, запятые и финальная точка не важны (`PolishText.AnswerKey`, тот же ключ — для кэша Claude). Диакритика важна: ответ, отличающийся только ею, получает «почти» со списком перепутанных букв — без Claude, в том числе в переводах. Типовые ошибки (`mistakes` в банке) объясняются заранее написанным пояснением, тоже без Claude; генерируя задания, сразу пиши к ним типовые ошибки. Claude — для свободных ответов (перевод) и только по кнопке «Объясни подробнее»: неверный ответ в закрытом задании сам по себе показывает лишь правильный ответ и пояснение из банка. Объяснение одной и той же ошибки (задание + нормализованный ответ + версия промпта) генерируется один раз и дальше отдаётся из кэша всем. Ответ Claude — JSON по схеме; невалидный ответ = ошибка, а не показ «как есть».
- **Контент грузится из файлов при старте**, не из БД. Сервер разбирает Markdown в типизированные блоки (discriminated union по `type`), клиент только рендерит. Любая ошибка формата останавливает запуск с файлом и строкой; неизвестная разметка — ошибка, а не «как есть».

## Набор фич

**Волна 1 (MVP):** уроки из Markdown; шпаргалка с поиском формы и печатью A4; задания закрытого типа; сессия из 10 заданий с итогом; Claude (проверка перевода, «Объясни подробнее» потоком); «Мои ошибки».

**Волна 2:** интервальное повторение (FSRS); фоновая генерация заданий Claude с кэшем; «Спросить Claude» о форме слова; озвучка через Web Speech API (pl-PL); статистика.

**Волна 3:** личный словарь, ролевые диалоги с Claude, разбор вставленного текста, деплой на VPS с аутентификацией.

## Claude CLI

- Вызов: `claude -p --output-format json --json-schema "<schema>" --system-prompt ... --tools "" --model haiku --no-session-persistence`, промпт — через stdin. Для потока: `--output-format stream-json --verbose --include-partial-messages` → SSE (`TypedResults.ServerSentEvents`). Схемы — из C#-записей через `JsonSchemaExporter`.
- Запуск в пустом временном каталоге, без инструментов и MCP; `SemaphoreSlim` на число параллельных вызовов, `CancellationToken` с таймаутом, `Process.Kill(entireProcessTree: true)`.
- **Не задавай `ANTHROPIC_API_KEY`** — иначе CLI перейдёт на оплату по API. `--bare` не использовать (игнорирует OAuth). В Docker — `CLAUDE_CODE_OAUTH_TOKEN` из `claude setup-token` (токен подписки, ~1 год) в `.env` (шаблон — `.env.example`); compose передаёт его в контейнер. Токен — доступ к подписке: только в `.env`, не в образ, репозиторий или секреты CI.
- Windows: запускай `claude.exe` по полному пути, а не `claude.cmd`.
- Health check — `claude --version` (статус Degraded, а не Unhealthy: уроки и закрытые задания работают без Claude). Авторизацию он не проверяет: истёкшая сессия видна как 503 на первом запросе. Войти: `claude` → `/login`.
- Промпты — в `content/prompts/*.md` (проверяет `polish-content-reviewer`), в `{{exercise}}` сервер подставляет описание задания с темой урока и пройденными уроками. Ответы кэшируются по заданию, ответу и версии промпта.
- Ошибка Claude → 503 ProblemDetails с полем `failure`; в SSE — событие `error`. Фейк: `Claude:UseFake=true` (тесты, CI).

## Контент

- Уроки пишет Claude; **каждый новый или изменённый файл в `content/` проверяет агент `polish-content-reviewer`** (`.claude/agents/`) до коммита. Правки по его отчёту — до вердикта «можно публиковать».
- Задания к уроку составляет агент `polish-exercise-writer` (`.claude/agents/`): критерии там же — один верный ответ, только пройденные формы, типовые ошибки сразу, баланс типов. Затем банк проверяет `polish-content-reviewer`.
- Польский с диакритикой (ą ć ę ł ń ó ś ź ż), все файлы в UTF-8. Пояснения на русском, примеры на польском с переводом.
- Тенденции не подаются как правила; в примерах нет непройденных форм без пометки.

## Дизайн

Бумажный коллаж (макеты «Раунд 5 · коллаж»; исходная основа — «польский плакат × журнал» из `style_doc.txt`):
- Цвета: бумага `#F4EFE6`, крафт `#E4D9C4` (скотч, плашки), чернила `#181818`, приглушённый `#57534E`, вермильон `#D9381E` (мелкий текст и цветные блоки с текстом — `#B42C16`), кобальт `#1D4ED8` (окончания), охра `#D97706` и шалфей `#8FA596` — только декор.
- Шрифты: Rubik (заголовки, капс, 500/700/900), Lora (текст), Caveat — только редкие пометки и не для польских форм.
- Контент лежит прямо на бумаге: без карточек, рамок и теней, строки и разделы разделяет воздух. Оставшиеся линии (разделитель колонок, линия ответа, линия под шапкой таблицы, контур кнопки) нарисованы от руки — SVG-штрихи из `index.css` (`btn-pen`, `pen-under`, `pen-edge-r`/`pen-edge-b`, `--pen-line*`), а не CSS-рамки. Коллаж — `tape` (крафтовый скотч: текущий пункт списка, исходная форма, плашки) и `torn` (рваный лист: блок «Практика»).
- Кнопки: основное действие — `btn-pen font-bold`, остальные — `btn-pen`; второстепенное («Не знаю», «Объясни подробнее», «← К уроку») — текст (`btn-quiet`/`kicker`), а не ещё одна кнопка.
- Раскладка: слева навигация (выход + содержание/список заданий), справа одна колонка для чтения (≈880px). Разделы нумерованы, пометки «↳» приглушённые и внутри своих разделов. Шпаргалки — в один столбец, рядом только связанные для сравнения. Прогресс сессии — только в списке заданий слева (✓ ≈ – ✕, все приглушённые; итог сессии — с тем же списком); прогресса по урокам нет. План урока — в левой колонке под текущим уроком, шапка урока — одна колонка.
- Красный — только вердикт «неверно» и зачёркнутый ответ; фокус и наведение рисуются чернилами (толще штрих). Исправление показывается один раз, в предложении: в «почти» подсвечены перепутанные буквы, в переводе — только отличающиеся слова.
- Компактно: H1 урока 60px, прочие H1 36px, H2 22px, кнопки 44px, отступ между разделами 56px. Обратная связь по заданию — на месте, под заданием.
- Доступность: видимый `:focus-visible`, `<del>/<ins>` для исправлений, `role="status"` для вердикта, цвет не единственный носитель смысла. До 768px левая колонка сворачивается.
