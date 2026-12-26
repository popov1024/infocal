#!/usr/bin/env bash
# Установка self-hosted GitHub Actions runner для деплоя Infocal.
# Использование: ./scripts/setup-runner.sh <REGISTRATION_TOKEN>
# Токен: GitHub → Settings → Actions → Runners → New self-hosted runner
#        (или: gh api -X POST repos/popov1024/infocal/actions/runners/registration-token --jq .token)
set -euo pipefail

if [ "${EUID}" -eq 0 ]; then
  echo "Не запускайте скрипт через sudo: config.sh отказывается работать от root." >&2
  echo "Запустите от обычного пользователя: ./scripts/setup-runner.sh <TOKEN>" >&2
  exit 1
fi

TOKEN="${1:?Укажите registration token}"
REPO_URL="${REPO_URL:-https://github.com/popov1024/infocal}"
RUNNER_NAME="${RUNNER_NAME:-infocal-server}"
RUNNER_LABELS="${RUNNER_LABELS:-infocal-deploy}"
RUNNER_DIR="${RUNNER_DIR:-$HOME/actions-runner}"

case "$(uname -s)" in
  Linux) OS="linux" ;;
  Darwin) OS="osx" ;;
  *) echo "Неподдерживаемая ОС: $(uname -s)" >&2; exit 1 ;;
esac

case "$(uname -m)" in
  x86_64|amd64) ARCH="x64" ;;
  arm64|aarch64) ARCH="arm64" ;;
  *) echo "Неподдерживаемая архитектура: $(uname -m)" >&2; exit 1 ;;
esac

echo "→ Определяю последнюю версию runner..."
VERSION="$(curl -fsSL https://api.github.com/repos/actions/runner/releases/latest \
  | grep -o '"tag_name": *"v[^"]*"' | grep -o 'v[0-9.]*' | head -1)"
PACKAGE="actions-runner-${OS}-${ARCH}-${VERSION#v}.tar.gz"
URL="https://github.com/actions/runner/releases/download/${VERSION}/${PACKAGE}"

echo "→ Скачиваю ${PACKAGE}..."
mkdir -p "$RUNNER_DIR"
curl -fsSL -o "$RUNNER_DIR/$PACKAGE" "$URL"
tar -xzf "$RUNNER_DIR/$PACKAGE" -C "$RUNNER_DIR"
rm "$RUNNER_DIR/$PACKAGE"

echo "→ Регистрирую runner «${RUNNER_NAME}» с метками «${RUNNER_LABELS}»..."
cd "$RUNNER_DIR"
./config.sh \
  --url "$REPO_URL" \
  --token "$TOKEN" \
  --name "$RUNNER_NAME" \
  --labels "$RUNNER_LABELS" \
  --work _work \
  --unattended \
  --replace

CAN_SUDO=0
if sudo -n true 2>/dev/null; then
  CAN_SUDO=1
fi

# Проверка доступа к Docker от имени пользователя runner'а (Linux)
NEED_RELOGIN=0
if [ "$OS" = "linux" ] && ! docker info >/dev/null 2>&1; then
  if [ "$CAN_SUDO" = "1" ]; then
    echo "→ Нет доступа к Docker без sudo, добавляю $USER в группу docker..."
    sudo usermod -aG docker "$USER"
    NEED_RELOGIN=1
  else
    echo "! Нет доступа к Docker без sudo. Попросите администратора:"
    echo "    sudo usermod -aG docker $USER"
  fi
fi

if [ "$CAN_SUDO" = "1" ]; then
  echo "→ Устанавливаю и запускаю сервис..."
  sudo ./svc.sh install "$USER"
  sudo ./svc.sh start
  if [ "$NEED_RELOGIN" = "1" ]; then
    echo "! Пользователь добавлен в группу docker. Чтобы сервис подхватил группу:"
    echo "    newgrp docker   # или перелогиньтесь"
    echo "    sudo $RUNNER_DIR/svc.sh restart"
  fi
else
  echo "→ Нет прав на sudo. Установите и запустите сервис от администратора:"
  echo "    sudo $RUNNER_DIR/svc.sh install $USER"
  echo "    sudo $RUNNER_DIR/svc.sh start"
fi

echo "Готово. Runner «${RUNNER_NAME}» с меткой «${RUNNER_LABELS}» появится в списке:"
echo "  https://github.com/popov1024/infocal/settings/actions/runners"
