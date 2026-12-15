# Moodle docker harness

Throwaway Moodle sites for the `MoodleTestGen.Moodle.IntegrationTests`, built on
[moodlehq/moodle-docker](https://github.com/moodlehq/moodle-docker) pinned to commit
`f0583ec8b00ebdefef51c99f15cd37e19299a998` (see `common.sh`).

| Version | Moodle tag | PHP | URL                     |
| ------- | ---------- | --- | ----------------------- |
| 5.0     | `v5.0.9`   | 8.3 | `http://127.0.0.1:8500` |
| 4.5     | `v4.5.17`  | 8.3 | `http://127.0.0.1:8405` |
| 4.1     | `v4.1.22`  | 8.1 | `http://127.0.0.1:8401` |

Requires Docker with Compose, git and curl. Run one version at a time: each site is heavy.

```sh
env_vars="$(build/moodle-docker/up.sh 4.5)" && eval "$env_vars"   # 4.5 is the default
dotnet test tests/MoodleTestGen.Moodle.IntegrationTests -c Release
build/moodle-docker/down.sh 4.5   # always stop the site afterwards, even after a failed setup
```

`up.sh` clones moodle-docker and a shallow Moodle checkout into `.work/` (override with
`MOODLETESTGEN_HARNESS_WORK_DIR`), installs Moodle on the first run, creates a test course and
prints the variables the tests read:

- `MOODLETESTGEN_MOODLE_DOCKER_URL`: the site root. Without it every integration test is skipped.
- `MOODLETESTGEN_MOODLE_DOCKER_USERNAME` and `MOODLETESTGEN_MOODLE_DOCKER_PASSWORD`: the local
  admin. These credentials exist only on this throwaway site.
- `MOODLETESTGEN_MOODLE_DOCKER_COURSE_ID`: the course the tests write to.

It also copies `create-cohort.php` into the site. The tests open that page to create cohorts of
students who are not in the course.

`down.sh` removes the containers and their volumes, so the next `up.sh` installs a clean site.
The `.work/` checkouts are kept to make the next start faster.

On NixOS, Playwright's bundled Chromium cannot start. Point the tests at a system Chromium:

```sh
export MOODLETESTGEN_MOODLE_BROWSER="$(command -v chromium)"
```
