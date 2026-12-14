using NINA.Core.Utility;
using Python.Runtime;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace NINA.Plugin.Python {

    internal static class PythonDiscovery {
        private const string PythonExecutableFileName = "python.exe";
        private const int DefaultLauncherTimeoutMilliseconds = 30000;
        private const int ProcessStreamDrainTimeoutMilliseconds = 5000;

        public static PythonInstallation ResolvePythonInstallation() {
            string pythonDllPath = Environment.GetEnvironmentVariable(PythonRuntimeManager.PythonDllEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(pythonDllPath)) {
                return FromDllPath(pythonDllPath);
            }

            foreach (string launcherArgument in GetLauncherArguments()) {
                var launcherInstallation = TryResolvePythonInstallationFromLauncher(launcherArgument);
                if (launcherInstallation != null) {
                    return launcherInstallation;
                }
            }

            var installation = FindPythonInstallations().FirstOrDefault();
            if (installation != null) {
                return installation;
            }

            throw new FileNotFoundException(
                $"No compatible {GetProcessArchitectureDisplayName()} Python 3 ({GetSupportedVersionRangeDisplay()}) installation was found. Install a compatible Python 3 release, or set {PythonRuntimeManager.PythonDllEnvironmentVariable} to the full path of the Python DLL.");
        }

        public static PythonInstallation FromBasePythonHome(string basePythonHome, string version) {
            string homePath = NormalizePath(basePythonHome);
            string pythonDllPath = ResolvePythonDllPathFromHome(homePath, version, requireCompatibleRuntime: false);
            string pythonExecutablePath = Path.Combine(homePath, PythonExecutableFileName);

            return new PythonInstallation(
                homePath,
                File.Exists(pythonExecutablePath) ? pythonExecutablePath : null,
                pythonDllPath,
                ResolveVersion(version, pythonDllPath));
        }

        public static string NormalizePath(string path) {
            if (string.IsNullOrWhiteSpace(path)) {
                return null;
            }

            string trimmed = path.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(trimmed)) {
                return null;
            }

            string expanded = Environment.ExpandEnvironmentVariables(trimmed);
            return Path.GetFullPath(expanded);
        }

        public static void ValidatePythonDllCompatibility(string pythonDllPath, Version versionHint = null) {
            if (string.IsNullOrWhiteSpace(pythonDllPath)) {
                throw new FileNotFoundException(
                    $"Python DLL path is empty. Set {PythonRuntimeManager.PythonDllEnvironmentVariable} to the full path of the Python DLL.");
            }

            if (Path.IsPathRooted(pythonDllPath) && !File.Exists(pythonDllPath)) {
                throw new FileNotFoundException(
                    $"The configured Python DLL was not found: {pythonDllPath}",
                    pythonDllPath);
            }

            if (File.Exists(pythonDllPath) && !IsCompatibleArchitecture(pythonDllPath)) {
                throw new BadImageFormatException(
                    $"The Python DLL '{pythonDllPath}' does not match N.I.N.A.'s {GetProcessArchitectureDisplayName()} process architecture.",
                    pythonDllPath);
            }

            Version resolvedVersion = ResolveVersion(versionHint?.ToString(), pythonDllPath);
            if (resolvedVersion != null && !IsSupportedPythonVersion(resolvedVersion)) {
                throw new NotSupportedException(
                    $"Python {resolvedVersion.Major}.{resolvedVersion.Minor} ('{pythonDllPath}') is not supported by pythonnet. Supported versions: {GetSupportedVersionRangeDisplay()}.");
            }
        }

        internal static bool IsSupportedPythonVersion(Version version) {
            if (version == null || version.Major != 3) {
                return false;
            }

            return PythonEngine.IsSupportedVersion(version);
        }

        internal static bool IsCompatibleArchitecture(string peFilePath) {
            if (string.IsNullOrWhiteSpace(peFilePath) || !File.Exists(peFilePath)) {
                return false;
            }

            if (!TryReadPeMachine(peFilePath, out ushort machine)) {
                return false;
            }

            return RuntimeInformation.ProcessArchitecture switch {
                Architecture.X64 => machine == 0x8664,
                Architecture.Arm64 => machine == 0xAA64,
                Architecture.X86 => machine == 0x014C,
                _ => true
            };
        }

        internal static Version TryParseDllVersion(string pythonDllPath) {
            string fileName = Path.GetFileNameWithoutExtension(pythonDllPath);
            if (string.IsNullOrWhiteSpace(fileName) || !fileName.StartsWith("python", StringComparison.OrdinalIgnoreCase)) {
                return null;
            }

            string digits = fileName.Substring("python".Length);
            if (digits.Length < 2 || !digits.All(char.IsDigit)) {
                return null;
            }

            if (!int.TryParse(digits.Substring(0, 1), out int major)) {
                return null;
            }

            if (!int.TryParse(digits.Substring(1), out int minor)) {
                return null;
            }

            return new Version(major, minor);
        }

        internal static string GetSupportedVersionRangeDisplay() {
            Version min = PythonEngine.MinSupportedVersion;
            Version max = PythonEngine.MaxSupportedVersion;
            return $"{min.Major}.{min.Minor} to {max.Major}.{max.Minor}";
        }

        internal static ProcessResult RunProcess(string fileName, int timeoutMilliseconds, params string[] arguments) {
            var startInfo = new ProcessStartInfo {
                FileName = fileName,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            foreach (string argument in arguments) {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = Process.Start(startInfo);
            if (process == null) {
                throw new InvalidOperationException($"Failed to start {fileName}.");
            }

            Task<string> standardOutputTask = process.StandardOutput.ReadToEndAsync();
            Task<string> standardErrorTask = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(timeoutMilliseconds)) {
                try {
                    process.Kill(entireProcessTree: true);
                } catch (Exception ex) {
                    Logger.Debug($"Failed to kill timed out process {fileName}: {ex.Message}");
                }

                throw new TimeoutException($"{fileName} did not finish within {timeoutMilliseconds / 1000} seconds.");
            }

            Task.WhenAll(standardOutputTask, standardErrorTask).Wait(ProcessStreamDrainTimeoutMilliseconds);
            string standardOutput = standardOutputTask.IsCompletedSuccessfully ? standardOutputTask.Result : string.Empty;
            string standardError = standardErrorTask.IsCompletedSuccessfully ? standardErrorTask.Result : string.Empty;

            if (process.ExitCode != 0) {
                throw new InvalidOperationException(
                    $"{fileName} exited with code {process.ExitCode}.{Environment.NewLine}{standardError}{Environment.NewLine}{standardOutput}".Trim());
            }

            return new ProcessResult(standardOutput, standardError);
        }

        private static PythonInstallation FromDllPath(string pythonDllPath) {
            string resolvedPythonDllPath = NormalizePath(pythonDllPath);
            ValidatePythonDllCompatibility(resolvedPythonDllPath);

            string homePath = Path.GetDirectoryName(resolvedPythonDllPath);
            string pythonExecutablePath = !string.IsNullOrWhiteSpace(homePath)
                ? Path.Combine(homePath, PythonExecutableFileName)
                : null;

            return new PythonInstallation(
                homePath,
                !string.IsNullOrWhiteSpace(pythonExecutablePath) && File.Exists(pythonExecutablePath) ? pythonExecutablePath : null,
                resolvedPythonDllPath,
                ResolveVersion(null, resolvedPythonDllPath));
        }

        private static PythonInstallation FromExecutablePath(string pythonExecutablePath) {
            string resolvedPythonExecutablePath = NormalizePath(pythonExecutablePath);
            string homePath = Path.GetDirectoryName(resolvedPythonExecutablePath);
            string pythonDllPath = ResolvePythonDllPathFromHome(homePath, null, requireCompatibleRuntime: true);

            return new PythonInstallation(
                homePath,
                resolvedPythonExecutablePath,
                pythonDllPath,
                ResolveVersion(null, pythonDllPath));
        }

        private static string ResolvePythonDllPathFromHome(string homePath, string version, bool requireCompatibleRuntime) {
            if (!string.IsNullOrWhiteSpace(version) && TryCreateDllFileName(version, out string versionedDllFileName)) {
                string versionedDllPath = Path.Combine(homePath, versionedDllFileName);
                if (File.Exists(versionedDllPath)) {
                    if (!requireCompatibleRuntime || IsCompatibleCandidate(versionedDllPath, TryParseDllVersion(versionedDllPath))) {
                        return versionedDllPath;
                    }
                }
            }

            string[] pythonDllPaths = !string.IsNullOrWhiteSpace(homePath) && Directory.Exists(homePath)
                ? Directory.GetFiles(homePath, "python*.dll", SearchOption.TopDirectoryOnly)
                : Array.Empty<string>();

            var candidates = pythonDllPaths
                .Select(path => new {
                    Path = path,
                    Version = TryParseDllVersion(path)
                })
                .Where(candidate => candidate.Version != null
                    && candidate.Version.Major == 3
                    && (!requireCompatibleRuntime || IsCompatibleCandidate(candidate.Path, candidate.Version)))
                .OrderByDescending(candidate => candidate.Version)
                .ToList();

            if (candidates.Count > 0) {
                return candidates[0].Path;
            }

            throw new FileNotFoundException(
                $"Unable to resolve a compatible Python DLL in {homePath}. Set {PythonRuntimeManager.PythonDllEnvironmentVariable} to the full Python DLL path.");
        }

        private static bool IsCompatibleCandidate(string pythonDllPath, Version version) {
            return IsSupportedPythonVersion(version) && IsCompatibleArchitecture(pythonDllPath);
        }

        private static IEnumerable<PythonInstallation> FindPythonInstallations() {
            return GetPythonInstallSearchRoots()
                .Where(Directory.Exists)
                .SelectMany(root => Directory.GetDirectories(root, "Python3*", SearchOption.TopDirectoryOnly))
                .Select(TryResolvePythonInstallationFromHome)
                .Where(installation => installation != null)
                .OrderByDescending(installation => installation.Version);
        }

        private static IEnumerable<string> GetPythonInstallSearchRoots() {
            yield return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs",
                "Python");

            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrWhiteSpace(programFiles)) {
                yield return programFiles;
            }
        }

        private static IEnumerable<string> GetLauncherArguments() {
            if (RuntimeInformation.ProcessArchitecture == Architecture.X64) {
                yield return "-3-64";
            } else if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64) {
                yield return "-3-arm64";
            }

            yield return "-3";
        }

        private static PythonInstallation TryResolvePythonInstallationFromHome(string homePath) {
            try {
                string pythonDllPath = ResolvePythonDllPathFromHome(homePath, null, requireCompatibleRuntime: true);
                string pythonExecutablePath = Path.Combine(homePath, PythonExecutableFileName);

                return new PythonInstallation(
                    homePath,
                    File.Exists(pythonExecutablePath) ? pythonExecutablePath : null,
                    pythonDllPath,
                    ResolveVersion(null, pythonDllPath));
            } catch (Exception ex) {
                Logger.Debug($"Skipping Python installation candidate {homePath}: {ex.Message}");
                return null;
            }
        }

        private static PythonInstallation TryResolvePythonInstallationFromLauncher(string launcherVersion) {
            try {
                var result = RunProcess(
                    "py",
                    DefaultLauncherTimeoutMilliseconds,
                    launcherVersion,
                    "-c",
                    "import sys; print(sys.base_prefix); print(sys.executable)");
                string[] lines = result.StandardOutput
                    .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(line => line.Trim())
                    .ToArray();

                if (lines.Length > 0 && Directory.Exists(lines[0])) {
                    var fromBasePrefix = TryResolvePythonInstallationFromHome(lines[0]);
                    if (fromBasePrefix != null) {
                        return fromBasePrefix;
                    }
                }

                if (lines.Length > 1 && File.Exists(lines[1])) {
                    return FromExecutablePath(lines[1]);
                }
            } catch (Exception ex) {
                Logger.Debug($"Python launcher did not resolve {launcherVersion}: {ex.Message}");
            }

            return null;
        }

        private static bool TryReadPeMachine(string filePath, out ushort machine) {
            machine = 0;

            try {
                using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (stream.Length < 0x40) {
                    return false;
                }

                using var reader = new BinaryReader(stream);
                if (reader.ReadByte() != (byte)'M' || reader.ReadByte() != (byte)'Z') {
                    return false;
                }

                stream.Seek(0x3C, SeekOrigin.Begin);
                int peHeaderOffset = reader.ReadInt32();
                if (peHeaderOffset < 0 || peHeaderOffset > stream.Length - 6) {
                    return false;
                }

                stream.Seek(peHeaderOffset, SeekOrigin.Begin);
                if (reader.ReadByte() != (byte)'P'
                    || reader.ReadByte() != (byte)'E'
                    || reader.ReadByte() != 0
                    || reader.ReadByte() != 0) {
                    return false;
                }

                machine = reader.ReadUInt16();
                return true;
            } catch {
                return false;
            }
        }

        private static string GetProcessArchitectureDisplayName() {
            return RuntimeInformation.ProcessArchitecture switch {
                Architecture.X64 => "64-bit (x64)",
                Architecture.Arm64 => "64-bit (ARM64)",
                Architecture.X86 => "32-bit (x86)",
                _ => RuntimeInformation.ProcessArchitecture.ToString()
            };
        }

        private static Version ResolveVersion(string version, string pythonDllPath) {
            if (!string.IsNullOrWhiteSpace(version) && Version.TryParse(version, out var parsedVersion)) {
                return parsedVersion;
            }

            return TryParseDllVersion(pythonDllPath);
        }

        private static bool TryCreateDllFileName(string version, out string fileName) {
            fileName = null;

            if (!Version.TryParse(version, out var parsedVersion)) {
                return false;
            }

            fileName = $"python{parsedVersion.Major}{parsedVersion.Minor}.dll";
            return true;
        }

        internal sealed class ProcessResult {
            public ProcessResult(string standardOutput, string standardError) {
                StandardOutput = standardOutput;
                StandardError = standardError;
            }

            public string StandardOutput { get; }
            public string StandardError { get; }
        }
    }

    internal sealed class PythonInstallation {
        public PythonInstallation(string homePath, string pythonExecutablePath, string pythonDllPath, Version version) {
            HomePath = homePath;
            PythonExecutablePath = pythonExecutablePath;
            PythonDllPath = pythonDllPath;
            Version = version;
        }

        public string HomePath { get; }
        public string PythonExecutablePath { get; }
        public string PythonDllPath { get; }
        public Version Version { get; }
    }
}
