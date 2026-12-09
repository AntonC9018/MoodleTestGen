using System.Text.Json;
using MoodleTestGen.Moodle.Browser;
using MoodleTestGen.Moodle.Browser.Pages;

namespace MoodleTestGen.Moodle.Tests;

internal sealed class ChromiumFactAttribute : FactAttribute
{
    public ChromiumFactAttribute()
    {
        if (!ChromiumTestEnvironment.IsAvailable)
        {
            Skip = "No Chromium executable available for browser script fixture tests.";
        }
    }
}

internal static class ChromiumTestEnvironment
{
    private static readonly string[] CandidateExecutables =
    [
        "/usr/bin/google-chrome",
        "/usr/bin/google-chrome-stable",
        "/usr/bin/chromium",
        "/usr/bin/chromium-browser",
        "/run/current-system/sw/bin/brave",
        "/run/current-system/sw/bin/chromium",
        "/run/current-system/sw/bin/google-chrome-stable",
        "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
        "/Applications/Chromium.app/Contents/MacOS/Chromium",
        @"C:\Program Files\Google\Chrome\Application\chrome.exe",
        @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
    ];

    public static string? ExecutablePath { get; } = FindExecutable();

    public static bool IsAvailable => ExecutablePath is not null;

    public static MoodleConnectionOptions CreateOptions(string storageStatePath)
    {
        return new MoodleConnectionOptions
        {
            BaseUrl = new Uri("http://127.0.0.1:8500/"),
            StorageStatePath = storageStatePath,
            BrowserExecutablePath = ExecutablePath!,
            UiTimeout = TimeSpan.FromSeconds(5),
            LongTimeout = TimeSpan.FromSeconds(5),
        };
    }

    private static string? FindExecutable()
    {
        var configured = Environment.GetEnvironmentVariable("MOODLETESTGEN_MOODLE_BROWSER");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (File.Exists(configured))
            {
                return configured;
            }
        }
        foreach (var candidate in CandidateExecutables)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }
}

/// <summary>
/// Real-Chromium DOM fixture tests for Moodle 4.1–5.0 browser scripts and page readers,
/// runnable without a live Docker Moodle instance.
/// </summary>
public sealed class BrowserScriptFixtureTests
{
    [ChromiumFact]
    public async Task CourseOverviewReadsQuizzesExpandsCollapsedWaitsForLoadingAndRejectsMissingSection()
    {
        var tempRoot = Path.GetTempPath();
        var fileName = $"moodletestgen-browser-fixture-{Guid.NewGuid():N}.json";
        var tempState = Path.Combine(path1: tempRoot, path2: fileName);
        await using var session = await MoodleBrowserSession.OpenAsync(ChromiumTestEnvironment.CreateOptions(tempState));
        var page = session.Page;
        var quizIndex = new QuizIndexPage(session);

        // 1. Moodle 5.0 course/overview.php DOM with Bootstrap 5 .visually-hidden + duplicate cmid.
        const string overviewHtml = """
            <!doctype html>
            <html>
            <body id="page-course-overview">
              <div id="region-main">
                <div id="course-overview-page">
                  <div class="collapsable-section mb-3" id="quiz_overview_collapsible">
                    <div id="quiz_overview" class="content collapse show">
                      <div class="course-overview">
                        <table class="course-overview-table">
                          <tbody>
                            <tr data-mdl-overview-cmid="6">
                              <td><a href="http://127.0.0.1:8500/mod/quiz/view.php?id=6" class="activityname">Exam 2026<span class="visually-hidden"> Quiz</span></a></td>
                            </tr>
                            <tr data-mdl-overview-cmid="6">
                              <td><a href="http://127.0.0.1:8500/mod/quiz/view.php?id=6" class="activityname">Exam 2026</a></td>
                            </tr>
                            <tr data-mdl-overview-cmid="10">
                              <td><a href="http://127.0.0.1:8500/mod/quiz/view.php?id=10" class="activityname">Midterm<span class="visually-hidden-focusable"> Skip</span></a></td>
                            </tr>
                          </tbody>
                        </table>
                      </div>
                    </div>
                  </div>
                </div>
              </div>
            </body>
            </html>
            """;
        await page.SetContentAsync(overviewHtml);
        var parsedOverview = await quizIndex.ReadFromCurrentPageAsync(
            bodyId: MoodleSelectors.PageIds.CourseOverview,
            expectQuizzes: true);
        Assert.Equal(expected: 2, actual: parsedOverview.Count);
        Assert.Equal(expected: 6, actual: parsedOverview[0].Id.Value);
        Assert.Equal(expected: "Exam 2026", actual: parsedOverview[0].Title);
        Assert.Equal(expected: 10, actual: parsedOverview[1].Id.Value);
        Assert.Equal(expected: "Midterm", actual: parsedOverview[1].Title);

        // 2. Collapsed toggle click + Moodle 5.0 in-place AJAX load (sets data-loaded="true" without detaching container).
        const string collapsedLoadingHtml = """
            <!doctype html>
            <html>
            <body id="page-course-overview">
              <div id="region-main">
                <div id="course-overview-page">
                  <div class="collapsable-section mb-3" id="quiz_overview_collapsible">
                    <a id="toggle-quiz" class="collapseexpand" aria-controls="quiz_overview" aria-expanded="false" href="#quiz_overview">Quizzes</a>
                    <div id="quiz_overview" class="content collapse">
                      <div id="quiz-loading" data-region="loading-icon-container">Loading...</div>
                    </div>
                  </div>
                </div>
              </div>
              <script>
                document.getElementById('toggle-quiz').addEventListener('click', (event) => {
                  event.preventDefault();
                  event.currentTarget.setAttribute('aria-expanded', 'true');
                  setTimeout(() => {
                    const container = document.getElementById('quiz-loading');
                    container.innerHTML =
                      '<table class="course-overview-table"><tbody><tr><td>' +
                      '<a href="http://127.0.0.1:8500/mod/quiz/view.php?id=21">Loaded Quiz</a>' +
                      '</td></tr></tbody></table>';
                    container.dataset.loaded = 'true';
                  }, 50);
                });
              </script>
            </body>
            </html>
            """;
        await page.SetContentAsync(collapsedLoadingHtml);
        var loadedQuizzes = await quizIndex.ReadFromCurrentPageAsync(
            bodyId: MoodleSelectors.PageIds.CourseOverview,
            expectQuizzes: true);
        var loadedQuiz = Assert.Single(loadedQuizzes);
        Assert.Equal(expected: 21, actual: loadedQuiz.Id.Value);
        Assert.Equal(expected: "Loaded Quiz", actual: loadedQuiz.Title);

        // 3. Missing #quiz_overview_collapsible returns [] when course has no quizzes,
        //    but throws UnrecognizedPage when quizzes exist on the course page.
        const string emptyOverviewHtml = """
            <!doctype html>
            <html>
            <body id="page-course-overview">
              <div id="region-main">
                <div id="course-overview-page"></div>
              </div>
            </body>
            </html>
            """;
        await page.SetContentAsync(emptyOverviewHtml);
        var emptyQuizzes = await quizIndex.ReadFromCurrentPageAsync(
            bodyId: MoodleSelectors.PageIds.CourseOverview,
            expectQuizzes: false);
        Assert.Empty(emptyQuizzes);

        var missingSectionError = await Assert.ThrowsAsync<MoodleAutomationException>(
            () => quizIndex.ReadFromCurrentPageAsync(
                bodyId: MoodleSelectors.PageIds.CourseOverview,
                expectQuizzes: true));
        Assert.Equal(expected: MoodleProblem.UnrecognizedPage, actual: missingSectionError.Problem);

        // 4. Missing #course-overview-page container throws UnrecognizedPage.
        await page.SetContentAsync(
            """<!doctype html><html><body id="page-course-overview"><div id="region-main"></div></body></html>""");
        var missingContainerError = await Assert.ThrowsAsync<MoodleAutomationException>(
            () => quizIndex.ReadFromCurrentPageAsync(
                bodyId: MoodleSelectors.PageIds.CourseOverview,
                expectQuizzes: false));
        Assert.Equal(expected: MoodleProblem.UnrecognizedPage, actual: missingContainerError.Problem);
    }

    [ChromiumFact]
    public async Task SharedBanksSectionsGuestAutoLoginAndModalFilterScriptsWorkInChromium()
    {
        var tempRoot = Path.GetTempPath();
        var fileName = $"moodletestgen-browser-fixture-{Guid.NewGuid():N}.json";
        var tempState = Path.Combine(path1: tempRoot, path2: fileName);
        await using var session = await MoodleBrowserSession.OpenAsync(ChromiumTestEnvironment.CreateOptions(tempState));
        var page = session.Page;
        var banksPage = new QuestionBanksPage(session);

        // 1. Shared banks: canonical title links only, ignoring descriptions, nested lists, and private banks.
        const string banksHtml = """
            <!doctype html>
            <html>
            <body id="page-question-banks">
              <div id="region-main">
                <div class="shared-banks">
                  <div class="question-banks-list">
                    <ul class="list-unstyled">
                      <li class="d-flex mb-2 me-2">
                        <div class="flex-shrink-0 activityiconcontainer">
                          <a href="http://127.0.0.1:8500/mod/qbank/view.php?id=42"><img alt="icon" /></a>
                        </div>
                        <div class="flex-grow-1 align-self-center ms-3">
                          <a href="http://127.0.0.1:8500/mod/qbank/view.php?id=42">Shared Exam Bank<span class="visually-hidden"> Open</span></a>
                          <div class="manage-bank-actions d-inline-block"></div>
                          <div class="no-overflow">
                            <p>Related: <a href="http://127.0.0.1:8500/question/edit.php?cmid=43">Wrong Label From Description</a></p>
                            <ul>
                              <li><a href="http://127.0.0.1:8500/question/edit.php?cmid=43">Wrong Label From Nested List</a></li>
                              <li><a href="http://127.0.0.1:8500/mod/qbank/view.php?id=77">Spurious Bank From Nested List</a></li>
                            </ul>
                          </div>
                        </div>
                      </li>
                      <li class="d-flex mb-2 me-2">
                        <div class="flex-grow-1 align-self-center ms-3">
                          <a href="http://127.0.0.1:8500/question/edit.php?cmid=43">Direct Edit Bank<span class="badge">3</span></a>
                        </div>
                      </li>
                    </ul>
                  </div>
                </div>
                <div class="private-banks">
                  <div class="question-banks-list">
                    <ul>
                      <li>
                        <a href="http://127.0.0.1:8500/mod/quiz/view.php?id=99">Private Quiz Bank</a>
                        <a href="http://127.0.0.1:8500/mod/qbank/view.php?id=98">Should Be Ignored</a>
                      </li>
                    </ul>
                  </div>
                </div>
              </div>
            </body>
            </html>
            """;
        await page.SetContentAsync(banksHtml);
        var sharedBanks = await banksPage.ReadBanksFromCurrentDomAsync();
        Assert.Equal(expected: 2, actual: sharedBanks.Count);
        Assert.Equal(expected: 42, actual: sharedBanks[0].Id.Value);
        Assert.Equal(expected: "Shared Exam Bank", actual: sharedBanks[0].Name);
        Assert.Equal(expected: 43, actual: sharedBanks[1].Id.Value);
        Assert.Equal(expected: "Direct Edit Bank", actual: sharedBanks[1].Name);

        // Empty shared banks alert returns [].
        await page.SetContentAsync("""
            <!doctype html>
            <html>
            <body id="page-question-banks">
              <div id="region-main"><div class="alert alert-info">No question banks.</div></div>
            </body>
            </html>
            """);
        Assert.Empty(await banksPage.ReadBanksFromCurrentDomAsync());

        // Broken .shared-banks with 0 parsed entries throws UnrecognizedPage.
        await page.SetContentAsync("""
            <!doctype html>
            <html>
            <body id="page-question-banks">
              <div id="region-main"><div class="shared-banks"><div class="changed-markup"></div></div></div>
            </body>
            </html>
            """);
        var brokenListError = await Assert.ThrowsAsync<MoodleAutomationException>(
            () => banksPage.ReadBanksFromCurrentDomAsync());
        Assert.Equal(expected: MoodleProblem.UnrecognizedPage, actual: brokenListError.Problem);

        // Missing both .shared-banks and .alert.alert-info throws UnrecognizedPage.
        await page.SetContentAsync("""
            <!doctype html>
            <html>
            <body id="page-question-banks"><div id="region-main"></div></body>
            </html>
            """);
        var missingBanksRegionError = await Assert.ThrowsAsync<MoodleAutomationException>(
            () => banksPage.ReadBanksFromCurrentDomAsync());
        Assert.Equal(expected: MoodleProblem.UnrecognizedPage, actual: missingBanksRegionError.Problem);

        // 2. Course sections: Bootstrap 5 .visually-hidden / .visually-hidden-focusable stripping,
        //    and Course.QuizActivities ignores /mod/quiz/view.php hyperlinks inside labels/summaries.
        const string sectionsHtml = """
            <!doctype html>
            <html>
            <body id="page-course-view-topics">
              <div id="region-main">
                <ul data-for="course_sectionlist">
                  <li data-for="section" data-number="1" data-id="15">
                    <div class="course-section-header">
                      <h3 id="sectionid-15-title" class="sectionname">
                        <span class="visually-hidden">Select section </span>Examen<span class="visually-hidden"> Collapse</span><span class="visually-hidden-focusable"> Expand</span>
                      </h3>
                    </div>
                    <div class="summarytext">
                      <p>See <a href="http://127.0.0.1:8500/mod/quiz/view.php?id=999">Sample Quiz in another course</a></p>
                    </div>
                    <ul class="section">
                      <li class="activity modtype_label">
                        <div class="contentwithoutlink"><a href="http://127.0.0.1:8500/mod/quiz/view.php?id=998">Label link</a></div>
                      </li>
                    </ul>
                  </li>
                </ul>
              </div>
            </body>
            </html>
            """;
        await page.SetContentAsync(sectionsHtml);
        var sectionPayload = await page.Locator(MoodleSelectors.Course.SectionItems)
            .EvaluateAllAsync<JsonElement>(MoodleSelectors.Course.ReadSectionsScript);
        var parsedSections = CoursePage.ParseSections(sectionPayload);
        var section = Assert.Single(parsedSections);
        Assert.Equal(expected: "Examen", actual: section.Name);
        var labelQuizCount = await page.Locator(MoodleSelectors.Course.QuizActivities)
            .CountAsync();
        Assert.Equal(expected: 0, actual: labelQuizCount);

        await page.SetContentAsync("""
            <!doctype html>
            <html>
            <body id="page-course-view-topics">
              <div id="region-main">
                <ul class="section"><li class="activity modtype_quiz">Quiz 1</li></ul>
              </div>
            </body>
            </html>
            """);
        var actualQuizCount = await page.Locator(MoodleSelectors.Course.QuizActivities)
            .CountAsync();
        Assert.Equal(expected: 1, actual: actualQuizCount);

        // 3. Guest auto-login detection & M.cfg.contextid across Moodle 4.1–5.0.
        await page.SetContentAsync("""
            <!doctype html>
            <html>
            <body>
              <div class="usermenu"><span class="login"><a href="https://sso.example.edu/auth">Log in</a></span></div>
              <script>window.M = { cfg: { userId: 1, sesskey: 'abc', courseId: 2, courseContextId: 11, contextid: 77, language: 'en' } };</script>
            </body>
            </html>
            """);
        var guest50Config = await session.ReadConfigAsync();
        Assert.False(guest50Config.IsSignedIn);
        Assert.True(guest50Config.HasLoginPrompt);
        Assert.Equal(expected: new MoodleContextId(77), actual: guest50Config.ContextId.ValueOrThrow);

        await page.SetContentAsync("""
            <!doctype html>
            <html>
            <body>
              <div class="usermenu"><span class="login"><a href="https://sso.example.edu/auth">Log in</a></span></div>
              <script>window.M = { cfg: { sesskey: 'abc', courseId: 2, courseContextId: 11, contextid: 77, language: 'en' } };</script>
            </body>
            </html>
            """);
        var guest41Config = await session.ReadConfigAsync();
        Assert.False(guest41Config.IsSignedIn);
        Assert.True(guest41Config.HasLoginPrompt);

        await page.SetContentAsync("""
            <!doctype html>
            <html>
            <body>
              <div class="logininfo">You are logged in as Admin User (<a href="http://127.0.0.1:8401/login/logout.php?sesskey=abc">Log out</a>)</div>
              <script>window.M = { cfg: { sesskey: 'abc', courseId: 2, courseContextId: 11, contextid: 77, language: 'en' } };</script>
            </body>
            </html>
            """);
        var signedIn41Config = await session.ReadConfigAsync();
        Assert.True(signedIn41Config.IsSignedIn);
        Assert.False(signedIn41Config.HasLoginPrompt);

        await page.SetContentAsync("""
            <!doctype html>
            <html>
            <body>
              <div class="logininfo">You are using guest access (<a href="http://127.0.0.1:8401/login/index.php">Log in</a>)</div>
              <script>window.M = { cfg: { sesskey: 'abc', courseId: 2, courseContextId: 11, contextid: 77, language: 'en' } };</script>
            </body>
            </html>
            """);
        var guest41FooterConfig = await session.ReadConfigAsync();
        Assert.False(guest41FooterConfig.IsSignedIn);
        Assert.True(guest41FooterConfig.HasLoginPrompt);

        await page.SetContentAsync("""
            <!doctype html>
            <html>
            <body>
              <div class="usermenu"><span class="login"><a href="https://sso.example.edu/auth">Log in</a></span></div>
              <script>window.M = { cfg: { userId: 2, sesskey: 'abc', courseId: 2, courseContextId: 11, contextid: 77, language: 'en' } };</script>
            </body>
            </html>
            """);
        var signedIn50Config = await session.ReadConfigAsync();
        Assert.True(signedIn50Config.IsSignedIn);

        // 4. QuizEditPage Moodle 5.0 modal category selection and filtercondition matching scripts.
        const string modalFilterHtml = """
            <!doctype html>
            <html>
            <body>
              <div id="modal" class="modal show">
                <select id="filter-value-category">
                  <option value="10">Default</option>
                  <option value="42">Exam / Set1</option>
                </select>
                <div data-filtercondition='{"filter":{"category":{"values":[42]}}}'></div>
              </div>
              <script>
                window.__changed = false;
                document.getElementById('filter-value-category').addEventListener('change', () => {
                  window.__changed = true;
                });
              </script>
            </body>
            </html>
            """;
        await page.SetContentAsync(modalFilterHtml);
        var selectLocator = page.Locator(MoodleSelectors.QuizEdit.ModalCategoryFilterSelect);
        var selectedExisting = await selectLocator.EvaluateAsync<bool>(QuizEditPage.SelectCategoryOptionScript, arg: 42);
        Assert.True(selectedExisting);
        Assert.Equal(expected: "42", actual: await selectLocator.InputValueAsync());
        Assert.True(await page.EvaluateAsync<bool>("() => window.__changed"));

        var selectedMissing = await selectLocator.EvaluateAsync<bool>(QuizEditPage.SelectCategoryOptionScript, arg: 999);
        Assert.False(selectedMissing);

        var matchedFilter = await page.EvaluateAsync<bool>(
            QuizEditPage.FilterConditionMatchesCategoryScript,
            arg: new object[] { MoodleSelectors.QuizEdit.RandomFilterCondition, 42 });
        Assert.True(matchedFilter);

        var mismatchedFilter = await page.EvaluateAsync<bool>(
            QuizEditPage.FilterConditionMatchesCategoryScript,
            arg: new object[] { MoodleSelectors.QuizEdit.RandomFilterCondition, 10 });
        Assert.False(mismatchedFilter);

        string[] truthySubcategoryJson =
        [
            """{"filter":{"category":{"values":[42],"filteroptions":{"includesubcategories":true}}}}""",
            """{"filter":{"category":{"values":[42],"filteroptions":{"includesubcategories":1}}}}""",
            """{"filter":{"category":{"values":[42],"filteroptions":{"includesubcategories":"1"}}}}""",
        ];
        foreach (var rawCondition in truthySubcategoryJson)
        {
            await page.EvaluateAsync(
                "(raw) => { document.querySelector('[data-filtercondition]').dataset.filtercondition = raw; }",
                arg: rawCondition);
            var matchedWithSubcategories = await page.EvaluateAsync<bool>(
                QuizEditPage.FilterConditionMatchesCategoryScript,
                arg: new object[] { MoodleSelectors.QuizEdit.RandomFilterCondition, 42 });
            Assert.False(matchedWithSubcategories);
        }

        string[] falsySubcategoryJson =
        [
            """{"filter":{"category":{"values":[42],"filteroptions":{"includesubcategories":false}}}}""",
            """{"filter":{"category":{"values":[42],"filteroptions":{"includesubcategories":0}}}}""",
            """{"filter":{"category":{"values":[42],"filteroptions":{"includesubcategories":"0"}}}}""",
        ];
        foreach (var rawCondition in falsySubcategoryJson)
        {
            await page.EvaluateAsync(
                "(raw) => { document.querySelector('[data-filtercondition]').dataset.filtercondition = raw; }",
                arg: rawCondition);
            var matchedWithoutSubcategories = await page.EvaluateAsync<bool>(
                QuizEditPage.FilterConditionMatchesCategoryScript,
                arg: new object[] { MoodleSelectors.QuizEdit.RandomFilterCondition, 42 });
            Assert.True(matchedWithoutSubcategories);
        }
    }
}
