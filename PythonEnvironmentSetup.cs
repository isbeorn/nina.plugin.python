using NINA.Core.Utility;
using System;
using System.Diagnostics;
using System.IO;

namespace NINA.Plugin.Python {

    internal static class PythonEnvironmentSetup {
        private const string PythonDownloadUrl = "https://www.python.org/downloads/windows/";
        private const int SetupProcessTimeoutMilliseconds = 120000;

        public static PythonEnvironmentSetupResult SetupDefaultVirtualEnvironment() {
            var pythonInstallation = PythonDiscovery.ResolvePythonInstallation();
            string pythonExecutablePath = pythonInstallation.PythonExecutablePath;
            if (string.IsNullOrWhiteSpace(pythonExecutablePath) || !File.Exists(pythonExecutablePath)) {
                throw new FileNotFoundException(
                    "The selected Python installation does not have python.exe. Set PYTHONNET_PYDLL to a Python installation that includes python.exe, or install Python normally.");
            }

            string virtualEnvironmentPath = GetDefaultVirtualEnvironmentPath();
            string virtualEnvironmentPythonPath = Path.Combine(virtualEnvironmentPath, "Scripts", "python.exe");
            bool createdVirtualEnvironment = false;

            Directory.CreateDirectory(Path.GetDirectoryName(virtualEnvironmentPath));

            if (!IsHealthyVirtualEnvironment(virtualEnvironmentPath, virtualEnvironmentPythonPath)) {
                if (Directory.Exists(virtualEnvironmentPath)) {
                    Logger.Warning($"Recreating broken Python virtual environment at {virtualEnvironmentPath}");
                    Directory.Delete(virtualEnvironmentPath, recursive: true);
                }

                PythonDiscovery.RunProcess(pythonExecutablePath, SetupProcessTimeoutMilliseconds, "-m", "venv", virtualEnvironmentPath);
                createdVirtualEnvironment = true;
            }

            if (!File.Exists(virtualEnvironmentPythonPath)) {
                throw new FileNotFoundException(
                    "The Python virtual environment was created, but Scripts\\python.exe was not found.",
                    virtualEnvironmentPythonPath);
            }

            PythonDiscovery.RunProcess(virtualEnvironmentPythonPath, SetupProcessTimeoutMilliseconds, "-m", "ensurepip", "--upgrade");

            Environment.SetEnvironmentVariable(
                PythonRuntimeManager.PythonVenvEnvironmentVariable,
                virtualEnvironmentPath,
                EnvironmentVariableTarget.User);
            Environment.SetEnvironmentVariable(
                PythonRuntimeManager.PythonVenvEnvironmentVariable,
                virtualEnvironmentPath,
                EnvironmentVariableTarget.Process);

            Logger.Info($"Python scripting virtual environment configured at {virtualEnvironmentPath}");

            return new PythonEnvironmentSetupResult(
                pythonExecutablePath,
                virtualEnvironmentPath,
                virtualEnvironmentPythonPath,
                createdVirtualEnvironment,
                PythonRuntimeManager.IsInitialized);
        }

        public static void OpenPythonDownloadPage() {
            Process.Start(new ProcessStartInfo {
                FileName = PythonDownloadUrl,
                UseShellExecute = true
            });
        }

        internal static bool IsHealthyVirtualEnvironment(string virtualEnvironmentPath, string virtualEnvironmentPythonPath) {
            string configurationPath = Path.Combine(virtualEnvironmentPath, "pyvenv.cfg");
            if (!File.Exists(configurationPath) || !File.Exists(virtualEnvironmentPythonPath)) {
                return false;
            }

            try {
                var values = PythonRuntimeManager.ReadVirtualEnvironmentConfiguration(configurationPath);
                if (!values.TryGetValue("home", out string basePythonHome) || string.IsNullOrWhiteSpace(basePythonHome)) {
                    return false;
                }

                string normalizedHome = PythonDiscovery.NormalizePath(basePythonHome);
                return !string.IsNullOrWhiteSpace(normalizedHome) && Directory.Exists(normalizedHome);
            } catch {
                return false;
            }
        }

        private static string GetDefaultVirtualEnvironmentPath() {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NINA",
                "PythonScripting",
                ".venv");
        }
    }

    internal sealed class PythonEnvironmentSetupResult {
        public PythonEnvironmentSetupResult(
            string basePythonExecutablePath,
            string virtualEnvironmentPath,
            string virtualEnvironmentPythonPath,
            bool createdVirtualEnvironment,
            bool restartRequired) {
            BasePythonExecutablePath = basePythonExecutablePath;
            VirtualEnvironmentPath = virtualEnvironmentPath;
            VirtualEnvironmentPythonPath = virtualEnvironmentPythonPath;
            CreatedVirtualEnvironment = createdVirtualEnvironment;
            RestartRequired = restartRequired;
        }

        public string BasePythonExecutablePath { get; }
        public string VirtualEnvironmentPath { get; }
        public string VirtualEnvironmentPythonPath { get; }
        public bool CreatedVirtualEnvironment { get; }
        public bool RestartRequired { get; }
    }
}
