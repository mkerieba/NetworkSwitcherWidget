using System;
using System.Diagnostics;

namespace NetworkSwitcherWidget
{
    /// <summary>
    /// Registers the widget to auto-start at Windows logon via a scheduled task.
    /// A scheduled task with "run with highest privileges" is used because the
    /// widget requires administrator rights (route/IP switching) — this avoids
    /// a UAC prompt on every login.
    /// </summary>
    public static class StartupManager
    {
        private const string TaskName = "NetworkSwitcherWidget";

        public static bool IsEnabled()
        {
            string output = Run("schtasks", $"/Query /TN \"{TaskName}\"");
            return !ContainsError(output);
        }

        public static bool Enable()
        {
            string exe = Environment.ProcessPath ?? "";
            if (string.IsNullOrWhiteSpace(exe)) return false;

            // /TR value must be a quoted path; a plain quote in the arguments
            // string is passed through verbatim by ProcessStartInfo.
            string tr = $"\"{exe}\"";
            string output = Run("schtasks",
                $"/Create /TN \"{TaskName}\" /TR {tr} /SC ONLOGON /RL HIGHEST /F");
            return !ContainsError(output);
        }

        public static bool Disable()
        {
            string output = Run("schtasks", $"/Delete /TN \"{TaskName}\" /F");
            return !ContainsError(output);
        }

        private static bool ContainsError(string output)
        {
            if (string.IsNullOrWhiteSpace(output)) return true;
            return output.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                   output.Contains("failed", StringComparison.OrdinalIgnoreCase) ||
                   output.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
                   output.Contains("cannot", StringComparison.OrdinalIgnoreCase) ||
                   output.Contains("invalid", StringComparison.OrdinalIgnoreCase);
        }

        private static string Run(string fileName, string arguments)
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