using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace LigacaoRdp
{
    internal static class RustDeskClient
    {
        internal const int DefaultPort = 21118;

        [DllImport("iphlpapi.dll")]
        private static extern uint GetBestInterface(uint address, out uint index);

        internal static bool IsTailscaleAddress(string host)
        {
            IPAddress address;
            if (!IPAddress.TryParse(host, out address) || address.AddressFamily != AddressFamily.InterNetwork
                || address.ToString() != host)
                return false;
            var bytes = address.GetAddressBytes();
            return bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127;
        }

        internal static void RequireTailscaleRoute(string host)
        {
            if (!IsTailscaleAddress(host))
                throw new ProfileException(Pt.NeedTailscaleAddress);
            try
            {
                uint index;
                var address = BitConverter.ToUInt32(IPAddress.Parse(host).GetAddressBytes(), 0);
                if (GetBestInterface(address, out index) == 0)
                {
                    foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
                    {
                        if (!adapter.Description.StartsWith("Tailscale Tunnel", StringComparison.OrdinalIgnoreCase)
                            || adapter.OperationalStatus != OperationalStatus.Up)
                            continue;
                        var ipv4 = adapter.GetIPProperties().GetIPv4Properties();
                        if (ipv4 != null && ipv4.Index == index)
                            return;
                    }
                }
            }
            catch (NetworkInformationException) { }
            throw new ProfileException(Pt.NeedTailscaleRoute);
        }

        internal static void Connect(Profile profile)
        {
            profile.Validate(false);
            RequireTailscaleRoute(profile.Host);
            string executable = FindExecutable();
            if (executable == null)
                throw new ProfileException(Pt.NeedRustDesk);
            var start = new ProcessStartInfo(executable, "--connect " + profile.Endpoint)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(executable)
            };
            using (var process = Process.Start(start))
            {
                if (process == null)
                    throw new InvalidOperationException();
            }
        }

        private static string FindExecutable()
        {
            var directories = new[]
            {
                Environment.GetEnvironmentVariable("ProgramW6432"),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
            };
            foreach (var directory in directories)
            {
                if (String.IsNullOrEmpty(directory))
                    continue;
                string path = Path.Combine(directory, "RustDesk", "RustDesk.exe");
                if (File.Exists(path))
                    return path;
            }
            return null;
        }
    }
}
