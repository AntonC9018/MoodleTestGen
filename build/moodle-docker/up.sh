#!/usr/bin/env bash
# Starts a throwaway Moodle site for MoodleTestGen.Moodle integration tests.
# Usage: build/moodle-docker/up.sh [5.0|4.5|4.1]
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"
select_version "${1:-4.5}"

# The webserver runs as www-data, so checked-out files must be world-readable.
umask 022
mkdir -p "$WORK_DIR"
ensure_admin_password

if [[ ! -d "$WORK_DIR/moodle-docker/.git" ]]; then
    git clone --quiet "$MOODLE_DOCKER_REPO" "$WORK_DIR/moodle-docker"
fi
git -C "$WORK_DIR/moodle-docker" fetch --quiet origin "$MOODLE_DOCKER_COMMIT"
git -C "$WORK_DIR/moodle-docker" checkout --quiet --detach "$MOODLE_DOCKER_COMMIT"

if [[ ! -d "$MOODLE_DIR/.git" ]]; then
    echo "Cloning Moodle $MOODLE_TAG (shallow)..." >&2
    git -c advice.detachedHead=false clone --quiet --depth 1 --branch "$MOODLE_TAG" "$MOODLE_REPO" "$MOODLE_DIR"
fi
cp "$WORK_DIR/moodle-docker/config.docker-template.php" "$MOODLE_DIR/config.php"
cp "$HARNESS_DIR/create-course.php" "$MOODLE_DIR/moodletestgen-create-course.php"
cp "$HARNESS_DIR/create-cohort.php" "$MOODLE_DIR/moodletestgen-create-cohort.php"
chmod -R a+rX "$MOODLE_DIR" "$WORK_DIR/moodle-docker"

echo "Starting containers ($COMPOSE_PROJECT_NAME)..." >&2
compose up -d >&2
"$WORK_DIR/moodle-docker/bin/moodle-docker-wait-for-db" >&2

if ! compose exec -T webserver php admin/cli/cfg.php --name=version >/dev/null 2>&1; then
    echo "Installing Moodle $MOODLE_TAG (takes a few minutes)..." >&2
    compose exec -T webserver php admin/cli/install_database.php \
        --agree-license \
        --fullname="MoodleTestGen test site" \
        --shortname="moodletestgen" \
        --summary="Throwaway site for integration tests" \
        --adminuser="$ADMIN_USERNAME" \
        --adminpass="$ADMIN_PASSWORD" \
        --adminemail="admin@example.com" >&2
fi
compose exec -T webserver php admin/cli/adhoc_task.php --execute >&2

COURSE_ID="$(compose exec -T webserver php moodletestgen-create-course.php | tail -n 1 | tr -d '\r')"
if [[ ! "$COURSE_ID" =~ ^[0-9]+$ ]]; then
    echo "Failed to create or determine Moodle course id (got: '$COURSE_ID')." >&2
    exit 1
fi

for _ in $(seq 1 60); do
    if curl --silent --fail --connect-timeout 2 --max-time 5 --output /dev/null "$MOODLE_URL/login/index.php"; then
        break
    fi
    sleep 2
done
curl --silent --fail --connect-timeout 2 --max-time 5 --output /dev/null "$MOODLE_URL/login/index.php"

echo "Moodle $MOODLE_VERSION is ready at $MOODLE_URL" >&2
printf 'export MOODLETESTGEN_MOODLE_DOCKER_URL=%q\n' "$MOODLE_URL"
printf 'export MOODLETESTGEN_MOODLE_DOCKER_USERNAME=%q\n' "$ADMIN_USERNAME"
printf 'export MOODLETESTGEN_MOODLE_DOCKER_PASSWORD=%q\n' "$ADMIN_PASSWORD"
printf 'export MOODLETESTGEN_MOODLE_DOCKER_COURSE_ID=%q\n' "$COURSE_ID"
