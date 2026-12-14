# Python Scripting

## 1.0.0.3
- Fix `setVariable` when writing strings containing newlines, tabs or other control characters.
- Fix reading sequencer variables returning `-inf` on invalid expressions or stale text after a variable changes from text to a number.
- Improve Python discovery and virtual environment setup: filter out 32-bit and unsupported Python versions, prioritize the venv `Scripts` folder on `PATH`, expand environment variables in `PYTHONNET_PYDLL`, detect mismatched `PYTHONNET_PYDLL` and `PYTHONNET_VENV` versions, recover cleanly after a failed initialization or broken default venv and run the Python setup test asynchronously so it cannot freeze the UI or stall parallel scripts.
- Fix Python `variables` mapping and `setVariable` behavior: implement `collections.abc.Mapping` with proper Python `KeyError` and non-string key handling, support keyword arguments (`setVariable(variable=Var_..., value=...)`) and Python `datetime.datetime` values, roll back a sequencer variable if evaluation fails, fix scoped constant shadowing crashes and isolate internal wrapper names from user script globals.
- Fix Mini Sequencer display for Python Script instructions, live color profile switching in Python script editors, async file preview loading with a 2 MB preview limit, file path validation for invalid characters and filenames containing `%`, empty inline script validation for Python Conditions and avoiding dumping full script contents into N.I.N.A. logs.
- Update Options documentation and Interface Lookup: add member documentation for `symbols`, `symbolFunctions`, `getSymbolProvider`, `variables` and `setVariable`, fix `Task<T>` and `out`/`ref` Python usage examples, enable horizontal scrolling on the Lookup tab and update Setup, Execution, Condition, Trigger and Troubleshooting tabs to match current behavior.
- Fix a crash when passing Python objects to `setVariable` or symbol functions while pythonnet has released the GIL.

## 1.0.0.2
- Inject in-scope N.I.N.A. sequencer variables into Python script scopes as a `variables` mapping, direct read-only `Var_name` aliases, and the `setVariable` write helper.
- Add `getSymbolProvider(name)` to get or register a custom symbol provider from Python scripts.

## 1.0.0.1
- Inject N.I.N.A. symbol broker values and functions into Python script scopes as read-only variables, callable functions, and read-only `symbols` / `symbolFunctions` mappings.

## 1.0.0.0
- Initial release
