// Settings & logs > About: developer, licence, privacy, other companies' names, feedback and crash reports.
// Also the window that shows a crash report before it is sent.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace KPSH
{
    public static class AboutPage
    {
        public static Control Create()
        {
            var p = new PageBuilder();
            p.Header("About", "Who makes this app, its licence, what happens to your data, and how to reach the developer.");
            p.Note(App.Name + " " + App.Version + (Paths.IsDevCopy ? " (development copy)" : "") + "\nDeveloped by " + App.Developer + "\nCopyright (C) 2026 " + App.Developer + "\nRuns from " + Paths.AppDir);

            UpdateSection(p);
            FeedbackSection(p);

            p.Section("Crash reports");
            p.Note("If the app runs into an error, a window shows you the report and asks before anything is sent. A report holds the app and Windows versions, the error and where in the app's code it happened. " +
                   "File paths, your Windows user name and the PC's name are taken out.");
            if (Feedback.Ready)
                p.Toggle("Always send crash reports", "Off: you are asked each time. On: reports are sent without asking.", CrashReporter.AlwaysSend, v => CrashReporter.AlwaysSend = v);

            p.Section("Your data");
            p.Note("No account, no adverts, no tracking. Your settings and logs stay in the app's folder on this PC.\n" +
                   "The app goes online to look for a new version of itself on GitHub (once a day; you can switch that off above), and otherwise only for things you ask for: downloading an update, sending feedback or a crash report, checking for driver updates (Windows Update), and installing a vendor's app (winget, Microsoft's package manager). Your web browser opens for links.\n" +
                   "The keyboard and mouse are watched only to make the remaps, the side buttons and the keyboard map work. What you type is never saved or sent.\n" +
                   "Feedback and crash reports are collected with Google Forms, so Google handles them under its own privacy policy. Only the developer reads them. Leave the contact box empty to stay anonymous.");

            p.Section("Licence");
            p.Note("Free software under the GNU General Public License, version 3. You may use, study, share and change it; if you pass on a copy or a changed version, it must stay under the same licence, with its source code.\n" +
                   "It comes with absolutely no warranty, to the extent the law allows.");
            p.Buttons("Read the licence", (Action)(() => Process.Start("notepad.exe", "\"" + Path.Combine(Paths.AppDir, "LICENSE") + "\"")),
                      "Source code on GitHub", (Action)(() => Process.Start(AppInfo.RepoUrl)));

            p.Section("Other companies' products");
            p.Note("This app is independent. It is not made, approved or supported by Microsoft, Google, Sogou, Tencent, Logitech, Razer, Corsair, SteelSeries, ASUS, Elgato, Jabra, HyperX, UGREEN or any other company it mentions. Their names and trademarks belong to them.\n" +
                   "Vendor apps are downloaded from their publishers and come under the publishers' own terms. The app itself contains no third-party code; it uses only what is part of Windows.");
            return p.Panel;
        }

        static void UpdateSection(PageBuilder p)
        {
            p.Section("Updates");
            p.Live(() => Updates.StatusText, () => Updates.Failed ? Theme.Bad : Updates.Busy ? Theme.Muted : Updates.Available != null ? Theme.Accent : Theme.Text);
            Button check = null, install = null;
            var bar = p.Buttons("Check now", (Action)(() => Updates.Check(null)), "Download and install", (Action)Updates.Install,
                                "See all versions on GitHub", (Action)(() => Process.Start(Updates.Available != null ? Updates.Available.Page : AppInfo.RepoUrl + "/releases")));
            check = (Button)bar.Controls[0]; install = (Button)bar.Controls[1];
            Action upd = () =>
            {
                check.Enabled = !Updates.Busy;
                install.Visible = Updates.Available != null && Updates.Available.CanInstall && !Paths.IsDevCopy; install.Enabled = !Updates.Busy;
            };
            upd();
            var t = new Timer { Interval = 500 }; t.Tick += delegate { if (bar.Visible) upd(); }; t.Start(); bar.Disposed += delegate { t.Dispose(); };
            if (Paths.IsDevCopy) p.Note("This is the development copy: it checks only when you press the button, and it is updated with git, not with the installer.");
            else p.Toggle("Check for updates automatically", "Once a day. You get one notice per new version, and nothing is installed until you say so.", Updates.Automatic, v => Updates.Automatic = v);
        }

        static void FeedbackSection(PageBuilder p)
        {
            p.Section("Send feedback");
            p.Note("Report a problem, suggest an idea or ask a question. Please leave out passwords and other private details.");
            var kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Font = Theme.Body, Width = 220, Margin = new Padding(0, 2, 0, 8), AccessibleName = "Kind of feedback" };
            kind.Items.AddRange(new object[] { "Problem", "Idea", "Question", "Something else" }); kind.SelectedIndex = 0;
            kind.MouseWheel += (s, e) => { ((HandledMouseEventArgs)e).Handled = true; };   // scrolling the page must not change the choice
            p.Panel.Controls.Add(kind);
            var text = new TextBox { Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Height = 120, Font = Theme.Body, BorderStyle = BorderStyle.FixedSingle,
                                     MaxLength = Feedback.MaxMessage, Margin = new Padding(0, 0, 0, 8), AccessibleName = "Your feedback" };
            p.Full(text);
            p.Panel.Controls.Add(new Label { UseMnemonic = false, Text = "How to reach you, if you want an answer (optional):", Font = Theme.Body, AutoSize = true, Margin = new Padding(0, 0, 0, 2) });
            var contact = new TextBox { Font = Theme.Body, BorderStyle = BorderStyle.FixedSingle, Width = 420, MaxLength = Feedback.MaxContact, Margin = new Padding(0, 0, 0, 8), AccessibleName = "Your contact details, optional" };
            p.Panel.Controls.Add(contact);
            string facts = Feedback.SystemFacts();
            p.Note("Sent along with it: " + facts + ".");

            var result = new Label { UseMnemonic = false, Font = Theme.Bold, AutoSize = true, Margin = new Padding(0, 2, 0, 6) };
            Action<string, Color> say = (t, c) => { result.Text = t; result.ForeColor = c; };
            Button send = null;
            Action go = () =>
            {
                if (text.Text.Trim().Length == 0) { say("Write something first.", Theme.Warn); text.Focus(); return; }
                send.Enabled = false; say("Sending...", Theme.Muted);
                Feedback.Send((string)kind.SelectedItem, text.Text.Trim(), contact.Text.Trim(), facts, err =>
                {
                    if (send.IsDisposed) return;
                    send.Enabled = true;
                    if (err == null) { text.Clear(); say("Sent. Thank you!", Theme.Good); }
                    else say("Not sent: " + err + " Your text is still here.", Theme.Bad);
                });
            };
            Action copy = () =>
            {
                if (text.Text.Trim().Length == 0) { say("Write something first.", Theme.Warn); text.Focus(); return; }
                Clipboard.SetText((string)kind.SelectedItem + "\r\n" + text.Text.Trim() + "\r\n\r\n" + facts); say("Copied.", Theme.Good);
            };
            Action github = () => Process.Start(AppInfo.RepoUrl + "/issues");
            if (Feedback.Ready) send = (Button)p.Buttons("Send", go, "Report on GitHub instead (public)", github).Controls[0];
            else
            {
                p.Note("This build cannot send feedback by itself. Copy your text and post it on the project's GitHub page, where everyone can read it.");
                p.Buttons("Copy text", copy, "Open the GitHub page", github);
            }
            p.Panel.Controls.Add(result);
        }
    }

    /// <summary>Shows exactly what would be sent after an error, and asks.</summary>
    public class CrashDialog : Form
    {
        public CrashDialog(string report, bool closed)
        {
            Text = App.Title; Font = Theme.Body; BackColor = Theme.Page; ClientSize = new Size(680, 560); MinimumSize = new Size(560, 480);
            StartPosition = FormStartPosition.CenterScreen; MinimizeBox = false; Icon = AppIcon.Make(Theme.Accent); TopMost = true;   // it may appear while the app sits in the tray

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(24, 18, 24, 12) };
            Action<Control, SizeType, float> row = (c, t, h) => { body.RowStyles.Add(new RowStyle(t, h)); body.Controls.Add(c); };
            Func<string, Font, Color, Label> label = (t, f, c) => new Label { UseMnemonic = false, Text = t, Font = f, ForeColor = c, AutoSize = true, Margin = new Padding(0, 0, 0, 8) };

            row(label(closed ? "The app closed because of an error" : "Something went wrong", Theme.H1, Theme.Text), SizeType.AutoSize, 0);
            var intro = label((closed ? "This happened the last time it ran. " : "The app is still running, but what you just did may not have finished. ") +
                              (Feedback.Ready ? "Send this report to help fix it? This is everything that would be sent:" : "You can copy this report and post it on the project's GitHub page, where everyone can read it:"), Theme.Body, Theme.Text);
            row(intro, SizeType.AutoSize, 0);
            row(new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = new Font("Consolas", 9f), BackColor = Theme.Card, Text = report, TabStop = false, Margin = new Padding(0, 0, 0, 10) }, SizeType.Percent, 100);
            var doing = new TextBox { Multiline = true, AcceptsReturn = true, Dock = DockStyle.Fill, Height = 58, MaxLength = 2000, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 0, 0, 8) };
            var always = new CheckBox { Text = "Always send crash reports without asking", AutoSize = true, UseMnemonic = false, Margin = new Padding(2, 0, 0, 8) };
            if (Feedback.Ready)
            {
                row(label("What were you doing? (optional)", Theme.Body, Theme.Text), SizeType.AutoSize, 0);
                row(doing, SizeType.AutoSize, 0);
                row(always, SizeType.AutoSize, 0);
            }
            var state = label("", Theme.Bold, Theme.Bad);
            row(state, SizeType.AutoSize, 0);

            var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Margin = new Padding(0) };
            Button close = null, send = null;
            close = PageBuilder.MakeButton(Feedback.Ready ? "Don't send" : "Close", Close);
            CancelButton = close; FormClosed += delegate { CrashReporter.Done(); };   // however it is closed, the same report is not shown again
            if (Feedback.Ready)
                send = PageBuilder.MakeButton("Send report", () =>
                {
                    if (always.Checked) CrashReporter.AlwaysSend = true;
                    send.Enabled = close.Enabled = false; state.ForeColor = Theme.Muted; state.Text = "Sending...";
                    Feedback.Send("Crash", doing.Text.Trim(), "", report, err =>
                    {
                        if (IsDisposed) return;
                        if (err == null) { Close(); return; }
                        send.Enabled = close.Enabled = true; state.ForeColor = Theme.Bad; state.Text = "Not sent: " + err;
                    });
                });
            else
                send = PageBuilder.MakeButton("Copy report", () => { Clipboard.SetText(report); state.ForeColor = Theme.Good; state.Text = "Copied."; });
            bar.Controls.Add(send); bar.Controls.Add(close);
            row(bar, SizeType.AutoSize, 0);
            Controls.Add(body);
            Action fit = () => { intro.MaximumSize = new Size(Math.Max(200, ClientSize.Width - 52), 0); };
            fit(); Resize += delegate { fit(); };
            ActiveControl = Feedback.Ready ? (Control)doing : send;
        }

        public static void Display(string report, bool closed) { using (var d = new CrashDialog(report, closed)) d.ShowDialog(); }
    }
}
