using System.IO.Compression;
using System.Text;
using System.Text.Json;
using MoodleTestGen.Moodle.Browser;
using MoodleTestGen.Moodle.Browser.Pages;

namespace MoodleTestGen.Moodle.Tests;

public sealed class BrowserHelpersTests
{
    [Fact]
    public void CategoryTreeBuildsPathsBelowTopForOneContext()
    {
        var course = new MoodleContextId(11);
        var system = new MoodleContextId(1);
        CategoryRow Row(int id, MoodleContextId context, string name, string parent)
        {
            var categoryRef = new MoodleCategoryRef(Category: new MoodleCategoryId(id), Context: context);
            return new CategoryRow(Ref: categoryRef, Name: name, ParentValue: parent);
        }
        var rows = new[]
        {
            Row(id: 3, context: course, name: "Set1", parent: "2,11"),
            Row(id: 2, context: course, name: "Quiz", parent: "1,11"),
            Row(id: 4, context: course, name: "A/B", parent: ""),
            Row(id: 6, context: system, name: "Default for System", parent: "5,1"),
        };

        var paths = CategoryTree.BuildPaths(rows, course)
            .ToDictionary(keySelector: category => category.Ref.Category.Value, elementSelector: category => category.Path.Value);

        Assert.Equal(expected: 3, actual: paths.Count);
        Assert.Equal(expected: "Quiz", actual: paths[2]);
        Assert.Equal(expected: "Quiz/Set1", actual: paths[3]);
        Assert.Equal(expected: "A//B", actual: paths[4]);
    }

    [Theory]
    [InlineData("""<input type="hidden" name="sesskey" value="AbC123xyz9">""")]
    [InlineData("""<input type="hidden" name="sesskey" id="id_sesskey" value="AbC123xyz9">""")]
    [InlineData("""<input value="AbC123xyz9" type="hidden" name="sesskey">""")]
    [InlineData("""<input value='AbC123xyz9' class="token" name='logintoken' />""")]
    [InlineData("""<input value=AbC123xyz9 name=sesskey>""")]
    [InlineData("""M.cfg = {"sesskey":"AbC123xyz9","userId":2}""")]
    [InlineData("http://moodle.example.edu/mod/quiz/edit.php?cmid=3&sesskey=AbC123xyz9")]
    [InlineData("""{&quot;sesskey&quot;:&quot;AbC123xyz9&quot;}""")]
    [InlineData("""<input name="logintoken" value="AbC123xyz9">""")]
    [InlineData("Cookie: MoodleSession=AbC123xyz9; path=/")]
    [InlineData("Set-Cookie: MoodleSessionTest=AbC123xyz9; HttpOnly")]
    [InlineData("Authorization: Bearer AbC123xyz9\r\nHost: moodle.example.edu")]
    [InlineData("Authorization: Basic AbC123xyz9")]
    [InlineData("""{"Authorization": "Bearer AbC123xyz9"}""")]
    [InlineData("""{"name":"cookie","value":"MoodleSession=AbC123xyz9; other=secret"}""")]
    [InlineData("""{"name":"Set-Cookie","value":"MoodleSession=AbC123xyz9; Path=/; HttpOnly"}""")]
    [InlineData("""{"name":"Authorization","value":"Bearer AbC123xyz9"}""")]
    [InlineData("""{"value":"MoodleSession=AbC123xyz9","name":"Cookie"}""")]
    public void ScrubRedactsSessionKeysCookiesAndAuthorizationHeaders(string text)
    {
        var scrubbed = MoodleDiagnostics.Scrub(text);

        Assert.DoesNotContain(expectedSubstring: "AbC123xyz9", actualString: scrubbed);
        Assert.Contains(expectedSubstring: "REDACTED", actualString: scrubbed);
    }

    [Fact]
    public void ScrubRedactsConfiguredSecretsWithoutTouchingUnrelatedInputs()
    {
        var html = """<input type="hidden" name="courseid" value="42"> failed for p@ss&word!""";

        var scrubbed = MoodleDiagnostics.Scrub(html, extraSecrets: ["p@ss&word!"]);

        Assert.Contains(expectedSubstring: "value=\"42\"", actualString: scrubbed);
        Assert.DoesNotContain(expectedSubstring: "p@ss&word!", actualString: scrubbed);
        Assert.Contains(expectedSubstring: "REDACTED", actualString: scrubbed);
    }

    [Fact]
    public void ScrubRedactsHtmlAndUrlEncodedSecrets()
    {
        var text = "url=p%40ss%26word html=p@ss&amp;word";

        var scrubbed = MoodleDiagnostics.Scrub(text, extraSecrets: ["p@ss&word"]);

        Assert.DoesNotContain(expectedSubstring: "p%40ss%26word", actualString: scrubbed);
        Assert.DoesNotContain(expectedSubstring: "p@ss&amp;word", actualString: scrubbed);
        Assert.Equal(expected: "url=REDACTED html=REDACTED", actual: scrubbed);
    }

    [Fact]
    public void QuestionBankLocationBuildsCourseAndModuleUrlsAndEnforcesKind()
    {
        var categoryId = new MoodleCategoryId(12);
        var courseContext = new MoodleContextId(11);
        var moduleContext = new MoodleContextId(99);
        var category = new MoodleCategoryRef(Category: categoryId, Context: courseContext);
        var course = new MoodleCourseId(2);
        var module = new MoodleCourseModuleId(55);

        var courseLocation = QuestionBankLocation.ForCourse(courseId: course, contextId: courseContext);
        var moduleLocation = QuestionBankLocation.ForModule(moduleId: module, contextId: moduleContext);

        Assert.Equal(expected: QuestionBankLocationKind.Course, actual: courseLocation.Kind);
        Assert.Equal(expected: course, actual: courseLocation.CourseId);
        Assert.Equal(expected: courseContext, actual: courseLocation.Context);
        Assert.Throws<InvalidOperationException>(() => _ = courseLocation.ModuleId);

        Assert.Equal(expected: QuestionBankLocationKind.Module, actual: moduleLocation.Kind);
        Assert.Equal(expected: module, actual: moduleLocation.ModuleId);
        Assert.Equal(expected: moduleContext, actual: moduleLocation.Context);
        Assert.Throws<InvalidOperationException>(() => _ = moduleLocation.CourseId);

        var escapedCourseUrl = MoodleUrls.QuestionBank(courseLocation, category);
        var courseUrl = Uri.UnescapeDataString(escapedCourseUrl);
        Assert.StartsWith(expectedStartString: "question/edit.php?courseid=2&cat=12,11&qperpage=4000", actualString: courseUrl);
        Assert.Contains(expectedSubstring: "showhidden=1", actualString: courseUrl);
        Assert.Contains(expectedSubstring: "\"values\":[\"12\"]", actualString: courseUrl);
        Assert.Contains(expectedSubstring: "\"hidden\":{\"jointype\":1,\"values\":[1]}", actualString: courseUrl);
        Assert.Contains(expectedSubstring: "\"includesubcategories\":false", actualString: courseUrl);

        var moduleCategory = new MoodleCategoryRef(Category: categoryId, Context: moduleContext);
        var escapedModuleUrl = MoodleUrls.QuestionBank(moduleLocation, moduleCategory);
        var moduleUrl = Uri.UnescapeDataString(escapedModuleUrl);
        Assert.StartsWith(expectedStartString: "question/edit.php?cmid=55&cat=12,99&qperpage=4000", actualString: moduleUrl);

        Assert.Equal(expected: "question/bank/managecategories/category.php?courseid=2", actual: MoodleUrls.Categories(courseLocation));
        Assert.Equal(expected: "question/bank/managecategories/category.php?cmid=55", actual: MoodleUrls.Categories(moduleLocation));
        Assert.Equal(expected: "question/bank/importquestions/import.php?courseid=2", actual: MoodleUrls.Import(courseLocation));
        Assert.Equal(expected: "question/bank/importquestions/import.php?cmid=55", actual: MoodleUrls.Import(moduleLocation));
        Assert.Equal(expected: "question/banks.php?courseid=2", actual: MoodleUrls.QuestionBanks(course));
        Assert.Equal(
            expected: "course/modedit.php?add=qbank&course=2&section=0&return=0&sr=0",
            actual: MoodleUrls.NewQuestionBank(course));
    }

    [Fact]
    public void ConnectionOptionsNormalizeTheBaseUrlToADirectory()
    {
        var options = new MoodleConnectionOptions
        {
            BaseUrl = new Uri("https://moodle.example.edu/moodle"),
            StorageStatePath = "state.json",
        };

        Assert.Equal(expected: "https://moodle.example.edu/moodle/", actual: options.BaseUrl.AbsoluteUri);
    }

    [Theory]
    [InlineData(1, new[] { 1 })]
    [InlineData(7, new[] { 7 })]
    [InlineData(10, new[] { 10 })]
    [InlineData(12, new[] { 10, 2 })]
    [InlineData(15, new[] { 10, 5 })]
    [InlineData(23, new[] { 20, 3 })]
    [InlineData(25, new[] { 20, 5 })]
    [InlineData(100, new[] { 100 })]
    [InlineData(135, new[] { 100, 30, 5 })]
    public void SplitRandomCountUsesOnlyValidDropdownChunks(int total, int[] expected)
    {
        var chunks = QuizEditPage.SplitRandomCount(total);

        Assert.Equal(expected: expected, actual: chunks);
        Assert.Equal(expected: total, actual: chunks.Sum());
    }

    [Theory]
    [InlineData("https://moodle.example.edu/course/view.php?id=2", true)]
    [InlineData("https://moodle.example.edu:443/mod/quiz/edit.php?cmid=3", true)]
    [InlineData("https://sso.example.edu/login", false)]
    [InlineData("http://moodle.example.edu/course/view.php?id=2", false)]
    [InlineData("https://moodle.example.edu:8443/course/view.php?id=2", false)]
    public void IsSameOriginDetectsOffOriginRedirects(string currentUrl, bool sameOrigin)
    {
        var baseUrl = new Uri("https://moodle.example.edu/moodle/");
        var actual = MoodleBrowserSession.IsSameOrigin(baseUrl: baseUrl, currentUrl: new Uri(currentUrl));

        Assert.Equal(expected: sameOrigin, actual: actual);
    }

    [Fact]
    public void ResolveTargetCategoriesIgnoresUnrelatedDuplicatesAndRejectsAmbiguousTargets()
    {
        var context = new MoodleContextId(11);
        ExistingCategory Category(int id, string path)
        {
            var categoryRef = new MoodleCategoryRef(Category: new MoodleCategoryId(id), Context: context);
            return new ExistingCategory(Ref: categoryRef, Path: new FullCategoryPath(path));
        }

        var categories = new[]
        {
            Category(id: 2, path: "Quiz/Set1"),
            Category(id: 3, path: "Other/Dup"),
            Category(id: 4, path: "other/dup"),
            Category(id: 5, path: "Ambiguous"),
            Category(id: 6, path: "ambiguous"),
        };

        var resolved = MoodleQuizApplier.ResolveTargetCategories(categories, [new FullCategoryPath("Quiz/Set1")]);
        Assert.Equal(expected: 2, actual: resolved["Quiz/Set1"].Category.Value);

        var error = Assert.Throws<MoodleAutomationException>(() =>
            MoodleQuizApplier.ResolveTargetCategories(categories, [new FullCategoryPath("Ambiguous")]));
        Assert.Equal(expected: MoodleProblem.AmbiguousCategory, actual: error.Problem);
    }

    [Fact]
    public void CategoryRefParseAcceptsPositiveCategoryAndContextIds()
    {
        var parsed = MoodleCategoryRef.Parse("12,34");

        Assert.Equal(expected: 12, actual: parsed.Category.Value);
        Assert.Equal(expected: 34, actual: parsed.Context.Value);
        Assert.Equal(expected: "12,34", actual: parsed.ToQueryValue());
    }

    [Theory]
    [InlineData("")]
    [InlineData("12")]
    [InlineData("12,34,56")]
    [InlineData("0,11")]
    [InlineData("11,0")]
    [InlineData("-1,11")]
    [InlineData("11,-2")]
    [InlineData("abc,11")]
    [InlineData("11,xyz")]
    public void CategoryRefParseRejectsInvalidOrNonPositiveValues(string value)
    {
        Assert.Throws<FormatException>(() => MoodleCategoryRef.Parse(value));
    }

    [Fact]
    public void ApplyExceptionExplainsWhetherMoodleMayHaveChanged()
    {
        var cause = new MoodleAutomationException(MoodleProblem.ImportFailed, detail: "Bad file. sesskey=AbC123xyz9");

        var readOnly = new MoodleApplyException(
            step: MoodleApplyStep.ReadQuestions,
            moodleMayBeChanged: false,
            diagnosticsDirectory: "",
            innerException: cause);
        var mutating = new MoodleApplyException(
            step: MoodleApplyStep.ImportQuestions,
            moodleMayBeChanged: true,
            diagnosticsDirectory: "/tmp/bundle",
            innerException: cause);

        Assert.Contains(expectedSubstring: "No changes were made", actualString: readOnly.Message);
        Assert.Contains(expectedSubstring: "nothing was retried", actualString: mutating.Message);
        Assert.Contains(expectedSubstring: "/tmp/bundle", actualString: mutating.Message);
        Assert.DoesNotContain(expectedSubstring: "AbC123xyz9", actualString: mutating.Message);
        Assert.True(MoodleApplySteps.IsMutating(MoodleApplyStep.ImportQuestions));
        Assert.True(MoodleApplySteps.IsMutating(MoodleApplyStep.PublishQuiz));
        Assert.False(MoodleApplySteps.IsMutating(MoodleApplyStep.VerifyImport));
        Assert.False(MoodleApplySteps.IsMutating(MoodleApplyStep.ReadSections));
        Assert.Equal(expected: "reading the course sections", actual: MoodleApplySteps.Describe(MoodleApplyStep.ReadSections));
        Assert.Equal(expected: "making the Moodle Quiz visible", actual: MoodleApplySteps.Describe(MoodleApplyStep.PublishQuiz));
        var editQuizUrl = MoodleUrls.EditQuiz(new MoodleCourseModuleId(42));
        Assert.Equal(expected: "course/modedit.php?update=42&return=1", actual: editQuizUrl);
        var courseViewUrl = MoodleUrls.CourseView(new MoodleCourseId(7));
        Assert.Equal(expected: "course/view.php?id=7", actual: courseViewUrl);
    }

    [Theory]
    // Moodle 4.3-5.0+: M.cfg.userId is present (0 = anonymous, 1 = guest, >= 2 = signed-in user).
    [InlineData(true, true, 2, true, true, false, false, true)]
    [InlineData(true, true, 2, true, true, false, true, true)]
    [InlineData(true, true, 1, true, true, false, false, false)]
    [InlineData(true, true, 1, true, true, false, true, false)]
    [InlineData(true, true, 0, true, true, true, false, false)]
    [InlineData(true, true, 0, true, true, false, false, false)]
    [InlineData(true, true, 2, false, true, false, false, false)]
    // Moodle 4.1-4.2: M.cfg.userId is absent; body.notloggedin and login prompt decide.
    [InlineData(true, false, 2, true, true, false, false, true)]
    [InlineData(true, false, 0, true, true, false, false, true)]
    [InlineData(true, false, 2, true, true, false, true, false)]
    [InlineData(true, false, 0, true, true, false, true, false)]
    [InlineData(true, false, 0, true, true, true, false, false)]
    [InlineData(true, false, 2, true, true, true, false, false)]
    [InlineData(true, false, 0, false, true, false, false, false)]
    [InlineData(true, false, 0, true, false, false, false, false)]
    // Blank or error page without window.M.cfg.
    [InlineData(false, false, 0, false, true, false, false, false)]
    [InlineData(false, false, 0, true, true, false, false, false)]
    public void PageConfigIsSignedInHandlesMoodle41ThroughMoodle50AndGuestAutoLogin(
        bool hasMoodleConfig,
        bool hasConfigUserId,
        int userId,
        bool hasSesskey,
        bool hasBody,
        bool hasNotLoggedInClass,
        bool hasLoginPrompt,
        bool expectedSignedIn)
    {
        var courseContextId = new MoodleContextId(11);
        var contextId = new MoodleContextId(44);
        var config = new MoodlePageConfig(
            HasMoodleConfig: hasMoodleConfig,
            HasConfigUserId: hasConfigUserId,
            UserId: userId,
            HasSesskey: hasSesskey,
            HasBody: hasBody,
            HasNotLoggedInClass: hasNotLoggedInClass,
            HasLoginPrompt: hasLoginPrompt,
            CourseId: 2,
            CourseContextId: courseContextId,
            ContextId: contextId,
            Language: "en");

        Assert.Equal(expected: expectedSignedIn, actual: config.IsSignedIn);
    }

    [Fact]
    public void PageConfigFromJsonParsesScriptPayloadIncludingContextIdAndLoginPrompt()
    {
        using var document = JsonDocument.Parse("""
            {
                "hasMoodleConfig": true,
                "hasConfigUserId": false,
                "userId": 2,
                "hasSesskey": true,
                "hasBody": true,
                "hasNotLoggedInClass": false,
                "hasLoginPrompt": false,
                "courseId": 5,
                "courseContextId": 21,
                "contextId": 88,
                "language": "en"
            }
            """);

        var config = MoodlePageConfig.FromJson(document.RootElement);

        Assert.True(config.IsSignedIn);
        Assert.True(config.HasMoodleConfig);
        Assert.False(config.HasConfigUserId);
        Assert.Equal(expected: 2, actual: config.UserId);
        Assert.True(config.HasSesskey);
        Assert.True(config.HasBody);
        Assert.False(config.HasNotLoggedInClass);
        Assert.False(config.HasLoginPrompt);
        Assert.Equal(expected: 5, actual: config.CourseId);
        Assert.True(config.CourseContextId.HasValue);
        Assert.Equal(expected: new MoodleContextId(21), actual: config.CourseContextId.ValueOrThrow);
        Assert.True(config.ContextId.HasValue);
        Assert.Equal(expected: new MoodleContextId(88), actual: config.ContextId.ValueOrThrow);
        Assert.Equal(expected: "en", actual: config.Language);
    }

    [Theory]
    [InlineData("""{"hasMoodleConfig":true,"hasConfigUserId":true,"userId":2,"hasSesskey":true,"hasBody":true,"hasNotLoggedInClass":false,"hasLoginPrompt":false,"courseId":5,"courseContextId":0,"contextId":0,"language":"en"}""")]
    [InlineData("""{"hasMoodleConfig":true,"hasConfigUserId":true,"userId":2,"hasSesskey":true,"hasBody":true,"hasNotLoggedInClass":false,"hasLoginPrompt":false,"courseId":5,"courseContextId":-3,"contextId":-1,"language":"en"}""")]
    [InlineData("""{"hasMoodleConfig":true,"hasConfigUserId":true,"userId":2,"hasSesskey":true,"hasBody":true,"hasNotLoggedInClass":false,"hasLoginPrompt":false,"courseId":5,"language":"en"}""")]
    public void PageConfigFromJsonMapsMissingOrNonPositiveContextIdsToNull(string json)
    {
        using var document = JsonDocument.Parse(json);

        var config = MoodlePageConfig.FromJson(document.RootElement);

        Assert.False(config.CourseContextId.HasValue);
        Assert.Equal(expected: OptionalMoodleContextId.Null, actual: config.CourseContextId);
        Assert.False(config.ContextId.HasValue);
        Assert.Equal(expected: OptionalMoodleContextId.Null, actual: config.ContextId);
    }

    [Fact]
    public void PublicValueTypesAndOptionsRejectOutOfRangeValues()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MoodleCourseId(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MoodleCourseId(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MoodleCourseSection(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MoodleSectionId(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MoodleSectionId(-4));
        Assert.Throws<ArgumentException>(() => MoodleSectionSelector.ByName(""));
        Assert.Throws<ArgumentException>(() => MoodleSectionSelector.ByName("   \t\n "));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MoodleContextId(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MoodleContextId(-5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MoodleCategoryId(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MoodleQuestionId(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MoodleCourseModuleId(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new QuizTimeLimit(TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new QuizTimeLimit(TimeSpan.FromSeconds(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new QuizTimeLimit(TimeSpan.FromMilliseconds(500)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MoodleWallClockTime(default));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new MoodleWallClockTime(new DateTime(year: 2030, month: 1, day: 1, hour: 9, minute: 0, second: 30)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new QuizAttemptLimit(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new QuizAttemptLimit(QuizAttemptLimit.MaximumFiniteAttempts + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new QuizMaximumGrade(0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => new QuizMaximumGrade(-10m));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RandomQuestionCount(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RandomQuestionCount(-2));

        Assert.Throws<ArgumentException>(() => new MoodleConnectionOptions
        {
            BaseUrl = new Uri("ftp://moodle.example.edu/"),
            StorageStatePath = "state.json",
        });
        Assert.Throws<ArgumentOutOfRangeException>(() => new MoodleConnectionOptions
        {
            BaseUrl = new Uri("https://moodle.example.edu/"),
            StorageStatePath = "state.json",
            UiTimeout = TimeSpan.Zero,
        });
        Assert.Throws<ArgumentOutOfRangeException>(() => new MoodleConnectionOptions
        {
            BaseUrl = new Uri("https://moodle.example.edu/"),
            StorageStatePath = "state.json",
            LongTimeout = TimeSpan.FromSeconds(-1),
        });
        Assert.Throws<ArgumentOutOfRangeException>(() => new MoodleConnectionOptions
        {
            BaseUrl = new Uri("https://moodle.example.edu/"),
            StorageStatePath = "state.json",
            InteractiveLoginTimeout = TimeSpan.Zero,
        });
    }

    [Fact]
    public void ScrubTraceArchiveRedactsSecretsInTextEntriesAndPreservesBinaryResources()
    {
        var tempDir = Directory.CreateTempSubdirectory("moodletestgen-trace-");
        try
        {
            var tracePath = Path.Combine(path1: tempDir.FullName, path2: "trace.zip");
            var password = "S3cr3t!Password";
            byte[] pngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x01, 0x02, 0x03];
            var networkContent = """
                {"type":"resource-snapshot","snapshot":{"request":{"url":"https://moodle.example.edu/mod/quiz/edit.php?sesskey=SessKey987654","headers":[{"name":"Cookie","value":"MoodleSession=CookieVal123456; path=/"},{"name":"Authorization","value":"Bearer TokenSecret999"}],"postData":{"text":"password=S3cr3t!Password&logintoken=LoginTok888777"}},"response":{"headers":[{"name":"Set-Cookie","value":"MoodleSession=NewCookie654321; HttpOnly"}]}}}
                """;
            var resourceHtml = """<input type="hidden" name="sesskey" value="SessKey987654">""";

            using (var stream = File.Create(tracePath))
            {
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    WriteZipTextEntry(archive: archive, entryName: "trace.network", content: networkContent);
                    WriteZipTextEntry(archive: archive, entryName: "resources/page-snapshot", content: resourceHtml);
                    var pngEntry = archive.CreateEntry("resources/screenshot.png");
                    using var pngStream = pngEntry.Open();
                    pngStream.Write(pngBytes);
                }
            }

            MoodleDiagnostics.ScrubTraceArchive(tracePath, extraSecrets: [password]);

            using var scrubbedStream = File.OpenRead(tracePath);
            using var scrubbedArchive = new ZipArchive(scrubbedStream, ZipArchiveMode.Read);
            var scrubbedNetwork = ReadZipTextEntry(scrubbedArchive, "trace.network");
            Assert.DoesNotContain(expectedSubstring: "CookieVal123456", actualString: scrubbedNetwork);
            Assert.DoesNotContain(expectedSubstring: "NewCookie654321", actualString: scrubbedNetwork);
            Assert.DoesNotContain(expectedSubstring: "SessKey987654", actualString: scrubbedNetwork);
            Assert.DoesNotContain(expectedSubstring: "TokenSecret999", actualString: scrubbedNetwork);
            Assert.DoesNotContain(expectedSubstring: "LoginTok888777", actualString: scrubbedNetwork);
            Assert.DoesNotContain(expectedSubstring: password, actualString: scrubbedNetwork);
            Assert.Contains(expectedSubstring: "REDACTED", actualString: scrubbedNetwork);

            var scrubbedResource = ReadZipTextEntry(scrubbedArchive, "resources/page-snapshot");
            Assert.DoesNotContain(expectedSubstring: "SessKey987654", actualString: scrubbedResource);
            Assert.Contains(expectedSubstring: "REDACTED", actualString: scrubbedResource);

            var scrubbedPngEntry = scrubbedArchive.GetEntry("resources/screenshot.png");
            Assert.NotNull(scrubbedPngEntry);
            using var actualPngStream = scrubbedPngEntry.Open();
            using var actualPngBuffer = new MemoryStream();
            actualPngStream.CopyTo(actualPngBuffer);
            Assert.Equal(expected: pngBytes, actual: actualPngBuffer.ToArray());
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task WritePrivateFilePreservesExistingParentDirectoryPermissionsAndCreatesPrivateFile()
    {
        var tempDir = Directory.CreateTempSubdirectory("moodletestgen-storage-");
        try
        {
            const UnixFileMode ExistingMode =
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(tempDir.FullName, ExistingMode);
            }
            var statePath = Path.Combine(path1: tempDir.FullName, path2: "state.json");

            await MoodleBrowserSession.WritePrivateFileAsync(path: statePath, content: """{"cookies":[]}""");

            Assert.Equal(expected: """{"cookies":[]}""", actual: await File.ReadAllTextAsync(statePath));
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(expected: ExistingMode, actual: File.GetUnixFileMode(tempDir.FullName));
                var fileMode = File.GetUnixFileMode(statePath);
                Assert.Equal(expected: UnixFileMode.UserRead | UnixFileMode.UserWrite, actual: fileMode);
            }

            var nestedDir = Path.Combine(path1: tempDir.FullName, path2: "nested-private");
            var nestedPath = Path.Combine(path1: nestedDir, path2: "state.json");
            await MoodleBrowserSession.WritePrivateFileAsync(path: nestedPath, content: "{}");
            if (!OperatingSystem.IsWindows())
            {
                const UnixFileMode PrivateDirMode =
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
                Assert.Equal(expected: PrivateDirMode, actual: File.GetUnixFileMode(nestedDir));
                Assert.Equal(expected: ExistingMode, actual: File.GetUnixFileMode(tempDir.FullName));
            }
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ExecuteStepAsyncDoesNotMaskOriginalErrorWhenDiagnosticsCaptureFails()
    {
        var originalError = new InvalidOperationException("Moodle page timed out");
        var moodleMayBeChanged = false;
        Task<int> FailingAction() => Task.FromException<int>(originalError);
        Task<string> FailingDiagnostics(MoodleApplyStep failedStep, Exception cause)
        {
            return Task.FromException<string>(new UnauthorizedAccessException("Read-only filesystem"));
        }
        bool GetChanged() => moodleMayBeChanged;
        void MarkMutating()
        {
            moodleMayBeChanged = true;
        }
        Task<int> RunStep()
        {
            return MoodleQuizApplier.ExecuteStepAsync(
                step: MoodleApplyStep.CreateQuiz,
                action: FailingAction,
                writeDiagnosticsAsync: FailingDiagnostics,
                getMoodleMayBeChanged: GetChanged,
                markMutating: MarkMutating,
                extraSecrets: [],
                cancellationToken: CancellationToken.None);
        }

        var applyError = await Assert.ThrowsAsync<MoodleApplyException>(RunStep);

        Assert.Same(expected: originalError, actual: applyError.InnerException);
        Assert.Equal(expected: MoodleApplyStep.CreateQuiz, actual: applyError.Step);
        Assert.True(applyError.MoodleMayBeChanged);
        Assert.False(applyError.HasDiagnostics);
        Assert.Equal(expected: "", actual: applyError.DiagnosticsDirectory);
    }

    [Fact]
    public void ApplyExceptionScrubsSecretsFromInnerExceptionAndToString()
    {
        const string password = "S3cr3t!Password";
        const string sesskey = "SessKey987654";
        const string automationDetail = "Rejected for S3cr3t!Password at ?sesskey=SessKey987654";
        var automationCause = new MoodleAutomationException(
            MoodleProblem.ImportFailed,
            detail: automationDetail);
        var automationApply = new MoodleApplyException(
            step: MoodleApplyStep.ImportQuestions,
            moodleMayBeChanged: true,
            diagnosticsDirectory: "/tmp/diag",
            innerException: automationCause,
            extraSecrets: [password]);

        var innerAutomation = Assert.IsType<MoodleAutomationException>(automationApply.InnerException);
        Assert.Equal(expected: MoodleProblem.ImportFailed, actual: innerAutomation.Problem);
        Assert.DoesNotContain(expectedSubstring: password, actualString: innerAutomation.Message);
        Assert.DoesNotContain(expectedSubstring: sesskey, actualString: innerAutomation.Message);
        Assert.DoesNotContain(expectedSubstring: password, actualString: automationApply.ToString());
        Assert.DoesNotContain(expectedSubstring: sesskey, actualString: automationApply.ToString());

        const string genericMessage = "Cookie: MoodleSession=CookieSecret123; password=S3cr3t!Password; sesskey=SessKey987654";
        var genericCause = new InvalidOperationException(genericMessage);
        var genericApply = new MoodleApplyException(
            step: MoodleApplyStep.Connect,
            moodleMayBeChanged: false,
            diagnosticsDirectory: "",
            innerException: genericCause,
            extraSecrets: [password]);

        Assert.NotNull(genericApply.InnerException);
        Assert.DoesNotContain(expectedSubstring: password, actualString: genericApply.InnerException.Message);
        Assert.DoesNotContain(expectedSubstring: sesskey, actualString: genericApply.InnerException.Message);
        Assert.DoesNotContain(expectedSubstring: "CookieSecret123", actualString: genericApply.InnerException.Message);
        Assert.DoesNotContain(expectedSubstring: password, actualString: genericApply.ToString());
        Assert.DoesNotContain(expectedSubstring: sesskey, actualString: genericApply.ToString());
        Assert.DoesNotContain(expectedSubstring: "CookieSecret123", actualString: genericApply.ToString());
    }

    [Fact]
    public void ValidateAndClaimPlanForApplyRejectsBlockedAndReusedPlans()
    {
        var quiz = Fixtures.CreateQuiz();
        var moodle = new Fixtures();
        moodle.Category("Quiz");
        var blockedPlan = ApplyPlanner.Plan(Fixtures.Request(quiz), moodle.Snapshot());
        Assert.False(blockedPlan.IsReady);

        Assert.Throws<InvalidOperationException>(() => MoodleQuizApplier.ValidateAndClaimPlanForApply(blockedPlan));

        var readyPlan = ApplyPlanner.Plan(Fixtures.Request(quiz), new Fixtures().Snapshot());
        Assert.True(readyPlan.IsReady);

        MoodleQuizApplier.ValidateAndClaimPlanForApply(readyPlan);
        Assert.Throws<InvalidOperationException>(() => MoodleQuizApplier.ValidateAndClaimPlanForApply(readyPlan));

        var sharedFixtures = new Fixtures();
        var bankAId = sharedFixtures.QuestionBank(name: "Bank A", id: 101, inspected: true);
        sharedFixtures.QuestionBank(name: "Bank B", id: 102, inspected: false);
        var sharedSnapshot = sharedFixtures.Snapshot();
        var sharedPlan = ApplyPlanner.Plan(Fixtures.Request(quiz, questionBankName: "Bank A"), sharedSnapshot);

        var missingBankPlan = sharedPlan with
        {
            QuestionBank = OptionalPlannedQuestionBank.Null,
        };
        Assert.Throws<InvalidOperationException>(() => MoodleQuizApplier.ValidateAndClaimPlanForApply(missingBankPlan));

        var willCreateWithInspectedPlan = sharedPlan with
        {
            QuestionBank = new PlannedQuestionBank(Name: "Bank C", ExistingId: OptionalMoodleCourseModuleId.Null),
        };
        Assert.Throws<InvalidOperationException>(
            () => MoodleQuizApplier.ValidateAndClaimPlanForApply(willCreateWithInspectedPlan));

        var wrongExistingBankPlan = sharedPlan with
        {
            QuestionBank = new PlannedQuestionBank(Name: "Bank B", ExistingId: new MoodleCourseModuleId(102)),
        };
        Assert.Throws<InvalidOperationException>(
            () => MoodleQuizApplier.ValidateAndClaimPlanForApply(wrongExistingBankPlan));

        var absentFixtures = new Fixtures();
        absentFixtures.UseSharedQuestionBanks();
        var absentPlan = ApplyPlanner.Plan(Fixtures.Request(quiz, questionBankName: "New Bank"), absentFixtures.Snapshot());
        var oversizedBankName = new string(c: 'a', count: QuestionBankNames.MaxLength + 1);
        var oversizedBankPlan = absentPlan with
        {
            QuestionBank = new PlannedQuestionBank(Name: oversizedBankName, ExistingId: OptionalMoodleCourseModuleId.Null),
        };
        Assert.Throws<InvalidOperationException>(
            () => MoodleQuizApplier.ValidateAndClaimPlanForApply(oversizedBankPlan));

        Assert.Equal(expected: bankAId, actual: sharedPlan.QuestionBank.ValueOrThrow.ExistingId.ValueOrThrow);
        MoodleQuizApplier.ValidateAndClaimPlanForApply(sharedPlan);
    }

    [Fact]
    public async Task RunExclusiveAsyncRejectsConcurrentOperationsAndReleasesAfterCompletion()
    {
        using var gate = new SemaphoreSlim(initialCount: 1, maxCount: 1);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<int> FirstOperation()
        {
            entered.SetResult();
            await release.Task;
            return 1;
        }
        Task<int> SecondOperation() => Task.FromResult(2);
        Task<int> ThirdOperation() => Task.FromResult(3);
        Task<int> RunConcurrent() => MoodleQuizApplier.RunExclusiveAsync(gate: gate, operation: SecondOperation);

        var first = MoodleQuizApplier.RunExclusiveAsync(gate: gate, operation: FirstOperation);
        await entered.Task;

        await Assert.ThrowsAsync<InvalidOperationException>(RunConcurrent);

        release.SetResult();
        Assert.Equal(expected: 1, actual: await first);

        var sequential = await MoodleQuizApplier.RunExclusiveAsync(gate: gate, operation: ThirdOperation);
        Assert.Equal(expected: 3, actual: sequential);
    }

    [Fact]
    public async Task ExecuteStepAsyncWrapsCancellationAfterMutationAndRethrowsOnReadOnly()
    {
        var diagnosticsCalled = false;
        var moodleChanged = false;
        Task<string> CaptureDiagnostics(MoodleApplyStep failedStep, Exception cause)
        {
            diagnosticsCalled = true;
            return Task.FromResult("/tmp/diag-cancel");
        }
        bool GetChanged() => moodleChanged;
        void MarkMutating()
        {
            moodleChanged = true;
        }
        Task<int> Succeed() => Task.FromResult(1);

        // Read-only step before any mutation rethrows OperationCanceledException directly.
        using var readOnlyCts = new CancellationTokenSource();
        await readOnlyCts.CancelAsync();
        Task<int> RunReadOnly()
        {
            return MoodleQuizApplier.ExecuteStepAsync(
                step: MoodleApplyStep.ReadQuestions,
                action: Succeed,
                writeDiagnosticsAsync: CaptureDiagnostics,
                getMoodleMayBeChanged: GetChanged,
                markMutating: MarkMutating,
                extraSecrets: [],
                cancellationToken: readOnlyCts.Token);
        }
        await Assert.ThrowsAsync<OperationCanceledException>(RunReadOnly);
        Assert.False(diagnosticsCalled);

        // Mutating step cancelled in flight wraps cancellation into MoodleApplyException with diagnostics.
        const string password = "S3cr3t!Password";
        const string canceledMessage = "Canceled for S3cr3t!Password";
        Task<int> CancelInFlight() => Task.FromException<int>(new OperationCanceledException(canceledMessage));
        Task<int> RunMutating()
        {
            return MoodleQuizApplier.ExecuteStepAsync(
                step: MoodleApplyStep.ImportQuestions,
                action: CancelInFlight,
                writeDiagnosticsAsync: CaptureDiagnostics,
                getMoodleMayBeChanged: GetChanged,
                markMutating: MarkMutating,
                extraSecrets: [password],
                cancellationToken: CancellationToken.None);
        }
        var mutatingError = await Assert.ThrowsAsync<MoodleApplyException>(RunMutating);

        Assert.True(diagnosticsCalled);
        Assert.True(mutatingError.MoodleMayBeChanged);
        Assert.Equal(expected: MoodleApplyStep.ImportQuestions, actual: mutatingError.Step);
        Assert.Equal(expected: "/tmp/diag-cancel", actual: mutatingError.DiagnosticsDirectory);
        var innerCancel = Assert.IsType<OperationCanceledException>(mutatingError.InnerException);
        Assert.DoesNotContain(expectedSubstring: password, actualString: innerCancel.Message);
        Assert.DoesNotContain(expectedSubstring: password, actualString: mutatingError.ToString());

        // Subsequent read-only step cancelled after a prior mutation also reports MoodleMayBeChanged.
        diagnosticsCalled = false;
        using var postMutationCts = new CancellationTokenSource();
        await postMutationCts.CancelAsync();
        Task<int> RunPostMutation()
        {
            return MoodleQuizApplier.ExecuteStepAsync(
                step: MoodleApplyStep.VerifyImport,
                action: Succeed,
                writeDiagnosticsAsync: CaptureDiagnostics,
                getMoodleMayBeChanged: GetChanged,
                markMutating: MarkMutating,
                extraSecrets: [],
                cancellationToken: postMutationCts.Token);
        }
        var postMutationError = await Assert.ThrowsAsync<MoodleApplyException>(RunPostMutation);

        Assert.True(diagnosticsCalled);
        Assert.True(postMutationError.MoodleMayBeChanged);
        Assert.Equal(expected: MoodleApplyStep.VerifyImport, actual: postMutationError.Step);
        Assert.IsType<OperationCanceledException>(postMutationError.InnerException);
    }

    [Fact]
    public void QuestionBankParseQuestionsParsesRowsAndRejectsMissingNameColumn()
    {
        var categoryId = new MoodleCategoryId(12);
        var contextId = new MoodleContextId(11);
        var category = new MoodleCategoryRef(Category: categoryId, Context: contextId);

        using var validDoc = JsonDocument.Parse("""
            {
                "missingNameColumn": false,
                "rows": [
                    { "id": 101, "name": "q1", "idNumber": "id-1", "isHidden": false },
                    { "id": 102, "name": "q2", "idNumber": "", "isHidden": true }
                ]
            }
            """);
        var questions = QuestionBankPage.ParseQuestions(validDoc.RootElement, category);

        Assert.Equal(expected: 2, actual: questions.Count);
        Assert.Equal(expected: 101, actual: questions[0].Id.Value);
        Assert.Equal(expected: "q1", actual: questions[0].Name);
        Assert.Equal(expected: "id-1", actual: questions[0].IdNumber.Value.Value);
        Assert.False(questions[0].IsHidden);
        Assert.Equal(expected: 102, actual: questions[1].Id.Value);
        Assert.False(questions[1].IdNumber.HasValue);
        Assert.True(questions[1].IsHidden);

        using var missingColDoc = JsonDocument.Parse("""
            {
                "missingNameColumn": true,
                "rows": []
            }
            """);
        var error = Assert.Throws<MoodleAutomationException>(() =>
            QuestionBankPage.ParseQuestions(missingColDoc.RootElement, category));
        Assert.Equal(expected: MoodleProblem.QuestionNameColumnMissing, actual: error.Problem);
        Assert.Equal(expected: "12,11", actual: error.Detail);
    }

    [Theory]
    [InlineData("\n        Default for Course 1\n         (0)\n    ", "Default for Course 1")]
    [InlineData("\n        Quiz  A\n         (12)\n    ", "Quiz  A")]
    [InlineData("\n        Quiz  (2)\n        \n         (5)\n    ", "Quiz  (2)")]
    [InlineData("  A   B   C  (0) ", "A   B   C")]
    [InlineData("  NoCount  Here  ", "NoCount  Here")]
    public void NormalizeClassicCategoryNamePreservesInternalWhitespace(string rawText, string expected)
    {
        var actual = QuestionCategoryPage.NormalizeClassicCategoryName(rawText);

        Assert.Equal(expected: expected, actual: actual);
    }

    [Theory]
    [InlineData(MoodleProblem.LoginNeedsInteraction, true, true)]
    [InlineData(MoodleProblem.LoginNeedsInteraction, false, false)]
    [InlineData(MoodleProblem.LoginRejected, true, false)]
    public void LoginFallbackOnlyTriggersOnCaptchaWhenHeaded(
        MoodleProblem problem,
        bool headed,
        bool expectedFallback)
    {
        var exception = new MoodleAutomationException(problem, detail: "");
        var options = new MoodleConnectionOptions
        {
            BaseUrl = new Uri("https://moodle.example.edu/"),
            StorageStatePath = "state.json",
            Headed = headed,
        };

        var actual = LoginPage.ShouldFallbackToInteractiveSignIn(exception, options);

        Assert.Equal(expected: expectedFallback, actual: actual);
    }

    [Theory]
    [InlineData(true, true, "1", "1")]
    [InlineData(true, true, "0", "")]
    [InlineData(true, false, "0", "")]
    public void ResolveVisibilityToRestoreHandlesEnabledAndFrozenHiddenStates(
        bool isPresent,
        bool isEnabled,
        string currentValue,
        string expectedRestore)
    {
        var actual = QuizSettingsPage.ResolveVisibilityToRestore(
            isPresent: isPresent,
            isEnabled: isEnabled,
            currentValue: currentValue);

        Assert.Equal(expected: expectedRestore, actual: actual);
    }

    [Theory]
    [InlineData(false, false, "")]
    [InlineData(true, false, "1")]
    public void ResolveVisibilityToRestoreFailsWhenQuizCannotBeHidden(
        bool isPresent,
        bool isEnabled,
        string currentValue)
    {
        var error = Assert.Throws<MoodleAutomationException>(() => QuizSettingsPage.ResolveVisibilityToRestore(
            isPresent: isPresent,
            isEnabled: isEnabled,
            currentValue: currentValue));

        Assert.Equal(expected: MoodleProblem.QuizVisibilityUnavailable, actual: error.Problem);
    }

    [Fact]
    public async Task TaskCancellationAwaitAsyncCancelsPendingOperationsPromptly()
    {
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource();
        var waitTask = TaskCancellation.AwaitAsync(pending.Task, cts.Token);

        await cts.CancelAsync();

        await Assert.ThrowsAsync<TaskCanceledException>(() => waitTask);
        pending.SetException(new InvalidOperationException("Late fault after cancellation"));
    }

    [Fact]
    public void SectionSelectorEnforcesKindAndNormalizesNames()
    {
        MoodleSectionSelector defaultSelector = default;
        Assert.Equal(expected: MoodleSectionSelector.Default, actual: defaultSelector);
        Assert.Equal(expected: MoodleSectionSelectorKind.Number, actual: defaultSelector.Kind);
        Assert.Equal(expected: 0, actual: defaultSelector.Number.Value);
        Assert.Throws<InvalidOperationException>(() => _ = defaultSelector.Id);
        Assert.Throws<InvalidOperationException>(() => _ = defaultSelector.Name);

        MoodleSectionSelector byId = new MoodleSectionId(42);
        Assert.Equal(expected: MoodleSectionSelectorKind.Id, actual: byId.Kind);
        Assert.Equal(expected: 42, actual: byId.Id.Value);
        Assert.Throws<InvalidOperationException>(() => _ = byId.Number);
        Assert.Throws<InvalidOperationException>(() => _ = byId.Name);

        var byName = MoodleSectionSelector.ByName("  Week  1:\nIntro\u00A0 ");
        Assert.Equal(expected: MoodleSectionSelectorKind.Name, actual: byName.Kind);
        Assert.Equal(expected: "Week 1: Intro", actual: byName.Name);
        Assert.Equal(expected: MoodleSectionSelector.ByName("Week 1: Intro"), actual: byName);
        Assert.Throws<InvalidOperationException>(() => _ = byName.Number);
        Assert.Throws<InvalidOperationException>(() => _ = byName.Id);

        Assert.False(OptionalPlannedSection.Null.HasValue);
        Assert.Throws<InvalidOperationException>(() => _ = OptionalPlannedSection.Null.ValueOrThrow);
    }

    [Fact]
    public void CoursePageParseSectionsSortsNormalizesDeduplicatesAndRejectsInvalidRows()
    {
        using var validDoc = JsonDocument.Parse("""
            [
                { "number": 2, "id": 15, "name": "  Week\n  2\u00A0 " },
                { "number": 0, "id": 12, "name": "General" },
                { "number": 1, "id": 14, "name": "Topic 1" },
                { "number": 1, "id": 14, "name": "Topic 1" }
            ]
            """);

        var sections = CoursePage.ParseSections(validDoc.RootElement);

        Assert.Equal(expected: 3, actual: sections.Count);
        Assert.Equal(expected: 0, actual: sections[0].Number.Value);
        Assert.Equal(expected: 12, actual: sections[0].Id.Value);
        Assert.Equal(expected: "General", actual: sections[0].Name);
        Assert.Equal(expected: 1, actual: sections[1].Number.Value);
        Assert.Equal(expected: 14, actual: sections[1].Id.Value);
        Assert.Equal(expected: "Topic 1", actual: sections[1].Name);
        Assert.Equal(expected: 2, actual: sections[2].Number.Value);
        Assert.Equal(expected: 15, actual: sections[2].Id.Value);
        Assert.Equal(expected: "Week 2", actual: sections[2].Name);

        foreach (var invalidJson in new[]
        {
            """[{ "number": -1, "id": 12, "name": "General" }]""",
            """[{ "number": 0, "id": 0, "name": "General" }]""",
            """[{ "number": 0, "id": 12, "name": "General" }, { "number": 1, "id": 12, "name": "Conflict" }]""",
        })
        {
            using var invalidDoc = JsonDocument.Parse(invalidJson);
            var error = Assert.Throws<MoodleAutomationException>(() => CoursePage.ParseSections(invalidDoc.RootElement));
            Assert.Equal(expected: MoodleProblem.UnrecognizedPage, actual: error.Problem);
        }
    }

    [Theory]
    [InlineData("page-course-view-topics", false, true)]
    [InlineData("page-course-view-weeks", false, true)]
    [InlineData("page-course-view-tiles", true, true)]
    [InlineData("page-course-view-singleactivity", false, false)]
    [InlineData("page-course-view-social", false, false)]
    public void CoursePageRequiresNonEmptySectionsForSectionedCourseFormats(
        string bodyId,
        bool hasSectionListContainer,
        bool expectedRequired)
    {
        var actual = CoursePage.RequiresNonEmptySections(
            bodyId: bodyId,
            hasSectionListContainer: hasSectionListContainer);

        Assert.Equal(expected: expectedRequired, actual: actual);
    }

    [Fact]
    public void VerifyPlannedSectionAcceptsUnchangedAndLegacyFallbackAndRejectsMovedOrDeletedSection()
    {
        var sectionNumber0 = new MoodleCourseSection(0);
        var sectionNumber2 = new MoodleCourseSection(2);
        var sectionNumber3 = new MoodleCourseSection(3);
        var sectionId12 = new MoodleSectionId(12);
        var sectionId45 = new MoodleSectionId(45);
        var section0 = new ExistingSection(Number: sectionNumber0, Id: sectionId12, Name: "General");
        var section2 = new ExistingSection(Number: sectionNumber2, Id: sectionId45, Name: "Midterm");
        var section3Moved = new ExistingSection(Number: sectionNumber3, Id: sectionId45, Name: "Midterm");

        var legacyPlanned = new PlannedSection(
            Number: sectionNumber2,
            Id: OptionalMoodleSectionId.Null,
            Name: "");
        MoodleQuizApplier.VerifyPlannedSection(planned: legacyPlanned, currentSections: []);

        var planned = new PlannedSection(
            Number: sectionNumber2,
            Id: sectionId45,
            Name: "Midterm");
        MoodleQuizApplier.VerifyPlannedSection(planned: planned, currentSections: [section0, section2]);

        var movedError = Assert.Throws<MoodleAutomationException>(() =>
            MoodleQuizApplier.VerifyPlannedSection(planned: planned, currentSections: [section0, section3Moved]));
        Assert.Equal(expected: MoodleProblem.SectionChanged, actual: movedError.Problem);
        Assert.Contains(expectedSubstring: "moved from section 2 to section 3", actualString: movedError.Message);

        var deletedError = Assert.Throws<MoodleAutomationException>(() =>
            MoodleQuizApplier.VerifyPlannedSection(planned: planned, currentSections: [section0]));
        Assert.Equal(expected: MoodleProblem.SectionChanged, actual: deletedError.Problem);
        Assert.Contains(expectedSubstring: "no longer exists", actualString: deletedError.Message);
    }

    [Fact]
    public void SharedBanksAndQuizIndexParsersNormalizeAndDeduplicateByCmid()
    {
        using var banksDoc = JsonDocument.Parse("""
            [
                { "cmid": 12, "name": "  Exam\n  2026  " },
                { "cmid": 12, "name": "Duplicate Cmid" },
                { "cmid": 18, "name": "Course Question Bank" }
            ]
            """);
        var banks = QuestionBanksPage.ParseSharedBanks(banksDoc.RootElement);
        Assert.Equal(expected: 2, actual: banks.Count);
        Assert.Equal(expected: 12, actual: banks[0].Id.Value);
        Assert.Equal(expected: "Exam 2026", actual: banks[0].Name);
        Assert.Equal(expected: 18, actual: banks[1].Id.Value);
        Assert.Equal(expected: "Course Question Bank", actual: banks[1].Name);

        using var quizzesDoc = JsonDocument.Parse("""
            [
                { "cmid": 31, "title": "Quiz A" },
                { "cmid": 31, "title": "Quiz A Duplicate" },
                { "cmid": 33, "title": "Quiz B" }
            ]
            """);
        var quizzes = QuizIndexPage.ParseQuizzes(quizzesDoc.RootElement);
        Assert.Equal(expected: 2, actual: quizzes.Count);
        Assert.Equal(expected: 31, actual: quizzes[0].Id.Value);
        Assert.Equal(expected: "Quiz A", actual: quizzes[0].Title);
        Assert.Equal(expected: 33, actual: quizzes[1].Id.Value);
        Assert.Equal(expected: "Quiz B", actual: quizzes[1].Title);
    }

    [Fact]
    public void EnumValuesAndStepMetadataIncludeMoodle50QuestionBankMembers()
    {
        Assert.Equal(expected: 4, actual: (int) MoodleApplyStep.ImportQuestions);
        Assert.Equal(expected: 10, actual: (int) MoodleApplyStep.PublishQuiz);
        Assert.Equal(expected: 11, actual: (int) MoodleApplyStep.ReadSections);
        Assert.Equal(expected: 12, actual: (int) MoodleApplyStep.ReadQuestionBanks);
        Assert.Equal(expected: 13, actual: (int) MoodleApplyStep.CreateQuestionBank);
        Assert.False(MoodleApplySteps.IsMutating(MoodleApplyStep.ReadQuestionBanks));
        Assert.True(MoodleApplySteps.IsMutating(MoodleApplyStep.CreateQuestionBank));
        Assert.Equal(expected: "reading the course Question Banks", actual: MoodleApplySteps.Describe(MoodleApplyStep.ReadQuestionBanks));
        Assert.Equal(expected: "creating the Question Bank", actual: MoodleApplySteps.Describe(MoodleApplyStep.CreateQuestionBank));

        Assert.Equal(expected: 16, actual: (int) MoodleProblem.QuestionNotOffered);
        Assert.Equal(expected: 17, actual: (int) MoodleProblem.SlotCountMismatch);
        Assert.Equal(expected: 18, actual: (int) MoodleProblem.SectionChanged);
        Assert.Equal(expected: 19, actual: (int) MoodleProblem.QuestionBankChanged);
        Assert.Equal(expected: 20, actual: (int) MoodleProblem.QuestionBankNotFound);
        Assert.Equal(expected: 21, actual: (int) MoodleProblem.AmbiguousQuestionBank);

        var bankChangedMessage = new MoodleAutomationException(MoodleProblem.QuestionBankChanged, detail: "").Message;
        var bankNotFoundMessage = new MoodleAutomationException(MoodleProblem.QuestionBankNotFound, detail: "").Message;
        var ambiguousBankMessage = new MoodleAutomationException(MoodleProblem.AmbiguousQuestionBank, detail: "").Message;
        Assert.Contains(expectedSubstring: "changed after preflight", actualString: bankChangedMessage);
        Assert.Contains(expectedSubstring: "could not be found", actualString: bankNotFoundMessage);
        Assert.Contains(expectedSubstring: "Multiple shared Question Banks", actualString: ambiguousBankMessage);

        Assert.False(OptionalPlannedQuestionBank.Null.HasValue);
        Assert.Throws<InvalidOperationException>(() => _ = OptionalPlannedQuestionBank.Null.ValueOrThrow);
    }

    [Fact]
    public void AllLabelExtractionScriptsUseSharedBootstrap5HiddenTextStripping()
    {
        string[] scripts =
        [
            MoodleSelectors.Course.ReadSectionsScript,
            MoodleSelectors.QuizIndex.ReadLinksScript,
            MoodleSelectors.Categories.ReadClassicScript,
            MoodleSelectors.QuestionBank.ReadRowsScript,
            MoodleSelectors.QuestionBanks.ReadSharedBanksScript,
        ];
        foreach (var script in scripts)
        {
            Assert.Contains(expectedSubstring: ".visually-hidden", actualString: script);
            Assert.Contains(expectedSubstring: ".visually-hidden-focusable", actualString: script);
            Assert.Contains(expectedSubstring: ".sr-only", actualString: script);
            Assert.Contains(expectedSubstring: ".accesshide", actualString: script);
        }
        Assert.Contains(expectedSubstring: "userId > 1", actualString: MoodleSelectors.Page.SignedInOnOriginScript);
        Assert.Contains(expectedSubstring: "hasLoginPrompt", actualString: MoodleSelectors.Page.SignedInOnOriginScript);
        Assert.Contains(expectedSubstring: "contextid", actualString: MoodleSelectors.Page.ReadConfigScript);
    }

    [Fact]
    public void PreflightBankProbeEnforcesModeOnAccessors()
    {
        var courseId = new MoodleCourseId(5);
        var contextId = new MoodleContextId(11);
        var course = new MoodleCourse(Id: courseId, Context: contextId);
        var courseProbe = PreflightBankProbe.ForCourse(new CourseCategories(Course: course, Categories: []));
        Assert.Equal(expected: QuestionBankMode.Course, actual: courseProbe.Mode);
        Assert.Equal(expected: course, actual: courseProbe.CourseCategories.Course);
        Assert.Throws<InvalidOperationException>(() => _ = courseProbe.SharedBanks);

        var sharedProbe = PreflightBankProbe.ForSharedBanks(new CourseQuestionBanks(Course: course, Banks: []));
        Assert.Equal(expected: QuestionBankMode.SharedModule, actual: sharedProbe.Mode);
        Assert.Equal(expected: course, actual: sharedProbe.SharedBanks.Course);
        Assert.Throws<InvalidOperationException>(() => _ = sharedProbe.CourseCategories);
    }

    [Fact]
    public async Task BankCreationLockSerializesSameSiteCourseBankAndAllowsDistinctBanks()
    {
        var baseUrl = new Uri("https://moodle.example.edu/sub/");
        var upperBaseUrl = new Uri("https://MOODLE.EXAMPLE.EDU/sub");
        var course = new MoodleCourseId(5);
        var firstKey = MoodleQuizApplier.SiteBankKey.From(baseUrl: baseUrl, courseId: course, name: "Shared  Bank");
        var sameKey = MoodleQuizApplier.SiteBankKey.From(baseUrl: upperBaseUrl, courseId: course, name: "shared bank");
        var otherKey = MoodleQuizApplier.SiteBankKey.From(baseUrl: baseUrl, courseId: course, name: "Other Bank");

        var firstHandle = await MoodleQuizApplier.AcquireBankCreationLockAsync(firstKey, CancellationToken.None);
        try
        {
            using var otherHandle = await MoodleQuizApplier.AcquireBankCreationLockAsync(otherKey, CancellationToken.None);

            var secondAcquire = MoodleQuizApplier.AcquireBankCreationLockAsync(sameKey, CancellationToken.None);
            Assert.False(secondAcquire.IsCompleted);

            firstHandle.Dispose();
            using var secondHandle = await secondAcquire.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            firstHandle.Dispose();
        }
    }

    [Fact]
    public void DefaultQuestionBankLocationThrowsConsistentInvalidOperationException()
    {
        QuestionBankLocation uninitialized = default;
        Assert.Throws<InvalidOperationException>(() => _ = uninitialized.Kind);
        Assert.Throws<InvalidOperationException>(() => _ = uninitialized.Context);
        Assert.Throws<InvalidOperationException>(() => _ = uninitialized.CourseId);
        Assert.Throws<InvalidOperationException>(() => _ = uninitialized.ModuleId);
    }

    [Fact]
    public void VerifyBankMatchRejectsDeletedAndRenamedQuestionBanks()
    {
        var bankId = new MoodleCourseModuleId(55);
        ExistingQuestionBank[] current = [new ExistingQuestionBank(Id: bankId, Name: "Shared  Bank")];

        MoodleQuizApplier.VerifyBankMatch(banks: current, expectedId: bankId, expectedName: "shared bank");

        var missingError = Assert.Throws<MoodleAutomationException>(() =>
            MoodleQuizApplier.VerifyBankMatch(banks: [], expectedId: bankId, expectedName: "Shared Bank"));
        Assert.Equal(expected: MoodleProblem.QuestionBankChanged, actual: missingError.Problem);
        Assert.Contains(expectedSubstring: "no longer exists", actualString: missingError.Detail);

        ExistingQuestionBank[] renamed = [new ExistingQuestionBank(Id: bankId, Name: "Renamed Bank")];
        var renamedError = Assert.Throws<MoodleAutomationException>(() =>
            MoodleQuizApplier.VerifyBankMatch(banks: renamed, expectedId: bankId, expectedName: "Shared Bank"));
        Assert.Equal(expected: MoodleProblem.QuestionBankChanged, actual: renamedError.Problem);
        Assert.Contains(expectedSubstring: "was renamed", actualString: renamedError.Detail);
    }

    [Fact]
    public void PruneCreatedBanksRemovesDeletedAndRenamedEntriesForCourseOnly()
    {
        var course5 = new MoodleCourseId(5);
        var course9 = new MoodleCourseId(9);
        var keptKey = new MoodleQuizApplier.CreatedBankKey(CourseId: course5, Name: QuestionBankNameKey.From("Kept Bank"));
        var deletedKey = new MoodleQuizApplier.CreatedBankKey(CourseId: course5, Name: QuestionBankNameKey.From("Deleted Bank"));
        var renamedKey = new MoodleQuizApplier.CreatedBankKey(CourseId: course5, Name: QuestionBankNameKey.From("Renamed Bank"));
        var otherCourseKey = new MoodleQuizApplier.CreatedBankKey(CourseId: course9, Name: QuestionBankNameKey.From("Other Course Bank"));

        static QuestionBankLocation ModuleLocation(int moduleId, int contextId)
        {
            var module = new MoodleCourseModuleId(moduleId);
            var context = new MoodleContextId(contextId);
            return QuestionBankLocation.ForModule(moduleId: module, contextId: context);
        }

        var keptLocation = ModuleLocation(moduleId: 10, contextId: 100);
        var deletedLocation = ModuleLocation(moduleId: 11, contextId: 101);
        var renamedLocation = ModuleLocation(moduleId: 12, contextId: 102);
        var otherCourseLocation = ModuleLocation(moduleId: 13, contextId: 103);

        var createdBanks = new Dictionary<MoodleQuizApplier.CreatedBankKey, QuestionBankLocation>
        {
            [keptKey] = keptLocation,
            [deletedKey] = deletedLocation,
            [renamedKey] = renamedLocation,
            [otherCourseKey] = otherCourseLocation,
        };

        ExistingQuestionBank[] currentCourse5Banks =
        [
            new ExistingQuestionBank(Id: new MoodleCourseModuleId(10), Name: "kept   bank"),
            new ExistingQuestionBank(Id: new MoodleCourseModuleId(12), Name: "Different Name"),
        ];

        MoodleQuizApplier.PruneCreatedBanks(
            createdBanks: createdBanks,
            courseId: course5,
            currentBanks: currentCourse5Banks);

        Assert.True(createdBanks.ContainsKey(keptKey));
        Assert.False(createdBanks.ContainsKey(deletedKey));
        Assert.False(createdBanks.ContainsKey(renamedKey));
        Assert.True(createdBanks.ContainsKey(otherCourseKey));
    }

    private static void WriteZipTextEntry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static string ReadZipTextEntry(ZipArchive archive, string entryName)
    {
        var entry = archive.GetEntry(entryName);
        Assert.NotNull(entry);
        using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
