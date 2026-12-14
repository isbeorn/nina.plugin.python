using NINA.Core.Model;
using NINA.Plugin.Python.PythonScriptingTestCategory;
using NINA.Sequencer.Container;
using NINA.Sequencer.Logic;
using NINA.Sequencer.SequenceItem.Expressions;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;

namespace NINA.Plugin.Python.Tests {

    [TestFixture]
    public class PythonSequenceVariableStoreTests {

        [TearDown]
        public void TearDown() {
            UserSymbol.ClearUserSymbols();
        }

        [Test]
        public void ToExpressionDefinition_ConvertsSupportedManagedTypesAndEscapesStrings() {
            Assert.That(PythonSequenceVariableStore.ToExpressionDefinition(true), Is.EqualTo("1"));
            Assert.That(PythonSequenceVariableStore.ToExpressionDefinition(false), Is.EqualTo("0"));
            Assert.That(PythonSequenceVariableStore.ToExpressionDefinition(42), Is.EqualTo("42"));
            Assert.That(PythonSequenceVariableStore.ToExpressionDefinition(3.5), Is.EqualTo("3.5"));
            Assert.That(PythonSequenceVariableStore.ToExpressionDefinition('a'), Is.EqualTo("'a'"));
            Assert.That(PythonSequenceVariableStore.ToExpressionDefinition("a\nb\tc'\\"), Is.EqualTo(@"'a\nb\tc\'\\'"));
            Assert.That(
                PythonSequenceVariableStore.ToExpressionDefinition(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero)),
                Is.EqualTo("1767323045"));
        }

        [Test]
        public void ToExpressionDefinition_RejectsUnsupportedOrInvalidValues() {
            Assert.Throws<ArgumentException>(() => PythonSequenceVariableStore.ToExpressionDefinition((object)null));
            Assert.Throws<ArgumentException>(() => PythonSequenceVariableStore.ToExpressionDefinition(DBNull.Value));
            Assert.Throws<ArgumentException>(() => PythonSequenceVariableStore.ToExpressionDefinition(double.NaN));
            Assert.Throws<ArgumentException>(() => PythonSequenceVariableStore.ToExpressionDefinition(double.PositiveInfinity));
            Assert.Throws<ArgumentException>(() => PythonSequenceVariableStore.ToExpressionDefinition(double.NegativeInfinity));
            Assert.Throws<ArgumentException>(() => PythonSequenceVariableStore.ToExpressionDefinition(new object()));
        }

        [Test]
        public void VariableStore_ReadsExecutedVariablesAndHandlesStringToNumberTransition() {
            var root = new SequenceRootContainer();
            var container = new SequentialContainer();
            root.Add(container);

            var variable = new Variable("TestVar", "'hello'", container) {
                Executed = true
            };
            container.Add(variable);
            variable.Expr.Evaluate(true);

            var store = new PythonSequenceVariableStore(container);

            Assert.That(store.Contains("TestVar"), Is.True);
            Assert.That(store.Get("TestVar"), Is.EqualTo("hello"));

            variable.Expr.Definition = "123";
            variable.Expr.Evaluate(true);
            Assert.That(store.Get("TestVar"), Is.EqualTo(123.0));
        }

        [Test]
        public void VariableStore_ExcludesOuterVariableShadowedByInnerConstant() {
            var root = new SequenceRootContainer();
            var outer = new SequentialContainer();
            var inner = new SequentialContainer();
            root.Add(outer);
            outer.Add(inner);

            var outerVar = new Variable("Shadowed", "10", outer) { Executed = true };
            outer.Add(outerVar);
            outerVar.Expr.Evaluate(true);

            var innerConst = new Constant { Identifier = "Shadowed" };
            inner.Add(innerConst);
            innerConst.Expr = new Expression("99", innerConst, innerConst);
            innerConst.AfterParentChanged();

            var innerStore = new PythonSequenceVariableStore(inner);

            Assert.That(innerStore.Contains("Shadowed"), Is.False);
            Assert.That(innerStore.Keys(), Does.Not.Contain("Shadowed"));
            Assert.Throws<KeyNotFoundException>(() => innerStore.Get("Shadowed"));
        }

        [Test]
        public void VariableStore_ReturnsNullForUnexecutedVariable() {
            var root = new SequenceRootContainer();
            var container = new SequentialContainer();
            root.Add(container);

            var variable = new Variable("PendingVar", "42", container) {
                Executed = false
            };
            container.Add(variable);

            var store = new PythonSequenceVariableStore(container);

            Assert.That(store.Contains("PendingVar"), Is.True);
            Assert.That(store.Get("PendingVar"), Is.Null);
        }
    }
}
