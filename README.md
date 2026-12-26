# Infocal

Инфраструктура событий Гомеля: расписания массовых катаний на коньках, квизов и других
активностей собираются с внешних источников и отдаются как JSON API, HTML-страницы и
iCalendar-подписки.

Прод: **[infocal.popov.by](https://infocal.popov.by)**

## Возможности

- **Календарь событий** — SQLite + EF Core, отдаёт `.ics`-подписки с фильтрами по городу,
  категории и типу события.
- **Автоматический сбор расписаний** — Quartz-джобы парсят сайты и VK-группы, дедуплицируют
  анонсы и синхронизируют события с календарём.
- **Админка** — веб-интерфейс для просмотра и управления событиями.

## Архитектура

| Проект | Тип | Роль |
| --- | --- | --- |
| `src/Infocal.Calendar` | Minimal API | Хранилище и API событий, SQLite + EF Core, отдаёт `.ics` |
| `src/Infocal.Scraper` | Worker + Quartz | Парсит источники по расписанию, пушит события в Calendar |
| `src/Infocal.Admin` | Minimal API | HTML-админка, проксирует запросы в Calendar |
| `src/Infocal.Contracts` | Библиотека | Общие DTO и контракты между сервисами |

```text
  ┌─────────────┐  HTTP   ┌──────────────┐
  │   Scraper   │────────▶│   Calendar   │◀─────── Admin
  └─────────────┘         │   SQLite     │
        │                 └──────┬───────┘
   внешние сайты / VK             │
                            .ics / JSON для
                              подписчиков
```

Calendar — единственный сервис, который пишет в БД. Scraper и Admin общаются с ним по HTTP
(`CalendarApi:BaseUrl`, прод — `http://calendar`). Запись защищена заголовком `X-Api-Key`
(значение `INFOCAL_API_KEY` из `.secret`; дефолт `dev-key-change-me` годится только локально).

Стек: .NET 11, EF Core 11 + SQLite, Ical.Net, HtmlAgilityPack, Quartz, Docker Compose.

## Публичные маршруты

Публичные URL — стабильный контракт: на них подписаны календари пользователей.

```text
GET  /                              HTML-страница со ссылками на календари
GET  /calendar.ics                  все события
GET  /calendar/{**rest}.ics         фильтры путём: city/…, category/…, type/…, комбинации
GET  /events?category=&city=&type=  JSON-выборка
GET  /health                        healthcheck (проверяет доступность БД)
POST /events                        создать/обновить события (требует X-Api-Key)
DELETE /events/by-source?sourceUrl= удалить события источника (требует X-Api-Key)
```

## Источники расписаний

| Джоб | Источник | Особенности |
| --- | --- | --- |
| `GomelMassSkatingJob` | Массовые катания | Агрессивный и ленивый cron из `ScrapeSchedule:*` |
| `WowQuizJob` | ВАУ КВИЗ | VK |
| `MozgoBoynyaJob` | Мозгобойня | VK |
| `SmuziQuizJob` | Смузи | Каталог сайта (Tilda-магазин), без LLM |
| `UmaparkQuizJob` | УмаПарк | Текст постов VK, без Vision |
| `VkImageScheduleJob` | Афиши-картинки VK | Vision (DeepSeek) для распознавания, ежедневно в 9:00 |

Все джобы принудительно триггерятся при старте воркера. Анонсы одной и той же игры из VK
объединяются в одно событие на дату-время (`VkScheduleDedup.Merge`).

Повторный парсинг защищён уникальным индексом `(SourceUrl, Start)`: перед вставкой источник
удаляет свои старые записи через `DELETE /events/by-source`.

## Быстрый старт

Нужен [.NET SDK 11](https://dotnet.microsoft.com/) (`global.json`) и Docker.

### Локально

```bash
# 1. Конфигурация: создайте .secret (в git не попадает) с ключами:
#    INFOCAL_API_KEY=…, VkApi__Token=…, Vision__ApiKey=…

# 2. Calendar
dotnet run --project src/Infocal.Calendar    # http://localhost:5223

# 3. Admin (в другом терминале)
dotnet run --project src/Infocal.Admin       # http://localhost:5037

# 4. Scraper (по желанию; джобы стартуют сразу)
dotnet run --project src/Infocal.Scraper
```

### Docker Compose

```bash
docker compose up -d --build     # calendar :5253, admin :5254
```

`docker-compose.yml` описывает сервисы и healthcheck, `docker-compose.override.yml` —
локальный конфиг (`.secret`, `env_file`), `docker-compose.traefik.yml` — прод-маршрутизацию.

### Проверка одного источника

Не запускайте Scraper по всем источникам ради проверки: это удары по чужим сайтам и платные
вызовы Vision. Используйте гейт:

```bash
ScrapeSchedule__OnlyJobs=SmuziQuizJob dotnet run --project src/Infocal.Scraper
```

Пустое значение = все джобы.

## Сборка образов

GitHub Actions (`.github/workflows/docker.yml`) собирает и пушит образы в GHCR на каждый пуш
в `master`, тег `v*` и по ручному запуску:

```text
ghcr.io/popov1024/infocal/calendar
ghcr.io/popov1024/infocal/scraper
ghcr.io/popov1024/infocal/admin
```

Теги: `latest` (default-ветка), имя ветки, `sha-<commit>`, версия для тегов `v*`.
На pull request образы только собираются, без пуша.

## Деплой на сервер

Деплой автоматизирован через **self-hosted runner** на домашнем сервере: после сборки и
пуша образов в GHCR job `deploy` выполняется уже на сервере, обновляет репозиторий в
`/opt/infocal` и перезапускает сервисы. Входящие порты и SSH не нужны — runner сам ходит
в GitHub по HTTPS.

### Настройка runner'а (один раз)

На сервере из каталога проекта:

```bash
# токен регистрации: GitHub → Settings → Actions → Runners → New self-hosted runner
./scripts/setup-runner.sh <REGISTRATION_TOKEN>
```

Скрипт скачивает runner нужной версии под ОС/архитектуру, регистрирует его с меткой
`infocal-deploy`, ставит системный сервис и при необходимости добавляет пользователя в
группу `docker`.

Требования: пользователь runner'а — владелец `/opt/infocal` (или репозиторий доступен ему
по SSH/HTTPS для `git fetch`) и имеет доступ к Docker без sudo.

### Что делает deploy

Job `deploy` (ветка `master`, ручной запуск) выполняет в `/opt/infocal`:

```bash
git fetch origin master && git reset --hard origin/master
docker compose -f docker-compose.yml -f docker-compose.traefik.yml \
  -f docker-compose.override.yml pull
docker compose -f docker-compose.yml -f docker-compose.traefik.yml \
  -f docker-compose.override.yml up -d --no-build
```

`.secret` подключается как `env_file` и в git не попадает. На PR деплой не запускается.

### Вручную

```bash
git pull && docker compose -f docker-compose.yml -f docker-compose.traefik.yml \
  -f docker-compose.override.yml pull
sudo docker compose -f docker-compose.yml -f docker-compose.traefik.yml \
  -f docker-compose.override.yml up -d --no-build
```

Для фиксированной версии замените `latest` на `sha-<коммит>`.

## Разработка

```bash
dotnet build Infocal.slnx     # единственная проверка; тестовых проектов нет
```

- Тестовых проектов нет: валидация — сборка без warnings плюс ручной прогон сценария.
- Схема БД создаётся `EnsureCreatedAsync()`, миграций нет; `DbSchema.UpgradeAsync` доводит
  индексы существующей БД.
- Конвенции: файловая область видимости namespace, primary constructors, collection
  expressions, комментарии и пользовательские строки — по-русски, коммиты — conventional
  commits (`feat(scraper): …`).
- Секреты из `.secret` не читать, не логировать и не коммитить.
