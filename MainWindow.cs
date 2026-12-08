using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace LigacaoRdp
{
    internal sealed class MainWindow : Form
    {
        private readonly ProfileStore store;
        private List<Profile> profiles;
        private Profile active = new Profile();
        private bool updatingList;
        private bool testing;
        private readonly ListBox profileList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, AccessibleName = Pt.Profiles };
        private readonly TextBox name = new TextBox { MaxLength = 80 };
        private readonly TextBox host = new TextBox { MaxLength = 255 };
        private readonly TextBox user = new TextBox { MaxLength = 256 };
        private readonly NumericUpDown port = Number(1, 65535, 3389);
        private readonly NumericUpDown width = Number(200, 8192, 1280);
        private readonly NumericUpDown height = Number(200, 8192, 720);
        private readonly ComboBox display = Choices(Pt.FullScreen, Pt.Window, Pt.AllMonitors);
        private readonly ComboBox protocol = Choices(Pt.WindowsRdp, Pt.RustDesk);
        private readonly ComboBox audio = Choices(Pt.AudioLocal, Pt.AudioRemote, Pt.AudioMuted);
        private readonly ComboBox certificate = Choices(Pt.Strict, Pt.Warn);
        private readonly CheckBox clipboard = Check(Pt.Clipboard);
        private readonly CheckBox drives = Check(Pt.Drives);
        private readonly CheckBox printers = Check(Pt.Printers);
        private readonly CheckBox microphone = Check(Pt.Microphone);
        private readonly CheckBox reconnect = Check(Pt.Reconnect);
        private readonly Button delete;
        private readonly Button test;
        private readonly Button export;
        private readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill };
        private readonly TabPage displayPage;
        private readonly TabPage securityPage;
        private Label hostHint;
        private Label userHint;
        private readonly Label status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        private readonly Color canvas = SystemInformation.HighContrast ? SystemColors.Control : Color.FromArgb(242, 246, 248);
        private readonly Color ink = SystemInformation.HighContrast ? SystemColors.ControlText : Color.FromArgb(20, 45, 59);

        internal MainWindow(ProfileStore store, List<Profile> profiles)
        {
            this.store = store;
            this.profiles = profiles;
            Text = Pt.App;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(900, 590);
            MinimumSize = new Size(740, 530);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = canvas;
            ForeColor = ink;

            var root = Grid(1, 3);
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 84));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
            root.Controls.Add(CreateHeader(), 0, 0);
            Controls.Add(root);

            var body = Grid(2, 1);
            body.Padding = new Padding(18, 18, 18, 6);
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 213));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.Controls.Add(body, 0, 1);
            status.Padding = new Padding(20, 0, 20, 0);
            root.Controls.Add(status, 0, 2);

            var side = Grid(1, 3);
            side.Margin = new Padding(0, 0, 15, 0);
            side.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
            side.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            side.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            side.Controls.Add(new Label { Text = Pt.Profiles, AutoSize = true, Font = new Font(Font, FontStyle.Bold) }, 0, 0);
            side.Controls.Add(profileList, 0, 1);
            var profileActions = ButtonBar(FlowDirection.LeftToRight);
            profileActions.Controls.Add(Action(Pt.New, (_, __) => ChooseNew()));
            delete = Action(Pt.Delete, (_, __) => DeleteProfile());
            profileActions.Controls.Add(delete);
            side.Controls.Add(profileActions, 0, 2);
            body.Controls.Add(side, 0, 0);

            var editor = Grid(1, 2);
            editor.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 47));
            tabs.TabPages.Add(CreateConnectionPage());
            displayPage = CreateDisplayPage();
            securityPage = CreateSecurityPage();
            tabs.TabPages.AddRange(new[] { displayPage, securityPage });
            editor.Controls.Add(tabs, 0, 0);
            var actions = ButtonBar(FlowDirection.RightToLeft);
            var connect = Action(Pt.Connect, (_, __) => Connect());
            var accent = SystemInformation.HighContrast ? SystemColors.Highlight : Color.FromArgb(0, 99, 104);
            connect.BackColor = accent;
            connect.ForeColor = SystemInformation.HighContrast ? SystemColors.HighlightText : Color.White;
            connect.FlatStyle = FlatStyle.Flat;
            connect.FlatAppearance.BorderColor = accent;
            actions.Controls.Add(connect);
            actions.Controls.Add(Action(Pt.Save, (_, __) => SaveProfile()));
            test = Action(Pt.Test, async (_, __) => await TestConnection());
            actions.Controls.Add(test);
            export = Action(Pt.Export, (_, __) => Export());
            actions.Controls.Add(export);
            editor.Controls.Add(actions, 0, 1);
            body.Controls.Add(editor, 1, 0);
            AcceptButton = connect;

            display.SelectedIndexChanged += (_, __) => width.Enabled = height.Enabled = display.SelectedIndex == (int)DisplayMode.Window;
            protocol.SelectedIndexChanged += (_, __) => UpdateProtocol();
            host.TextChanged += (_, __) => ClearTestStatus();
            port.ValueChanged += (_, __) => ClearTestStatus();
            profileList.SelectedIndexChanged += (_, __) => ChangeSelection();
            profileList.MouseDoubleClick += (_, e) =>
            {
                int clicked = profileList.IndexFromPoint(e.Location);
                if (clicked >= 0 && clicked == profileList.SelectedIndex)
                    Connect();
            };
            FormClosing += (_, e) =>
            {
                if (e.CloseReason == CloseReason.UserClosing && !ConfirmChanges())
                    e.Cancel = true;
            };
            ShowProfile(profiles.Count == 0 ? new Profile() : profiles[0]);
        }

        private Control CreateHeader()
        {
            var header = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                BackColor = SystemInformation.HighContrast ? SystemColors.Control : Color.FromArgb(17, 40, 54),
                ForeColor = SystemInformation.HighContrast ? SystemColors.ControlText : Color.White
            };
            var title = new Label { Text = Pt.App, AutoSize = true, Font = new Font(Font.FontFamily, 21, FontStyle.Bold), Location = new Point(20, 10) };
            var info = new Label { Text = Pt.HeaderDescription, AutoSize = true, Location = new Point(22, 53) };
            var setup = Action(Pt.Setup, (_, __) =>
            {
                if (protocol.SelectedIndex == (int)ConnectionProtocol.RustDesk)
                    MessageBox.Show(this, Pt.RustDeskSetup, Pt.Setup, MessageBoxButtons.OK, MessageBoxIcon.Information);
                else
                    ShowSetup();
            });
            setup.ForeColor = SystemColors.ControlText;
            setup.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            header.Size = new Size(ClientSize.Width, 84);
            setup.Location = new Point(header.Width - setup.Width - 21, 26);
            header.Controls.AddRange(new Control[] { title, info, setup });
            return header;
        }

        private TabPage CreateConnectionPage()
        {
            var page = Page(Pt.Connection);
            var fields = Fields();
            AddField(fields, Pt.Name, name);
            AddField(fields, Pt.Protocol, protocol);
            hostHint = AddField(fields, Pt.Host, host, Pt.HostHint);
            AddField(fields, Pt.Port, port);
            userHint = AddField(fields, Pt.User, user, Pt.UserHint);
            page.Controls.Add(fields);
            return page;
        }

        private TabPage CreateDisplayPage()
        {
            var page = Page(Pt.Display);
            var fields = Fields();
            AddField(fields, Pt.DisplayMode, display);
            AddField(fields, Pt.Width, width);
            AddField(fields, Pt.Height, height);
            AddField(fields, Pt.AudioMode, audio);
            page.Controls.Add(fields);
            return page;
        }

        private TabPage CreateSecurityPage()
        {
            var page = Page(Pt.Security);
            var fields = Fields();
            AddField(fields, Pt.Certificate, certificate, Pt.CertificateHint);
            AddRow(fields, reconnect);
            AddRow(fields, new Label { Text = Pt.Redirect, AutoSize = true, Margin = new Padding(3, 10, 0, 4), Font = new Font(Font, FontStyle.Bold) });
            AddRow(fields, clipboard);
            AddRow(fields, drives);
            AddRow(fields, printers);
            AddRow(fields, microphone);
            page.Controls.Add(fields);
            return page;
        }

        private void ShowProfile(Profile profile)
        {
            active = profile;
            updatingList = true;
            profileList.BeginUpdate();
            try
            {
                profileList.Items.Clear();
                foreach (var entry in profiles)
                    profileList.Items.Add(entry.Name);
                profileList.SelectedIndex = profiles.FindIndex(entry => entry.Id == profile.Id);
            }
            finally
            {
                profileList.EndUpdate();
                updatingList = false;
            }
            protocol.SelectedIndex = (int)profile.Protocol;
            name.Text = profile.Name;
            host.Text = profile.Host;
            port.Value = profile.Port;
            user.Text = profile.User;
            display.SelectedIndex = (int)profile.Display;
            width.Value = profile.Width;
            height.Value = profile.Height;
            audio.SelectedIndex = (int)profile.Audio;
            certificate.SelectedIndex = profile.WarnOnCertificateError ? 1 : 0;
            clipboard.Checked = profile.Clipboard;
            drives.Checked = profile.Drives;
            printers.Checked = profile.Printers;
            microphone.Checked = profile.Microphone;
            reconnect.Checked = profile.AutoReconnect;
            delete.Enabled = active.Id != Guid.Empty;
            status.Text = delete.Enabled ? Pt.Selected : Pt.Ready;
        }

        private void UpdateProtocol()
        {
            bool rustDesk = protocol.SelectedIndex == (int)ConnectionProtocol.RustDesk;
            export.Enabled = user.Enabled = !rustDesk;
            hostHint.Text = host.AccessibleDescription = rustDesk ? Pt.RustDeskHostHint : Pt.HostHint;
            userHint.Text = user.AccessibleDescription = rustDesk ? Pt.RustDeskSettings : Pt.UserHint;
            if (rustDesk)
            {
                tabs.TabPages.Remove(displayPage);
                tabs.TabPages.Remove(securityPage);
                if (port.Value == 3389)
                    port.Value = RustDeskClient.DefaultPort;
            }
            else
            {
                if (!tabs.TabPages.Contains(displayPage))
                    tabs.TabPages.AddRange(new[] { displayPage, securityPage });
                if (port.Value == RustDeskClient.DefaultPort)
                    port.Value = 3389;
            }
            ClearTestStatus();
        }

        private Profile ReadEditor()
        {
            var destination = host.Text.Trim();
            if (destination.StartsWith("[", StringComparison.Ordinal) && destination.EndsWith("]", StringComparison.Ordinal))
                destination = destination.Substring(1, destination.Length - 2);

            return new Profile
            {
                Id = active.Id,
                Name = name.Text.Trim(),
                Host = destination,
                Port = (int)port.Value,
                Protocol = (ConnectionProtocol)protocol.SelectedIndex,
                User = user.Text.Trim(),
                Display = (DisplayMode)display.SelectedIndex,
                Width = (int)width.Value,
                Height = (int)height.Value,
                Audio = (AudioMode)audio.SelectedIndex,
                WarnOnCertificateError = certificate.SelectedIndex == 1,
                Clipboard = clipboard.Checked,
                Drives = drives.Checked,
                Printers = printers.Checked,
                Microphone = microphone.Checked,
                AutoReconnect = reconnect.Checked
            };
        }

        private void ChangeSelection()
        {
            if (updatingList || profileList.SelectedIndex < 0)
                return;
            var next = profiles[profileList.SelectedIndex];
            if (next.Id == active.Id)
                return;
            if (ConfirmChanges())
                ShowProfile(next);
            else
            {
                updatingList = true;
                profileList.SelectedIndex = profiles.FindIndex(entry => entry.Id == active.Id);
                updatingList = false;
            }
        }

        private void ChooseNew()
        {
            if (!ConfirmChanges())
                return;
            ShowProfile(new Profile());
            name.Focus();
        }

        private bool ConfirmChanges()
        {
            if (ReadEditor().IsSameAs(active))
                return true;
            var answer = MessageBox.Show(this, Pt.ConfirmChanges, Pt.App, MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
            return answer == DialogResult.No || (answer == DialogResult.Yes && SaveProfile());
        }

        private bool SaveProfile()
        {
            var profile = ReadEditor();
            try { profile.Validate(true); }
            catch (ProfileException error) { Notice(error.Message); return false; }
            if (profile.Id == Guid.Empty)
                profile.Id = Guid.NewGuid();

            var updated = new List<Profile>(profiles);
            var index = updated.FindIndex(entry => entry.Id == profile.Id);
            if (index >= 0)
                updated[index] = profile;
            else
                updated.Add(profile);
            if (!WriteProfiles(updated))
                return false;
            ShowProfile(profile);
            status.Text = Pt.Saved;
            return true;
        }

        private void DeleteProfile()
        {
            if (MessageBox.Show(this, String.Format(Pt.ConfirmDelete, active.Name), Pt.App, MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            var updated = profiles.FindAll(entry => entry.Id != active.Id);
            if (!WriteProfiles(updated))
                return;
            ShowProfile(profiles.Count == 0 ? new Profile() : profiles[0]);
            status.Text = Pt.Deleted;
        }

        private bool WriteProfiles(List<Profile> updated)
        {
            try { store.Save(updated); }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is InvalidOperationException))
                    throw;
                Notice(Pt.SaveFailed);
                return false;
            }
            profiles = updated;
            return true;
        }

        private void Connect()
        {
            var profile = ReadEditor();
            bool rustDesk = profile.Protocol == ConnectionProtocol.RustDesk;
            try
            {
                if (rustDesk)
                    RustDeskClient.Connect(profile);
                else
                    RdpClient.Connect(profile, store.DirectoryPath);
                status.Text = rustDesk ? Pt.RustDeskLaunched : Pt.Launched;
            }
            catch (ProfileException error) { Notice(error.Message); }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException
                    || error is Win32Exception || error is InvalidOperationException))
                    throw;
                Notice(rustDesk ? Pt.RustDeskConnectFailed : Pt.ConnectFailed);
            }
        }

        private void Export()
        {
            var profile = ReadEditor();
            try
            {
                profile.Validate(false);
                using (var dialog = new SaveFileDialog { Filter = Pt.ExportFilter, DefaultExt = "rdp", FileName = Pt.UntitledFile, RestoreDirectory = true })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK)
                        return;
                    RdpClient.Export(profile, dialog.FileName);
                }
                status.Text = Pt.Exported;
            }
            catch (ProfileException error) { Notice(error.Message); }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException))
                    throw;
                Notice(Pt.ExportFailed);
            }
        }

        private async System.Threading.Tasks.Task TestConnection()
        {
            if (testing)
                return;
            var profile = ReadEditor();
            try
            {
                profile.Validate(false);
                if (profile.Protocol == ConnectionProtocol.RustDesk)
                    RustDeskClient.RequireTailscaleRoute(profile.Host);
            }
            catch (ProfileException error) { Notice(error.Message); return; }
            testing = true;
            test.Enabled = false;
            status.Text = String.Format(Pt.Testing, profile.Endpoint);
            try
            {
                var result = await RdpClient.Probe(profile.Host, profile.Port, 4000);
                if (!IsDisposed && ReadEditor().Endpoint == profile.Endpoint && protocol.SelectedIndex == (int)profile.Protocol)
                {
                    string message = result == ProbeResult.Reachable ? Pt.Reachable :
                        result == ProbeResult.TimedOut ? Pt.TimedOut : Pt.Unreachable;
                    status.Text = String.Format(message, profile.Endpoint);
                }
            }
            catch (Exception error)
            {
                if (!(error is InvalidOperationException || error is System.Net.Sockets.SocketException))
                    throw;
                if (!IsDisposed && ReadEditor().Endpoint == profile.Endpoint && protocol.SelectedIndex == (int)profile.Protocol)
                    status.Text = Pt.TestFailed;
            }
            finally
            {
                testing = false;
                if (!IsDisposed)
                    test.Enabled = true;
            }
        }

        private void ClearTestStatus()
        {
            if (testing)
                status.Text = Pt.Ready;
        }

        private void ShowSetup()
        {
            var edition = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID", "") as string;
            var windowsHome = edition != null && edition.StartsWith("Core", StringComparison.OrdinalIgnoreCase);
            using (var dialog = new Form
            {
                Text = Pt.Setup, Font = Font, AutoScaleMode = AutoScaleMode.Dpi, ClientSize = new Size(530, 248),
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent
            })
            {
                var root = Grid(1, 4);
                root.Padding = new Padding(18);
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 53));
                root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
                root.Controls.Add(new Label { Text = windowsHome ? Pt.SetupHome : Pt.SetupInstructions, Dock = DockStyle.Fill }, 0, 0);
                root.Controls.Add(new Label { Text = Pt.SetupNetwork, Dock = DockStyle.Fill }, 0, 1);
                var fields = Fields();
                var pcName = new TextBox { Text = Environment.MachineName, ReadOnly = true };
                AddField(fields, Pt.CurrentPc, pcName);
                root.Controls.Add(fields, 0, 2);
                var actions = ButtonBar(FlowDirection.RightToLeft);
                var close = Action(Pt.Close, (_, __) => dialog.Close());
                dialog.CancelButton = close;
                actions.Controls.Add(close);
                actions.Controls.Add(Action(Pt.OpenSettings, (_, __) =>
                {
                    try
                    {
                        using (Process.Start(new ProcessStartInfo("ms-settings:remotedesktop") { UseShellExecute = true })) { }
                    }
                    catch (Win32Exception)
                    {
                        MessageBox.Show(dialog, Pt.SetupFailed, Pt.App);
                    }
                }));
                actions.Controls.Add(Action(Pt.CopyPc, (_, __) =>
                {
                    try { Clipboard.SetText(pcName.Text); }
                    catch (System.Runtime.InteropServices.ExternalException) { MessageBox.Show(dialog, Pt.CopyFailed, Pt.App); }
                }));
                root.Controls.Add(actions, 0, 3);
                dialog.Controls.Add(root);
                dialog.ShowDialog(this);
            }
        }

        private void Notice(string message)
        {
            MessageBox.Show(this, message, Pt.App, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private static TableLayoutPanel Grid(int columns, int rows)
        {
            return new TableLayoutPanel { ColumnCount = columns, RowCount = rows, Dock = DockStyle.Fill, Margin = Padding.Empty };
        }

        private static TableLayoutPanel Fields()
        {
            var table = Grid(2, 0);
            table.Dock = DockStyle.Top;
            table.AutoSize = true;
            table.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 167));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return table;
        }

        private static TabPage Page(string title)
        {
            return new TabPage { Text = title, AutoScroll = true, BackColor = SystemColors.Window, ForeColor = SystemColors.WindowText, Padding = new Padding(15) };
        }

        private static Label AddField(TableLayoutPanel table, string title, Control field, string hint = null)
        {
            var row = table.RowCount++;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(new Label { Text = title, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 3, 8, 8) }, 0, row);
            field.AccessibleName = title;
            field.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            field.Margin = new Padding(3, 3, 3, hint == null ? 11 : 4);
            table.Controls.Add(field, 1, row);
            if (hint == null)
                return null;
            row = table.RowCount++;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var description = new Label { Text = hint, AutoSize = true, MaximumSize = new Size(230, 0), Margin = new Padding(3, 0, 3, 11) };
            table.Controls.Add(description, 1, row);
            field.AccessibleDescription = hint;
            return description;
        }

        private static void AddRow(TableLayoutPanel table, Control control)
        {
            int row = table.RowCount++;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(control, 0, row);
            table.SetColumnSpan(control, 2);
        }

        private static FlowLayoutPanel ButtonBar(FlowDirection direction)
        {
            return new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = direction, WrapContents = false, Padding = new Padding(0, 5, 0, 0) };
        }

        private static Button Action(string title, EventHandler click)
        {
            var button = new Button
            {
                Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(72, 30), Padding = new Padding(8, 0, 8, 0), UseVisualStyleBackColor = true
            };
            button.Click += click;
            button.Size = button.GetPreferredSize(Size.Empty);
            return button;
        }

        private static NumericUpDown Number(int minimum, int maximum, int value)
        {
            return new NumericUpDown { Minimum = minimum, Maximum = maximum, Value = value };
        }

        private static ComboBox Choices(params string[] values)
        {
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            box.Items.AddRange(values);
            return box;
        }

        private static CheckBox Check(string title)
        {
            return new CheckBox { Text = title, AutoSize = true, Margin = new Padding(3, 3, 3, 5) };
        }
    }
}
