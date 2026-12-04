<?php
// Creates (or finds) the integration-test course and prints its id on the last line.
define('CLI_SCRIPT', true);
require(__DIR__ . '/config.php');
require_once($CFG->dirroot . '/course/lib.php');

$shortname = 'moodletestgen-it';
$course = $DB->get_record('course', ['shortname' => $shortname]);
if (!$course) {
    $course = create_course((object) [
        'fullname' => 'MoodleTestGen integration tests',
        'shortname' => $shortname,
        'category' => $DB->get_field_select('course_categories', 'MIN(id)', '1 = 1'),
        'format' => 'topics',
        'numsections' => 1,
    ]);
}
echo $course->id, PHP_EOL;
