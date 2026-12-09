#!/usr/bin/env bash
# Shared settings for up.sh and down.sh. Source this file; do not execute it.

# moodlehq/moodle-docker is pinned to a known-good commit.
MOODLE_DOCKER_REPO="https://github.com/moodlehq/moodle-docker.git"
MOODLE_DOCKER_COMMIT="f0583ec8b00ebdefef51c99f15cd37e19299a998"
MOODLE_REPO="https://github.com/moodle/moodle.git"

HARNESS_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
WORK_DIR="${MOODLETESTGEN_HARNESS_WORK_DIR:-$HARNESS_DIR/.work}"
if [[ "$WORK_DIR" != /* ]]; then
    WORK_DIR="$PWD/$WORK_DIR"
fi

# Local-only credentials for the throwaway test site. They never leave this machine.
ADMIN_USERNAME="admin"

select_version() {
    local version="${1:-4.5}"
    case "$version" in
        5.0)
            MOODLE_TAG="v5.0.9"
            PHP_VERSION="8.3"
            WEB_PORT="8500"
            ;;
        4.5)
            MOODLE_TAG="v4.5.17"
            PHP_VERSION="8.3"
            WEB_PORT="8405"
            ;;
        4.1)
            MOODLE_TAG="v4.1.22"
            PHP_VERSION="8.1"
            WEB_PORT="8401"
            ;;
        *)
            echo "Unsupported Moodle version '$version'. Use 5.0, 4.5, or 4.1." >&2
            exit 2
            ;;
    esac
    MOODLE_VERSION="$version"
    MOODLE_DIR="$WORK_DIR/moodle-${version}"
    PASSWORD_FILE="$WORK_DIR/.admin-password-${version}"
    export COMPOSE_PROJECT_NAME="moodletestgen-${version//./}"
    export MOODLE_DOCKER_WWWROOT="$MOODLE_DIR"
    export MOODLE_DOCKER_DB="pgsql"
    export MOODLE_DOCKER_PHP_VERSION="$PHP_VERSION"
    export MOODLE_DOCKER_WEB_HOST="127.0.0.1"
    export MOODLE_DOCKER_WEB_PORT="127.0.0.1:${WEB_PORT}"
    MOODLE_URL="http://127.0.0.1:${WEB_PORT}"
}

ensure_admin_password() {
    if [[ -s "$PASSWORD_FILE" ]]; then
        chmod 600 "$PASSWORD_FILE"
        IFS= read -r ADMIN_PASSWORD < "$PASSWORD_FILE"
        return
    fi
    local random_hex
    random_hex="$(od -An -tx1 -N 12 /dev/urandom | tr -d ' \n')"
    if [[ ${#random_hex} -lt 24 ]]; then
        echo "Failed to generate random admin password." >&2
        exit 1
    fi
    # Meets Moodle's password policy (upper, lower, digit, symbol, >= 12 chars).
    ADMIN_PASSWORD="Mtg!A1-${random_hex}"
    (
        umask 077
        printf '%s\n' "$ADMIN_PASSWORD" > "$PASSWORD_FILE"
    )
    chmod 600 "$PASSWORD_FILE"
}

compose() {
    "$WORK_DIR/moodle-docker/bin/moodle-docker-compose" "$@"
}
