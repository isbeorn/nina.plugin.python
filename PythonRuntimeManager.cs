using NINA.Core.Utility;
using Python.Runtime;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NINA.Plugin.Python {

    internal static class PythonRuntimeManager {
        internal const string PythonDllEnvironmentVariable = "PYTHONNET_PYDLL";
        internal const string PythonVenvEnvironmentVariable = "PYTHONNET_VENV";

        private static readonly object syncRoot = new object();
        private static volatile bool isReady;
        private static bool initializedByPlugin;
        private static IntPtr allowThreadsState = IntPtr.Zero;
        private static string pluginConfiguredPythonDll;

        public static bool IsInitialized => PythonEngine.IsInitialized;

        public static void Execute(Action action) {
            Execute(() => {
                action();
                return true;
            });
        }

        public static T Execute<T>(Func<T> action) {
            EnsureInitialized();

            using (Py.GIL()) {
                return action();
            }
        }

        public static void PrepareForApplicationShutdown() {
            if (initializedByPlugin) {
                Logger.Info("Python scripting engine left initialized for process exit");
            }
        }

        public static PythonSetupTestResult TestSetup() {
            string pythonVersion = string.Empty;
            string pythonExecutable = string.Empty;
            string pythonPrefix = string.Empty;
            string pythonBasePrefix = string.Empty;

            Execute(() => {
                using var sys = Py.Import("sys");
                using var version = sys.GetAttr("version");
                using var executable = sys.GetAttr("executable");
                using var prefix = sys.GetAttr("prefix");
                using var basePrefix = sys.GetAttr("base_prefix");
                pythonVersion = version.ToString();
                pythonExecutable = executable.ToString();
                pythonPrefix = prefix.ToString();
                pythonBasePrefix = basePrefix.ToString();
            });

            string virtualEnvironmentPath = string.Equals(pythonPrefix, pythonBasePrefix, StringComparison.OrdinalIgnoreCase)
                ? null
                : pythonPrefix;

            return new PythonSetupTestResult(
                Runtime.PythonDLL,
                virtualEnvironmentPath,
                pythonVersion,
                pythonExecutable,
                pythonPrefix,
                pythonBasePrefix);
        }

        private static void EnsureInitialized() {
            if (isReady && PythonEngine.IsInitialized) {
                return;
            }

            lock (syncRoot) {
                if (PythonEngine.IsInitialized) {
                    isReady = true;
                    return;
                }

                var configuration = ResolvePythonRuntimeConfiguration();
                string previousPythonDll = Runtime.PythonDLL;
                string previousProgramName = PythonEngine.ProgramName;
                string previousPath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Process);
                string previousPythonHome = Environment.GetEnvironmentVariable("PYTHONHOME", EnvironmentVariableTarget.Process);
                string previousVirtualEnv = Environment.GetEnvironmentVariable("VIRTUAL_ENV", EnvironmentVariableTarget.Process);

                ConfigurePythonRuntime(configuration);

                try {
                    PythonEngine.Initialize();
                    allowThreadsState = PythonEngine.BeginAllowThreads();
                    initializedByPlugin = true;
                    isReady = true;
                    Logger.Info($"Python scripting engine initialized using {Runtime.PythonDLL}");
                } catch (Exception ex) {
                    Logger.Error($"Failed to initialize Python scripting engine using {Runtime.PythonDLL}", ex);

                    if (PythonEngine.IsInitialized) {
                        if (allowThreadsState != IntPtr.Zero) {
                            PythonEngine.EndAllowThreads(allowThreadsState);
                            allowThreadsState = IntPtr.Zero;
                        }

                        PythonEngine.Shutdown();
                    }

                    RestoreRuntimeEnvironment(previousPythonDll, previousProgramName, previousPath, previousPythonHome, previousVirtualEnv);
                    allowThreadsState = IntPtr.Zero;
                    initializedByPlugin = false;
                    isReady = false;
                    throw;
                }
            }
        }

        private static void RestoreRuntimeEnvironment(
            string previousPythonDll,
            string previousProgramName,
            string previousPath,
            string previousPythonHome,
            string previousVirtualEnv) {
            try {
                Runtime.PythonDLL = previousPythonDll;
            } catch {
            }

            try {
                PythonEngine.ProgramName = previousProgramName;
            } catch {
            }

            pluginConfiguredPythonDll = null;
            Environment.SetEnvironmentVariable("PATH", previousPath, EnvironmentVariableTarget.Process);
            Environment.SetEnvironmentVariable("PYTHONHOME", previousPythonHome, EnvironmentVariableTarget.Process);
            Environment.SetEnvironmentVariable("VIRTUAL_ENV", previousVirtualEnv, EnvironmentVariableTarget.Process);
        }

        internal static PythonRuntimeConfiguration ResolvePythonRuntimeConfiguration() {
            string virtualEnvironmentPath = ResolveVirtualEnvironmentPath();

            if (!string.IsNullOrWhiteSpace(virtualEnvironmentPath)) {
                return ResolveVirtualEnvironmentConfiguration(virtualEnvironmentPath);
            }

            string pythonDllPath = ResolvePythonDllPath();
            PythonDiscovery.ValidatePythonDllCompatibility(pythonDllPath);
            return new PythonRuntimeConfiguration(pythonDllPath, null, null, null);
        }

        private static string ResolvePythonDllPath() {
            string explicitPythonDllPath = ResolveExplicitPythonDllPath();
            if (!string.IsNullOrWhiteSpace(explicitPythonDllPath)) {
                return explicitPythonDllPath;
            }

            return PythonDiscovery.ResolvePythonInstallation().PythonDllPath;
        }

        private static string ResolveVirtualEnvironmentPath() {
            string virtualEnvironmentPath = Environment.GetEnvironmentVariable(PythonVenvEnvironmentVariable);
            if (string.IsNullOrWhiteSpace(virtualEnvironmentPath)) {
                return null;
            }

            return PythonDiscovery.NormalizePath(virtualEnvironmentPath);
        }

        internal static PythonRuntimeConfiguration ResolveVirtualEnvironmentConfiguration(string virtualEnvironmentPath) {
            if (!Directory.Exists(virtualEnvironmentPath)) {
                throw new DirectoryNotFoundException(
                    $"{PythonVenvEnvironmentVariable} points to a Python virtual environment directory that does not exist: {virtualEnvironmentPath}");
            }

            string configurationPath = Path.Combine(virtualEnvironmentPath, "pyvenv.cfg");
            if (!File.Exists(configurationPath)) {
                throw new FileNotFoundException(
                    $"{PythonVenvEnvironmentVariable} must point to a Python virtual environment root directory containing pyvenv.cfg.",
                    configurationPath);
            }

            string pythonExecutablePath = Path.Combine(virtualEnvironmentPath, "Scripts", "python.exe");
            if (!File.Exists(pythonExecutablePath)) {
                throw new FileNotFoundException(
                    $"{PythonVenvEnvironmentVariable} must point to a Windows Python virtual environment with Scripts\\python.exe.",
                    pythonExecutablePath);
            }

            var configurationValues = ReadVirtualEnvironmentConfiguration(configurationPath);
            configurationValues.TryGetValue("home", out string basePythonHome);
            if (string.IsNullOrWhiteSpace(basePythonHome)) {
                throw new InvalidOperationException(
                    $"{configurationPath} does not contain a home entry pointing to the base Python installation.");
            }

            if (!configurationValues.TryGetValue("version", out string pythonVersion)) {
                configurationValues.TryGetValue("version_info", out pythonVersion);
            }

            var basePythonInstallation = PythonDiscovery.FromBasePythonHome(basePythonHome, pythonVersion);
            string explicitPythonDllPath = ResolveExplicitPythonDllPath();
            string pythonDllPath = explicitPythonDllPath ?? basePythonInstallation.PythonDllPath;

            if (!string.IsNullOrWhiteSpace(explicitPythonDllPath)) {
                ValidateVirtualEnvironmentDllCompatibility(explicitPythonDllPath, basePythonInstallation.Version, virtualEnvironmentPath);
            }

            PythonDiscovery.ValidatePythonDllCompatibility(pythonDllPath, basePythonInstallation.Version);

            return new PythonRuntimeConfiguration(
                pythonDllPath,
                virtualEnvironmentPath,
                pythonExecutablePath,
                basePythonInstallation.HomePath);
        }

        internal static void ValidateVirtualEnvironmentDllCompatibility(
            string explicitPythonDllPath,
            Version virtualEnvironmentVersion,
            string virtualEnvironmentPath) {
            Version explicitDllVersion = PythonDiscovery.TryParseDllVersion(explicitPythonDllPath);
            if (explicitDllVersion != null
                && virtualEnvironmentVersion != null
                && (explicitDllVersion.Major != virtualEnvironmentVersion.Major
                    || explicitDllVersion.Minor != virtualEnvironmentVersion.Minor)) {
                throw new InvalidOperationException(
                    $"{PythonDllEnvironmentVariable} points to Python {explicitDllVersion.Major}.{explicitDllVersion.Minor} ('{explicitPythonDllPath}'), which does not match {PythonVenvEnvironmentVariable} ('{virtualEnvironmentPath}', Python {virtualEnvironmentVersion.Major}.{virtualEnvironmentVersion.Minor}). Clear {PythonDllEnvironmentVariable} or point both variables to the same Python version.");
            }
        }

        internal static string ResolveExplicitPythonDllPath() {
            string environmentPath = Environment.GetEnvironmentVariable(PythonDllEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(environmentPath)) {
                return NormalizePythonDllPath(environmentPath);
            }

            if (PythonEngine.IsInitialized) {
                string runtimeDll = Runtime.PythonDLL;
                if (!string.IsNullOrWhiteSpace(runtimeDll)
                    && !string.Equals(runtimeDll, pluginConfiguredPythonDll, StringComparison.OrdinalIgnoreCase)) {
                    return NormalizePythonDllPath(runtimeDll);
                }
            }

            return null;
        }

        private static string NormalizePythonDllPath(string pythonDllPath) {
            string trimmed = pythonDllPath.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(trimmed)) {
                return null;
            }

            string expanded = Environment.ExpandEnvironmentVariables(trimmed);
            bool hasDirectory = expanded.Contains(Path.DirectorySeparatorChar)
                || expanded.Contains(Path.AltDirectorySeparatorChar);
            return hasDirectory || Path.IsPathRooted(expanded)
                ? Path.GetFullPath(expanded)
                : expanded;
        }

        internal static Dictionary<string, string> ReadVirtualEnvironmentConfiguration(string configurationPath) {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (string line in File.ReadAllLines(configurationPath)) {
                int separatorIndex = line.IndexOf('=');
                if (separatorIndex <= 0) {
                    continue;
                }

                string name = line.Substring(0, separatorIndex).Trim();
                string value = line.Substring(separatorIndex + 1).Trim();
                if (!string.IsNullOrWhiteSpace(name)) {
                    values[name] = value;
                }
            }

            return values;
        }

        private static void ConfigurePythonRuntime(PythonRuntimeConfiguration configuration) {
            Runtime.PythonDLL = configuration.PythonDllPath;
            pluginConfiguredPythonDll = configuration.PythonDllPath;

            if (string.IsNullOrWhiteSpace(configuration.VirtualEnvironmentPath)) {
                return;
            }

            PythonEngine.ProgramName = configuration.PythonExecutablePath;
            Environment.SetEnvironmentVariable("PYTHONHOME", null, EnvironmentVariableTarget.Process);
            Environment.SetEnvironmentVariable("VIRTUAL_ENV", configuration.VirtualEnvironmentPath, EnvironmentVariableTarget.Process);
            Environment.SetEnvironmentVariable(
                "PATH",
                BuildVirtualEnvironmentPath(
                    Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Process),
                    Path.Combine(configuration.VirtualEnvironmentPath, "Scripts"),
                    configuration.BasePythonHome),
                EnvironmentVariableTarget.Process);
        }

        internal static string BuildVirtualEnvironmentPath(string currentPath, string scriptsPath, string basePythonHome) {
            string result = PrependPathEntry(currentPath, basePythonHome);
            result = PrependPathEntry(result, scriptsPath);
            return result;
        }

        internal static string PrependPathEntry(string currentPath, string pathToPrepend) {
            if (string.IsNullOrWhiteSpace(pathToPrepend) || !Directory.Exists(pathToPrepend)) {
                return currentPath ?? string.Empty;
            }

            string normalizedTarget = pathToPrepend.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string[] existingEntries = (currentPath ?? string.Empty)
                .Split(new[] { Path.PathSeparator }, StringSplitOptions.RemoveEmptyEntries)
                .Select(entry => entry.Trim())
                .Where(entry => !string.IsNullOrWhiteSpace(entry)
                    && !string.Equals(
                        entry.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        normalizedTarget,
                        StringComparison.OrdinalIgnoreCase))
                .ToArray();

            return existingEntries.Length == 0
                ? pathToPrepend
                : pathToPrepend + Path.PathSeparator + string.Join(Path.PathSeparator, existingEntries);
        }

        internal sealed class PythonRuntimeConfiguration {
            public PythonRuntimeConfiguration(
                string pythonDllPath,
                string virtualEnvironmentPath,
                string pythonExecutablePath,
                string basePythonHome) {
                PythonDllPath = pythonDllPath;
                VirtualEnvironmentPath = virtualEnvironmentPath;
                PythonExecutablePath = pythonExecutablePath;
                BasePythonHome = basePythonHome;
            }

            public string PythonDllPath { get; }
            public string VirtualEnvironmentPath { get; }
            public string PythonExecutablePath { get; }
            public string BasePythonHome { get; }
        }
    }

    internal class PythonSetupTestResult {
        public PythonSetupTestResult(
            string pythonDllPath,
            string virtualEnvironmentPath,
            string pythonVersion,
            string pythonExecutable,
            string pythonPrefix,
            string pythonBasePrefix) {
            PythonDllPath = pythonDllPath;
            VirtualEnvironmentPath = virtualEnvironmentPath;
            PythonVersion = pythonVersion;
            PythonExecutable = pythonExecutable;
            PythonPrefix = pythonPrefix;
            PythonBasePrefix = pythonBasePrefix;
        }

        public string PythonDllPath { get; }
        public string VirtualEnvironmentPath { get; }
        public string PythonVersion { get; }
        public string PythonExecutable { get; }
        public string PythonPrefix { get; }
        public string PythonBasePrefix { get; }
        public bool IsVirtualEnvironment => !string.Equals(PythonPrefix, PythonBasePrefix, StringComparison.OrdinalIgnoreCase);
    }
}
