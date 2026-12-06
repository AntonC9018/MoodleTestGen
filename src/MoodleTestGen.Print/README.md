# MoodleTestGen.Print

Generate Print Exams from `Quiz` using a configurable DOCX template and a typed model mapper.
The package embeds its Node.js renderer and a small neutral sample template. The template is
embedded to keep the default printing path usable from library, CLI, and single-file consumers
without relying on a working directory or a shipped template file.

```csharp
using MoodleTestGen.Print;

var pipeline = new PrintExamPipeline<DefaultPrintExamModel>(
    new PrintExamOptions
    {
        TemplatePath = PrintTemplates.GetSampleTemplatePath(),
        Duration = TimeSpan.FromMinutes(60),
        VariantSplitter = new RoundRobinByGrade(variantCount: 2),
    },
    DefaultPrintExamModelMapper.Map);

var files = await pipeline.PrintAsync(quiz, outputDirectory: "./out");
```

Use `PrintExamPipelineBuilder` (with `UseModel(...)` and `Build()` returning
`IPrintExamPipeline`) or construct `PrintExamPipeline<TModel>` directly. Use `IVariantSplitter`
implementations directly or provide a custom splitter and `Func<PrintExamContext, TModel>` mapper.
Add a `GradingScale` through `PrintExamOptions` or `PrintExamPipelineBuilder` when needed. Pass an
`IDocxPdfConverter` to `PrintAsync` to also create PDFs. Rich text is converted to WordprocessingML
runs by `Anton.Utilities.RichText.Docx`.

Files are named `<quiz>-<language>-variant-<n>.docx` (and `.pdf`). They are rendered into a private
staging subdirectory of the output directory and moved to their final names only after every
variant, and every PDF conversion, has succeeded, so a failed batch publishes nothing.
External processes have a time limit of 10 minutes by default
(`PrintExamOptions.ProcessTimeout`, and `processTimeout` of `DocxPdfConversion.CreateDefaultAsync`).

The renderer runs `node` with JSON over standard input. It extracts the embedded bundle lazily to a
content-hashed user cache file and keeps `DOCX_CONVERSION_IMPL_DIR` as a development override.
PDF output uses Word COM on Windows when available, with LibreOffice fallback; elsewhere it uses
LibreOffice (`soffice --headless --convert-to pdf`). LibreOffice batches run in chunks of 200.

## Templates are trusted code

DOCX templates can contain JavaScript expressions that are evaluated by `docx-templates` with
`noSandbox: true`. The Node.js `vm` module is not a security boundary, so a template can run
arbitrary code with the privileges of the current user. Only render templates you trust,
exactly as you would only run a script you trust.
