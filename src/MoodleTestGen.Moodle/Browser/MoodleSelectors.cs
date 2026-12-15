namespace MoodleTestGen.Moodle.Browser;

/// <summary>
/// Every CSS selector and page script the automation uses, in one place.
/// Rules: prefer ids and <c>data-*</c> attributes, then form <c>name</c> attributes and structural
/// classes, then ARIA roles without names. Never match visible (localized) text.
/// Each group names the <c>moodle/moodle</c> source that renders the markup.
/// </summary>
internal static class MoodleSelectors
{
    /// <summary>Bootstrap 4/5 and Moodle screen-reader / badge elements stripped before reading visible labels.</summary>
    internal const string HiddenTextSelector =
        ".accesshide, .sr-only, .visually-hidden, .visually-hidden-focusable, .badge";

    internal const string StripHiddenTextScript = $$"""
        (element, extraSelector = '') => {
            if (!element) {
                return '';
            }
            const clone = element.cloneNode(true);
            const selector = extraSelector
                ? `{{HiddenTextSelector}}, ${extraSelector}`
                : '{{HiddenTextSelector}}';
            clone.querySelectorAll(selector).forEach(node => node.remove());
            return clone.textContent ?? '';
        }
        """;

    /// <summary>lib/javascript-static.js and lib/amd/src/pending.js.</summary>
    internal static class Page
    {
        public const string IsIdleScript = "() => !window.M?.util?.pending_js || window.M.util.pending_js.length === 0";

        /// <summary>
        /// Reads <c>M.cfg</c> without <c>sesskey</c>'s value, which must never be logged.
        /// Moodle 4.3+ sets <c>M.cfg.userId</c> (0 = anonymous, 1 = guest, real accounts start at 2);
        /// 4.1 to 4.2 omit it and rely on <c>body.notloggedin</c> plus login prompts in the usermenu/logininfo.
        /// </summary>
        public const string ReadConfigScript = """
            () => {
                const cfg = window.M?.cfg;
                const hasMoodleConfig = Boolean(cfg);
                const hasConfigUserId = hasMoodleConfig && cfg.userId !== undefined && cfg.userId !== null;
                const hasSesskey = Boolean(cfg?.sesskey);
                const hasBody = Boolean(document.body);
                const hasNotLoggedInClass = hasBody && document.body.classList.contains('notloggedin');
                const hasLoginPrompt = Boolean(
                    document.querySelector(
                        '.usermenu .login a, [data-region="usermenu"] .login a, .logininfo a[href*="/login/"]:not([href*="/login/logout.php"])'
                    )
                );
                const isLoggedInBody = hasBody && !hasNotLoggedInClass;
                const domUserId = isLoggedInBody
                    ? (document.querySelector('#nav-notification-popover-container')?.getAttribute('data-userid')
                        ?? document.querySelector('[data-userid]')?.getAttribute('data-userid'))
                    : null;
                const toPositiveInt = (value) => {
                    const parsed = Number(value ?? 0);
                    return Number.isInteger(parsed) && parsed > 0 ? parsed : 0;
                };
                const userId = toPositiveInt(hasConfigUserId ? cfg.userId : domUserId);
                return {
                    hasMoodleConfig,
                    hasConfigUserId,
                    userId,
                    hasSesskey,
                    hasBody,
                    hasNotLoggedInClass,
                    hasLoginPrompt,
                    courseId: toPositiveInt(cfg?.courseId),
                    courseContextId: toPositiveInt(cfg?.courseContextId),
                    contextId: toPositiveInt(cfg?.contextid),
                    language: String(cfg?.language ?? ''),
                };
            }
            """;

        /// <summary>
        /// Checks that the current page is on <c>origin</c>, outside <c>/login/</c>, and signed in
        /// under the same 4.1–4.2 and 4.3+ rules as <see cref="MoodlePageConfig.IsSignedIn"/>.
        /// </summary>
        public const string SignedInOnOriginScript = $$"""
            (origin) => {
                if (location.origin !== origin || location.pathname.includes('/login/')) {
                    return false;
                }
                const config = ({{ReadConfigScript}})();
                if (!config.hasMoodleConfig || !config.hasSesskey) {
                    return false;
                }
                if (config.hasConfigUserId) {
                    return config.userId > 1;
                }
                return config.hasBody && !config.hasNotLoggedInClass && !config.hasLoginPrompt;
            }
            """;

        public const string PendingJsScript = "() => Array.from(window.M?.util?.pending_js ?? [], String)";

        /// <summary>The "Expand all" link of a moodleform with collapsible sections (lib/formslib.php).</summary>
        public const string ExpandAll = "form.mform a.collapseexpand[aria-expanded=\"false\"]";

        /// <summary>lib/outputrenderers.php, <c>fatal_error()</c>.</summary>
        public const string FatalError = "[data-rel=\"fatalerror\"]";

        /// <summary>
        /// Moodle derives the body id from the script path (<c>moodle_page::initialise_default_pagetype</c>),
        /// which identifies the page independently of the theme and language.
        /// </summary>
        public static string Body(string pageId) => $"body#{pageId}";
    }

    /// <summary>Body ids of the pages the automation visits.</summary>
    internal static class PageIds
    {
        public const string Login = "page-login-index";
        public const string Categories = "page-question-bank-managecategories-category";
        public const string QuestionBank = "page-question-edit";
        public const string Import = "page-question-bank-importquestions-import";
        public const string QuizIndex = "page-mod-quiz-index";
        public const string CourseOverview = "page-course-overview";
        public const string QuestionBanks = "page-question-banks";
        public const string QuestionBankModEdit = "page-mod-qbank-mod";
        public const string QuizForm = "page-mod-quiz-mod";
        public const string QuizView = "page-mod-quiz-view";
        public const string QuizEdit = "page-mod-quiz-edit";
        public const string Groups = "page-group-index";
        public const string AutoCreateGroups = "page-group-autogroup";
        public const string Participants = "page-course-view-participants";
        public const string CourseViewPrefix = "page-course-view-";
        public const string CourseViewTopics = "page-course-view-topics";
        public const string CourseViewWeeks = "page-course-view-weeks";
    }

    /// <summary>lib/templates/loginform.mustache.</summary>
    internal static class Login
    {
        public const string Path = "/login/index.php";
        public const string Username = "input#username[name=\"username\"]";
        public const string Password = "input#password[name=\"password\"]";
        public const string Submit = "#loginbtn";
        public const string ErrorMessage = "#loginerrormessage";
        public const string Captcha = ".login-form-recaptcha";
    }

    /// <summary>course/view.php with course/format/templates/local/content/section.mustache.</summary>
    internal static class Course
    {
        public const string SectionItems = "#region-main li[data-for=\"section\"]";
        public const string FallbackSectionItems = "#region-main li.section[id^=\"section-\"]";
        public const string SectionListContainer = "#region-main [data-for=\"course_sectionlist\"]";
        public const string QuizActivities = "#region-main .activity.modtype_quiz, #region-main .activitytitle.modtype_quiz";

        /// <summary>
        /// Reads every rendered course section inside <c>#region-main</c>.
        /// In Moodle 4.1–4.5 <c>section.mustache</c>, <c>data-number</c> (and <c>id="section-N"</c>)
        /// hold the 0-based section number while <c>data-id</c> holds <c>course_sections.id</c>.
        /// Section names prefer the rendered heading text (decoding entities like <c>&amp;</c>
        /// accurately) and fall back to HTML-decoded <c>data-sectionname</c> or course-index titles.
        /// </summary>
        public const string ReadSectionsScript = $$"""
            (items) => {
                const stripHiddenText = {{StripHiddenTextScript}};
                const parseNonNegativeInt = (value) => {
                    if (value === null || value === undefined || value === '') {
                        return -1;
                    }
                    const parsed = Number(value);
                    return Number.isInteger(parsed) && parsed >= 0 ? parsed : -1;
                };
                const parsePositiveInt = (value) => {
                    const parsed = parseNonNegativeInt(value);
                    return parsed > 0 ? parsed : 0;
                };
                const parseIdFromHref = (href) => {
                    try {
                        const url = new URL(href, document.baseURI);
                        if (url.pathname.endsWith('/course/section.php')) {
                            return parsePositiveInt(url.searchParams.get('id'));
                        }
                    } catch {
                    }
                    return 0;
                };
                const cleanText = (element) => {
                    return stripHiddenText(
                        element,
                        '.quickediticon, .sectionbadges, [data-region="sectionbadges"], .section_action_menu, .section-collapsemenu'
                    );
                };
                const decodeHtmlAttribute = (value) => {
                    if (!value) {
                        return '';
                    }
                    const template = document.createElement('template');
                    template.innerHTML = value;
                    return template.content.textContent ?? '';
                };
                const findOwnHeader = (item) => {
                    return item.querySelector(':scope > .section-item > .course-section-header')
                        ?? item.querySelector(':scope > .course-section-header')
                        ?? item;
                };
                const rows = [];
                for (const item of items) {
                    let number = parseNonNegativeInt(item.dataset.number);
                    if (number < 0 && item.id?.startsWith('section-')) {
                        number = parseNonNegativeInt(item.id.substring('section-'.length));
                    }

                    const ownHeader = findOwnHeader(item);
                    let id = parsePositiveInt(item.dataset.id);
                    if (id <= 0) {
                        id = parsePositiveInt(ownHeader.dataset?.id);
                    }
                    if (id <= 0) {
                        const titleWithId = ownHeader.querySelector(
                            '[data-for="section_title"][data-id], [id^="sectionid-"][id$="-title"]');
                        if (titleWithId) {
                            id = parsePositiveInt(titleWithId.dataset?.id);
                            if (id <= 0 && titleWithId.id?.startsWith('sectionid-') && titleWithId.id.endsWith('-title')) {
                                const middle = titleWithId.id.slice('sectionid-'.length, -'-title'.length);
                                id = parsePositiveInt(middle);
                            }
                        }
                    }
                    if (id <= 0) {
                        const sectionLink = ownHeader.querySelector('a[href*="section.php"]');
                        if (sectionLink) {
                            id = parseIdFromHref(sectionLink.href);
                        }
                    }

                    const heading = (id > 0 ? item.querySelector(`#sectionid-${id}-title`) : null)
                        ?? ownHeader.querySelector('.sectionname')
                        ?? ownHeader.querySelector('h1, h2, h3, h4, [data-for="section_title"]');
                    let name = cleanText(heading);
                    if (!name.trim() && item.dataset.sectionname) {
                        name = decodeHtmlAttribute(item.dataset.sectionname);
                    }
                    if (!name.trim()) {
                        const toggler = ownHeader.querySelector('a[aria-label]');
                        name = decodeHtmlAttribute(toggler?.getAttribute('aria-label') ?? '');
                    }
                    if (!name.trim() && id > 0) {
                        const courseIndexTitle = document.querySelector(
                            `#course-index-section-${id} [data-for="section_title"]`);
                        name = cleanText(courseIndexTitle);
                    }
                    rows.push({ number, id, name });
                }
                return rows;
            }
            """;
    }

    /// <summary>group/index.php with group/templates/index.mustache.</summary>
    internal static class Groups
    {
        public const string List = "select#groups";

        /// <summary>The label is "name (member count)". A course without groups has one blank option.</summary>
        public const string ReadOptionsScript = """
            (list) => Array.from(list.options)
                .filter(option => Number(option.value) > 0)
                .map(option => ({ id: Number(option.value), label: option.textContent.trim() }))
            """;
    }

    /// <summary>group/autogroup.php with group/autogroup_form.php.</summary>
    internal static class AutoCreateGroups
    {
        public const string NamingScheme = "input#id_namingscheme";
        public const string SplitBy = "select#id_groupby";
        public const string SplitIntoGroups = "groups";
        public const string Number = "input#id_number";
        public const string Grouping = "select#id_grouping";
        public const string NoGrouping = "0";

        /// <summary>
        /// Only lists cohorts with members in the course, and is a hidden input when there are none.
        /// </summary>
        public const string Cohort = "select#id_cohortid";

        public const string Submit = "input#id_submitbutton[name=\"submitbutton\"]";
        public const string ValidationErrors = ".invalid-feedback:not(:empty)";
    }

    /// <summary>The manual enrolment button of user/index.php (enrol/manual/lib.php).</summary>
    internal static class Participants
    {
        public const string ManualEnrolmentId = ".enrol_manual_plugin input[name=\"enrolid\"]";

        /// <summary>
        /// Reads the preselected role from the HTML of the "Enrol users" dialog
        /// (enrol/manual/classes/enrol_users_form.php); 0 when the user cannot assign the default role.
        /// </summary>
        public const string ReadDefaultRoleScript = """
            (html) => {
                const dialog = new DOMParser().parseFromString(html, 'text/html');
                const option = dialog.querySelector('select[name="roletoassign"] option[selected]');
                return Number(option?.value ?? 0);
            }
            """;
    }

    /// <summary>mod/quiz/index.php and Moodle 5.0+ course/overview.php.</summary>
    internal static class QuizIndex
    {
        public const string QuizLinks =
            "#region-main table a[href^=\"view.php?id=\"], #region-main table a[href*=\"/mod/quiz/view.php?id=\"]";

        public const string OverviewPage = "#course-overview-page";
        public const string OverviewQuizSection = "#quiz_overview_collapsible";
        public const string OverviewQuizContent = "#quiz_overview";
        public const string OverviewQuizCollapsedToggle =
            "#quiz_overview_collapsible a[aria-controls=\"quiz_overview\"][aria-expanded=\"false\"]";
        public const string OverviewQuizLoading =
            "#quiz_overview [data-region=\"loading-icon-container\"]:not([data-loaded=\"true\"])";
        public const string OverviewQuizTable = "#quiz_overview table";
        public const string OverviewQuizLinks =
            "#quiz_overview table a[href*=\"/mod/quiz/view.php?id=\"], #quiz_overview table a[href^=\"view.php?id=\"]";

        public const string ReadLinksScript = $$"""
            (links) => {
                const stripHiddenText = {{StripHiddenTextScript}};
                return links.flatMap(link => {
                    const url = new URL(link.href, document.baseURI);
                    if (!url.pathname.endsWith('/mod/quiz/view.php')) {
                        return [];
                    }
                    const id = Number(url.searchParams.get('id'));
                    if (!Number.isInteger(id) || id <= 0) {
                        return [];
                    }
                    const title = stripHiddenText(link).replace(/\s+/g, ' ').trim();
                    if (!title) {
                        return [];
                    }
                    return [{ cmid: id, title }];
                });
            }
            """;
    }

    /// <summary>Moodle 5.0+ question/banks.php and mod/qbank/mod_form.php.</summary>
    internal static class QuestionBanks
    {
        public const string SharedBanksContainer = "#region-main .shared-banks";
        public const string EmptyBanksAlert = "#region-main .alert.alert-info";
        public const string BankItems =
            "#region-main .shared-banks .question-banks-list > ul > li";

        /// <summary>
        /// Reads each shared <c>mod_qbank</c> entry's canonical title link from
        /// <c>question/templates/question_banks_list.mustache</c>, ignoring icon links,
        /// <c>.manage-bank-actions</c>, and any links or nested lists inside user-authored descriptions.
        /// </summary>
        public const string ReadSharedBanksScript = $$"""
            (items) => {
                const stripHiddenText = {{StripHiddenTextScript}};
                const seen = new Map();
                const parseCmid = (link) => {
                    let url;
                    try {
                        url = new URL(link.href, document.baseURI);
                    } catch {
                        return 0;
                    }
                    let cmid = 0;
                    if (url.pathname.endsWith('/mod/qbank/view.php')) {
                        cmid = Number(url.searchParams.get('id'));
                    } else if (url.pathname.endsWith('/question/edit.php')) {
                        cmid = Number(url.searchParams.get('cmid'));
                    } else {
                        return 0;
                    }
                    return Number.isInteger(cmid) && cmid > 0 ? cmid : 0;
                };
                for (const item of items) {
                    if (item.closest('.private-banks') || item.parentElement?.closest('li')) {
                        continue;
                    }
                    let candidates = item.querySelectorAll(
                        ':scope > div:not(.activityiconcontainer):not(.manage-bank-actions) > a'
                    );
                    if (candidates.length === 0) {
                        candidates = item.querySelectorAll(':scope > a');
                    }
                    for (const link of candidates) {
                        const cmid = parseCmid(link);
                        if (cmid <= 0) {
                            continue;
                        }
                        const name = stripHiddenText(link).replace(/\s+/g, ' ').trim();
                        if (!name) {
                            continue;
                        }
                        if (!seen.has(cmid)) {
                            seen.set(cmid, name);
                        }
                        break;
                    }
                }
                return Array.from(seen, ([cmid, name]) => ({ cmid, name }));
            }
            """;

        public const string Name = "input#id_name[name=\"name\"]";
        public const string Submit = "input#id_submitbutton[name=\"submitbutton\"], input#id_submitbutton2[name=\"submitbutton2\"]";
        public const string ValidationErrors = ".invalid-feedback:not(:empty)";
    }

    /// <summary>question/bank/managecategories/category.php and its templates.</summary>
    internal static class Categories
    {
            /// <summary>Moodle 4.5 reactive category manager: one list per context (templates/categorylist.mustache).</summary>
        public const string ReactiveCategoryLists = "ul.qbank_managecategories-categorylist[data-contextid]";

        public const string ReactiveItems = "li.qbank_managecategories-item[data-categoryid][data-contextid]";

        /// <summary>Moodle 4.1 to 4.4 static list (templates/listitem.mustache).</summary>
        public const string ClassicItemLinks = "li > b > a[href*=\"cat=\"]";

        /// <summary>
        /// Reads the 4.1 to 4.4 nested list: each item's link carries <c>cat=id,ctx</c>, and its text is
        /// the name followed by an optional idnumber badge and a mandatory <c>" (count)"</c>. Internal
        /// spaces inside the category name are preserved; trimming and stripping the trailing count happen
        /// in <see cref="Pages.QuestionCategoryPage.NormalizeClassicCategoryName"/>.
        /// </summary>
        public const string ReadClassicScript = $$"""
            (links) => {
                const stripHiddenText = {{StripHiddenTextScript}};
                return links.map(link => {
                    const name = stripHiddenText(link);
                    const cat = new URL(link.href, document.baseURI).searchParams.get('cat');
                    const item = link.closest('li');
                    const parentItem = item.parentElement.closest('li');
                    const parentLink = parentItem?.querySelector(':scope > b > a[href*="cat="]');
                    const parentCat = parentLink
                        ? new URL(parentLink.href, document.baseURI).searchParams.get('cat')
                        : '';
                    return { cat, name, parentCat };
                });
            }
            """;

        /// <summary>Reads the 4.5 reactive list (templates/category.mustache data attributes).</summary>
        public const string ReadReactiveScript = """
            (items) => items.map(item => ({
                cat: `${item.dataset.categoryid},${item.dataset.contextid}`,
                name: item.dataset.categoryname,
                parentCat: `${item.dataset.parent},${item.dataset.contextid}`,
            }))
            """;
    }

    /// <summary>question/edit.php and question/classes/local/bank/*_column.php.</summary>
    internal static class QuestionBank
    {
        public const string Table = "table#categoryquestions";
        public const string Pagination = "#questionscontainer .pagination, .categoryquestionscontainer .pagination";

        /// <summary>
        /// Reads every row: id from <c>checkq{id}</c>, name from the in-place editable value or label,
        /// idnumber from the non-tag badge next to it (question_name_idnumber_tags_column.php), and
        /// hidden status from the row's <c>dimmed_text</c> class (question/classes/local/bank/view.php).
        /// Signals <c>missingNameColumn: true</c> if any question row lacks the <c>qnameidnumbertags</c> cell.
        /// </summary>
        public const string ReadRowsScript = $$"""
            (rows) => {
                const stripHiddenText = {{StripHiddenTextScript}};
                let missingNameColumn = false;
                const questions = [];
                for (const row of rows) {
                    const checkbox = row.querySelector('input[type="checkbox"][id^="checkq"]');
                    if (!checkbox) {
                        continue;
                    }
                    const id = Number(checkbox.id.substring('checkq'.length));
                    const cell = row.querySelector('td.qnameidnumbertags, th.qnameidnumbertags');
                    if (!cell) {
                        missingNameColumn = true;
                        continue;
                    }
                    const editable = cell.querySelector('[data-inplaceeditable][data-value]');
                    let name = editable?.dataset.value;
                    if (name === undefined) {
                        const label = cell.querySelector(`label[for="checkq${id}"], .questionname`);
                        name = stripHiddenText(label).replace(/\s+/g, ' ').trim();
                    }
                    const badge = Array.from(cell.querySelectorAll('span.badge'))
                        .find(element => !element.closest('.tag_list'));
                    const idNumber = badge ? badge.textContent.trim() : '';
                    const isHidden = row.classList.contains('dimmed_text');
                    questions.push({ id, name, idNumber, isHidden });
                }
                return { missingNameColumn, rows: questions };
            }
            """;
    }

    /// <summary>question/bank/importquestions/import.php, lib/form/filepicker.php, repository/filepicker.js.</summary>
    internal static class Import
    {
        public const string FormatXml = "input#id_format_xml[name=\"format\"][value=\"xml\"]";
        public const string Category = "select#id_category[name=\"category\"]";
        public const string CategoryFromFile = "input#id_catfromfile[name=\"catfromfile\"]";
        public const string ContextFromFile = "input#id_contextfromfile[name=\"contextfromfile\"]";
        public const string MatchGrades = "select#id_matchgrades[name=\"matchgrades\"]";
        public const string StopOnError = "select#id_stoponerror[name=\"stoponerror\"]";
        public const string ChooseFile = "input.fp-btn-choose[name=\"newfilechoose\"]";
        public const string FilePickerDialog = ".file-picker.fp-generallayout";
        public const string UploadForm = ".fp-upload-form";
        public const string UploadRepository = ".fp-repo-area .fp-repo:has(img.fp-repo-icon[src*=\"repository_upload\"])";
        public const string UploadInput = ".fp-upload-form input[type=\"file\"][name=\"repo_upload_file\"]";
        public const string UploadButton = ".fp-upload-form button.fp-upload-btn";
        public const string ChosenFileName = ".filepicker-filename";
        public const string Submit = "input#id_submitbutton[name=\"submitbutton\"]";
        public const string SuccessContinue = ".continuebutton form[action*=\"/question/edit.php\"]";
        public const string Errors = "div.alert.alert-danger, " + Page.FatalError;
        public const string FormValidationErrors = ".invalid-feedback:not(:empty), .form-control-feedback:not(:empty)";
    }

    /// <summary>course/modedit.php with mod/quiz/mod_form.php.</summary>
    internal static class QuizForm
    {
        public const string Name = "input#id_name[name=\"name\"]";
        public const string TimeLimitEnabled = "input#id_timelimit_enabled";
        public const string TimeLimitNumber = "input#id_timelimit_number";
        public const string TimeLimitUnit = "select#id_timelimit_timeunit";
        public const string Attempts = "select#id_attempts";
        public const string GradeMethod = "select#id_grademethod";
        public const string ShuffleAnswers = "select#id_shuffleanswers";
        public const string Visible = "select#id_visible[name=\"visible\"]";
        public const string AccessRestrictions = "[name=\"availabilityconditionsjson\"]";
        public const string SaveAndDisplay = "input#id_submitbutton[name=\"submitbutton\"]";
        public const string ValidationErrors = ".invalid-feedback:not(:empty)";

        /// <summary>The date_time_selector element (lib/form/datetimeselector.php) for a field.</summary>
        public static string DateEnabled(string field) => $"input#id_{field}_enabled";

        public static string DatePart(string field, string part) => $"select#id_{field}_{part}";

        /// <summary>One checkbox of the review options matrix, e.g. <c>id_marksclosed</c>.</summary>
        public static string ReviewOption(string item, string time) => $"input[type=\"checkbox\"]#id_{item}{time}";
    }

    /// <summary>mod/quiz/edit.php with mod/quiz/classes/output/edit_renderer.php.</summary>
    internal static class QuizEdit
    {
        /// <summary>The "Add" toggle of the action menu at the end of the quiz; absent once attempts exist.</summary>
        public const string AddMenu = ".last-add-menu span.add-menu";

        public const string AddFromBank = ".last-add-menu a.add-menu[data-action=\"questionbank\"]";
        public const string AddRandom = ".last-add-menu a.add-menu[data-action=\"addarandomquestion\"]";
        public const string Slots = "li.activity.slot[id^=\"slot-\"]";
        public const string RandomSlots = "li.activity.slot.qtype_random[id^=\"slot-\"]";
        public const string ShuffleQuestions = "input[type=\"checkbox\"][data-action=\"shuffle_questions\"]";
        public const string MaximumGrade = "form.quizsavegradesform input#inputmaxgrade[name=\"maxgrade\"]";
        public const string SaveMaximumGrade = "form.quizsavegradesform input[type=\"submit\"][name=\"savechanges\"]";

        /// <summary>mod/quiz/amd/src/modal_quiz_question_bank.js.</summary>
        public const string BankModalForm = ".modal.show form#questionsubmit";
        public const string BankModalTable = ".modal.show form#questionsubmit table#categoryquestions";
        public const string BankModalAdd = ".modal.show form#questionsubmit input[type=\"submit\"][name=\"add\"]";
        public const string SwitchBankButton = ".modal.show button[data-action=\"switch-question-bank\"]";
        public const string ModalCategoryFilterSelect = ".modal.show select#filter-value-category";
        public const string ModalIncludeSubcategories = ".modal.show input[name=\"category-subcategories\"]";
        public const string ModalApplyFilters = ".modal.show button[data-filteraction=\"apply\"]";
        public const string ModalShowAll = ".modal.show button[data-filteraction=\"showall\"][data-status=\"0\"]";

        public static string SwitchBankLink(int bankCmid) => $".modal.show a[data-newmodid=\"{bankCmid}\"]";

        public static string BankModalCheckbox(int questionId) => $".modal.show input#checkq{questionId}[type=\"checkbox\"]";

        /// <summary>
        /// mod/quiz/amd/src/modal_add_random_question.js: 4.3+ uses a <c>core/datafilter</c> form with
        /// <c>#menurandomcount</c>; 4.1 to 4.2 use the classic addrandomform.php fields.
        /// </summary>
        public const string RandomForm = ".modal.show #add_random_question_form, .modal.show form.mform";
        public const string RandomFilterCondition = ".modal.show [data-filtercondition]";
        public const string RandomCountDataFilter = ".modal.show select#menurandomcount";
        public const string RandomSubmitDataFilter = ".modal.show input[type=\"submit\"][name=\"addrandom\"]";
        public const string RandomCategoryClassic = ".modal.show select#id_category[name=\"category\"]";
        public const string RandomCountClassic = ".modal.show select#id_numbertoadd";
        public const string RandomSubmitClassic = ".modal.show input[type=\"submit\"][name=\"existingcategory\"]";
    }
}
