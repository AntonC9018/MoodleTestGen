# Glossary

- **Quiz**: the authored collection of questions, translations, and grading rules kept in C#.
- **Question Set**: a named group of questions within a Quiz. Questions outside a named set belong
  to the default set.
- **Moodle XML**: a language-specific XML export of questions for import into Moodle.
- **Question Bank**: the container where Moodle stores Question Bank Categories and questions.
  On Moodle 4.1–4.5 each course has a single course Question Bank; on Moodle 5.0+, courses can hold
  named shared Question Banks (`mod_qbank` activities) separate from each Moodle Quiz's own private
  question bank.
- **Question Bank Category**: a Moodle category that contains imported questions. A category path
  selector maps each Question Set to a category path.
- **Moodle Quiz**: a live Moodle activity that can use questions from Question Bank Categories.
- **Moodle Quiz Slot**: one position in a Moodle Quiz, holding either a specific question or a
  random question drawn from a Question Bank Category.
- **Cohort**: a site-wide or category-wide Moodle group of users, independent of any course.
- **Course Group**: a Moodle group within one course. Access to a Moodle Quiz can be restricted to
  it.
- **Quiz Target**: one student group to create a Moodle Quiz for. Its name matches a Course Group,
  or a Cohort from which the Course Group is created.
- **Visibility**: when students see a new Moodle Quiz: right away (unless the course hides new
  activities), from its open time, or only after a teacher shows it.
- **Preflight**: the read-only pass over a Moodle course that finds what already exists before
  anything changes.
- **Apply Plan**: the result of Preflight: the categories, questions, Course Groups and Moodle
  Quizzes that applying a Quiz would create or reuse, plus any Conflicts.
- **Conflict**: existing Moodle content that collides with an Apply Plan: an existing Question Bank
  Category, duplicate questions, or a Moodle Quiz with the same title.
- **Conflict Policy**: the chosen resolution for each kind of Conflict: abort, create new, or skip
  (reuse the existing questions).
- **Diagnostics Bundle**: the screenshot, page HTML, browser trace and event log written when an
  apply step fails.
- **Print Exam**: a printable document generated from a Quiz.
- **Variant**: one of the alternative question arrangements in a Print Exam.
- **Grading Scale**: a mapping from points earned to a grade for a Print Exam.

A Quiz is the source for language-specific Moodle XML, Print Exams, and their Variants. Moodle XML
places questions into Question Bank Categories; a Moodle Quiz can then use those questions. A
Print Exam may include a Grading Scale. Public APIs use “Quiz”, never “Test”.

Applying a Quiz to Moodle starts with Preflight, which produces an Apply Plan. The Conflict Policy
decides whether each Conflict blocks the plan. Applying the plan imports Moodle XML once, then
creates a Moodle Quiz for each Quiz Target and fills its Moodle Quiz Slots; a failed step stops the
apply and leaves a Diagnostics Bundle.

`MoodleTestGen.Print` renders each Variant from a typed model mapper and a DOCX template. Its
default template contains only neutral sample text; applications can configure their own template
and optionally convert generated DOCX files to PDF.
