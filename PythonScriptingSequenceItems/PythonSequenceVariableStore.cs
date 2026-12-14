using NINA.Core.Model;
using NINA.Core.Utility;
using NINA.Sequencer.Container;
using NINA.Sequencer.Logic;
using NINA.Sequencer.SequenceItem.Expressions;
using Python.Runtime;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace NINA.Plugin.Python.PythonScriptingTestCategory {

    internal sealed class PythonSequenceVariableStore {
        private readonly ISequenceContainer context;

        public PythonSequenceVariableStore(ISequenceContainer context) {
            this.context = context;
        }

        public bool Contains(string name) {
            return FindVariable(name) != null;
        }

        public object Get(string name) {
            var variable = FindVariable(name);
            if (variable == null) {
                throw new KeyNotFoundException($"N.I.N.A. sequencer variable '{name}' is not in scope.");
            }

            return GetVariableValue(variable);
        }

        public IReadOnlyList<string> Keys() {
            return GetVariablesInScope().Select(x => x.Identifier).ToList();
        }

        public void Set(string name, PyObject value) {
            var variable = FindVariable(name);
            if (variable == null) {
                throw new SequenceEntityFailedException($"N.I.N.A. sequencer variable '{name}' is not in scope.");
            }

            if (!variable.Executed) {
                throw new SequenceEntityFailedException($"N.I.N.A. sequencer variable '{name}' has not been executed.");
            }

            if (variable.Expr == null) {
                throw new SequenceEntityFailedException($"N.I.N.A. sequencer variable '{name}' does not have an expression.");
            }

            string oldDefinition = variable.Expr.Definition;
            string newDefinition = ToExpressionDefinition(value);
            variable.Expr.Error = null;
            variable.Expr.Definition = newDefinition;
            variable.Expr.Evaluate();

            if (variable.Expr.Error != null && !Expression.JustWarnings(variable.Expr.Error)) {
                variable.Expr.Error = null;
                variable.Expr.Definition = oldDefinition;
                variable.Expr.Evaluate();
                throw new SequenceEntityFailedException($"The value '{newDefinition}' was invalid for N.I.N.A. sequencer variable '{name}'.");
            }

            Logger.Info("Python SetVariable: " + name + " from " + oldDefinition + " to " + variable.Expr.Definition);
            UserSymbol.SymbolDirty(variable);
        }

        internal IEnumerable<Variable> GetVariablesInScope() {
            var variables = new Dictionary<string, Variable>();
            var shadowedIdentifiers = new HashSet<string>();

            ISequenceContainer current = context;
            while (current != null) {
                AddSequenceVariables(current, variables, shadowedIdentifiers);
                current = current.Parent;
            }

            AddSequenceVariables(UserSymbol.GlobalSymbols, variables, shadowedIdentifiers);
            return variables.Values;
        }

        private static void AddSequenceVariables(
            ISequenceContainer scopeContainer,
            IDictionary<string, Variable> variables,
            ISet<string> shadowedIdentifiers) {
            if (scopeContainer == null || !UserSymbol.SymbolCache.TryGetValue(scopeContainer, out var symbols)) {
                return;
            }

            foreach (var symbol in symbols.Values) {
                if (string.IsNullOrWhiteSpace(symbol?.Identifier)
                    || !UserSymbol.IsAttachedToRoot(symbol)
                    || !shadowedIdentifiers.Add(symbol.Identifier)) {
                    continue;
                }

                if (symbol is Variable variable) {
                    variables.Add(variable.Identifier, variable);
                }
            }
        }

        private Variable FindVariable(string name) {
            if (string.IsNullOrWhiteSpace(name)) {
                return null;
            }

            return UserSymbol.FindSymbol(name, context) is Variable variable && UserSymbol.IsAttachedToRoot(variable)
                ? variable
                : null;
        }

        private static object GetVariableValue(Variable variable) {
            if (variable?.Expr == null || !variable.Executed) {
                return null;
            }

            variable.Expr.Evaluate();

            if (variable.Expr.Error != null && !Expression.JustWarnings(variable.Expr.Error)) {
                return null;
            }

            if (double.IsNegativeInfinity(variable.Expr.Value)) {
                return variable.Expr.StringValue;
            }

            return double.IsNaN(variable.Expr.Value)
                ? null
                : variable.Expr.Value;
        }

        internal static string ToExpressionDefinition(PyObject value) {
            using (Py.GIL()) {
                if (value == null || value.IsNone()) {
                    throw new ArgumentException("N.I.N.A. sequencer variables cannot be set to None.");
                }

                if (TryConvertPythonDateTime(value, out string unixSecondsDefinition)) {
                    return unixSecondsDefinition;
                }

                object managedValue = value.AsManagedObject(typeof(object));
                return ToExpressionDefinition(managedValue);
            }
        }

        internal static string ToExpressionDefinition(object managedValue) {
            return managedValue switch {
                null => throw new ArgumentException("N.I.N.A. sequencer variables cannot be set to None."),
                DBNull => throw new ArgumentException("N.I.N.A. sequencer variables cannot be set to DBNull."),
                bool boolValue => boolValue ? "1" : "0",
                string stringValue => QuoteString(stringValue),
                char charValue => QuoteString(charValue.ToString()),
                DateTime dateTime => CoreUtil.ToUnixSeconds(dateTime).ToString(CultureInfo.InvariantCulture),
                DateTimeOffset dateTimeOffset => dateTimeOffset.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
                IConvertible convertible => ConvertConvertible(convertible),
                _ => throw new ArgumentException($"Unsupported N.I.N.A. sequencer variable value type: {managedValue.GetType().Name}")
            };
        }

        private static bool TryConvertPythonDateTime(PyObject value, out string unixSecondsDefinition) {
            unixSecondsDefinition = null;

            using var datetimeModule = Py.Import("datetime");
            using var datetimeType = datetimeModule.GetAttr("datetime");
            using var builtins = Py.Import("builtins");
            using var isinstance = builtins.GetAttr("isinstance");
            using var isDateTime = isinstance.Invoke(value, datetimeType);
            if (!isDateTime.IsTrue()) {
                return false;
            }

            using var timestampMethod = value.GetAttr("timestamp");
            using var timestampValue = timestampMethod.Invoke();
            double unixSeconds = timestampValue.As<double>();
            if (double.IsNaN(unixSeconds) || double.IsInfinity(unixSeconds)) {
                throw new ArgumentException("N.I.N.A. sequencer variables cannot be set to NaN or infinity.");
            }

            unixSecondsDefinition = ((long)Math.Floor(unixSeconds)).ToString(CultureInfo.InvariantCulture);
            return true;
        }

        private static string ConvertConvertible(IConvertible value) {
            double numericValue = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            if (double.IsNaN(numericValue) || double.IsInfinity(numericValue)) {
                throw new ArgumentException("N.I.N.A. sequencer variables cannot be set to NaN or infinity.");
            }

            return numericValue.ToString(CultureInfo.InvariantCulture);
        }

        private static string QuoteString(string value) {
            var builder = new StringBuilder(value.Length + 2);
            builder.Append('\'');

            foreach (char c in value) {
                switch (c) {
                    case '\\':
                        builder.Append(@"\\");
                        break;
                    case '\'':
                        builder.Append(@"\'");
                        break;
                    case '\r':
                        builder.Append(@"\r");
                        break;
                    case '\n':
                        builder.Append(@"\n");
                        break;
                    case '\t':
                        builder.Append(@"\t");
                        break;
                    case '\b':
                        builder.Append(@"\b");
                        break;
                    case '\f':
                        builder.Append(@"\f");
                        break;
                    default:
                        if (c < 0x20 || c == '\u007F' || c == '\u0085' || c == '\u2028' || c == '\u2029') {
                            builder.Append(@"\u");
                            builder.Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                        } else {
                            builder.Append(c);
                        }
                        break;
                }
            }

            builder.Append('\'');
            return builder.ToString();
        }
    }
}
