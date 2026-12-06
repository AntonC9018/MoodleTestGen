# MoodleTestGen

Build language-aware quizzes in C# and export Moodle XML. Questions may be grouped into named
Question Sets and mapped to Moodle Question Bank Categories with a `CategoryPathSelector`.

`QuizBuilder` supports quiz-level defaults (`DefaultGrade`, `DefaultMultipleResponse`,
`DefaultShuffleAnswers`, and `DefaultScoring`), interpolated rich text via
`RichText($"...")`, rich answer content/feedback, and configurable `MultiChoiceScoring`
policies with Moodle standard percentage rounding.
