# MoodleTestGen.Sample

Run the sample driver from this directory to create a DOCX from its synthetic arithmetic quiz:

```sh
dotnet run -- print arithmetic --output ./out
dotnet run -- print arithmetic --output ./out --pdf
```

The DOCX command uses the embedded neutral template. PDF output requires LibreOffice (`soffice`)
on non-Windows systems; Windows uses Word COM when available and falls back to LibreOffice.
