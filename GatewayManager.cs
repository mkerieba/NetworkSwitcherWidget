using System;
using System.Diagnostics;

namespace NetworkSwitcherWidget
{
    public enum SwitchResult
    {
        Success,
        NoInterface,
        Failed
    }

    public static class GatewayManager
    {
        public static SwitchResult SwitchToLine(string ifName, string gateway)
        {
            if (string.IsNullOrWhiteSpace(ifName)) return SwitchResult.NoInterface;

            // Remove any existing default routes on this interface
            RunNetsh($"interface ipv4 delete route 0.0.0.0/0 interface=\"{ifName}\" store=active");

            // Add the new default route via the chosen gateway
            string addOut = RunNetsh($"interface ipv4 add route 0.0.0.0/0 interface=\"{ifName}\" nexthop={gateway} metric=20 store=active");
            if (ContainsError(addOut))
            {
                return SwitchResult.Failed;
            }

            return SwitchResult.Success;
        }

        public static SwitchResult SwitchToAutomatic(string ifName)
        {
            if (string.IsNullOrWhiteSpace(ifName)) return SwitchResult.NoInterface;

            // Remove any manually added default routes first
            RunNetsh($"interface ipv4 delete route 0.0.0.0/0 interface=\"{ifName}\" store=active");

            // Restore DHCP for the address
            string addrOut = RunNetsh($"interface ipv4 set address name=\"{ifName}\" source=dhcp");
            // Restore DHCP for DNS
            string dnsOut = RunNetsh($"interface ip set dns name=\"{ifName}\" source=dhcp");

            if (ContainsError(addrOut) && ContainsError(dnsOut)) return SwitchResult.Failed;
            return SwitchResult.Success;
        }

        public static SwitchResult SetStaticIp(string ifName, string ip, string mask, string gateway)
        {
            if (string.IsNullOrWhiteSpace(ifName)) return SwitchResult.NoInterface;
            if (string.IsNullOrWhiteSpace(ip) || string.IsNullOrWhiteSpace(mask)) return SwitchResult.Failed;

            string args = $"interface ipv4 set address name=\"{ifName}\" static {ip} {mask}";
            if (!string.IsNullOrWhiteSpace(gateway)) args += $" {gateway} 1";

            string outText = RunNetsh(args);
            return ContainsError(outText) ? SwitchResult.Failed : SwitchResult.Success;
        }

        private static bool ContainsError(string output)
        {
            if (string.IsNullOrWhiteSpace(output)) return false;
            return output.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                   output.Contains("failed", StringComparison.OrdinalIgnoreCase) ||
                   output.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
                   output.Contains("cannot", StringComparison.OrdinalIgnoreCase);
        }

        private static string RunNetsh(string arguments)
        {
            return RunProcess("netsh", arguments);
        }

        private static string RunProcess(string fileName, string arguments)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                using var proc = Process.Start(psi);
                if (proc is null) return "";
                string stdout = proc.StandardOutput.ReadToEnd();
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                return stdout + stderr;
            }
            catch
            {
                return "error: failed to run process";
            }
        }
    }
}