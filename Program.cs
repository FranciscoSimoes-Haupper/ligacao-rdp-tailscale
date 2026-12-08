using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace LigacaoRdp
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LigacaoRDP");
            if (args.Length != 0)
                return AddTailscaleProfile(directory, args);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            ProfileStore store;
            try
            {
                store = new ProfileStore(directory);
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException))
                    throw;
                MessageBox.Show(String.Format(Pt.StartupFailed, directory), Pt.App, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }

            using (store)
            {
                System.Collections.Generic.List<Profile> profiles;
                try
                {
                    profiles = store.Load();
                }
                catch (Exception error)
                {
                    if (!(error is IOException || error is UnauthorizedAccessException
                        || error is InvalidOperationException || error is ProfileException))
                        throw;
                    MessageBox.Show(String.Format(Pt.LoadFailed, store.FilePath), Pt.App, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
                using (var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
                using (var window = new MainWindow(store, profiles))
                {
                    if (icon != null)
                        window.Icon = icon;
                    Application.Run(window);
                }
            }
            return 0;
        }

        private static int AddTailscaleProfile(string directory, string[] args)
        {
            int port;
            if (args.Length != 3 || (args[0] != "--adicionar-tailscale" && args[0] != "--adicionar-rustdesk")
                || !Int32.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out port))
                return 2;
            try
            {
                using (var store = new ProfileStore(directory))
                    store.AddTailscaleProfile(args[1], port,
                        args[0] == "--adicionar-rustdesk" ? ConnectionProtocol.RustDesk : ConnectionProtocol.Rdp);
                return 0;
            }
            catch (ProfileException) { return 2; }
            catch (UnauthorizedAccessException) { return 1; }
            catch (IOException) { return 1; }
            catch (InvalidOperationException) { return 1; }
        }
    }
}
