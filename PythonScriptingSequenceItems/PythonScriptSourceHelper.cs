using NINA.Core.Model;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace NINA.Plugin.Python.PythonScriptingTestCategory {

    public enum PythonScriptSource {
        Inline,
        File
    }

    public sealed class PythonScriptSourceOption {
        public PythonScriptSourceOption(PythonScriptSource value, string label) {
            Value = value;
            Label = label;
        }

        public PythonScriptSource Value { get; }
        public string Label { get; }
    }

    public sealed class PythonScriptExecutionSource {
        public PythonScriptExecutionSource(string script, string filePath) {
            Script = script;
            FilePath = filePath;
        }

        public string Script { get; }
        public string FilePath { get; }
    }

    public static class PythonScriptSourceHelper {
        internal const long MaxPreviewFileSizeBytes = 2 * 1024 * 1024;
        private static readonly Regex environmentVariablePattern = new Regex(@"(?<=^|[\\/])%[A-Za-z_][A-Za-z0-9_()]*%", RegexOptions.Compiled);
        private static readonly char[] invalidPathChars = Path.GetInvalidPathChars();
        private static readonly char[] invalidFileNameChars = Path.GetInvalidFileNameChars();

        public static IReadOnlyList<PythonScriptSourceOption> SourceOptions { get; } = new[] {
            new PythonScriptSourceOption(PythonScriptSource.Inline, "Inline"),
            new PythonScriptSourceOption(PythonScriptSource.File, "File")
        };

        public static string PreviewNotLoadedStatus => "Preview not loaded.";

        public static string SelectScriptFileToolTip(PythonScriptSource scriptSource) {
            return scriptSource == PythonScriptSource.File
                ? "Select external Python script file"
                : "Import script from file into inline editor";
        }

        public static string GetMiniDisplayText(PythonScriptSource scriptSource, string scriptFilePath) {
            if (scriptSource == PythonScriptSource.File && !string.IsNullOrWhiteSpace(scriptFilePath)) {
                string fileName = Path.GetFileName(scriptFilePath.Trim());
                if (!string.IsNullOrWhiteSpace(fileName)) {
                    return fileName;
                }
            }

            return "Python";
        }

        public static string FormatScriptSummary(PythonScriptSource scriptSource, string inlineScript, string scriptFilePath) {
            if (scriptSource == PythonScriptSource.File) {
                return $"Source: {scriptSource}, File: {scriptFilePath}";
            }

            int lineCount = string.IsNullOrEmpty(inlineScript)
                ? 0
                : inlineScript.Split('\n').Length;
            int charCount = inlineScript?.Length ?? 0;
            return $"Source: {scriptSource}, Lines: {lineCount}, Length: {charCount}";
        }

        public static bool ShouldTraceExecutionLines(PythonScriptSource scriptSource, bool scriptExpanded, bool scriptPreviewExpanded) {
            return scriptSource == PythonScriptSource.File
                ? scriptPreviewExpanded
                : scriptExpanded;
        }

        public static PythonScriptExecutionSource GetScriptExecutionSource(
            PythonScriptSource scriptSource,
            string inlineScript,
            string scriptFilePath) {
            if (scriptSource == PythonScriptSource.Inline) {
                return new PythonScriptExecutionSource(inlineScript ?? string.Empty, null);
            }

            string resolvedPath = ResolveAbsoluteFilePath(scriptFilePath);
            try {
                return new PythonScriptExecutionSource(ReadAllTextUtf8(resolvedPath), resolvedPath);
            } catch (Exception ex) {
                throw new SequenceEntityFailedException($"Failed to read Python script file '{resolvedPath}': {ex.Message}", ex);
            }
        }

        public static string ReadScriptFile(string scriptFilePath) {
            string resolvedPath = ResolveAbsoluteFilePath(scriptFilePath);
            var fileInfo = new FileInfo(resolvedPath);
            if (fileInfo.Exists && fileInfo.Length > MaxPreviewFileSizeBytes) {
                throw new InvalidOperationException(
                    $"Python script preview is limited to {MaxPreviewFileSizeBytes / (1024 * 1024)} MB (file is {fileInfo.Length / (1024 * 1024.0):0.1} MB).");
            }

            return ReadAllTextUtf8(resolvedPath);
        }

        public static string ImportScriptFile(string scriptFilePath) {
            return ReadAllTextUtf8(scriptFilePath);
        }

        public static bool TryValidateScriptSource(
            PythonScriptSource scriptSource,
            string scriptFilePath,
            out string issue) {
            issue = string.Empty;

            if (scriptSource == PythonScriptSource.Inline) {
                return true;
            }

            return TryValidateFilePathSyntax(scriptFilePath, out issue);
        }

        public static bool TryValidateFilePathSyntax(string scriptFilePath, out string issue) {
            issue = string.Empty;

            if (string.IsNullOrWhiteSpace(scriptFilePath)) {
                issue = "Python script file path must not be empty.";
                return false;
            }

            string trimmedPath = scriptFilePath.Trim();
            if (UsesUnsupportedPathShortcut(trimmedPath)) {
                issue = "Environment variables and path shortcuts are not supported. Use a fully qualified path.";
                return false;
            }

            if (!Path.IsPathFullyQualified(trimmedPath)) {
                issue = "Python script file path must be absolute.";
                return false;
            }

            if (Path.EndsInDirectorySeparator(trimmedPath)) {
                issue = "Python script file path must point to a file, not a directory.";
                return false;
            }

            if (trimmedPath.IndexOfAny(invalidPathChars) >= 0) {
                issue = "Python script file path contains invalid path characters.";
                return false;
            }

            try {
                string fullPath = Path.GetFullPath(trimmedPath);
                string fileName = Path.GetFileName(fullPath);
                if (string.IsNullOrWhiteSpace(fileName)) {
                    issue = "Python script file path must include a file name.";
                    return false;
                }

                if (fileName.IndexOfAny(invalidFileNameChars) >= 0) {
                    issue = "Python script file name contains invalid characters.";
                    return false;
                }

                string root = Path.GetPathRoot(fullPath) ?? string.Empty;
                string remainder = fullPath.Substring(root.Length);
                foreach (string segment in remainder.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries)) {
                    if (segment.IndexOfAny(invalidFileNameChars) >= 0) {
                        issue = "Python script file path contains invalid characters.";
                        return false;
                    }
                }

                return true;
            } catch (Exception ex) {
                issue = $"Python script file path is not valid: {ex.Message}";
                return false;
            }
        }

        public static string ResolveAbsoluteFilePath(string scriptFilePath) {
            if (!TryValidateFilePathSyntax(scriptFilePath, out string issue)) {
                throw new SequenceEntityFailedException(issue);
            }

            return Path.GetFullPath(scriptFilePath.Trim());
        }

        private static bool UsesUnsupportedPathShortcut(string scriptFilePath) {
            return scriptFilePath.StartsWith("~", StringComparison.Ordinal)
                || scriptFilePath.StartsWith("$env:", StringComparison.OrdinalIgnoreCase)
                || environmentVariablePattern.IsMatch(scriptFilePath)
                || !string.Equals(Environment.ExpandEnvironmentVariables(scriptFilePath), scriptFilePath, StringComparison.Ordinal);
        }

        private static string ReadAllTextUtf8(string path) {
            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
    }
}
