# Локальная Ollama для Рассказчика

Руководство для Ubuntu Server 26.04 LTS (amd64), RTX 3060 12 ГБ, 32 ГБ RAM и SATA SSD. Все команды выполняйте на сервере в Bash. Цель проверки — получить русский ответ от Qwen 3.5 9B, подтвердить работу на GPU и освобождение видеопамяти через 10 минут простоя.

Ollama запускается отдельно от BartenderBot. Действующий бот, его файл `.env`, сеть Caddy и данные розыгрышей остаются без изменений. После проверки генерации подключите бота по шагу 8.

## 1. Проверьте окружение

Инструкция рассчитана на **Portainer с окружением Docker Standalone** на сервере `192.168.1.101`. Docker, драйвер NVIDIA и NVIDIA Container Toolkit уже установлены. Стеком управляет Portainer. На хосте нужны только подготовка каталога и диагностика. Не запускайте второй экземпляр через `docker compose up`.

Выполните на сервере Ubuntu через SSH или локальную консоль.

```bash
nvidia-smi
sudo docker run --rm --gpus all ubuntu:26.04 nvidia-smi
findmnt -T /mnt/base/appdata
lsblk -o NAME,TRAN,SIZE,MOUNTPOINTS
df -h /mnt/base/appdata
sudo ufw status
```

Обе команды с `nvidia-smi` должны показать RTX 3060. При первом запуске Docker скачает образ Ubuntu. Если GPU виден только на хосте, проверьте [настройку NVIDIA Container Toolkit для Docker](https://docs.nvidia.com/datacenter/cloud-native/container-toolkit/latest/install-guide.html) до развёртывания. Не перезапускайте Docker во время работы других проектов.

Проверьте, что `/mnt/base/appdata` действительно находится на нужном SATA SSD. [Модель Q4_K_M](https://ollama.com/library/qwen3.5:9b-q4_K_M) занимает около 6,6 ГБ на диске. Оставьте запас для обновлений. Если SSD смонтирован отдельно, укажите его фактический абсолютный путь для `data` и в команде ниже, и в разделе `volumes` стека.

```bash
sudo mkdir -p /mnt/base/appdata/ollama/data
```

## 2. Создайте сеть в Portainer

В окружении сервера откройте **Networks → Add network**. Задайте имя `rimdice-llm`, выберите драйвер `bridge` и нажмите **Create the network**. Оставьте исходящий доступ для скачивания весов. Если сеть уже есть, проверьте её драйвер и подключённые контейнеры.

| Компонент | Настройка |
|---|---|
| Ollama | Только сеть `rimdice-llm`. API доступен по `http://ollama:11434` внутри неё. |
| BartenderBot | При интеграции подключить к `rimdice-llm` и сохранить существующую сеть `proxy`. |
| Caddy | Оставить в `proxy`. В имеющемся Caddyfile маршрута к Ollama нет. Блок локальной страницы `http://192.168.1.101` менять не требуется. |
| UFW и маршрутизатор | Не открывать и не перенаправлять TCP 11434. Для доступа бота не нужны домен, внешний IP или новый сертификат. |

[Локальный API Ollama](https://docs.ollama.com/api/authentication) работает без аутентификации. Подключайте к сети только доверенные контейнеры. Не добавляйте `ports`, режим сети хоста или маршрут Caddy даже при включённом UFW. [Docker может направлять трафик на опубликованные порты в обход правил UFW](https://docs.docker.com/engine/network/packet-filtering-firewalls/#docker-and-ufw).

## 3. Сохраните конфигурацию

Храните файлы рядом с данными сервиса. В Portainer Web editor используется отдельная копия Compose. Правки на диске автоматически в стек не попадают. При каждом изменении обновляйте обе копии.

Создайте `/mnt/base/appdata/ollama/.env` с переменными только для этого стека.

```dotenv
OLLAMA_MODEL=qwen3.5:9b-q4_K_M
OLLAMA_KEEP_ALIVE=10m
OLLAMA_CONTEXT_LENGTH=8192
```

Создайте `/mnt/base/appdata/ollama/compose.yaml`. Для данных используется абсолютный путь на Docker-хосте, поскольку рабочий каталог Portainer может отличаться от каталога с вашей копией файла.

```yaml
services:
  ollama:
    image: ollama/ollama:latest
    container_name: rimdice-ollama
    restart: unless-stopped
    environment:
      OLLAMA_MODEL: "${OLLAMA_MODEL:?}"
      OLLAMA_HOST: "0.0.0.0:11434"
      OLLAMA_NO_CLOUD: "1"
      OLLAMA_KEEP_ALIVE: "${OLLAMA_KEEP_ALIVE:?}"
      OLLAMA_CONTEXT_LENGTH: "${OLLAMA_CONTEXT_LENGTH:?}"
      OLLAMA_NUM_PARALLEL: "1"
      OLLAMA_MAX_LOADED_MODELS: "1"
      OLLAMA_MAX_QUEUE: "5"
    volumes:
      - /mnt/base/appdata/ollama/data:/root/.ollama
    logging:
      driver: local
      options:
        max-size: "10m"
        max-file: "3"
    networks:
      - llm
    deploy:
      resources:
        reservations:
          devices:
            - driver: nvidia
              count: 1
              capabilities: [gpu]

networks:
  llm:
    external: true
    name: rimdice-llm
```

Имя контейнера `rimdice-ollama` задано для команд диагностики. Имя сервиса `ollama` используется в сети Docker. Адрес `0.0.0.0` относится к интерфейсам контейнера. Параметр `OLLAMA_NO_CLOUD` отключает облачные возможности Ollama.

При общении сериями модель загружается по первому запросу и остаётся в памяти 10 минут после последнего. Один одновременный запрос и одна загруженная модель ограничивают расход памяти внутри Ollama. Другие приложения могут конкурировать с ней за VRAM.

## 4. Разверните стек

1. В Portainer выберите окружение сервера → **Stacks → Add stack → Web editor**.
2. Укажите имя стека `rimdice-ollama`. Вставьте содержимое `compose.yaml` из шага 3.
3. В **Environment variables** задайте три переменные из шага 3 вручную или нажмите **Load variables from .env file**, если файл доступен с компьютера, на котором открыт браузер. Не загружайте файл бота с токеном Discord.
4. Нажмите **Deploy the stack**. В **Containers → rimdice-ollama → Logs** проверьте запуск сервера.
5. В карточке контейнера проверьте сеть `rimdice-llm`, путь к данным и отсутствие опубликованных портов. На хосте можно дополнительно выполнить проверку ниже.

```bash
sudo docker port rimdice-ollama
sudo docker network inspect rimdice-llm --format '{{range .Containers}}{{println .Name}}{{end}}'
```

Первая команда должна вернуть пустой вывод. Надпись `11434/tcp` без привязки к адресу хоста допустима. На этом этапе во второй команде ожидается только `rimdice-ollama`. Если обнаружена публикация порта, остановите стек и проверьте Compose.

## 5. Скачайте модель через Portainer

Откройте **Containers → rimdice-ollama → Console**, выберите `/bin/sh` и нажмите **Connect**. Выполните внутри контейнера.

```sh
ollama --version
echo "$OLLAMA_MODEL"
ollama pull "${OLLAMA_MODEL:?}"
ollama list
ollama ps
```

В `list` должна появиться скачанная модель. До первого запроса список `ps` на свежей установке пуст. Переменная `OLLAMA_MODEL` нужна для команд и теста. Ollama сама по ней веса не скачивает и модель для API не выбирает. Клиент передаёт тег в каждом запросе.

## 6. Проверьте ответы через API

Выполните команды в Bash на сервере Ubuntu. Понадобится jq (при отсутствии установите через `sudo apt-get install -y jq`). Запускайте тест, когда другие проекты не нагружают GPU. Временный контейнер curl обращается к Ollama из сети `rimdice-llm`. Сначала скачайте его образ, чтобы время скачивания не попало в замер. В тесте используется короткая инструкция для проверки связи.

```bash
sudo docker pull curlimages/curl:latest
MODEL=$(sudo docker exec rimdice-ollama printenv OLLAMA_MODEL)
set -o pipefail
check_ollama_chat() {
  jq -n --arg model "${MODEL:?Проверьте .env}" '{
    model: $model, stream: false, think: false,
    messages: [
      {role: "system", content: "Ты Рассказчик. Ответь по-русски в двух предложениях."},
      {role: "user", content: "Как подготовить колонию к первой зиме в RimWorld?"}
    ],
    options: {num_predict: 512, temperature: 0.5, top_p: 0.9, repeat_penalty: 1.1}
  }' |
  sudo docker run --rm -i --network rimdice-llm curlimages/curl:latest \
    --silent --show-error --fail-with-body --max-time 90 \
    -H 'Content-Type: application/json' --data-binary @- http://ollama:11434/api/chat |
  jq -e 'if .error then error(.error)
    elif .done and (.message.content | length > 0) then
      {answer: .message.content, reason: .done_reason,
       load_seconds: (.load_duration / 1e9), total_seconds: (.total_duration / 1e9)}
    else error("Нет завершённого ответа") end'
}
check_ollama_chat
check_ollama_chat
sudo docker exec rimdice-ollama ollama ps
nvidia-smi
```

Проверьте результаты.

1. В обоих ответах есть связный русский текст. Значение `reason: length` означает, что генерация достигла лимита токенов. Ограничение в 1000 символов будет отдельно проверять бот.
2. Сравните `load_seconds` и `total_seconds` в двух запросах. При повторном запросе модель обычно уже в памяти. Время на SATA SSD определяйте по фактическому замеру.
3. В `ollama ps` ожидаются `100% GPU`, контекст 8192 и срок выгрузки около 10 минут. В `nvidia-smi` проверьте фактический расход памяти. Размер скачанного файла не равен расходу VRAM.
4. Оставьте сервис без запросов на 11 минут и снова выполните две команды ниже. Модель должна исчезнуть из списка, а занятая ею память освободиться. Другие процессы могут продолжать использовать GPU.

```bash
sudo docker exec rimdice-ollama ollama ps
nvidia-smi
```

Тест наследует контекст и время удержания из настроек сервера. Явное поле `keep_alive` в запросе имеет приоритет над `OLLAMA_KEEP_ALIVE`. При подключении бота сохраняйте одинаковые значения, если задаёте их в обоих местах.

## 7. Управление через Portainer

| Ситуация | Действие |
|---|---|
| Другому проекту нужна видеопамять | После завершения генерации в Console контейнера выполните `ollama stop "${OLLAMA_MODEL:?}"`. Новый запрос загрузит модель снова. |
| Нужно исключить повторную загрузку | В **Stacks → rimdice-ollama** остановите стек. Когда GPU освободится, запустите стек снова. |
| Виден CPU или смешанный режим | Проверьте свободную VRAM и контейнерный тест из шага 1. Освободите GPU, выгрузите модель и повторите шаг 6. Для диагностики можно временно уменьшить контекст до 4096. |
| Истёк тайм-аут 90 секунд | Проверьте **Logs**, загрузку диска и GPU. Повторите тест после освобождения ресурсов. |
| Ошибка соединения | Проверьте состояние контейнера, логи и сеть. Имя `ollama` доступно внутри `rimdice-llm`. |
| Ошибка 503 | Очередь заполнена. Дождитесь окончания генерации. |
| Модель остаётся в памяти | Проверьте, нет ли новых запросов или переопределения `keep_alive` клиентом. |

**Изменение настроек.** Обновите копию `.env` на диске. В **Stacks → rimdice-ollama → Editor → Environment variables** измените соответствующие переменные и нажмите **Update the stack**. После изменения контекста или времени удержания повторите шаг 6.

**Смена модели.** Измените `OLLAMA_MODEL` указанным выше способом, заново откройте Console и повторите шаги 5–6. Проверьте поддержку `think: false`, качество русского текста и расход памяти. После интеграции укажите тот же тег в настройках стека бота. Для возврата выберите прежний тег, если его веса сохранены.

**Обновление и откат.** Перед обновлением сохраните текущий идентификатор образа на сервере.

```bash
sudo docker image inspect "$(sudo docker inspect -f '{{.Image}}' rimdice-ollama)" --format '{{json .RepoDigests}}'
```

В окно обслуживания обновите стек через **Editor** с повторной загрузкой образа и выполните шаг 6. При проблемах укажите сохранённое значение `ollama/ollama@sha256:…` в поле `image` в файле и редакторе и обновите стек. Веса остаются в каталоге `data`.

## 8. Подключите бота в Portainer

Для этого шага нужен образ BartenderBot, собранный из версии с чатом. Проверьте тег в `BARTENDERBOT_IMAGE` перед обновлением. Локальный коммит сам по себе не обновляет образ в реестре.

1. В Discord Developer Portal включите **Bot → Privileged Gateway Intents → Message Content Intent**. На сервере проверьте права **View Channel**, **Read Message History**, **Send Messages** и в ветках **Send Messages in Threads**. Для картинок нужен **Attach Files**. Управляйте доступом через права Discord. Списки каналов розыгрышей и превью чат не ограничивают.
2. Предупредите участников, что в доступных каналах до 20 последних реплик временно учитываются в диалоге, включая сообщения без упоминания бота.
3. Подготовьте каталог на сервере. Перенесите приватный файл `prompts/storyteller.txt` с рабочего компьютера в него по доверенному каналу. После клонирования репозитория этого файла не будет. Сохраните отдельную резервную копию. Не добавляйте секреты в промпт.

```bash
sudo mkdir -p /mnt/base/appdata/bartenderbot/prompts
```

4. Проверьте права от имени пользователя образа. Ниже вместо ссылки на образ укажите тот же тег, что в стеке. Команда не выводит содержимое файла.

```bash
IMAGE=ghcr.io/onecodeunit/bartenderbot:latest
sudo docker run --rm --network none --entrypoint /bin/sh \
  -v /mnt/base/appdata/bartenderbot/prompts:/app/prompts:ro "$IMAGE" \
  -c 'test -r /app/prompts/storyteller.txt && test -s /app/prompts/storyteller.txt && echo OK'
```

Если нет `OK`, проверьте права чтения файла и прохода в каталог для UID контейнера. Владелец сервера может узнать UID командой `sudo docker run --rm --network none --entrypoint id "$IMAGE" -u`.

5. Сохраните [portainer-chat.yaml](../portainer-chat.yaml) в `/mnt/base/appdata/bartenderbot/`. В Portainer откройте **Stacks → существующий стек бота → Editor**. Сохраните копию старой конфигурации и перенесите изменения из шаблона. Для новой установки используйте **Add stack → Web editor**. Не создавайте второй экземпляр с тем же токеном. Сохраните имя действующего стека, текущий том розыгрышей и индивидуальные настройки.
6. В **Environment variables** сохраните `DISCORD_TOKEN`, `DISCORD_GUILD_ID`, `DISCORD_CHANNEL_IDS`, настройки превью и образа. Добавьте переменные из блока ниже. В [Portainer Standalone](https://docs.portainer.io/user/docker/stacks/add) файл `stack.env` формируется из переменных этого стека. Переменные стека Ollama сюда автоматически не переносятся.

```dotenv
LLM_ENABLED=true
DISCORD_BOT_NICKNAME=RimDice
OLLAMA_BASE_URL=http://ollama:11434
OLLAMA_MODEL=qwen3.5:9b-q4_K_M
LLM_SYSTEM_PROMPT_PATH=/app/prompts/storyteller.txt
LLM_HISTORY_LIMIT=20
LLM_HISTORY_TTL_MINUTES=10
LLM_MAX_INPUT_LENGTH=1000
LLM_MAX_OUTPUT_LENGTH=1000
LLM_USER_COOLDOWN_SECONDS=10
LLM_REQUEST_TIMEOUT_SECONDS=90
```

Ник задаётся без @. Для автоматической смены на этом сервере требуется **Change Nickname**. Оставьте переменную пустой для ручного управления. При смене ника бот продолжит узнавать упоминания по ID. Изменение ника независимо от флага чата.

7. Нажмите **Update the stack** или **Deploy the stack**. В **Logs** проверьте подключение к Discord. В сети `rimdice-llm` должны быть бот и Ollama. Только бот остаётся также в `proxy`. Не меняйте Caddy и UFW.
8. Выберите бота в списке упоминаний и спросите «Как пережить первую зиму?». Через **Ответить** уточните «А если нет электричества?». Оба ответа должны быть привязаны к вопросам. Проверьте также канал вне списка превью. Для оценки контекста сравните количество входных токенов в журнале бота с окном 8192 и запасом под 512 токенов ответа. При длинной истории клиент может исключить старые реплики и сократить описания работ.

**Изменение промпта.** Замените текстовый файл в каталоге сервера и перезапустите контейнер бота. Файл читается при старте. При включённом чате пустой или недоступный промпт вызывает ошибку конфигурации до входа в Discord.

**Отключение и откат.** Задайте `LLM_ENABLED=false`, обновите стек и проверьте розыгрыши и превью. Для полного отключения сети или возврата к предыдущему образу восстановите сохранённую конфигурацию стека с прежним томом. Базовый [docker-compose.yaml](../docker-compose.yaml) рассчитан на обычный Compose с локальным файлом `.env` и не требует сети Ollama. Не удаляйте том розыгрышей.

## Справочные материалы

- Portainer — [создание сети](https://docs.portainer.io/user/docker/networks/add), [развёртывание стека](https://docs.portainer.io/user/docker/stacks/add), [изменение стека](https://docs.portainer.io/user/docker/stacks/edit)
- [Ollama в Docker](https://docs.ollama.com/docker) и [доступ к GPU в Compose](https://docs.docker.com/compose/how-tos/gpu-support/)
- [Параметры работы Ollama, управление памятью и очередями](https://docs.ollama.com/faq)
- [Формат запросов и метрики API чата](https://docs.ollama.com/api/chat)
