using NINA.Sequencer.Logic;
using Python.Runtime;
using System;

namespace NINA.Plugin.Python.PythonScriptingTestCategory {

    internal sealed class PythonSymbolFunctionInvoker {
        private readonly ISymbolBroker symbolBroker;

        public PythonSymbolFunctionInvoker(ISymbolBroker symbolBroker) {
            this.symbolBroker = symbolBroker ?? throw new ArgumentNullException(nameof(symbolBroker));
        }

        public object Invoke(string name, PyObject arguments) {
            var functionArgs = new PythonSymbolFunctionArguments(ToManagedValues(arguments));
            symbolBroker.InvokeFunction(name, functionArgs, out var result, out _);
            return result;
        }

        private static object[] ToManagedValues(PyObject arguments) {
            using (Py.GIL()) {
                if (arguments == null || arguments.IsNone()) {
                    return [];
                }

                int count = checked((int)arguments.Length());
                var values = new object[count];

                for (int i = 0; i < count; i++) {
                    using var item = arguments.GetItem(i);
                    values[i] = ToManagedValue(item);
                }

                return values;
            }
        }

        private static object ToManagedValue(PyObject value) {
            return value == null || value.IsNone()
                ? null
                : value.AsManagedObject(typeof(object));
        }

        private sealed class PythonSymbolFunctionArguments : ISymbolFunctionArguments {
            private readonly object[] values;

            public PythonSymbolFunctionArguments(object[] values) {
                this.values = values;
            }

            public int Count => values.Length;

            public object Evaluate(int index) {
                return values[index];
            }
        }
    }
}
