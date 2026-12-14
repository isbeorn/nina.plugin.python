using Moq;
using NINA.Astrometry.Interfaces;
using NINA.Core.Interfaces;
using NINA.Core.Utility;
using NINA.Core.Utility.WindowService;
using NINA.Equipment.Interfaces;
using NINA.Equipment.Interfaces.Mediator;
using NINA.Equipment.Interfaces.ViewModel;
using NINA.Image.ImageAnalysis;
using NINA.Image.Interfaces;
using NINA.PlateSolving.Interfaces;
using NINA.Plugin.Interfaces;
using NINA.Plugin.Python;
using NINA.Plugin.Python.PythonScriptingTestCategory;
using NINA.Profile.Interfaces;
using NINA.Sequencer;
using NINA.Sequencer.Interfaces.Mediator;
using NINA.Sequencer.Logic;
using NINA.WPF.Base.Interfaces;
using NINA.WPF.Base.Interfaces.Mediator;
using NINA.WPF.Base.Interfaces.ViewModel;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;

namespace NINA.Plugin.Python.Tests {

    [TestFixture]
    public class PythonScriptingItemsAndLookupTests {

        [Test]
        public void Instruction_ValidationCloningToStringAndNullIssuesSafety() {
            var instruction = CreateInstruction();

            Assert.That(instruction.Validate(), Is.True);
            Assert.That(instruction.MiniDisplayText, Is.EqualTo("Python"));

            instruction.Script = "secret = 'do-not-log-me'\nprint(secret)";
            Assert.That(instruction.ToString(), Does.Not.Contain("do-not-log-me"));
            Assert.That(instruction.ToString(), Does.Contain("Source: Inline"));

            instruction.ScriptSource = PythonScriptSource.File;
            Assert.That(instruction.Validate(), Is.False);

            instruction.ScriptFilePath = @"C:\Scripts\capture.py";
            Assert.That(instruction.Validate(), Is.True);
            Assert.That(instruction.MiniDisplayText, Is.EqualTo("capture.py"));

            instruction.Issues = null;
            Assert.That(instruction.Issues, Is.Not.Null);
            Assert.That(instruction.Issues, Is.Empty);

            var clone = (PythonScriptingInstruction)instruction.Clone();
            Assert.That(clone.ScriptSource, Is.EqualTo(PythonScriptSource.File));
            Assert.That(clone.ScriptFilePath, Is.EqualTo(@"C:\Scripts\capture.py"));
        }

        [Test]
        public void Condition_ValidatesEmptyInlineScriptAndAvoidsRawScriptInToString() {
            var condition = CreateCondition();

            Assert.That(condition.Validate(), Is.True);

            condition.Script = "   ";
            Assert.That(condition.Validate(), Is.False);
            Assert.That(condition.Issues, Has.Some.Contains("empty"));

            condition.Script = "secret_token = 'xyz'\nresult = True";
            Assert.That(condition.Validate(), Is.True);
            Assert.That(condition.ToString(), Does.Not.Contain("secret_token"));
        }

        [Test]
        public void Trigger_ValidatesScriptAndTriggeredInstructionsAndIncludesSourceInToString() {
            var trigger = CreateTrigger();

            Assert.That(trigger.Validate(), Is.False);
            Assert.That(trigger.Issues, Has.Some.Contains("triggered instruction"));

            trigger.Script = string.Empty;
            Assert.That(trigger.Validate(), Is.False);
            Assert.That(trigger.Issues, Has.Some.Contains("empty"));

            trigger.ScriptSource = PythonScriptSource.File;
            trigger.ScriptFilePath = @"C:\Scripts\pred.py";
            Assert.That(trigger.ToString(), Does.Contain("Source: File"));
            Assert.That(trigger.ToString(), Does.Contain(@"C:\Scripts\pred.py"));
        }

        [Test]
        public void ExecutionLineReporter_ReportsAndResetsToZeroOnDispose() {
            var observed = new List<int>();
            using (var reporter = new PythonScriptExecutionLineReporter(line => observed.Add(line))) {
                reporter.Report(4);
                reporter.Report(4);
                reporter.Report(9);
            }

            Assert.That(observed.First(), Is.EqualTo(0));
            Assert.That(observed, Does.Contain(4));
            Assert.That(observed, Does.Contain(9));
            Assert.That(observed.Last(), Is.EqualTo(0));
        }

        [Test]
        public void InterfaceLookup_ProvidesAccurateCustomRuntimeMembersAndInteropHints() {
            var entries = PythonScripting.CreateInterfaceLookup();
            var byName = entries.ToDictionary(x => x.PythonName);

            Assert.That(entries.Count, Is.EqualTo(67));
            Assert.That(byName.Keys, Does.Contain("variables"));
            Assert.That(byName.Keys, Does.Contain("setVariable"));
            Assert.That(byName.Keys, Does.Contain("symbols"));
            Assert.That(byName.Keys, Does.Contain("symbolFunctions"));
            Assert.That(byName.Keys, Does.Contain("getSymbolProvider"));

            foreach (string runtimeName in new[] { "symbols", "symbolFunctions", "getSymbolProvider", "variables", "setVariable" }) {
                var members = byName[runtimeName].Members;
                Assert.That(members, Is.Not.Empty);
                Assert.That(members.Any(m => m.Name == "Runtime value"), Is.False, $"Expected dedicated member docs for {runtimeName}");
            }

            Assert.That(byName["getSymbolProvider"].Members.Any(m => m.Name == "AddOrUpdateSymbol"), Is.True);

            var tryGetValueMember = byName["symbolBroker"].Members.First(m => m.Name == "TryGetValue");
            Assert.That(tryGetValueMember.Usage, Does.StartWith("result, value = symbolBroker.TryGetValue("));
            Assert.That(tryGetValueMember.Annotation, Does.Contain("out parameter"));

            var connectMember = byName["camera"].Members.First(m => m.Name == "Connect");
            Assert.That(connectMember.Usage, Does.Contain(".Result"));
        }

        private static PythonScriptingInstruction CreateInstruction() {
            return new PythonScriptingInstruction(
                Mock.Of<IProfileService>(),
                Mock.Of<ICameraMediator>(),
                Mock.Of<ITelescopeMediator>(),
                Mock.Of<IFocuserMediator>(),
                Mock.Of<IFilterWheelMediator>(),
                Mock.Of<IGuiderMediator>(),
                Mock.Of<IRotatorMediator>(),
                Mock.Of<IFlatDeviceMediator>(),
                Mock.Of<IWeatherDataMediator>(),
                Mock.Of<IImagingMediator>(),
                Mock.Of<IApplicationStatusMediator>(),
                Mock.Of<INighttimeCalculator>(),
                Mock.Of<IPlanetariumFactory>(),
                Mock.Of<IImageHistoryVM>(),
                Mock.Of<IDeepSkyObjectSearchVM>(),
                Mock.Of<IDomeMediator>(),
                Mock.Of<IImageSaveMediator>(),
                Mock.Of<ISwitchMediator>(),
                Mock.Of<ISafetyMonitorMediator>(),
                Mock.Of<IApplicationResourceDictionary>(),
                Mock.Of<IApplicationMediator>(),
                Mock.Of<IFramingAssistantVM>(),
                Mock.Of<IPlateSolverFactory>(),
                Mock.Of<IWindowServiceFactory>(),
                Mock.Of<IDomeFollower>(),
                Mock.Of<IPluggableBehaviorSelector<IStarDetection>>(),
                Mock.Of<IPluggableBehaviorSelector<IStarAnnotator>>(),
                Mock.Of<IImageDataFactory>(),
                Mock.Of<IMeridianFlipVMFactory>(),
                Mock.Of<IAutoFocusVMFactory>(),
                Mock.Of<IImageControlVM>(),
                Mock.Of<IImageStatisticsVM>(),
                Mock.Of<IDomeSynchronization>(),
                Mock.Of<ISequenceMediator>(),
                Mock.Of<IOptionsVM>(),
                Mock.Of<IExposureDataFactory>(),
                Mock.Of<ITwilightCalculator>(),
                Mock.Of<IMessageBroker>(),
                Mock.Of<ISymbolBroker>(),
                Mock.Of<ITemplateLinkResolver>());
        }

        private static PythonScriptingCondition CreateCondition() {
            return new PythonScriptingCondition(
                Mock.Of<IProfileService>(),
                Mock.Of<ICameraMediator>(),
                Mock.Of<ITelescopeMediator>(),
                Mock.Of<IFocuserMediator>(),
                Mock.Of<IFilterWheelMediator>(),
                Mock.Of<IGuiderMediator>(),
                Mock.Of<IRotatorMediator>(),
                Mock.Of<IFlatDeviceMediator>(),
                Mock.Of<IWeatherDataMediator>(),
                Mock.Of<IImagingMediator>(),
                Mock.Of<IApplicationStatusMediator>(),
                Mock.Of<INighttimeCalculator>(),
                Mock.Of<IPlanetariumFactory>(),
                Mock.Of<IImageHistoryVM>(),
                Mock.Of<IDeepSkyObjectSearchVM>(),
                Mock.Of<IDomeMediator>(),
                Mock.Of<IImageSaveMediator>(),
                Mock.Of<ISwitchMediator>(),
                Mock.Of<ISafetyMonitorMediator>(),
                Mock.Of<IApplicationResourceDictionary>(),
                Mock.Of<IApplicationMediator>(),
                Mock.Of<IFramingAssistantVM>(),
                Mock.Of<IPlateSolverFactory>(),
                Mock.Of<IWindowServiceFactory>(),
                Mock.Of<IDomeFollower>(),
                Mock.Of<IPluggableBehaviorSelector<IStarDetection>>(),
                Mock.Of<IPluggableBehaviorSelector<IStarAnnotator>>(),
                Mock.Of<IImageDataFactory>(),
                Mock.Of<IMeridianFlipVMFactory>(),
                Mock.Of<IAutoFocusVMFactory>(),
                Mock.Of<IImageControlVM>(),
                Mock.Of<IImageStatisticsVM>(),
                Mock.Of<IDomeSynchronization>(),
                Mock.Of<ISequenceMediator>(),
                Mock.Of<IOptionsVM>(),
                Mock.Of<IExposureDataFactory>(),
                Mock.Of<ITwilightCalculator>(),
                Mock.Of<IMessageBroker>(),
                Mock.Of<ISymbolBroker>(),
                Mock.Of<ITemplateLinkResolver>());
        }

        private static PythonScriptingTrigger CreateTrigger() {
            return new PythonScriptingTrigger(
                Mock.Of<IProfileService>(),
                Mock.Of<ICameraMediator>(),
                Mock.Of<ITelescopeMediator>(),
                Mock.Of<IFocuserMediator>(),
                Mock.Of<IFilterWheelMediator>(),
                Mock.Of<IGuiderMediator>(),
                Mock.Of<IRotatorMediator>(),
                Mock.Of<IFlatDeviceMediator>(),
                Mock.Of<IWeatherDataMediator>(),
                Mock.Of<IImagingMediator>(),
                Mock.Of<IApplicationStatusMediator>(),
                Mock.Of<INighttimeCalculator>(),
                Mock.Of<IPlanetariumFactory>(),
                Mock.Of<IImageHistoryVM>(),
                Mock.Of<IDeepSkyObjectSearchVM>(),
                Mock.Of<IDomeMediator>(),
                Mock.Of<IImageSaveMediator>(),
                Mock.Of<ISwitchMediator>(),
                Mock.Of<ISafetyMonitorMediator>(),
                Mock.Of<IApplicationResourceDictionary>(),
                Mock.Of<IApplicationMediator>(),
                Mock.Of<IFramingAssistantVM>(),
                Mock.Of<IPlateSolverFactory>(),
                Mock.Of<IWindowServiceFactory>(),
                Mock.Of<IDomeFollower>(),
                Mock.Of<IPluggableBehaviorSelector<IStarDetection>>(),
                Mock.Of<IPluggableBehaviorSelector<IStarAnnotator>>(),
                Mock.Of<IImageDataFactory>(),
                Mock.Of<IMeridianFlipVMFactory>(),
                Mock.Of<IAutoFocusVMFactory>(),
                Mock.Of<IImageControlVM>(),
                Mock.Of<IImageStatisticsVM>(),
                Mock.Of<IDomeSynchronization>(),
                Mock.Of<ISequenceMediator>(),
                Mock.Of<IOptionsVM>(),
                Mock.Of<IExposureDataFactory>(),
                Mock.Of<ITwilightCalculator>(),
                Mock.Of<IMessageBroker>(),
                Mock.Of<ISymbolBroker>(),
                Mock.Of<ITemplateLinkResolver>());
        }
    }
}
