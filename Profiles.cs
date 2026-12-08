using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Serialization;

namespace LigacaoRdp
{
    public enum DisplayMode { FullScreen, Window, AllMonitors }
    public enum AudioMode { Local, Remote, Muted }
    public enum ConnectionProtocol { Rdp, RustDesk }

    public sealed class Profile
    {
        public Guid Id { get; set; }
        public string Name { get; set; }
        public string Host { get; set; }
        public int Port { get; set; }
        public string User { get; set; }
        public ConnectionProtocol Protocol { get; set; }
        public DisplayMode Display { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public AudioMode Audio { get; set; }
        public bool Clipboard { get; set; }
        public bool Drives { get; set; }
        public bool Printers { get; set; }
        public bool Microphone { get; set; }
        public bool WarnOnCertificateError { get; set; }
        public bool AutoReconnect { get; set; }

        public Profile()
        {
            Name = Host = User = "";
            Port = 3389;
            Width = 1280;
            Height = 720;
            AutoReconnect = true;
        }

        internal string Endpoint
        {
            get
            {
                var server = Host.IndexOf(':') >= 0 ? "[" + Host + "]" : Host;
                return server + ":" + Port.ToString(CultureInfo.InvariantCulture);
            }
        }

        internal bool IsSameAs(Profile other)
        {
            return Name == other.Name && Host == other.Host && Port == other.Port && User == other.User && Protocol == other.Protocol
                && Display == other.Display && Width == other.Width && Height == other.Height && Audio == other.Audio
                && Clipboard == other.Clipboard && Drives == other.Drives && Printers == other.Printers
                && Microphone == other.Microphone && WarnOnCertificateError == other.WarnOnCertificateError
                && AutoReconnect == other.AutoReconnect;
        }

        internal void Validate(bool requireName)
        {
            if (requireName && String.IsNullOrWhiteSpace(Name))
                throw new ProfileException(Pt.NeedName);
            if (!IsSafeText(Name, 80))
                throw new ProfileException(Pt.BadName);
            if (!IsSafeText(User, 256))
                throw new ProfileException(Pt.BadUser);
            if (!IsValidHost(Host))
                throw new ProfileException(Pt.BadHost);
            if (Protocol == ConnectionProtocol.RustDesk && !RustDeskClient.IsTailscaleAddress(Host))
                throw new ProfileException(Pt.NeedTailscaleAddress);
            if (Port < 1 || Port > 65535)
                throw new ProfileException(Pt.BadPort);
            if (Width < 200 || Width > 8192 || Height < 200 || Height > 8192)
                throw new ProfileException(Pt.BadResolution);
            if (!Enum.IsDefined(typeof(DisplayMode), Display) || !Enum.IsDefined(typeof(AudioMode), Audio)
                || !Enum.IsDefined(typeof(ConnectionProtocol), Protocol))
                throw new ProfileException(Pt.BadOptions);
        }

        private static bool IsSafeText(string value, int maxLength)
        {
            if (value == null || value.Length > maxLength)
                return false;
            foreach (char character in value)
                if (Char.IsControl(character) || character == '\u2028' || character == '\u2029')
                    return false;
            return true;
        }

        private static bool IsValidHost(string host)
        {
            if (!IsSafeText(host, 253) || host.Length == 0)
                return false;

            IPAddress address;
            if (host.IndexOf(':') >= 0)
                return System.Text.RegularExpressions.Regex.IsMatch(host, @"\A[0-9A-Fa-f:.]+(%[0-9]+)?\z")
                    && IPAddress.TryParse(host, out address) && address.AddressFamily == AddressFamily.InterNetworkV6;

            if (System.Text.RegularExpressions.Regex.IsMatch(host, @"\A[0-9.]+\z"))
                return Uri.CheckHostName(host) == UriHostNameType.IPv4;

            return System.Text.RegularExpressions.Regex.IsMatch(host,
                @"\A[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?)*\.?\z");
        }
    }

    internal sealed class ProfileException : Exception
    {
        internal ProfileException(string message) : base(message) { }
    }

    internal sealed class ProfileStore : IDisposable
    {
        private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(List<Profile>));
        private readonly FileStream sessionLock;
        internal string DirectoryPath { get; private set; }
        internal string FilePath { get { return Path.Combine(DirectoryPath, "perfis.xml"); } }

        internal ProfileStore(string directoryPath)
        {
            DirectoryPath = directoryPath;
            Directory.CreateDirectory(DirectoryPath);
            sessionLock = new FileStream(Path.Combine(DirectoryPath, "perfis.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        internal List<Profile> Load()
        {
            FileStream stream;
            try
            {
                stream = File.OpenRead(FilePath);
            }
            catch (FileNotFoundException)
            {
                return new List<Profile>();
            }

            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 8 * 1024 * 1024
            };
            using (stream)
            using (var reader = XmlReader.Create(stream, settings))
            {
                var profiles = (List<Profile>)Serializer.Deserialize(reader);
                var ids = new HashSet<Guid>();
                foreach (var profile in profiles)
                {
                    if (profile == null || profile.Id == Guid.Empty || !ids.Add(profile.Id))
                        throw new InvalidDataException();
                    profile.Validate(true);
                }
                return profiles;
            }
        }

        internal void Save(List<Profile> profiles)
        {
            var temporary = Path.Combine(DirectoryPath, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    Serializer.Serialize(stream, profiles);
                    stream.Flush(true);
                }
                if (File.Exists(FilePath))
                    File.Replace(temporary, FilePath, FilePath + ".bak");
                else
                    File.Move(temporary, FilePath);
            }
            finally
            {
                RdpClient.TryDelete(temporary);
            }
        }

        internal void AddTailscaleProfile(string host, int port, ConnectionProtocol protocol = ConnectionProtocol.Rdp)
        {
            if (!RustDeskClient.IsTailscaleAddress(host))
                throw new ProfileException(Pt.NeedTailscaleAddress);

            var profile = new Profile
            {
                Id = Guid.NewGuid(),
                Name = String.Format(protocol == ConnectionProtocol.RustDesk ? Pt.RustDeskProfile : Pt.TailscaleProfile, host),
                Host = host,
                Port = port,
                Protocol = protocol
            };
            profile.Validate(true);
            var profiles = Load();
            if (profiles.Exists(existing => existing.Host == host && existing.Port == port && existing.Protocol == protocol))
                return;
            profiles.Add(profile);
            Save(profiles);
        }

        public void Dispose()
        {
            sessionLock.Dispose();
        }
    }

    internal enum ProbeResult { Reachable, TimedOut, Unreachable }

    internal static class RdpClient
    {
        internal static string BuildFile(Profile profile)
        {
            profile.Validate(false);
            if (profile.Protocol != ConnectionProtocol.Rdp)
                throw new ProfileException(Pt.RdpExportOnly);
            var lines = new List<string>
            {
                "full address:s:" + profile.Endpoint,
                "username:s:" + profile.User,
                "authentication level:i:" + (profile.WarnOnCertificateError ? "2" : "1"),
                "enablecredsspsupport:i:1",
                "prompt for credentials:i:1",
                "public mode:i:1",
                "gatewayusagemethod:i:0",
                "screen mode id:i:" + (profile.Display == DisplayMode.Window ? "1" : "2"),
                "use multimon:i:" + Flag(profile.Display == DisplayMode.AllMonitors),
                "autoreconnection enabled:i:" + Flag(profile.AutoReconnect),
                "audiomode:i:" + ((int)profile.Audio).ToString(CultureInfo.InvariantCulture),
                "audiocapturemode:i:" + Flag(profile.Microphone),
                "redirectclipboard:i:" + Flag(profile.Clipboard),
                "drivestoredirect:s:" + (profile.Drives ? "*" : ""),
                "redirectprinters:i:" + Flag(profile.Printers),
                "redirectcomports:i:0",
                "redirectsmartcards:i:0",
                "redirectwebauthn:i:0",
                "redirectlocation:i:0",
                "devicestoredirect:s:",
                "usbdevicestoredirect:s:",
                "camerastoredirect:s:"
            };
            if (profile.Display == DisplayMode.Window)
            {
                lines.Add("desktopwidth:i:" + profile.Width.ToString(CultureInfo.InvariantCulture));
                lines.Add("desktopheight:i:" + profile.Height.ToString(CultureInfo.InvariantCulture));
                lines.Add("dynamic resolution:i:0");
            }
            return String.Join("\r\n", lines) + "\r\n";
        }

        internal static void Export(Profile profile, string filePath)
        {
            File.WriteAllText(filePath, BuildFile(profile), Encoding.Unicode);
        }

        internal static void Connect(Profile profile, string directoryPath)
        {
            string content = BuildFile(profile);
            var sessions = Path.Combine(directoryPath, "Sessoes");
            Directory.CreateDirectory(sessions);
            foreach (var stale in Directory.EnumerateFiles(sessions, "*.rdp"))
            {
                Guid id;
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(stale), "N", out id)
                    && File.GetLastWriteTimeUtc(stale) < DateTime.UtcNow.AddDays(-7))
                    TryDelete(stale);
            }

            var path = Path.Combine(sessions, Guid.NewGuid().ToString("N") + ".rdp");
            try
            {
                File.WriteAllText(path, content, Encoding.Unicode);
                var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "mstsc.exe"),
                    "\"" + path + "\" /public /prompt") { UseShellExecute = false };
                using (var process = Process.Start(start))
                {
                    if (process == null)
                        throw new InvalidOperationException();
                }
                // MSTSC can hand the file to another process. Keep recent files until the next cleanup.
            }
            catch
            {
                TryDelete(path);
                throw;
            }
        }

        internal static async Task<ProbeResult> Probe(string host, int port, int timeoutMilliseconds)
        {
            var family = Socket.OSSupportsIPv6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork;
            using (var client = new TcpClient(family))
            {
                try
                {
                    if (family == AddressFamily.InterNetworkV6)
                        client.Client.DualMode = true;
                    var connect = client.ConnectAsync(host, port);
                    if (await Task.WhenAny(connect, Task.Delay(timeoutMilliseconds)) != connect)
                    {
                        // Closing the socket can fault the pending task after a timeout.
                        ObserveFailure(connect);
                        return ProbeResult.TimedOut;
                    }
                    await connect;
                    return ProbeResult.Reachable;
                }
                catch (SocketException)
                {
                    return ProbeResult.Unreachable;
                }
            }
        }

        private static void ObserveFailure(Task task)
        {
            task.ContinueWith(faulted => GC.KeepAlive(faulted.Exception),
                System.Threading.CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }

        internal static void TryDelete(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static string Flag(bool value) { return value ? "1" : "0"; }
    }
}
