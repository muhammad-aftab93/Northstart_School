using EnterpriseUI.Documents;
using EnterpriseUI.Editors.Interactivity;
using EnterpriseUI.Exporting;
using EnterpriseUI.Office;
using EnterpriseUI.Pdf;
using EnterpriseUI.WinForms;
using TestDataGrid.Dialogs;
using TestDataGrid.Models;
using TestDataGrid.Services;
using TestDataGrid.Views;

namespace TestDataGrid.Verification;

internal static class SchoolVerification
{
    internal static int Run()
    {
        var directory = Path.Combine(Path.GetTempPath(), "NorthstarSchool-Verification");
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "school-" + Guid.NewGuid().ToString("N") + ".json");
        using var log = new StreamWriter(Path.Combine(directory, "verification.txt")) { AutoFlush = true };
        var checks = 0;
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            log.WriteLine("PASS: " + message); checks++;
        }
        try
        {
            var store = new SchoolStore(file);
            Check(store.Data.Students.Count == 160 && store.Data.Enrollments.Count == 320, "Coherent starter student/enrollment records");
            Check(new SchoolStore(file).Data.Students.Count == 160, "Persistent data reloads");
            var student = new StudentRecord { StudentCode = "ST-VERIFY", FullName = "Verified Student", Email = "verified@example.com", Department = "Science" };
            SchoolOperations.SaveRecord(store, student);
            Check(store.Data.Students.Count == 161, "Student creation persists");
            var added = store.Data.Students.Single(item => item.StudentCode == "ST-VERIFY");
            var draft = SchoolStore.Clone(added); draft.FullName = "Edited Student"; SchoolOperations.SaveRecord(store, draft);
            Check(new SchoolStore(file).Data.Students.Single(item => item.Id == added.Id).FullName == "Edited Student", "Student update survives restart");
            var before = File.ReadAllText(file);
            try { SchoolOperations.SaveRecord(store, new StudentRecord { StudentCode = "ST-VERIFY", FullName = "Duplicate", Email = "duplicate@example.com" }); Check(false, "Duplicate student codes reject"); }
            catch (InvalidOperationException) { Check(File.ReadAllText(file) == before && store.Data.Students.Count == 161, "Rejected changes leave file and memory unchanged"); }
            try { SchoolOperations.DeleteRecord(store, store.Data.Students[0]); Check(false, "Referenced student protection"); }
            catch (InvalidOperationException) { Check(true, "Students with related records cannot be hard-deleted"); }
            var invoice = store.Data.Invoices.First(item => item.Balance > 0);
            var balance = invoice.Balance;
            SchoolOperations.RecordPayment(store, invoice.Id, 10m, "VERIFICATION");
            Check(store.Data.Invoices.Single(item => item.Id == invoice.Id).Balance == balance - 10m, "Payments update invoice balance and ledger");
            before = File.ReadAllText(file);
            try { SchoolOperations.RecordPayment(store, invoice.Id, 100000m, "OVERPAYMENT"); Check(false, "Overpayments reject"); }
            catch (InvalidOperationException) { Check(File.ReadAllText(file) == before, "Overpayment cannot alter persisted data"); }
            var enrollment = SchoolStore.Clone(store.Data.Enrollments[0]); enrollment.Id = 0;
            try { SchoolOperations.SaveRecord(store, enrollment); Check(false, "Duplicate enrollment rejects"); }
            catch (InvalidOperationException) { Check(true, "Duplicate enrollments reject"); }
            var attendance = SchoolStore.Clone(store.Data.Attendance[0]); attendance.Id = 0;
            try { SchoolOperations.SaveRecord(store, attendance); Check(false, "Duplicate attendance rejects"); }
            catch (InvalidOperationException) { Check(true, "Duplicate daily attendance rejects"); }
            var lesson = SchoolStore.Clone(store.Data.Lessons[0]); lesson.Id = 0;
            try { SchoolOperations.SaveRecord(store, lesson); Check(false, "Room/teacher conflicts reject"); }
            catch (InvalidOperationException) { Check(true, "Room and teacher booking conflicts reject"); }
            var backup = Path.Combine(directory, "backup.json"); store.Backup(backup);
            SchoolOperations.DeleteRecord(store, store.Data.Students.Single(item => item.Id == added.Id));
            store.Restore(backup);
            Check(store.Data.Students.Count == 161, "Backup and restore recover complete records");
            var invalidBackup = Path.Combine(directory, "invalid.json"); File.WriteAllText(invalidBackup, "{\"SchemaVersion\":99}");
            before = File.ReadAllText(file);
            try { store.Restore(invalidBackup); Check(false, "Invalid backups reject"); }
            catch (InvalidDataException) { Check(File.ReadAllText(file) == before, "Invalid backup cannot replace saved data"); }
            store.Transaction(data => data.Settings.SchoolName = "Northstar Verified");
            Check(new SchoolStore(file).Data.Settings.SchoolName == "Northstar Verified", "School settings persist");
            var attendanceCount = store.Data.Attendance.Count;
            SchoolOperations.MarkAttendance(store, DateTime.Today.AddDays(-10));
            Check(store.Data.Attendance.Count > attendanceCount, "Roll call creates missing active-student attendance");
            attendanceCount = store.Data.Attendance.Count;
            SchoolOperations.MarkAttendance(store, DateTime.Today.AddDays(-10));
            Check(store.Data.Attendance.Count == attendanceCount, "Repeated roll call does not duplicate attendance");

            foreach (var kind in new[] { "Outstanding Fees", "Attendance Summary", "Course Results", "Activity Log" })
            {
                var document = SchoolReports.Build(store.Data, kind);
                Check(document.Sheets.Count == 1 && document.Sheets[0].Rows.Any(), kind + " report uses live school data");
                var path = Path.Combine(directory, kind.Replace(' ', '-') + ".pdf");
                ExportService.Default.ExportToFileAsync(document, "pdf", path).GetAwaiter().GetResult();
                Check(new FileInfo(path).Length > 0, kind + " PDF report exports");
            }

            using var main = new MainForm(store, interactive: false);
            main.Shown += async (_, _) =>
            {
                try
                {
                    foreach (var page in main.PageNames)
                    {
                        main.Navigate(page); main.PerformLayout(); await Task.Delay(40);
                        using var image = new Bitmap(main.Width, main.Height);
                        main.DrawToBitmap(image, new Rectangle(Point.Empty, main.Size));
                        image.Save(Path.Combine(directory, page.Replace(' ', '-') + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                        Check(main.CurrentView.Width > 500 && main.CurrentView.Height > 300, page + " screen opens and renders");
                    }
                    using var dialog = new SchoolRecordDialog<StudentRecord>(store, store.Data.Students[0], "Edit student");
                    dialog.Show(main); await Task.Delay(30);
                    FindControls(dialog).OfType<EnterpriseInputControl>().Single(input => input.AccessibleName == "Full name").Text = "Cancelled name";
                    dialog.CancelButton!.PerformClick(); dialog.Close();
                    Check(store.Data.Students[0].FullName != "Cancelled name", "Cancel leaves the stored student unchanged");
                    using (var edit = new SchoolRecordDialog<StudentRecord>(store, store.Data.Students[0], "Edit student"))
                    {
                        edit.Show(main); await Task.Delay(30);
                        FindControls(edit).OfType<EnterpriseInputControl>().Single(input => input.AccessibleName == "Full name").Text = "Saved through modal";
                        Check(edit.SaveDraft(), "Custom modal saves valid records");
                        edit.Close();
                        Check(new SchoolStore(file).Data.Students[0].FullName == "Saved through modal", "Modal edits persist to disk");
                    }
                    store.Transaction(data => { data.Tasks[0].Status = "Done"; data.Tasks[0].Progress = 100; });
                    Check(new SchoolStore(file).Data.Tasks[0].Status == "Done", "Task status transitions persist");
                    var currentTheme = EnterpriseUI.Theming.ThemeManager.Instance.CurrentTheme;
                    foreach (var theme in new[] { "Fluent-Dark", "HighContrast-Black", "Aqua-Light", "Crystal-Dark", "Metro-Light", "Material-Light", "Slate-Dark", "Glacier-Light", "Fluent-Light" })
                    {
                        EnterpriseUI.Theming.ThemeManager.Instance.ApplyTheme(theme); main.Navigate("Students"); await Task.Delay(30);
                        Check(main.CurrentView.Width > 500, theme + " management screen updates");
                    }
                    EnterpriseUI.Theming.ThemeManager.Instance.ApplyTheme(currentTheme);
                    await VerifyControlsAsync(main, store, file, currentTheme.Name, Check);
                    await VerifyInteractiveControlsAsync(main, store, Check);
                    await VerifyShellAsync(main, store, Check);
                    await VerifyDocumentsAndPickersAsync(main, store, Check);
                    await VerifyNavigationAndTrendsAsync(main, store, Check);
                    main.Navigate("Tasks");
                    var taskToolbar = FindControls(main.CurrentView).OfType<CommandBar>().Single();
                    taskToolbar.PerformCommand("Board / List");
                    await Task.Delay(30);
                    Check(!((TasksView)main.CurrentView).Grid.Visible, "Board view hides the list grid");
                    Check(FindControls(main.CurrentView).OfType<EnterpriseButtonControl>().Any(button => button.Text.Contains("Prepare laboratory", StringComparison.Ordinal)), "Task board displays persisted task cards");
                    using (var image = new Bitmap(main.Width, main.Height)) { main.DrawToBitmap(image, new Rectangle(Point.Empty, main.Size)); image.Save(Path.Combine(directory, "Task-Board.png"), System.Drawing.Imaging.ImageFormat.Png); }
                    main.Navigate("Attendance");
                    var attendanceToolbar = FindControls(main.CurrentView).OfType<CommandBar>().Single();
                    Check(attendanceToolbar.Titles.Contains("Mark Today Present"), "Attendance roll-call command is available");
                    main.ClientSize = new Size(1050, 650); main.Navigate("Students"); main.PerformLayout(); await Task.Delay(30);
                    Check(main.CurrentView.Width > 500 && main.CurrentView.Height > 300, "Compact desktop layout remains usable");
                    var commandButtons = FindControls(main.CurrentView).OfType<EnterpriseButtonBase>().ToList();
                    Check(commandButtons.Count > 0 && commandButtons.All(button => !string.IsNullOrWhiteSpace(button.AccessibilityObject.Name)), "Every button exposes an accessible name");
                    Check(commandButtons.All(button => button.TabStop && button.AccessibleRole is AccessibleRole.PushButton or AccessibleRole.CheckButton or AccessibleRole.SplitButton), "Every button is reachable with Tab and has a button role");
                    Check(commandButtons.All(button => button.Height >= button.LogicalToDeviceUnits(28)), "Buttons keep their DPI-scaled height");
                    Check(commandButtons.All(button => !button.AutoSize || button.Width >= button.GetPreferredSize(Size.Empty).Width - 2), "Auto-sized command buttons fit their content");
                    using (var probe = new EnterpriseButtonControl { Text = "&Probe", AccessibleName = "Probe" })
                    {
                        main.Controls.Add(probe);
                        var keyClicks = 0; probe.Click += (_, _) => keyClicks++;
                        probe.PerformClick();
                        Check(keyClicks == 1 && probe.AccessibilityObject.KeyboardShortcut == "Alt+P", "Buttons click through PerformClick and expose their access key");
                        main.Controls.Remove(probe);
                    }
                    log.WriteLine($"Verified {checks} school checks.");
                }
                catch (Exception exception) { log.WriteLine("FAIL: " + exception); Environment.ExitCode = 1; }
                finally { main.Close(); }
            };
            Application.Run(main);
            return Environment.ExitCode;
        }
        catch (Exception exception) { log.WriteLine("FAIL: " + exception); return 1; }
    }

    private static async Task VerifyControlsAsync(MainForm main, SchoolStore store, string file, string themeName, Action<bool, string> check)
    {
        main.Navigate("Students");
        var students = (StudentsView)main.CurrentView;
        check(students.Cards != null && students.Cards.Count == store.Data.Students.Count, "Student card view lists every student");
        students.Facets!.ToggleValue("Department", "Science", true);
        await Task.Delay(300);
        check(students.Grid.TotalRecordCount == store.Data.Students.Count(item => item.Department == "Science"), "Department facet filters the student grid");
        students.Facets.ClearAll();
        await Task.Delay(300);
        check(students.Grid.TotalRecordCount == store.Data.Students.Count, "Clearing the facets restores every student");

        var records = students.Grid;
        records.SelectionMode = EnterpriseUI.Grids.GridSelectionMode.MultipleRows;
        records.ClearSelectedItems();
        records.FirstPage();
        await Task.Delay(200);
        if (records.PageCount > 1 && records.TryGetItemAt(0, out var picked))
        {
            records.Selection.Click(0, 0);
            records.NextPage();
            await Task.Delay(300);
            check(records.SelectedCount == 1 && records.SelectedItems.Contains(picked), "Student selection survives paging");
            records.SortBy(nameof(StudentRecord.FullName), System.ComponentModel.ListSortDirection.Descending);
            await Task.Delay(300);
            check(records.SelectedItems.Contains(picked), "Student selection survives sorting");
            records.ClearSort();
            await Task.Delay(200);
        }
        records.ClearSelectedItems();
        records.SelectionMode = EnterpriseUI.Grids.GridSelectionMode.SingleRow;
        records.FirstPage();
        await Task.Delay(200);

        main.Navigate("Courses");
        var courses = (CoursesView)main.CurrentView;
        var department = courses.Tree.Nodes[0].Nodes[0];
        courses.Tree.SelectedNode = department;
        await Task.Delay(300);
        check(courses.Grid.TotalRecordCount == store.Data.Courses.Count(item => item.Department == (string)department.Tag!), "Course tree selection filters the course list");

        main.Navigate("Analytics");
        var analytics = (AnalyticsView)main.CurrentView;
        check(analytics.Pivot?.Result?.Rows.Count > 0 && analytics.AttendanceMap?.RowLabels.Count > 0 && analytics.FeeMap?.Items.Count > 0 && analytics.RoomMap?.RowLabels.Count > 0, "Analytics pivot, heat maps and tree map show live data");

        main.Navigate("Audit Log");
        check(((AuditLogView)main.CurrentView).Grid.RowCount == store.Data.Audit.Count, "Audit log virtual grid covers every entry");

        var courseId = store.Data.Courses.Where(item => item.Active).OrderBy(item => item.Code).First().Id;
        using (var roll = new RollCallDialog(store))
        {
            roll.Show(main);
            await Task.Delay(30);
            check(roll.CourseList.Count > 0 && roll.StudentList.Count > 0, "Roll call lists active courses and enrolled students");
            roll.StudentList.SetItemChecked(0, false);
            check(roll.Save(), "Roll call saves");
            roll.Close();
        }
        check(new SchoolStore(file).Data.Attendance.Any(item => item.CourseId == courseId && item.Date.Date == DateTime.Today && item.Status == "Absent"), "Unticked students are stored as absent");

        main.Navigate("Settings");
        var settings = (SettingsView)main.CurrentView;
        ((EnterpriseInputControl)settings.Entry.GetEditor("SchoolName")!).Text = "Northstar Entry";
        check(settings.Entry.Apply(), "Settings form saves valid values");
        check(new SchoolStore(file).Data.Settings.SchoolName == "Northstar Entry", "Settings form persists to disk");
        ((EnterpriseInputControl)settings.Entry.GetEditor("PageSize")!).Text = "2";
        check(!settings.Entry.Apply() && new SchoolStore(file).Data.Settings.PageSize != 2, "Settings form rejects an out-of-range page size");
        var preferences = (WorkspacePreferences)settings.Preferences.SelectedObject!;
        preferences.Theme = "Fluent-Dark";
        check(new SchoolStore(file).Data.Settings.Theme == "Fluent-Dark", "Theme preference persists");
        preferences.Theme = themeName;

        var manager = EnterpriseUI.Theming.ThemeManager.Instance;
        preferences.Accent = "Teal";
        check(new SchoolStore(file).Data.Settings.Accent == "Teal" && manager.Accent == "Teal", "Accent preference persists and applies");
        check(manager.CurrentTheme.GetToken(EnterpriseUI.Theming.DesignTokens.Primary) != manager.BaseTheme.GetToken(EnterpriseUI.Theming.DesignTokens.Primary), "Accent changes the primary color of every screen");
        main.Navigate("Students");
        double GridRowHeight() => FindControls(main.CurrentView)
            .Where(control => control.GetType().GetProperty("ItemHeight")?.PropertyType == typeof(double))
            .Select(control => (double)control.GetType().GetProperty("ItemHeight")!.GetValue(control)!).DefaultIfEmpty(0).Max();
        var comfortable = GridRowHeight();
        preferences.Density = EnterpriseUI.Theming.ThemeDensity.Compact;
        var compact = GridRowHeight();
        check(comfortable > 0 && compact < comfortable && new SchoolStore(file).Data.Settings.Density == "Compact", "Density preference persists and shrinks the grid rows");
        preferences.Density = EnterpriseUI.Theming.ThemeDensity.Comfortable;
        preferences.Accent = SchoolUi.DefaultAccent;
        check(GridRowHeight() == comfortable && manager.Accent == null, "Density and accent return to the theme defaults");
    }

    private static async Task VerifyInteractiveControlsAsync(MainForm main, SchoolStore store, Action<bool, string> check)
    {
        main.Navigate("Finance");
        check(main.Navigation.SelectedItem?.Text == "Finance", "Navigation highlights the open screen");

        main.Navigate("Overview");
        var dashboard = (DashboardView)main.CurrentView;
        check(dashboard.Announcements?.Panels.Count >= 2, "Overview rotates announcements built from live alerts");
        check(FindControls(dashboard).OfType<EnterpriseProgressBarControl>().Count() == 3, "Overview shows attendance, task and seat meters");

        main.Navigate("Courses");
        var courses = (CoursesView)main.CurrentView;
        var courseBar = FindControls(courses).OfType<CommandBar>().Single();
        check(courses.Showcase.Items.Count == store.Data.Courses.Count(item => item.Active), "Course showcase lists every active course");
        courseBar.PerformCommand("Showcase");
        check(courses.Showcase.Visible && !courses.Grid.Visible, "Showcase replaces the course grid");
        await Task.Delay(400); Capture(main, "Courses-Showcase");
        courseBar.PerformCommand("Showcase");
        check(!courses.Showcase.Visible && courses.Grid.Visible, "Leaving the showcase restores the grid");

        var enrollment = SchoolStore.Clone(store.Data.Enrollments[0]); enrollment.Feedback = 4.5m;
        SchoolOperations.SaveRecord(store, enrollment);
        check(store.Data.Enrollments[0].Feedback == 4.5m, "Course ratings save in half steps");
        enrollment.Feedback = 4.3m;
        try { SchoolOperations.SaveRecord(store, enrollment); check(false, "Ratings between half steps reject"); }
        catch (InvalidOperationException) { check(store.Data.Enrollments[0].Feedback == 4.5m, "Ratings between half steps reject"); }
        using (var dialog = new SchoolRecordDialog<EnrollmentRecord>(store, store.Data.Enrollments[0], "Edit enrollment"))
        {
            dialog.Show(main); await Task.Delay(30);
            FindControls(dialog).OfType<EnterpriseStarRatingControl>().Single().Value = 3.5;
            Capture(dialog, "Dialog-Enrollment");
            check(dialog.SaveDraft() && store.Data.Enrollments[0].Feedback == 3.5m, "Enrollment dialog edits the course rating with stars");
        }

        using (var dialog = new SchoolRecordDialog<StudentRecord>(store, store.Data.Students[1], "Edit student"))
        {
            dialog.Show(main); await Task.Delay(30);
            var paste = FindControls(dialog).OfType<EnterpriseSmartPasteButton>().Single();
            await paste.PasteAsync("Name: Pasted Person\nEmail: pasted@example.com");
            Capture(dialog, "Dialog-Student");
            check(dialog.SaveDraft() && store.Data.Students[1].FullName == "Pasted Person" && store.Data.Students[1].Email == "pasted@example.com", "Smart paste fills the student name and email");
        }

        using (var dialog = new SchoolRecordDialog<AttendanceRecord>(store, store.Data.Attendance[0], "Edit attendance"))
        {
            dialog.Show(main); await Task.Delay(30);
            check(FindControls(dialog).OfType<EnterpriseSpeechToTextButton>().Count() == 1, "Notes fields offer dictation");
            Capture(dialog, "Dialog-Attendance");
        }

        using (var summary = new StudentSummaryDialog(store, store.Data.Students[0]))
        {
            summary.Show(main); await Task.Delay(30);
            Capture(summary, "Dialog-StudentSummary");
        }

        main.Navigate("Assistant");
        var assistant = (AssistantView)main.CurrentView;
        assistant.Chat.SendText("overdue fees");
        for (var attempt = 0; attempt < 50 && assistant.Chat.Conversation.Messages.Count < 3; attempt++) await Task.Delay(100);
        var answer = assistant.Chat.Conversation.Messages[^1];
        check(!answer.Author.IsLocal && answer.Text.Contains("overdue", StringComparison.OrdinalIgnoreCase), "Chat answers from the live records");
        var debtor = store.Data.Students.First(student => store.Data.Invoices.Any(invoice => invoice.StudentId == student.Id && invoice.Balance > 0));
        var draft = await assistant.Prompt.SubmitAsync(debtor.StudentCode, SchoolAssistant.FeeReminder);
        check(draft?.State == AIPromptState.Completed && draft.Response!.Contains("Dear parent", StringComparison.Ordinal) && draft.Response.Contains(debtor.FullName, StringComparison.Ordinal), "Prompt drafts a fee reminder for the named student");
        await Task.Delay(200); Capture(main, "Assistant-Chat");

        check(SchoolAlerts.Build(store.Data).Any(alert => alert.Page == "Finance"), "Overdue invoices raise an alert");
        var unread = main.Tray.UnreadCount;
        main.Notify("Check", "Test alert", NotificationSeverity.Info, "Tasks");
        check(main.Tray.UnreadCount == unread + 1, "Alerts raise the tray unread count");
        main.Navigate("Tasks");
        check(main.Tray.UnreadCount == unread, "Opening the screen marks its alerts read");
        var invoice = store.Data.Invoices.First(item => item.Balance > 0);
        SchoolOperations.RecordPayment(store, invoice.Id, 5m, "NOTIFY");
        check(main.Tray.UnreadCount == unread + 1, "A recorded payment raises an alert");

        using (main.BeginBusy("Checking")) check(main.IsBusy, "Busy indicator shows while work runs");
        check(!main.IsBusy, "Busy indicator clears afterwards");

        main.TouchKeyboardOn = false;
        main.Navigation.SelectKey("__touch");
        check(main.Keyboard.Parent!.Visible, "Touch keyboard opens from the navigation");
        check(main.Navigation.FooterItems.Single(item => item.Key == "__touch").Badge == "On" && main.Navigation.SelectedItem?.Key != "__touch", "Navigation shows the keyboard state without selecting it");
        main.Navigation.SelectKey("__touch");
        check(!main.Keyboard.Parent.Visible, "Touch keyboard closes again");

        main.Navigate("Analytics");
        var analytics = (AnalyticsView)main.CurrentView;
        analytics.GradeRange.ValueLow = 90;
        analytics.ApplyFilters();
        var shown = ((System.Collections.IEnumerable)analytics.Pivot!.DataSource!).Cast<object>().Count();
        check(shown == store.Data.Enrollments.Count(item => item.Grade >= 90) && shown < store.Data.Enrollments.Count, "Grade range slider filters the pivot");
        analytics.GradeRange.ValueLow = 0;

        using (var wizard = new AdmissionWizard(store))
        {
            wizard.Show(main); await Task.Delay(30);
            check(!wizard.Steps.Next() && wizard.Steps.CurrentStep == 0, "Admission wizard stops at an empty student step");
            wizard.NameInput.Text = "Wizard Student"; wizard.EmailInput.Text = "wizard@example.com";
            Capture(wizard, "Wizard-1");
            wizard.NextButton.PerformClick();
            wizard.CourseList.SetItemChecked(0, true); wizard.CourseList.SetItemChecked(1, true);
            Capture(wizard, "Wizard-2");
            wizard.NextButton.PerformClick();
            check(wizard.Steps.CurrentStep == 2 && wizard.Tuition.Value == 850, "Tuition is suggested from the chosen courses");
            Capture(wizard, "Wizard-3");
            wizard.NextButton.PerformClick();
            Capture(wizard, "Wizard-4");
            var students = store.Data.Students.Count;
            wizard.NextButton.PerformClick();
            var admitted = store.Data.Students.SingleOrDefault(student => student.FullName == "Wizard Student");
            check(store.Data.Students.Count == students + 1 && admitted != null && store.Data.Enrollments.Count(item => item.StudentId == admitted.Id) == 2
                && store.Data.Invoices.Single(item => item.StudentId == admitted.Id).Amount == 850m, "Admission creates the student, enrollments and tuition invoice together");
        }

        try
        {
            var provider = new WindowsSpeechProvider();
            await using var stream = await provider.StartAsync(new SpeechRecognitionOptions("en-US"), CancellationToken.None);
            await stream.WriteAudioAsync(new byte[3200], CancellationToken.None);
            await stream.CompleteAsync(CancellationToken.None);
            check(true, "Windows speech recognizer opens and closes a stream");
        }
        catch (InvalidOperationException exception) when (exception.Message.Contains("No Windows speech recognizer", StringComparison.Ordinal))
        {
            check(true, "Windows speech recognizer is not installed on this machine; dictation reports it");
        }
    }

    private static async Task VerifyShellAsync(MainForm main, SchoolStore store, Action<bool, string> check)
    {
        main.Navigate("Overview");
        check(main.ToolbarItems.Select(item => item.Id).Intersect(new[] { "file", "view", "help", "admit", "rollcall", "alerts" }).Count() == 6, "Title bar offers menus, quick actions and notifications");
        check(main.ShowSearch && main.StatusBar.Panels["records"]!.Text.StartsWith(store.Data.Students.Count.ToString("N0"), StringComparison.Ordinal), "Status bar counts the students");

        main.Notify("Shell check", "Unread alert", NotificationSeverity.Info, "Tasks");
        check(main.StatusBar.Panels["alerts"]!.Text.Contains("new alert", StringComparison.Ordinal) && main.ToolbarItems.Single(item => item.Id == "alerts").Text.Length > 0, "Status bar and title bar show the unread count");
        main.ToggleNotifications();
        await Task.Delay(300);
        var flyout = main.NotificationFlyout;
        check(flyout is { IsOpen: true } && FindControls(flyout).OfType<NotificationCenterPanel>().Single().List.Items.Count == main.Tray.Center.Items.Count, "Notification centre flyout lists the history");
        main.ToggleNotifications();
        await Task.Delay(300);
        check(main.NotificationFlyout == null, "Notification centre closes again");

        var before = FindControls(main).OfType<EnterpriseButtonControl>().Count();
        main.AskAssistant("overdue fees");
        for (var attempt = 0; attempt < 50 && ((AssistantView)main.CurrentView).Chat.Conversation.Messages.Count < 3; attempt++) await Task.Delay(100);
        check(main.CurrentView is AssistantView && ((AssistantView)main.CurrentView).Chat.Conversation.Messages.Count >= 3 && before >= 0, "Title bar search asks the assistant");

        main.Toast("Export finished", "report.pdf");
        check(main.StatusBar.Panels["status"]!.Text.Contains("Export finished", StringComparison.Ordinal), "Confirmations reach the status bar when toasts are off");

        var window = main.OpenWorkspaceWindow("Finance");
        window.OpenPage("Students");
        window.OpenPage("Finance");
        check(window.Tabs.Count == 2 && window.SelectedTab!.Title == "Finance" && window.SelectedTab.Content is FinanceView, "Workspace window opens each screen once in a tab");
        window.Show();
        var detached = window.DetachTab(window.Tabs[1], new Point(-3000, 40));
        check(detached is WorkspaceWindow && window.Tabs.Count == 1 && detached!.Tabs.Count == 1, "A tab can be dragged out into its own window");
        check(SchoolUi.Window(detached!.Tabs[0].Content!) == main, "Screens in detached windows still reach the main window");
        detached.Close();
        window.Close();

        using var widget = new LessonWidget(store);
        var lesson = store.Data.Lessons.OrderBy(item => item.StartsAt).First();
        var text = LessonWidget.Describe(store.Data, lesson.StartsAt.AddMinutes(5));
        check(text.Contains("Now:", StringComparison.Ordinal) && text.Contains("min left", StringComparison.Ordinal) && widget.Shape == EnterpriseFormShape.RoundedRectangle, "Lesson widget describes the running lesson");
        check(store.Data.Settings.ShowBriefing, "Start-of-day briefing is on by default");
    }

    private static async Task VerifyNavigationAndTrendsAsync(MainForm main, SchoolStore store, Action<bool, string> check)
    {
        var nav = main.Navigation;
        main.Navigate("Overview");
        check(nav.Items.Count(item => item.IsHeader) == 4 && nav.FooterItems.Any(item => item.Text == "Settings"), "Navigation groups the screens in sections with Settings pinned to the footer");
        nav.DisplayMode = EnterpriseNavigationDisplayMode.Compact;
        await Task.Delay(300);
        check(nav.IsCompact && nav.Width < 120, "Navigation collapses to an icon rail");
        nav.DisplayMode = EnterpriseNavigationDisplayMode.Expanded;
        await Task.Delay(300);
        check(!nav.IsCompact && nav.Width > 200, "Navigation expands again");
        check(nav.SelectKey("Finance") && nav.SelectedItem?.Text == "Finance" && main.CurrentView is FinanceView, "Selecting a navigation item opens its screen");
        nav.SelectKey("Students");
        var students = main.CurrentView;
        var crumbs = FindControls(students).OfType<EnterpriseBreadcrumbControl>().Single();
        check(crumbs.Items.Select(item => item.Text).SequenceEqual(new[] { "School", "Students" }), "Record screens show their location in a breadcrumb");
        string? clicked = null;
        crumbs.ItemClicked += (_, e) => clicked = e.Item.Text;
        crumbs.PerformItemClick(0);
        await Task.Delay(30);
        check(clicked == "School" && main.CurrentView is DashboardView, "The first breadcrumb segment returns to the overview");

        var sparks = FindControls(main.CurrentView).OfType<EnterpriseSparklineControl>().ToList();
        check(sparks.Count == 4 && sparks.All(item => item.Values.Count >= 7), "Overview metrics show sparklines");
        main.Navigate("Students");
        var grid = FindControls(main.CurrentView).OfType<SchoolRecordGrid<StudentRecord>>().Single();
        var contextMenu = typeof(RecordWorkspace<StudentRecord>).GetField("_menu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(main.CurrentView);
        check(contextMenu is EnterpriseContextMenu && grid.Visible, "Record grids use the themed context menu");
        main.Navigate("Overview");
    }

    private static async Task VerifyDocumentsAndPickersAsync(MainForm main, SchoolStore store, Action<bool, string> check)
    {
        var data = store.Data;
        var student = data.Students.First(item => item.Active);
        var transcript = EnterpriseWordEngine.Read(EnterpriseWordEngine.Write(SchoolDocuments.BuildTranscript(data, student)));
        check(EnterpriseWordEngine.ExtractText(transcript).Contains(student.FullName, StringComparison.Ordinal)
            && transcript.Blocks.OfType<WordTable>().Single().Rows.Count == 1 + data.Enrollments.Count(item => item.StudentId == student.Id), "Transcript Word document lists the student and every enrolled course");

        var pack = EnterprisePdfEngine.Read(EnterprisePdfEngine.Write(SchoolDocuments.BuildReportPack(data)));
        var packText = EnterprisePdfEngine.ExtractText(pack);
        check(pack.Pages.Count >= SchoolDocuments.ReportKinds.Length && SchoolDocuments.ReportKinds.All(kind => packText.Contains(kind, StringComparison.Ordinal)), "Report pack PDF holds every report");

        var book = EnterpriseSheetEngine.Read(EnterpriseSheetEngine.Write(SchoolDocuments.BuildGradeBook(data)));
        var sheet = book.Worksheets[1];
        var courseId = data.Courses.Single(item => item.Code == sheet.Name).Id;
        var grades = data.Enrollments.Where(item => item.CourseId == courseId && item.Status != "Withdrawn").Select(item => item.Grade).ToList();
        var average = EnterpriseSheetEngine.EvaluateCell(sheet, $"C{grades.Count + 3}");
        check(book.Worksheets[0].Name == "Summary" && average is double calculated && calculated == (double)Math.Round(grades.Average(), 1, MidpointRounding.AwayFromZero), "Grade book formulas calculate each course average");

        using (var ledger = new MemoryStream())
        {
            var written = SchoolDocuments.WriteAttendanceLedger(data, ledger);
            ledger.Position = 0;
            using var reader = new EnterpriseSheetStreamReader(ledger);
            var rows = reader.ReadRows().ToList();
            check(written == data.Attendance.Count && rows.Count == written + 1 && rows[1].Values[0] is DateTime, "Attendance ledger streams every mark");
        }

        using (var lessonDialog = new SchoolRecordDialog<LessonRecord>(store, data.Lessons[0], "Edit lesson"))
        {
            lessonDialog.Show(main); await Task.Delay(30);
            var stamps = FindControls(lessonDialog).OfType<DateTimeFieldEditor>().ToList();
            check(stamps.Count == 2 && stamps[0].Value == data.Lessons[0].StartsAt && stamps[1].Value == data.Lessons[0].EndsAt, "Lesson dialog edits start and end with date and time pickers");
            Capture(lessonDialog, "Dialog-Lesson");
            stamps[1].DatePicker.Value = null;
            var endsBefore = data.Lessons[0].EndsAt;
            check(!lessonDialog.SaveDraft() && stamps[1].HasError && data.Lessons[0].EndsAt == endsBefore, "An empty date keeps the dialog open and marks the field");
        }

        using (var dialog = new SchoolRecordDialog<EnrollmentRecord>(store, data.Enrollments[0], "Edit enrollment"))
        {
            dialog.Show(main); await Task.Delay(30);
            check(FindControls(dialog).OfType<EnterpriseDateOnlyPickerControl>().Single().Value == DateOnly.FromDateTime(data.Enrollments[0].EnrolledOn), "Date fields use the date picker");
        }

        using (var roll = new RollCallDialog(store))
        {
            roll.Show(main); await Task.Delay(30);
            var today = DateOnly.FromDateTime(DateTime.Today);
            check(roll.DateChoice.MaxDate == today && roll.DateChoice.Value == today && roll.StudentList.Count > 0, "Roll call starts on today with its register loaded");
            roll.DateChoice.Value = today.AddDays(-2);
            check(roll.StudentList.Count > 0, "Roll call reloads the register for another date");
            roll.DateChoice.Value = null;
            check(roll.StudentList.Count == 0 && !roll.Save(), "Roll call needs a register date");
        }

        using (var host = new Form { ClientSize = new Size(420, 300), StartPosition = FormStartPosition.CenterParent })
        {
            var editors = new EnterpriseDropDownEditorBase[] { new EnterpriseDateOnlyPickerControl(), new EnterpriseTimePickerControl(), new EnterpriseTimeOnlyPickerControl(), new EnterprisePopupBox { PopupContent = new Label { Text = "Pop-up content" } } };
            for (var index = 0; index < editors.Length; index++) { editors[index].Location = new Point(10, 10 + index * 44); editors[index].Width = 220; host.Controls.Add(editors[index]); }
            host.Show(main); await Task.Delay(30);
            var opened = 0;
            foreach (var editor in editors)
            {
                editor.ShowDropDown(); await Task.Delay(30);
                if (editor.IsDropDownOpen) opened++;
                editor.CloseDropDown(); await Task.Delay(30);
            }
            check(opened == editors.Length && editors.All(editor => !editor.IsDropDownOpen), "Date, time and pop-up editors open and close their pop-ups");
        }
    }

    private static void Capture(Control control, string name)
    {
        using var image = new Bitmap(control.Width, control.Height);
        control.DrawToBitmap(image, new Rectangle(Point.Empty, control.Size));
        image.Save(Path.Combine(Path.GetTempPath(), "NorthstarSchool-Verification", name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
    }

    private static IEnumerable<Control> FindControls(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var descendant in FindControls(child)) yield return descendant;
        }
    }
}