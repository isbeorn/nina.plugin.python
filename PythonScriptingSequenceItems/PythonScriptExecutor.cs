using Python.Runtime;
using System;

namespace NINA.Plugin.Python.PythonScriptingTestCategory {

    internal static class PythonScriptExecutor {
        private const string InlineScriptFileName = "<nina-python-script>";

        private const string WrappedExecScript = """
            def __nina_run(__nina_globals):
                import ast
                from collections.abc import Mapping
                import sys
                from types import MappingProxyType

                _settrace = sys.settrace
                _previous_trace = sys.gettrace()
                _trace_callback = __nina_globals.pop("__nina_trace_line", None)
                _script_source = __nina_globals.pop("__nina_script_source")
                _script_filename = __nina_globals.pop("__nina_script_filename")
                _symbol_values = __nina_globals.get("__nina_symbols_snapshot", {})
                _sequence_variable_store = __nina_globals.pop("__nina_sequence_variable_store")
                _sequence_variable_direct_names = __nina_globals.pop("__nina_sequence_variable_direct_names", {})
                _symbol_function_invoker = __nina_globals.pop("__nina_symbol_function_invoker")
                _symbol_provider_helper = __nina_globals.pop("__nina_symbol_provider_helper")
                _symbol_names = frozenset(__nina_globals.pop("__nina_symbol_variable_names", ()))
                _symbol_function_names = frozenset(__nina_globals.pop("__nina_symbol_function_names", ()))
                _symbol_function_variable_names = frozenset(__nina_globals.pop("__nina_symbol_function_variable_names", ()))
                _sequence_variable_names = frozenset(__nina_globals.pop("__nina_sequence_variable_names", ()))
                _protected_helper_names = frozenset((
                    "symbols",
                    "symbolFunctions",
                    "variables",
                    "setVariable",
                    "getSymbolProvider",
                    "__nina_symbols_snapshot",
                    "__nina_symbol_function_values",
                    "__nina_sequence_variable_direct_values"
                ))

                class _nina_sequence_variables(Mapping):
                    def __contains__(self, name):
                        if not isinstance(name, str):
                            return False

                        return _sequence_variable_store.Contains(name)

                    def __getitem__(self, name):
                        if not isinstance(name, str) or not _sequence_variable_store.Contains(name):
                            raise KeyError(name)

                        return _sequence_variable_store.Get(name)

                    def __iter__(self):
                        return iter(_sequence_variable_store.Keys())

                    def __len__(self):
                        return len(_sequence_variable_store.Keys())

                    def __repr__(self):
                        return repr(dict(self.items()))

                variables = _nina_sequence_variables()

                class _nina_sequence_variable_aliases:
                    def __getitem__(self, alias):
                        return variables[_sequence_variable_direct_names[alias]]

                def setVariable(variable, value):
                    _sequence_variable_store.Set(variable, value)

                def getSymbolProvider(name):
                    return _symbol_provider_helper.GetOrCreate(name)

                def _make_symbol_function(name):
                    def _nina_symbol_function(*args):
                        return _symbol_function_invoker.Invoke(name, args)

                    return _nina_symbol_function

                _symbol_function_values = {
                    name: _make_symbol_function(name)
                    for name in _symbol_function_names
                }

                __nina_globals["symbols"] = MappingProxyType(_symbol_values)
                __nina_globals["variables"] = variables
                __nina_globals["__nina_sequence_variable_direct_values"] = _nina_sequence_variable_aliases()
                __nina_globals["setVariable"] = setVariable
                __nina_globals["getSymbolProvider"] = getSymbolProvider
                __nina_globals["__nina_symbol_function_values"] = _symbol_function_values
                __nina_globals["symbolFunctions"] = MappingProxyType(_symbol_function_values)

                class _nina_symbol_name_guard(ast.NodeTransformer):
                    def _reject(self, name, node):
                        raise SyntaxError(
                            f"{name} is a protected N.I.N.A. injected value or function.",
                            (_script_filename, getattr(node, "lineno", 1), getattr(node, "col_offset", 0) + 1, ""))

                    def _is_read_only_name(self, name):
                        return (
                            name in _symbol_names
                            or name in _symbol_function_variable_names
                            or name in _sequence_variable_names
                            or name in _protected_helper_names
                        )

                    def visit_Name(self, node):
                        if node.id in _symbol_names:
                            if isinstance(node.ctx, ast.Load):
                                return ast.copy_location(
                                    ast.Subscript(
                                        value=ast.Name(id="__nina_symbols_snapshot", ctx=ast.Load()),
                                        slice=ast.Constant(value=node.id),
                                        ctx=node.ctx),
                                    node)

                            if isinstance(node.ctx, (ast.Store, ast.Del)):
                                self._reject(node.id, node)

                        if node.id in _symbol_function_variable_names:
                            if isinstance(node.ctx, ast.Load):
                                return ast.copy_location(
                                    ast.Subscript(
                                        value=ast.Name(id="__nina_symbol_function_values", ctx=ast.Load()),
                                        slice=ast.Constant(value=node.id),
                                        ctx=node.ctx),
                                    node)

                            if isinstance(node.ctx, (ast.Store, ast.Del)):
                                self._reject(node.id, node)

                        if node.id in _sequence_variable_names:
                            if isinstance(node.ctx, ast.Load):
                                return ast.copy_location(
                                    ast.Subscript(
                                        value=ast.Name(id="__nina_sequence_variable_direct_values", ctx=ast.Load()),
                                        slice=ast.Constant(value=node.id),
                                        ctx=node.ctx),
                                    node)

                            if isinstance(node.ctx, (ast.Store, ast.Del)):
                                self._reject(node.id, node)

                        if node.id in _protected_helper_names and isinstance(node.ctx, (ast.Store, ast.Del)):
                            self._reject(node.id, node)

                        return node

                    def visit_Call(self, node):
                        is_set_variable_call = isinstance(node.func, ast.Name) and node.func.id == "setVariable"
                        if is_set_variable_call:
                            if node.args and isinstance(node.args[0], ast.Name) and node.args[0].id in _sequence_variable_names:
                                direct_name = node.args[0].id
                                node.args[0] = ast.copy_location(
                                    ast.Constant(value=_sequence_variable_direct_names[direct_name]),
                                    node.args[0])
                            else:
                                for keyword in node.keywords:
                                    if keyword.arg == "variable" and isinstance(keyword.value, ast.Name) and keyword.value.id in _sequence_variable_names:
                                        direct_name = keyword.value.id
                                        keyword.value = ast.copy_location(
                                            ast.Constant(value=_sequence_variable_direct_names[direct_name]),
                                            keyword.value)

                        self.generic_visit(node)
                        return node

                    def visit_Global(self, node):
                        for name in node.names:
                            if self._is_read_only_name(name):
                                self._reject(name, node)

                        return node

                    def visit_Nonlocal(self, node):
                        for name in node.names:
                            if self._is_read_only_name(name):
                                self._reject(name, node)

                        return node

                    def visit_FunctionDef(self, node):
                        self._reject_binding_name(node.name, node)
                        self.generic_visit(node)
                        return node

                    def visit_AsyncFunctionDef(self, node):
                        self._reject_binding_name(node.name, node)
                        self.generic_visit(node)
                        return node

                    def visit_ClassDef(self, node):
                        self._reject_binding_name(node.name, node)
                        self.generic_visit(node)
                        return node

                    def visit_Import(self, node):
                        for alias in node.names:
                            name = alias.asname or alias.name.split(".", 1)[0]
                            self._reject_binding_name(name, node)

                        return node

                    def visit_ImportFrom(self, node):
                        for alias in node.names:
                            name = alias.asname or alias.name
                            self._reject_binding_name(name, node)

                        return node

                    def visit_ExceptHandler(self, node):
                        if node.name is not None:
                            self._reject_binding_name(node.name, node)

                        self.generic_visit(node)
                        return node

                    def visit_arg(self, node):
                        self._reject_binding_name(node.arg, node)
                        return node

                    def visit_MatchAs(self, node):
                        if node.name is not None:
                            self._reject_binding_name(node.name, node)

                        self.generic_visit(node)
                        return node

                    def visit_MatchStar(self, node):
                        if node.name is not None:
                            self._reject_binding_name(node.name, node)

                        return node

                    def visit_MatchMapping(self, node):
                        if node.rest is not None:
                            self._reject_binding_name(node.rest, node)

                        self.generic_visit(node)
                        return node

                    def _reject_binding_name(self, name, node):
                        if self._is_read_only_name(name):
                            self._reject(name, node)

                _last_traced_line = 0

                def _nina_trace(frame, event, arg):
                    nonlocal _last_traced_line
                    if frame.f_code.co_filename != _script_filename:
                        return None

                    if event == "line":
                        lineno = frame.f_lineno
                        if lineno != _last_traced_line:
                            _last_traced_line = lineno
                            try:
                                _trace_callback(lineno)
                            except Exception:
                                pass

                    return _nina_trace

                _tree = ast.parse(_script_source, _script_filename, "exec")
                _tree = _nina_symbol_name_guard().visit(_tree)
                ast.fix_missing_locations(_tree)
                _code = compile(_tree, _script_filename, "exec")

                if _trace_callback is None:
                    exec(_code, __nina_globals, __nina_globals)
                else:
                    try:
                        _settrace(_nina_trace)
                        exec(_code, __nina_globals, __nina_globals)
                    finally:
                        _settrace(_previous_trace)

            __nina_runner = globals().pop("__nina_run")
            try:
                __nina_runner(globals())
            finally:
                globals().pop("__nina_runner", None)
            """;

        public static void Execute(PyModule scope, PythonScriptExecutionSource scriptToExecute, Action<int> reportLine) {
            if (scope == null) {
                throw new ArgumentNullException(nameof(scope));
            }

            if (scriptToExecute == null) {
                throw new ArgumentNullException(nameof(scriptToExecute));
            }

            PythonScriptScopeHelper.SetScopeValue(scope, "__nina_script_source", scriptToExecute.Script);
            PythonScriptScopeHelper.SetScopeValue(scope, "__nina_script_filename", ResolveScriptFileName(scriptToExecute));

            if (reportLine != null) {
                PythonScriptScopeHelper.SetScopeValue(scope, "__nina_trace_line", reportLine);
            }

            scope.Exec(WrappedExecScript);
        }

        private static string ResolveScriptFileName(PythonScriptExecutionSource scriptToExecute) {
            return string.IsNullOrWhiteSpace(scriptToExecute.FilePath)
                ? InlineScriptFileName
                : scriptToExecute.FilePath;
        }
    }
}
