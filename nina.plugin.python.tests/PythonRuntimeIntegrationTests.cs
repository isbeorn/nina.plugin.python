using Moq;
using NINA.Plugin.Python;
using NINA.Plugin.Python.PythonScriptingTestCategory;
using NINA.Sequencer.Container;
using NINA.Sequencer.Logic;
using NINA.Sequencer.SequenceItem.Expressions;
using NUnit.Framework;
using Python.Runtime;
using System;
using System.Collections.Generic;

namespace NINA.Plugin.Python.Tests {

    [TestFixture]
    public class PythonRuntimeIntegrationTests {

        [OneTimeSetUp]
        public void EnsurePythonAvailable() {
            try {
                PythonRuntimeManager.TestSetup();
            } catch (Exception ex) {
                Assert.Ignore($"Skipping live pythonnet integration tests because no compatible Python runtime is available in this environment: {ex.Message}");
            }
        }

        [TearDown]
        public void TearDown() {
            UserSymbol.ClearUserSymbols();
        }

        [Test]
        public void Executor_VariablesMappingSupportsMappingProtocolKeyErrorAndKeywordSetVariable() {
            var root = new SequenceRootContainer();
            var container = new SequentialContainer();
            root.Add(container);

            var variable = new Variable("Counter", "1", container) { Executed = true };
            container.Add(variable);
            variable.Expr.Evaluate(true);

            var broker = new Mock<ISymbolBroker>();
            broker.Setup(x => x.GetSymbols()).Returns(new List<Symbol> { new Symbol("MoonAltitude", 42.5, "NINA", null, default) });
            broker.Setup(x => x.GetFunctions()).Returns(Array.Empty<SymbolFunction>());
            broker.Setup(x => x.GetMyProviders()).Returns(Array.Empty<ISymbolProvider>());

            string script = """
                from collections.abc import Mapping
                import datetime

                assert isinstance(variables, Mapping)
                assert 123 not in variables
                assert variables.get(123, "fallback") == "fallback"
                assert "Counter" in variables
                assert Var_Counter == 1.0

                caught_key_error = False
                try:
                    _ = variables["DoesNotExist"]
                except KeyError:
                    caught_key_error = True
                assert caught_key_error

                setVariable(variable=Var_Counter, value=7)
                assert Var_Counter == 7.0

                dt = datetime.datetime(2026, 1, 2, 3, 4, 5, tzinfo=datetime.timezone.utc)
                setVariable(Var_Counter, dt)
                assert Var_Counter == 1767323045.0

                assert NINA_MoonAltitude == 42.5
                assert "ast" not in globals()
                assert "sys" not in globals()
                result = True
                """;

            bool result = ExecuteScript(container, broker.Object, script);
            Assert.That(result, Is.True);
        }

        [Test]
        public void Executor_TraceRestorationSurvivesUserShadowingSys() {
            var broker = new Mock<ISymbolBroker>();
            broker.Setup(x => x.GetSymbols()).Returns(new List<Symbol>());
            broker.Setup(x => x.GetFunctions()).Returns(Array.Empty<SymbolFunction>());
            broker.Setup(x => x.GetMyProviders()).Returns(Array.Empty<ISymbolProvider>());

            var tracedLines = new List<int>();
            string script = """
                sys = None
                x = 1 + 2
                result = x == 3
                """;

            bool result = ExecuteScript(null, broker.Object, script, line => tracedLines.Add(line));

            Assert.That(result, Is.True);
            Assert.That(tracedLines, Is.Not.Empty);
        }

        [Test]
        public void Executor_MatchCaseCannotShadowProtectedNames() {
            var broker = new Mock<ISymbolBroker>();
            broker.Setup(x => x.GetSymbols()).Returns(new List<Symbol>());
            broker.Setup(x => x.GetFunctions()).Returns(Array.Empty<SymbolFunction>());
            broker.Setup(x => x.GetMyProviders()).Returns(Array.Empty<ISymbolProvider>());

            string script = """
                match 1:
                    case symbols:
                        pass
                """;

            var ex = Assert.Throws<PythonException>(() => ExecuteScript(null, broker.Object, script));
            Assert.That(ex.Message, Does.Contain("protected"));
        }

        [Test]
        public void Executor_SymbolFunctionInvokerAndSymbolProviderWorkUnderLiveRuntime() {
            var providerMock = new Mock<ISymbolProvider>();
            providerMock.Setup(x => x.GetProviderName()).Returns("CustomProvider");

            var broker = new Mock<ISymbolBroker>();
            broker.Setup(x => x.GetSymbols()).Returns(new List<Symbol>());
            broker.Setup(x => x.GetFunctions()).Returns(new[] {
                new SymbolFunction("Add", "Math", "Adds two numbers", "Math_Add(1, 2)", args => Convert.ToDouble(args.Evaluate(0)) + Convert.ToDouble(args.Evaluate(1)), 2, 2, false)
            });
            broker.Setup(x => x.InvokeFunction("Math_Add", It.IsAny<ISymbolFunctionArguments>(), out It.Ref<object>.IsAny, out It.Ref<bool>.IsAny))
                .Callback((string _, ISymbolFunctionArguments args, out object res, out bool isVol) => {
                    res = Convert.ToDouble(args.Evaluate(0)) + Convert.ToDouble(args.Evaluate(1));
                    isVol = false;
                });
            broker.Setup(x => x.GetMyProviders()).Returns(Array.Empty<ISymbolProvider>());
            broker.Setup(x => x.RegisterSymbolProvider("CustomProvider")).Returns(providerMock.Object);

            string script = """
                assert Math_Add(2, 3) == 5.0
                assert symbolFunctions["Math_Add"](10, 20) == 30.0
                p = getSymbolProvider("CustomProvider")
                p.AddOrUpdateSymbol("MyVal", 99)
                result = True
                """;

            bool result = ExecuteScript(null, broker.Object, script);

            Assert.That(result, Is.True);
            providerMock.Verify(x => x.AddOrUpdateSymbol("MyVal", It.Is<object>(v => Convert.ToInt32(v) == 99)), Times.Once);
        }

        [Test]
        public void RuntimeManager_AllowsConcurrentExecutionWhileAnotherScriptWaitsOnDotNetTask() {
            var broker = new Mock<ISymbolBroker>();
            broker.Setup(x => x.GetSymbols()).Returns(new List<Symbol>());
            broker.Setup(x => x.GetFunctions()).Returns(Array.Empty<SymbolFunction>());
            broker.Setup(x => x.GetMyProviders()).Returns(Array.Empty<ISymbolProvider>());

            using var started = new System.Threading.ManualResetEventSlim(false);
            using var release = new System.Threading.ManualResetEventSlim(false);

            var blockingTask = System.Threading.Tasks.Task.Run(() => PythonRuntimeManager.Execute(() => {
                using var scope = Py.CreateScope();
                PythonScriptScopeHelper.SetScopeValue(scope, "started", started);
                PythonScriptScopeHelper.SetScopeValue(scope, "release", release);
                PythonScriptScopeHelper.RegisterSymbolSnapshot(scope, broker.Object);
                PythonScriptScopeHelper.RegisterSequenceVariableSnapshot(scope, null);

                string script = """
                    started.Set()
                    release.Wait(5000)
                    """;
                PythonScriptExecutor.Execute(scope, new PythonScriptExecutionSource(script, null), null);
            }));

            Assert.That(started.Wait(5000), Is.True);

            try {
                bool concurrentResult = ExecuteScript(null, broker.Object, "result = 2 + 2 == 4");
                Assert.That(concurrentResult, Is.True);
            } finally {
                release.Set();
                Assert.That(blockingTask.Wait(5000), Is.True);
            }
        }

        private static bool ExecuteScript(ISequenceContainer context, ISymbolBroker broker, string script, Action<int> reportLine = null) {
            return PythonRuntimeManager.Execute(() => {
                using var scope = Py.CreateScope();
                PythonScriptScopeHelper.RegisterSymbolSnapshot(scope, broker);
                PythonScriptScopeHelper.RegisterSequenceVariableSnapshot(scope, context);

                var source = new PythonScriptExecutionSource(script, null);
                PythonScriptExecutor.Execute(scope, source, reportLine);

                if (!scope.Contains("result")) {
                    return false;
                }

                using var pyResult = scope.Get("result");
                return pyResult.IsTrue();
            });
        }
    }
}
