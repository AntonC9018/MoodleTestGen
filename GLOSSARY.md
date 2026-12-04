# Glossary

- **Quiz**: the authored collection of questions, translations, and grading rules kept in C#.
- **Question Set**: a named group of questions within a Quiz. Questions outside a named set belong
  to the default set.
- **Moodle XML**: a language-specific XML export of questions for import into Moodle.
- **Question Bank Category**: a Moodle category that contains imported questions. A category path
  selector maps each Question Set to a category path.
- **Moodle Quiz**: a live Moodle activity that can use questions from Question Bank Categories.
- **Print Exam**: a printable document generated from a Quiz.
- **Variant**: one of the alternative question arrangements in a Print Exam.
- **Grading Scale**: a mapping from points earned to a grade for a Print Exam.

A Quiz is the source for language-specific Moodle XML, Print Exams, and their Variants. Moodle XML
places questions into Question Bank Categories; a Moodle Quiz can then use those questions. A
Print Exam may include a Grading Scale. Public APIs use “Quiz”, never “Test”.

`MoodleTestGen.Print` renders each Variant from a typed model mapper and a DOCX template. Its
default template contains only neutral sample text; applications can configure their own template
and optionally convert generated DOCX files to PDF.
