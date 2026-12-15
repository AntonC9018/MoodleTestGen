<?php
// Creates a cohort whose students are not in any course, for the integration tests. The tests post
// name, students, password and sesskey to this page as the admin.
// Student N signs in as "{name}-{N}" in lowercase, with the given password.
require(__DIR__ . '/config.php');
require_once($CFG->dirroot . '/cohort/lib.php');
require_once($CFG->dirroot . '/user/lib.php');

require_admin();
require_sesskey();
$name = required_param('name', PARAM_ALPHANUMEXT);
$students = required_param('students', PARAM_INT);
$password = required_param('password', PARAM_RAW);

$cohortid = cohort_add_cohort((object) [
    'contextid' => context_system::instance()->id,
    'name' => $name,
    'idnumber' => '',
    'description' => '',
    'descriptionformat' => FORMAT_HTML,
]);
for ($number = 1; $number <= $students; $number++) {
    $username = core_text::strtolower("$name-$number");
    $userid = user_create_user((object) [
        'username' => $username,
        'password' => $password,
        'firstname' => 'Student',
        'lastname' => $username,
        'email' => "$username@example.com",
        'auth' => 'manual',
        'confirmed' => 1,
        'mnethostid' => $CFG->mnet_localhost_id,
    ]);
    cohort_add_member($cohortid, $userid);
}
echo $cohortid;
