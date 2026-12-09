#!/usr/bin/env bash
# Stops and removes the containers and volumes started by up.sh.
# Usage: build/moodle-docker/down.sh [5.0|4.5|4.1]
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"
select_version "${1:-4.5}"

if [[ ! -x "$WORK_DIR/moodle-docker/bin/moodle-docker-compose" ]]; then
    rm -f "$PASSWORD_FILE"
    echo "Nothing to stop: moodle-docker is not checked out." >&2
    exit 0
fi
compose down --volumes --remove-orphans >&2
rm -f "$PASSWORD_FILE"
