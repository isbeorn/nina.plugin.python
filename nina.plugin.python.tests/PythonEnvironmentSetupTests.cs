using NINA.Plugin.Python;
using NUnit.Framework;
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace NINA.Plugin.Python.Tests {

    [TestFixture]
    public class PythonEnvironmentSetupTests {
        private string tempDir;

        [SetUp]
        public void SetUp() {
            tempDir = Path.Combine(Path.GetTempPath(), "nina-python-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        [TearDown]
        public void TearDown() {
            if (Directory.Exists(tempDir)) {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestCase("python312.dll", 3, 12)]
        [TestCase(@"C:\Python311\python311.dll", 3, 11)]
        [TestCase("PYTHON314.DLL", 3, 14)]
        [TestCase("python39.dll", 3, 9)]
        public void TryParseDllVersion_ParsesValidPython3DllNames(string path, int expectedMajor, int expectedMinor) {
            Version parsed = PythonDiscovery.TryParseDllVersion(path);

            Assert.That(parsed, Is.EqualTo(new Version(expectedMajor, expectedMinor)));
        }

        [TestCase("python3.dll")]
        [TestCase("python313t.dll")]
        [TestCase("python.dll")]
        [TestCase("other312.dll")]
        [TestCase("")]
        public void TryParseDllVersion_ReturnsNullForNonVersionedOrFreeThreadedDlls(string path) {
            Assert.That(PythonDiscovery.TryParseDllVersion(path), Is.Null);
        }

        [Test]
        public void IsSupportedPythonVersion_RespectsPythonNetVersionBounds() {
            Assert.That(PythonDiscovery.IsSupportedPythonVersion(new Version(2, 7)), Is.False);
            Assert.That(PythonDiscovery.IsSupportedPythonVersion(new Version(3, 6)), Is.False);
            Assert.That(PythonDiscovery.IsSupportedPythonVersion(new Version(3, 7)), Is.True);
            Assert.That(PythonDiscovery.IsSupportedPythonVersion(new Version(3, 12)), Is.True);
            Assert.That(PythonDiscovery.IsSupportedPythonVersion(new Version(3, 14)), Is.True);
            Assert.That(PythonDiscovery.IsSupportedPythonVersion(new Version(3, 15)), Is.False);
        }

        [Test]
        public void IsCompatibleArchitecture_MatchesCurrentProcessPeMachine() {
            string x64Dll = WriteSyntheticPe("python312_x64.dll", 0x8664);
            string x86Dll = WriteSyntheticPe("python312_x86.dll", 0x014C);
            string arm64Dll = WriteSyntheticPe("python312_arm64.dll", 0xAA64);
            string corruptDll = Path.Combine(tempDir, "corrupt.dll");
            File.WriteAllBytes(corruptDll, new byte[] { 1, 2, 3, 4 });

            Assert.That(PythonDiscovery.IsCompatibleArchitecture(x64Dll), Is.EqualTo(RuntimeInformation.ProcessArchitecture == Architecture.X64));
            Assert.That(PythonDiscovery.IsCompatibleArchitecture(x86Dll), Is.EqualTo(RuntimeInformation.ProcessArchitecture == Architecture.X86));
            Assert.That(PythonDiscovery.IsCompatibleArchitecture(arm64Dll), Is.EqualTo(RuntimeInformation.ProcessArchitecture == Architecture.Arm64));
            Assert.That(PythonDiscovery.IsCompatibleArchitecture(corruptDll), Is.False);
        }

        [Test]
        public void BuildVirtualEnvironmentPath_PrependsScriptsAheadOfBasePythonHome() {
            string baseHome = Path.Combine(tempDir, "BasePython");
            string venvScripts = Path.Combine(tempDir, "Venv", "Scripts");
            Directory.CreateDirectory(baseHome);
            Directory.CreateDirectory(venvScripts);

            string existingPath = $"{baseHome}\\;{Path.Combine(tempDir, "Other")}";
            string builtPath = PythonRuntimeManager.BuildVirtualEnvironmentPath(existingPath, venvScripts, baseHome);
            string[] entries = builtPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

            Assert.That(entries[0], Is.EqualTo(venvScripts));
            Assert.That(entries[1], Is.EqualTo(baseHome));
            Assert.That(entries.Length, Is.EqualTo(3));
        }

        [Test]
        public void ValidateVirtualEnvironmentDllCompatibility_ThrowsOnMajorMinorMismatch() {
            Assert.DoesNotThrow(() =>
                PythonRuntimeManager.ValidateVirtualEnvironmentDllCompatibility(
                    @"C:\Python312\python312.dll",
                    new Version(3, 12, 4),
                    @"C:\Venv"));

            var ex = Assert.Throws<InvalidOperationException>(() =>
                PythonRuntimeManager.ValidateVirtualEnvironmentDllCompatibility(
                    @"C:\Python311\python311.dll",
                    new Version(3, 12, 4),
                    @"C:\Venv"));

            Assert.That(ex.Message, Does.Contain("3.11"));
            Assert.That(ex.Message, Does.Contain("3.12"));
        }

        [Test]
        public void ResolveExplicitPythonDllPath_ExpandsEnvironmentVariablesAndStripsQuotes() {
            string original = Environment.GetEnvironmentVariable(PythonRuntimeManager.PythonDllEnvironmentVariable, EnvironmentVariableTarget.Process);
            string testEnvVar = "NINA_PY_TEST_ROOT_" + Guid.NewGuid().ToString("N");
            try {
                Environment.SetEnvironmentVariable(testEnvVar, tempDir, EnvironmentVariableTarget.Process);
                Environment.SetEnvironmentVariable(
                    PythonRuntimeManager.PythonDllEnvironmentVariable,
                    $"\"%{testEnvVar}%\\python312.dll\"",
                    EnvironmentVariableTarget.Process);

                string resolved = PythonRuntimeManager.ResolveExplicitPythonDllPath();

                Assert.That(resolved, Is.EqualTo(Path.Combine(tempDir, "python312.dll")));
            } finally {
                Environment.SetEnvironmentVariable(testEnvVar, null, EnvironmentVariableTarget.Process);
                Environment.SetEnvironmentVariable(PythonRuntimeManager.PythonDllEnvironmentVariable, original, EnvironmentVariableTarget.Process);
            }
        }

        [Test]
        public void IsHealthyVirtualEnvironment_DetectsBrokenHomeOrMissingExecutable() {
            string baseHome = Path.Combine(tempDir, "BasePython");
            string venvDir = Path.Combine(tempDir, ".venv");
            string scriptsDir = Path.Combine(venvDir, "Scripts");
            string venvPython = Path.Combine(scriptsDir, "python.exe");
            Directory.CreateDirectory(baseHome);
            Directory.CreateDirectory(scriptsDir);
            File.WriteAllText(venvPython, string.Empty);
            File.WriteAllText(Path.Combine(venvDir, "pyvenv.cfg"), $"home = {baseHome}{Environment.NewLine}version_info = 3.12.4{Environment.NewLine}");

            Assert.That(PythonEnvironmentSetup.IsHealthyVirtualEnvironment(venvDir, venvPython), Is.True);

            Directory.Delete(baseHome);
            Assert.That(PythonEnvironmentSetup.IsHealthyVirtualEnvironment(venvDir, venvPython), Is.False);
        }

        [Test]
        public void RunProcess_HandlesConcurrentStdoutAndStderrWithoutDeadlock() {
            var result = PythonDiscovery.RunProcess(
                "cmd.exe",
                15000,
                "/c",
                "for /L %i in (1,1,200) do @(echo stdout-line-%i-012345678901234567890123456789 & echo stderr-line-%i-012345678901234567890123456789 1>&2)");

            Assert.That(result.StandardOutput, Does.Contain("stdout-line-200"));
            Assert.That(result.StandardError, Does.Contain("stderr-line-200"));
        }

        [Test]
        public void RunProcess_EnforcesTimeoutOnHungProcess() {
            Assert.Throws<TimeoutException>(() =>
                PythonDiscovery.RunProcess(
                    "pwsh",
                    500,
                    "-NoProfile",
                    "-Command",
                    "Start-Sleep -Seconds 10"));
        }

        private string WriteSyntheticPe(string fileName, ushort machine) {
            string path = Path.Combine(tempDir, fileName);
            byte[] bytes = new byte[0x90];
            bytes[0] = (byte)'M';
            bytes[1] = (byte)'Z';
            BitConverter.GetBytes(0x80).CopyTo(bytes, 0x3C);
            bytes[0x80] = (byte)'P';
            bytes[0x81] = (byte)'E';
            bytes[0x82] = 0;
            bytes[0x83] = 0;
            BitConverter.GetBytes(machine).CopyTo(bytes, 0x84);
            File.WriteAllBytes(path, bytes);
            return path;
        }
    }
}
