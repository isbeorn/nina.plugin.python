using NINA.Plugin.Python.PythonScriptingTestCategory;
using NUnit.Framework;
using System;
using System.IO;
using System.Text;

namespace NINA.Plugin.Python.Tests {

    [TestFixture]
    public class PythonScriptSourceHelperTests {
        private string tempDir;

        [SetUp]
        public void SetUp() {
            tempDir = Path.Combine(Path.GetTempPath(), "nina-python-src-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        [TearDown]
        public void TearDown() {
            if (Directory.Exists(tempDir)) {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestCase(@"C:\Scripts\script.py")]
        [TestCase(@"\\server\share\script.py")]
        [TestCase(@"C:\Scripts\gain_50%_to_100%.py")]
        public void TryValidateFilePathSyntax_AcceptsValidAbsoluteFilePaths(string path) {
            bool valid = PythonScriptSourceHelper.TryValidateFilePathSyntax(path, out string issue);

            Assert.That(valid, Is.True, issue);
            Assert.That(issue, Is.Empty);
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase(@"scripts\relative.py")]
        [TestCase(@"~\script.py")]
        [TestCase(@"$env:USERPROFILE\script.py")]
        [TestCase(@"%USERPROFILE%\script.py")]
        [TestCase(@"%LOCALAPPDATA%\NINA\script.py")]
        [TestCase(@"C:\Scripts\")]
        [TestCase(@"C:\Scripts\*.py")]
        [TestCase(@"C:\Scripts\foo|bar.py")]
        [TestCase(@"C:\Scripts\foo?bar.py")]
        public void TryValidateFilePathSyntax_RejectsInvalidPathsAndShortcuts(string path) {
            bool valid = PythonScriptSourceHelper.TryValidateFilePathSyntax(path, out string issue);

            Assert.That(valid, Is.False);
            Assert.That(issue, Is.Not.Empty);
        }

        [Test]
        public void ReadScriptFile_ReadsUtf8WithBomAndRejectsOversizedPreviewFiles() {
            string smallPath = Path.Combine(tempDir, "small.py");
            File.WriteAllText(smallPath, "x = 'äöü'", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            Assert.That(PythonScriptSourceHelper.ReadScriptFile(smallPath), Is.EqualTo("x = 'äöü'"));

            string largePath = Path.Combine(tempDir, "large.py");
            using (var fs = new FileStream(largePath, FileMode.Create, FileAccess.Write)) {
                fs.SetLength(PythonScriptSourceHelper.MaxPreviewFileSizeBytes + 1);
            }

            Assert.Throws<InvalidOperationException>(() => PythonScriptSourceHelper.ReadScriptFile(largePath));
        }

        [Test]
        public void GetMiniDisplayText_ReturnsFilenameForFileModeAndPythonForInline() {
            Assert.That(PythonScriptSourceHelper.GetMiniDisplayText(PythonScriptSource.Inline, @"C:\Scripts\a.py"), Is.EqualTo("Python"));
            Assert.That(PythonScriptSourceHelper.GetMiniDisplayText(PythonScriptSource.File, @"C:\Scripts\my_script.py"), Is.EqualTo("my_script.py"));
            Assert.That(PythonScriptSourceHelper.GetMiniDisplayText(PythonScriptSource.File, ""), Is.EqualTo("Python"));
        }

        [Test]
        public void FormatScriptSummary_DoesNotLeakRawInlineScriptContents() {
            string secretScript = "api_token = 'super-secret-value'\nprint(api_token)";
            string summary = PythonScriptSourceHelper.FormatScriptSummary(PythonScriptSource.Inline, secretScript, string.Empty);

            Assert.That(summary, Does.Not.Contain("super-secret-value"));
            Assert.That(summary, Does.Contain("Source: Inline"));
            Assert.That(summary, Does.Contain("Lines: 2"));
        }

        [Test]
        public void ShouldTraceExecutionLines_FollowsVisibleEditorState() {
            Assert.That(PythonScriptSourceHelper.ShouldTraceExecutionLines(PythonScriptSource.Inline, true, false), Is.True);
            Assert.That(PythonScriptSourceHelper.ShouldTraceExecutionLines(PythonScriptSource.Inline, false, true), Is.False);
            Assert.That(PythonScriptSourceHelper.ShouldTraceExecutionLines(PythonScriptSource.File, true, false), Is.False);
            Assert.That(PythonScriptSourceHelper.ShouldTraceExecutionLines(PythonScriptSource.File, false, true), Is.True);
        }
    }
}
